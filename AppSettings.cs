using System.Text.Json;

namespace ResumeSiteBuilder;

/// <summary>
/// 設定來源優先序：CLI 參數 &gt; 環境變數 &gt; appsettings.json &gt; 程式預設值。
/// API Key 一律只從環境變數讀取（變數名稱由 ApiKeyEnv 指定），不會寫在設定檔或程式碼中。
/// </summary>
public sealed class AppSettings
{
    public LlmSettings Llm { get; set; } = new();
    public PathSettings Paths { get; set; } = new();
    public PrivacySettings Privacy { get; set; } = new();
    public DesignSettings Design { get; set; } = new();
    public PdfSettings Pdf { get; set; } = new();
    public AdminSettings Admin { get; set; } = new();
    public WorkSettings Work { get; set; } = new();
    public SiteSettings Site { get; set; } = new();

    public static AppSettings Load(string root)
    {
        var path = Path.Combine(root, "appsettings.json");
        var settings = new AppSettings();
        if (File.Exists(path))
        {
            try
            {
                settings = JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(path), new JsonSerializerOptions
                {
                    PropertyNameCaseInsensitive = true,
                    ReadCommentHandling = JsonCommentHandling.Skip,
                    AllowTrailingCommas = true,
                }) ?? new AppSettings();
            }
            catch (JsonException ex)
            {
                throw new InvalidOperationException($"appsettings.json 格式錯誤：{ex.Message}", ex);
            }
        }

        settings.Llm ??= new LlmSettings();
        settings.Llm.Claude ??= new ClaudeSettings();
        settings.Llm.Ollama ??= new OllamaSettings();
        settings.Llm.Gemini ??= new GeminiSettings();
        settings.Paths ??= new PathSettings();
        settings.Privacy ??= new PrivacySettings();
        settings.Design ??= new DesignSettings();
        settings.Pdf ??= new PdfSettings();
        settings.Admin ??= new AdminSettings();
        settings.Work ??= new WorkSettings();
        settings.Site ??= new SiteSettings();
        settings.ApplyEnvironment();
        return settings;
    }

    private void ApplyEnvironment()
    {
        // 先套用 Provider，Model / BaseUrl 才會落在正確的區段
        if (Env("RSB_PROVIDER") is { } provider) Llm.Provider = provider;
        if (Env("RSB_MODEL") is { } model) Llm.SetModel(model);
        if (Env("RSB_BASE_URL") is { } baseUrl) Llm.SetBaseUrl(baseUrl);
        if (Env("RSB_PRIVACY_MODE") is { } mode) Privacy.Mode = mode;
    }

    private static string? Env(string name)
    {
        var v = Environment.GetEnvironmentVariable(name);
        return string.IsNullOrWhiteSpace(v) ? null : v.Trim();
    }
}

public sealed class LlmSettings
{
    /// <summary>claude | ollama | openai</summary>
    public string Provider { get; set; } = "claude";
    /// <summary>結構驗證失敗時，把錯誤回饋給模型重試的次數（不含第一次）</summary>
    public int MaxRetries { get; set; } = 2;
    public int TimeoutSeconds { get; set; } = 180;
    public ClaudeSettings Claude { get; set; } = new();
    public OllamaSettings Ollama { get; set; } = new();
    public GeminiSettings Gemini { get; set; } = new();

    public string NormalizedProvider => (Provider ?? "claude").Trim().ToLowerInvariant();
    public bool IsClaude => NormalizedProvider is "claude" or "anthropic";
    public bool IsGemini => NormalizedProvider is "gemini" or "google";
    /// <summary>雲端服務（速度快、不需本機算力）；本機模型才需要長逾時與 CPU 提醒</summary>
    public bool IsCloud => IsClaude || IsGemini;

    public void SetModel(string model)
    {
        if (IsClaude) Claude.Model = model; else if (IsGemini) Gemini.Model = model; else Ollama.Model = model;
    }

