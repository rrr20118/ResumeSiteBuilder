using System.Text;
using System.Text.Json;

namespace ResumeSiteBuilder.Services;

/// <summary>Anthropic Claude Messages API（POST /v1/messages），支援圖片輸入。</summary>
public sealed class ClaudeClient : ILlmClient, IDisposable
{
    private const string ApiVersion = "2023-06-01";
    private readonly HttpClient _http;
    private readonly ClaudeSettings _settings;
    private readonly TimeSpan _defaultTimeout;

    public string DisplayName => $"Anthropic Claude ({_settings.Model})";

    public ClaudeClient(ClaudeSettings settings, string apiKey, TimeSpan timeout)
    {
        _settings = settings;
        _defaultTimeout = timeout;
        _http = LlmHttp.CreateHttpClient(settings.BaseUrl);
        _http.DefaultRequestHeaders.Add("x-api-key", apiKey);
        _http.DefaultRequestHeaders.Add("anthropic-version", ApiVersion);
    }

    public async Task<LlmResponse> CompleteAsync(string systemPrompt, IReadOnlyList<ChatMessage> messages,
        LlmRequestOptions? options = null, CancellationToken ct = default)
    {
        var payload = new Dictionary<string, object?>
        {
            ["model"] = _settings.Model,
            ["max_tokens"] = options?.MaxTokens ?? _settings.MaxTokens,
            ["system"] = systemPrompt,
            ["messages"] = messages.Select(m => new { role = m.Role, content = BuildContent(m) }).ToArray(),
        };

        var body = await LlmHttp.PostJsonAsync(_http, "v1/messages", payload, "Claude API", status => status switch
        {
            400 => "請求格式被拒絕：若有附截圖，請確認圖片小於 5 MB 且為 PNG / JPEG / WebP / GIF。",
            401 => $"API Key 無效，請確認環境變數 {_settings.ApiKeyEnv} 的值。",
            403 => "此 API Key 沒有存取權限。",
            404 => $"找不到模型「{_settings.Model}」，請確認 appsettings.json 的 Llm.Claude.Model。",
            413 => "請求太大：請縮小參考截圖或改用較短的參考 HTML。",
            429 => "已達速率或額度上限，請稍後再試或檢查帳戶用量。",
            _ => null,
        }, options?.Timeout ?? _defaultTimeout, ct);

        using var doc = JsonDocument.Parse(body);
        var root = doc.RootElement;

        var text = new StringBuilder();
        if (root.TryGetProperty("content", out var content) && content.ValueKind == JsonValueKind.Array)
        {
            foreach (var block in content.EnumerateArray())
            {
                if (block.TryGetProperty("type", out var type) && type.GetString() == "text" &&
                    block.TryGetProperty("text", out var t))
                {
                    text.Append(t.GetString());
                }
            }
        }

        var stopReason = root.TryGetProperty("stop_reason", out var sr) ? sr.GetString() : null;
        int? inTok = null, outTok = null;
        if (root.TryGetProperty("usage", out var usage))
        {
            if (usage.TryGetProperty("input_tokens", out var i) && i.ValueKind == JsonValueKind.Number) inTok = i.GetInt32();
            if (usage.TryGetProperty("output_tokens", out var o) && o.ValueKind == JsonValueKind.Number) outTok = o.GetInt32();
        }

        return new LlmResponse(text.ToString(), stopReason == "max_tokens", inTok, outTok);
    }

    /// <summary>沒有圖片時傳字串；有圖片時傳 content blocks（圖片在前、文字在後）。</summary>
    private static object BuildContent(ChatMessage m)
    {
        if (m.Images is not { Count: > 0 }) return m.Content;
        var blocks = new List<object>();
        foreach (var img in m.Images)
            blocks.Add(new { type = "image", source = new { type = "base64", media_type = img.MediaType, data = Convert.ToBase64String(img.Data) } });
        blocks.Add(new { type = "text", text = m.Content });
        return blocks;
    }

    public void Dispose() => _http.Dispose();
}
