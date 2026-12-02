using System.Diagnostics;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;

namespace ResumeSiteBuilder.Services;

/// <summary>
/// 本機 / 內網模型用戶端，支援兩種協定：
///  - ApiStyle = "ollama"：POST {BaseUrl}/api/chat（Ollama 原生；JSON 模式時啟用 format=json）
///  - ApiStyle = "openai"：POST {BaseUrl}/chat/completions（vLLM、LM Studio、LiteLLM、內網 OpenAI 相容閘道）
/// 截圖需要視覺模型（例如 qwen2.5vl、llava、gemma3）。
/// </summary>
public sealed class OllamaClient : ILlmClient, IDisposable
{
    private readonly HttpClient _http;
    private readonly OllamaSettings _settings;
    private readonly bool _openAiStyle;
    private readonly TimeSpan _defaultTimeout;

    private readonly string? _label;

    public string DisplayName => _label ?? (_openAiStyle
        ? $"OpenAI 相容端點 ({_settings.Model} @ {_settings.BaseUrl})"
        : $"Ollama ({_settings.Model} @ {_settings.BaseUrl})");

    public OllamaClient(OllamaSettings settings, bool openAiStyle, string? apiKey, TimeSpan timeout, string? label = null)
    {
        _label = label;
        _settings = settings;
        _openAiStyle = openAiStyle;
        _defaultTimeout = timeout;
        _http = LlmHttp.CreateHttpClient(settings.BaseUrl);
        if (!string.IsNullOrWhiteSpace(apiKey))
            _http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", apiKey);
    }

    public Task<LlmResponse> CompleteAsync(string systemPrompt, IReadOnlyList<ChatMessage> messages,
        LlmRequestOptions? options = null, CancellationToken ct = default)
        => _openAiStyle ? CompleteOpenAiAsync(systemPrompt, messages, options, ct) : CompleteOllamaAsync(systemPrompt, messages, options, ct);

    private async Task<LlmResponse> CompleteOllamaAsync(string systemPrompt, IReadOnlyList<ChatMessage> messages, LlmRequestOptions? options, CancellationToken ct)
    {
        var jsonMode = options?.JsonOutput ?? true;
        var msgs = new List<object> { new { role = "system", content = systemPrompt } };
        foreach (var m in messages)
        {
            if (m.Images is { Count: > 0 })
                msgs.Add(new { role = m.Role, content = m.Content, images = m.Images.Select(i => Convert.ToBase64String(i.Data)).ToArray() });
            else
                msgs.Add(new { role = m.Role, content = m.Content });
        }

        var payload = new Dictionary<string, object?>
        {
            ["model"] = _settings.Model,
            ["messages"] = msgs,
            ["stream"] = true,                  // 串流：本機模型很慢，邊產生邊顯示進度
            ["think"] = _settings.Think,        // 思考型模型（qwen3.5、deepseek-r1…）預設關閉思考，否則輸出額度會被思考用光
            ["options"] = new Dictionary<string, object>
            {
                ["temperature"] = jsonMode ? 0 : 0.4,
                ["num_predict"] = options?.MaxTokens ?? _settings.MaxTokens,
                ["num_ctx"] = jsonMode ? 16384 : 32768,
            },
        };
        if (jsonMode) payload["format"] = "json";

        // 本機模型取「設定的逾時」與「這次呼叫要求的逾時」中較長者
        var timeout = options?.Timeout is { } t && t > _defaultTimeout ? t : _defaultTimeout;
        return await StreamAsync(payload, timeout, ct);
    }