    public void SetBaseUrl(string url)
    {
        if (IsClaude) Claude.BaseUrl = url; else if (IsGemini) Gemini.BaseUrl = url; else Ollama.BaseUrl = url;
    }
}

/// <summary>Google Gemini，走官方的 OpenAI 相容端點（/v1beta/openai/chat/completions）。</summary>
public sealed class GeminiSettings
{
    public string BaseUrl { get; set; } = "https://generativelanguage.googleapis.com/v1beta/openai/";
    public string Model { get; set; } = "gemini-3.5-flash";
    /// <summary>Gemini 是思考型模型，思考 token 也算在輸出額度內，所以給大一點</summary>
    public int MaxTokens { get; set; } = 16384;
    public string ApiKeyEnv { get; set; } = "GEMINI_API_KEY";
    /// <summary>主模型忙碌（HTTP 503）或被淘汰（404）時，依序改用的備用模型</summary>
    public List<string> FallbackModels { get; set; } = ["gemini-3.5-flash-lite", "gemini-flash-latest"];
}

public sealed class ClaudeSettings
{
    public string BaseUrl { get; set; } = "https://api.anthropic.com";
    public string Model { get; set; } = "claude-opus-5-5";
    public int MaxTokens { get; set; } = 8192;
    public string ApiKeyEnv { get; set; } = "ANTHROPIC_API_KEY";
}

public sealed class OllamaSettings
{
    public string BaseUrl { get; set; } = "http://localhost:11434";
    public string Model { get; set; } = "qwen2.5:14b";
    /// <summary>ollama = 原生 /api/chat；openai = OpenAI 相容 /chat/completions</summary>
    public string ApiStyle { get; set; } = "ollama";
    public int MaxTokens { get; set; } = 8192;
    /// <summary>思考型模型（qwen3.5、deepseek-r1）是否開啟思考；關閉才不會把輸出額度用在思考上</summary>
    public bool Think { get; set; } = false;
    /// <summary>本機模型（尤其只用 CPU）很慢，給比雲端更長的逾時</summary>
    public int TimeoutSeconds { get; set; } = 1800;
    /// <summary>OpenAI 相容端點若需要金鑰，從此環境變數讀取（可留空）</summary>
    public string ApiKeyEnv { get; set; } = "OPENAI_API_KEY";
    /// <summary>主模型忙碌或淘汰時依序改用的備用模型（OpenAI 相容模式）</summary>
    public List<string> FallbackModels { get; set; } = new();
}

public sealed class PathSettings
{
    public string Input { get; set; } = "input";
    public string Output { get; set; } = "output";
    public string Template { get; set; } = "Templates/retro.template.html";
    /// <summary>私人資料夾：profile.json、private.json、備份、投遞版 PDF、後台通行碼（不部署）</summary>
    public string Data { get; set; } = "data";
}

public sealed class PdfSettings
{
    public bool Enabled { get; set; } = true;
    public string Template { get; set; } = "Templates/print.template.html";
    /// <summary>公開版（放在 output/，網站上提供下載）</summary>
    public string PublicFileName { get; set; } = "resume.pdf";
    /// <summary>投遞版（含手機，放在 data/，不會被部署）</summary>
    public string ApplyFileName { get; set; } = "resume-apply.pdf";
}

public sealed class AdminSettings
{
    public int Port { get; set; } = 5080;
}

/// <summary>--style：依參考範本由 AI 設計版型</summary>
public sealed class DesignSettings
{
    /// <summary>版型 HTML 較長，需要比解析履歷更大的輸出上限</summary>
    public int MaxTokens { get; set; } = 16000;
    public int TimeoutSeconds { get; set; } = 600;
    public int MaxRetries { get; set; } = 2;
    /// <summary>用 Edge / Chrome 無頭模式實際渲染驗證</summary>
    public bool VerifyInBrowser { get; set; } = true;
    /// <summary>留空 = 自動尋找 Edge / Chrome</summary>
    public string BrowserPath { get; set; } = "";
}

