using System.Net.Http.Json;
using System.Text.Json;

namespace ResumeSiteBuilder.Services;

/// <summary>共用 HTTP 呼叫：暫時性錯誤（429/5xx/529/網路中斷）自動退避重試，其餘錯誤轉成易讀訊息。</summary>
internal static class LlmHttp
{
    private static readonly HashSet<int> TransientStatus = [408, 429, 500, 502, 503, 504, 529];
    private const int MaxTransientRetries = 4;

    /// <summary>HttpClient 本身不設逾時（Infinite），由這裡依每次呼叫的 timeout 控制，讓「解析」與「設計版型」可用不同上限。</summary>
    public static HttpClient CreateHttpClient(string baseUrl) => new()
    {
        BaseAddress = new Uri(baseUrl.TrimEnd('/') + "/"),
        Timeout = Timeout.InfiniteTimeSpan,
    };

    public static async Task<string> PostJsonAsync(
        HttpClient http, string relativeUrl, object payload, string providerName,
        Func<int, string?>? hintForStatus, TimeSpan timeout, CancellationToken ct)
    {
        var target = new Uri(http.BaseAddress!, relativeUrl);
        for (var attempt = 0; ; attempt++)
        {
            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeoutCts.CancelAfter(timeout);
            int status;
            string body;
            TimeSpan? retryAfter;
            try
            {
                using var req = new HttpRequestMessage(HttpMethod.Post, target) { Content = JsonContent.Create(payload) };
                using var resp = await http.SendAsync(req, timeoutCts.Token);
                body = await resp.Content.ReadAsStringAsync(timeoutCts.Token);
                if (resp.IsSuccessStatusCode) return body;
                status = (int)resp.StatusCode;
                retryAfter = resp.Headers.RetryAfter?.Delta;
            }
            catch (HttpRequestException ex) when (attempt < MaxTransientRetries)
            {
                ConsoleUi.Dim($"連線失敗（{ex.Message}），{Backoff(attempt).TotalSeconds:0} 秒後重試…");
                await Task.Delay(Backoff(attempt), ct);
                continue;
            }
            catch (HttpRequestException ex)
            {
                throw new LlmException($"無法連線到 {providerName}（{target}）：{ex.Message}", ex);
            }
            catch (OperationCanceledException ex) when (!ct.IsCancellationRequested)
            {
                throw new LlmException($"{providerName} 回應逾時（超過 {timeout.TotalSeconds:0} 秒）。可調高 appsettings.json 的 TimeoutSeconds。", ex);
            }

            if (TransientStatus.Contains(status) && attempt < MaxTransientRetries)
            {
                var wait = retryAfter ?? Backoff(attempt);
                if (wait > TimeSpan.FromSeconds(60)) wait = TimeSpan.FromSeconds(60);
                ConsoleUi.Dim($"{providerName} 暫時無法服務（HTTP {status}），{wait.TotalSeconds:0} 秒後重試…");
                await Task.Delay(wait, ct);
                continue;
            }

            var detail = ExtractErrorMessage(body);
            var hint = hintForStatus?.Invoke(status);
            throw new LlmException($"{providerName} 回傳 HTTP {status}{(detail is null ? "" : $"：{detail}")}{(hint is null ? "" : $"\n    → {hint}")}", null, status);
        }
    }

    // 雲端「伺服器忙碌」通常要幾十秒才恢復：3 → 8 → 20 → 40 秒（共約 1 分多鐘）
    private static TimeSpan Backoff(int attempt) => TimeSpan.FromSeconds(attempt switch { 0 => 3, 1 => 8, 2 => 20, _ => 40 });

    /// <summary>相容 Anthropic / OpenAI（{"error":{"message":..}}）與 Ollama（{"error":".."}）的錯誤格式。</summary>
    private static string? ExtractErrorMessage(string body)
    {
        if (string.IsNullOrWhiteSpace(body)) return null;
        try
        {
            using var doc = JsonDocument.Parse(body);
            if (doc.RootElement.ValueKind == JsonValueKind.Object && doc.RootElement.TryGetProperty("error", out var err))
            {
                if (err.ValueKind == JsonValueKind.String) return err.GetString();
                if (err.ValueKind == JsonValueKind.Object && err.TryGetProperty("message", out var m)) return m.GetString();
            }
        }
        catch (JsonException) { /* 非 JSON 錯誤頁 */ }
        return body.Length > 300 ? body[..300] + "…" : body;
    }
}
