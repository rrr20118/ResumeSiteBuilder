namespace ResumeSiteBuilder.Services;

public static class LlmClientFactory
{
    public static ILlmClient Create(AppSettings settings, bool mock, bool mockRetryDemo)
    {
        if (mock) return new MockLlmClient(mockRetryDemo);

        var llm = settings.Llm;
        var timeout = TimeSpan.FromSeconds(Math.Clamp(llm.TimeoutSeconds, 10, 1800));

        switch (llm.NormalizedProvider)
        {
            case "claude" or "anthropic":
            {
                var envName = string.IsNullOrWhiteSpace(llm.Claude.ApiKeyEnv) ? "ANTHROPIC_API_KEY" : llm.Claude.ApiKeyEnv;
                var key = Environment.GetEnvironmentVariable(envName);
                if (string.IsNullOrWhiteSpace(key))
                {
                    throw new LlmConfigurationException(
                        $"""
                        尚未設定環境變數 {envName}，無法呼叫 Claude API。

                          選項 A：設定 API Key 後重新執行
                            PowerShell： $env:{envName} = "sk-ant-..."
                            CMD：        set {envName}=sk-ant-...
                            Bash：       export {envName}=sk-ant-...

                          選項 B：先用內建範例資料預覽網頁效果
                            dotnet run -- --mock

                          選項 C：改用本機 Ollama
                            dotnet run -- --provider ollama --model qwen2.5:14b
                        """);
                }
                return new ClaudeClient(llm.Claude, key.Trim(), timeout);
            }

            case "gemini" or "google":
            {
                var g = llm.Gemini;
                var envName = string.IsNullOrWhiteSpace(g.ApiKeyEnv) ? "GEMINI_API_KEY" : g.ApiKeyEnv;
                var key = Environment.GetEnvironmentVariable(envName);
                if (string.IsNullOrWhiteSpace(key))
                {
                    throw new LlmConfigurationException(
                        $"""
                        尚未設定環境變數 {envName}，無法呼叫 Gemini API。

                          PowerShell（只對目前視窗有效）： $env:{envName} = "你的金鑰"
                          永久設定（之後開新視窗都有效）： setx {envName} "你的金鑰"

                          或改用本機 Ollama：dotnet run -- --provider ollama
                        """);
                }
                var asOpenAi = new OllamaSettings
                {
                    BaseUrl = g.BaseUrl, Model = g.Model, MaxTokens = g.MaxTokens, ApiStyle = "openai", ApiKeyEnv = envName, FallbackModels = g.FallbackModels ?? new(),
                };
                return new OllamaClient(asOpenAi, openAiStyle: true, key.Trim(), timeout, $"Gemini ({g.Model})");
            }

            case "ollama":
            {
                var openAiStyle = string.Equals(llm.Ollama.ApiStyle, "openai", StringComparison.OrdinalIgnoreCase);
                return new OllamaClient(llm.Ollama, openAiStyle, ReadOptionalKey(llm.Ollama), LocalTimeout(llm, timeout));
            }

            case "openai" or "openai-compatible":
                return new OllamaClient(llm.Ollama, openAiStyle: true, ReadOptionalKey(llm.Ollama), LocalTimeout(llm, timeout));

            default:
                throw new LlmConfigurationException($"未知的推論來源「{llm.Provider}」，可用值：gemini | claude | ollama | openai");
        }
    }

    private static TimeSpan LocalTimeout(LlmSettings llm, TimeSpan fallback)
        => llm.Ollama.TimeoutSeconds > 0 ? TimeSpan.FromSeconds(Math.Clamp(llm.Ollama.TimeoutSeconds, 30, 7200)) : fallback;

    private static string? ReadOptionalKey(OllamaSettings s)
        => string.IsNullOrWhiteSpace(s.ApiKeyEnv) ? null : Environment.GetEnvironmentVariable(s.ApiKeyEnv);
}