    private async Task<LlmResponse> StreamAsync(Dictionary<string, object?> payload, TimeSpan timeout, CancellationToken ct)
    {
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(timeout);
        LlmException Timeout(Exception ex) => new($"Ollama 回應逾時（超過 {timeout.TotalMinutes:0} 分鐘）。可調高 appsettings.json 的 Llm.Ollama.TimeoutSeconds，或改用較小的模型。", ex);

        HttpResponseMessage resp;
        try
        {
            var req = new HttpRequestMessage(HttpMethod.Post, "api/chat") { Content = System.Net.Http.Json.JsonContent.Create(payload) };
            resp = await _http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, cts.Token);
        }
        catch (HttpRequestException ex)
        {
            throw new LlmException($"無法連線到 Ollama（{_settings.BaseUrl}）：{ex.Message}\n    → 請確認 Ollama 已啟動（Windows 右下角有羊駝圖示）。", ex);
        }
        catch (OperationCanceledException ex) when (!ct.IsCancellationRequested) { throw Timeout(ex); }

        using (resp)
        {
            if (!resp.IsSuccessStatusCode)
            {
                var err = await resp.Content.ReadAsStringAsync(ct);
                var hint = (int)resp.StatusCode == 404 ? $"\n    → 找不到模型，請先下載：ollama pull {_settings.Model}（或在 Ollama 視窗中選擇此模型）" : "";
                throw new LlmException($"Ollama 回傳 HTTP {(int)resp.StatusCode}：{err.Trim()}{hint}");
            }

            var text = new StringBuilder();
            var counter = new int[1];
            var sw = Stopwatch.StartNew();
            bool truncated = false;
            int? inTok = null, outTok = null;

            using var tickCts = new CancellationTokenSource();
            var ticker = Task.Run(async () =>
            {
                while (!tickCts.IsCancellationRequested)
                {
                    try { await Task.Delay(2000, tickCts.Token); } catch (OperationCanceledException) { break; }
                    var n = Volatile.Read(ref counter[0]);
                    var elapsed = sw.Elapsed.ToString(@"mm\:ss");
                    ConsoleUi.Progress(n == 0
                        ? $"等待模型回應… {elapsed}（第一次要載入模型、讀取內容，可能需要 1–3 分鐘）"
                        : $"生成中… {n:N0} tokens（{n / Math.Max(1, sw.Elapsed.TotalSeconds - firstTokenAt):0.0} tok/s）{elapsed}");
                }
            });

            try
            {
                await using var stream = await resp.Content.ReadAsStreamAsync(cts.Token);
                using var reader = new StreamReader(stream, Encoding.UTF8);
                string? line;
                while ((line = await reader.ReadLineAsync(cts.Token)) is not null)
                {
                    if (line.Length == 0) continue;
                    using var doc = JsonDocument.Parse(line);
                    var root = doc.RootElement;
                    if (root.TryGetProperty("error", out var e)) throw new LlmException("Ollama 錯誤：" + e.GetString());
                    if (root.TryGetProperty("message", out var m) && m.TryGetProperty("content", out var c) && c.GetString() is { Length: > 0 } piece)
                    {
                        if (counter[0] == 0) firstTokenAt = sw.Elapsed.TotalSeconds;
                        text.Append(piece);
                        Interlocked.Increment(ref counter[0]);
                    }
                    if (root.TryGetProperty("done", out var done) && done.GetBoolean())
                    {
                        truncated = root.TryGetProperty("done_reason", out var dr) && dr.GetString() == "length";
                        if (root.TryGetProperty("prompt_eval_count", out var p) && p.ValueKind == JsonValueKind.Number) inTok = p.GetInt32();
                        if (root.TryGetProperty("eval_count", out var ec) && ec.ValueKind == JsonValueKind.Number) outTok = ec.GetInt32();
                        break;
                    }
                }
            }
            catch (OperationCanceledException ex) when (!ct.IsCancellationRequested) { throw Timeout(ex); }
            finally
            {
                tickCts.Cancel();
                await ticker;
                ConsoleUi.ProgressDone();
            }
            ConsoleUi.Dim($"本機模型完成：{outTok ?? counter[0]:N0} tokens，耗時 {sw.Elapsed:mm\\:ss}");
            return new LlmResponse(text.ToString(), truncated, inTok, outTok);
        }
    }

    private double firstTokenAt;
    private int _modelIndex;

    private async Task<LlmResponse> CompleteOpenAiAsync(string systemPrompt, IReadOnlyList<ChatMessage> messages, LlmRequestOptions? options, CancellationToken ct)
    {
        var msgs = new List<object> { new { role = "system", content = systemPrompt } };
        foreach (var m in messages)
        {
            if (m.Images is { Count: > 0 })
            {
                var parts = new List<object> { new { type = "text", text = m.Content } };
                parts.AddRange(m.Images.Select(i => (object)new { type = "image_url", image_url = new { url = $"data:{i.MediaType};base64,{Convert.ToBase64String(i.Data)}" } }));
                msgs.Add(new { role = m.Role, content = parts });
            }
            else msgs.Add(new { role = m.Role, content = m.Content });
        }

        // 主模型忙碌（重試後仍 429/5xx）或已淘汰（404）時，依序改用備用模型；換成功後這次執行都沿用
        var models = new[] { _settings.Model }.Concat(_settings.FallbackModels ?? []).Where(m => !string.IsNullOrWhiteSpace(m)).Distinct().ToList();
        string body;
        while (true)
        {
            var model = models[Math.Min(_modelIndex, models.Count - 1)];
            var payload = new Dictionary<string, object?>
            {
                ["model"] = model,
                ["messages"] = msgs,
                ["temperature"] = (options?.JsonOutput ?? true) ? 0 : 0.4,
                ["max_tokens"] = options?.MaxTokens ?? _settings.MaxTokens,
                ["stream"] = false,
            };
            try
            {
                body = await LlmHttp.PostJsonAsync(_http, "chat/completions", payload, _label is null ? "OpenAI 相容端點" : $"{_label.Split(' ')[0]} ({model})", status => status switch
                {
                    401 => $"端點需要金鑰，請設定環境變數 {_settings.ApiKeyEnv}。",
                    404 => "找不到端點或模型：請確認 appsettings.json 裡的 Model 名稱（雲端服務會淘汰舊型號）；自架端點的 BaseUrl 通常需要包含 /v1。",
                    503 or 529 => "服務暫時忙碌，通常幾分鐘後就會恢復，請稍後再執行一次。",
                    _ => null,
                }, options?.Timeout ?? _defaultTimeout, ct);
                break;
            }
            catch (LlmException ex) when ((ex.IsOverloaded || ex.StatusCode == 404) && _modelIndex < models.Count - 1)
            {
                _modelIndex++;
                ConsoleUi.Warn($"{model} {(ex.StatusCode == 404 ? "無法使用" : "目前太忙")}，改用備用模型 {models[_modelIndex]}");
            }
        }

        using var doc = JsonDocument.Parse(body);
        var root = doc.RootElement;
        string text = "";
        bool truncated = false;
        if (root.TryGetProperty("choices", out var choices) && choices.ValueKind == JsonValueKind.Array && choices.GetArrayLength() > 0)
        {
            var first = choices[0];
            if (first.TryGetProperty("message", out var msg) && msg.TryGetProperty("content", out var c)) text = c.GetString() ?? "";
            truncated = first.TryGetProperty("finish_reason", out var fr) && fr.GetString() == "length";
        }
        int? inTok = null, outTok = null;
        if (root.TryGetProperty("usage", out var u))
        {
            if (u.TryGetProperty("prompt_tokens", out var pt) && pt.ValueKind == JsonValueKind.Number) inTok = pt.GetInt32();
            if (u.TryGetProperty("completion_tokens", out var ctk) && ctk.ValueKind == JsonValueKind.Number) outTok = ctk.GetInt32();
        }
        return new LlmResponse(text, truncated, inTok, outTok);
    }

    public void Dispose() => _http.Dispose();
}