public sealed class PrivacySettings
{
    /// <summary>mask | warn | strict</summary>
    public string Mode { get; set; } = "mask";
    public bool MaskBeforeLlm { get; set; } = true;
}

/// <summary>路徑解析：支援在專案目錄執行 dotnet run，也支援直接執行 bin 下的 exe。</summary>
public static class AppPaths
{
    /// <summary>是否在 Docker 容器裡執行（微軟官方 .NET 映像檔會設定這個環境變數）</summary>
    public static bool InContainer => string.Equals(Environment.GetEnvironmentVariable("DOTNET_RUNNING_IN_CONTAINER"), "true", StringComparison.OrdinalIgnoreCase);

    public static string ResolveRoot()
    {
        var cwd = Directory.GetCurrentDirectory();
        if (File.Exists(Path.Combine(cwd, "appsettings.json"))) return cwd;

        // 從執行檔位置往上找專案根目錄（含 .csproj）
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, "ResumeSiteBuilder.csproj"))) return dir.FullName;
        }
        return File.Exists(Path.Combine(AppContext.BaseDirectory, "appsettings.json")) ? AppContext.BaseDirectory : cwd;
    }

    public static string Resolve(string root, string path)
        => Path.GetFullPath(Path.IsPathRooted(path) ? path : Path.Combine(root, path));

    public static string Display(string root, string fullPath)
    {
        var rel = Path.GetRelativePath(root, fullPath);
        return rel.StartsWith("..", StringComparison.Ordinal) ? fullPath : rel.Replace('\\', '/');
    }
}

/// <summary>掃描工作成果（--scan-work / 後台「掃描建議」）：沿用「工作成果統計」工具的統計結果。</summary>
public sealed class WorkSettings
{
    /// <summary>工作成果統計工具的資料夾（內含 report.js 與 config.json），相對於專案根目錄</summary>
    public string StatsTool { get; set; } = "../工作成果統計";
    /// <summary>建議放進履歷的公司專案數上限（AI 會挑 3 到這個數字）</summary>
    public int MaxProjects { get; set; } = 4;
    /// <summary>履歷上的專案總數上限（公司專案 + 個人專案 + 原有的）；套用掃描建議時超過的舊專案會被移除</summary>
    public int MaxTotalProjects { get; set; } = 5;
    /// <summary>同一個上層資料夾的多個 repo 合併成一個專案（例如主系統 + 子系統）</summary>
    public bool GroupByFolder { get; set; } = true;
    /// <summary>最後一筆 commit 在幾天內，期間就寫「仍在進行」</summary>
    public int OngoingDays { get; set; } = 14;
    /// <summary>個人專案（不屬於公司、不計入公司經歷）：從 git 紀錄、專案檔與 README 整理事實，由 AI 寫成條目</summary>
    public List<PersonalProjectSetting> PersonalProjects { get; set; } = [new() { Path = ".", Name = "AI 履歷網站生成器（ResumeSiteBuilder）" }];
}

/// <summary>自己的網站：網頁版隱藏連到自己的連結，PDF 保留並標成 SelfLinkLabel（沒寫就自動補上）。</summary>
public sealed class SiteSettings
{
    /// <summary>網站網址，例如自訂網域 https://example.dev/。留空則從「發布履歷網站」記住的 GitHub Pages repo 推算</summary>
    public string PublicUrl { get; set; } = "";
    public string SelfLinkLabel { get; set; } = "個人網站";
}

public sealed class PersonalProjectSetting
{
    /// <summary>專案資料夾（相對於本專案根目錄，"." = 本專案）</summary>
    public string Path { get; set; } = ".";
    /// <summary>履歷上的專案名稱</summary>
    public string Name { get; set; } = "";
    /// <summary>擔任角色；AI 協作開發的專案請誠實標示</summary>
    public string Role { get; set; } = "個人專案（AI 協作開發）";
    /// <summary>公開的專案連結（私人 repo 請留空，別人點了會看到 404）</summary>
    public string Link { get; set; } = "";
}
