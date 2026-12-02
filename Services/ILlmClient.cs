namespace ResumeSiteBuilder.Services;

/// <summary>附加圖片（例如參考網站截圖），需要支援視覺輸入的模型。</summary>
public sealed record ImageAttachment(string MediaType, byte[] Data, string Name);

/// <summary>對話訊息，Role 為 "user" 或 "assistant"（system prompt 另外傳）。</summary>
public sealed record ChatMessage(string Role, string Content, IReadOnlyList<ImageAttachment>? Images = null);

/// <summary>
/// 單次呼叫的選項。JsonOutput = true 時，支援的後端會啟用 JSON 模式（例如 Ollama format=json）；
/// 產生 HTML 版型時要設為 false。
/// </summary>
public sealed record LlmRequestOptions(int? MaxTokens = null, TimeSpan? Timeout = null, bool JsonOutput = true);

/// <summary>LLM 回應。Truncated = 因輸出長度上限被截斷。</summary>
public sealed record LlmResponse(string Text, bool Truncated, int? InputTokens = null, int? OutputTokens = null);

/// <summary>可替換的推論後端：Claude、Ollama、OpenAI 相容端點、Mock。</summary>
public interface ILlmClient
{
    /// <summary>顯示用名稱，例如「Anthropic Claude (claude-opus-5-5)」</summary>
    string DisplayName { get; }

    Task<LlmResponse> CompleteAsync(string systemPrompt, IReadOnlyList<ChatMessage> messages,
        LlmRequestOptions? options = null, CancellationToken ct = default);
}

/// <summary>推論服務呼叫失敗（網路、授權、速率限制…）。這類錯誤不屬於格式問題，不會觸發自我修正重試。</summary>
public sealed class LlmException(string message, Exception? inner = null, int? statusCode = null) : Exception(message, inner)
{
    /// <summary>HTTP 狀態碼（有的話）；用來判斷是不是「伺服器忙碌」這類可以換模型再試的錯誤</summary>
    public int? StatusCode { get; } = statusCode;
    public bool IsOverloaded => StatusCode is 429 or 500 or 502 or 503 or 504 or 529;
}

/// <summary>設定不完整（例如缺少 API Key）。</summary>
public sealed class LlmConfigurationException(string message) : Exception(message);
