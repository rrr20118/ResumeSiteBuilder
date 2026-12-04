namespace ResumeSiteBuilder;

public sealed class CliOptions
{
    public bool ShowHelp { get; private set; }
    public bool Mock { get; private set; }
    public bool MockRetryDemo { get; private set; }
    public string? Input { get; private set; }
    public string? Output { get; private set; }
    public string? Provider { get; private set; }
    public string? Model { get; private set; }
    public string? FromJson { get; private set; }
    public string? Privacy { get; private set; }
    public string? Theme { get; private set; }
    public bool ExtractOnly { get; private set; }
    public string? Style { get; private set; }
    public string? StyleNote { get; private set; }
    public string? TemplateName { get; private set; }
    public bool Admin { get; private set; }
    public bool Lan { get; private set; }
    public int? Port { get; private set; }
    public bool ResetToken { get; private set; }
    public bool NoPdf { get; private set; }
    public bool ScanWork { get; private set; }
    /// <summary>--stats：用現成的統計檔（report.js 的 JSON 或 Excel），不執行統計工具</summary>
    public string? StatsFile { get; private set; }
    /// <summary>--force：統計沒變也重新請 AI 產生建議</summary>
    public bool Force { get; private set; }
    public string? Tab { get; private set; }
    public string? Error { get; private set; }

    public static CliOptions Parse(string[] args)
    {
        var o = new CliOptions();
        for (var i = 0; i < args.Length; i++)
        {
            var a = args[i];
            string? Next()
            {
                if (i + 1 < args.Length && !args[i + 1].StartsWith("--", StringComparison.Ordinal)) return args[++i];
                o.Error ??= $"參數 {a} 需要一個值";
                return null;
            }

            switch (a.ToLowerInvariant())
            {
                case "-h" or "--help" or "/?": o.ShowHelp = true; break;
                case "--mock": o.Mock = true; break;
                case "--mock-retry-demo": o.Mock = true; o.MockRetryDemo = true; break;
                case "--input" or "-i": o.Input = Next(); break;
                case "--output" or "-o": o.Output = Next(); break;
                case "--provider" or "-p": o.Provider = Next(); break;
                case "--model" or "-m": o.Model = Next(); break;
                case "--from-json": o.FromJson = Next(); break;
                case "--privacy": o.Privacy = Next(); break;
                case "--theme" or "-t": o.Theme = Next(); break;
                case "--extract-only": o.ExtractOnly = true; break;
                case "--style" or "-s": o.Style = Next(); break;
                case "--style-note": o.StyleNote = Next(); break;
                case "--save-as": o.TemplateName = Next(); break;
                case "--admin": o.Admin = true; break;
                case "--lan": o.Lan = true; break;
                case "--port": o.Port = int.TryParse(Next(), out var port) && port is > 0 and < 65536 ? port : null; if (o.Port is null) o.Error ??= "--port 需要 1–65535 的數字"; break;
                case "--reset-token": o.ResetToken = true; break;
                case "--no-pdf": o.NoPdf = true; break;
                case "--scan-work": o.ScanWork = true; break;
                case "--stats": o.StatsFile = Next(); o.ScanWork = true; break;
                case "--force": o.Force = true; break;
                case "--tab": o.Tab = Next()?.Trim().ToLowerInvariant(); break;
                default: o.Error ??= $"無法辨識的參數：{a}"; break;
            }
        }
        return o;
    }

    public void ApplyTo(AppSettings s)
    {
        if (Provider is not null) s.Llm.Provider = Provider;
        if (Model is not null) s.Llm.SetModel(Model);
        if (Privacy is not null) s.Privacy.Mode = Privacy;
        if (Theme is not null) s.Paths.Template = ThemeToTemplate(Theme);
        if (NoPdf) s.Pdf.Enabled = false;
    }

    /// <summary>retro → Templates/retro.template.html；modern → Templates/index.template.html（Tailwind 現代版型）</summary>
    public static string ThemeToTemplate(string theme)
    {
        var t = theme.Trim().ToLowerInvariant();
        return t is "modern" or "index" ? "Templates/index.template.html" : $"Templates/{t}.template.html";
    }

    public static void PrintHelp()
    {
        Console.WriteLine("""
        用法：dotnet run -- [選項]

          --mock                 不呼叫任何 API，使用內建範例資料產出網頁（預覽版型用）
          --mock-retry-demo      同 --mock，但模擬第一次回傳壞掉的 JSON，展示自我修正重試流程
          -i, --input <路徑>     履歷檔案或資料夾（預設 input/，支援 .pdf / .md / .txt）
          -o, --output <資料夾>  輸出資料夾（預設 output）
          -p, --provider <名稱>  gemini | claude | ollama | openai（覆寫設定檔）
          -m, --model <模型>     覆寫目前推論來源的模型名稱
              --from-json <路徑> 跳過 AI 解析，直接用既有的 profile.json 重新渲染網頁（調整版型時免費快速）
              --extract-only     只讀取履歷並印出（遮罩後的）文字，不呼叫 AI —— 用來確認 PDF 轉文字是否正確
          -s, --style <參考>     丟一個你想要的網站範本，AI 依它設計版型後產出網頁
                                 參考可以是：網址、.html 檔、截圖（.png/.jpg/.webp）、或放這些檔案的資料夾
              --style-note <文字> 額外描述你要的效果，例如 "主色改成深綠、專案用卡片排列"
              --save-as <名稱>   AI 設計的版型存成 Templates/<名稱>.template.html（預設 custom），之後用 --theme <名稱> 重複使用
          -t, --theme <版型>     retro（懷舊個人首頁風，預設）| modern（Tailwind 現代風）
              --privacy <模式>   mask（遮罩，預設）| warn（只警告）| strict（發現個資即中止）
              --no-pdf           不產出 PDF
              --scan-work        掃描工作成果統計，由 AI 挑出值得放的專案並更新經歷數字（只送統計數字，不送程式碼），結果到後台「掃描建議」勾選套用
              --stats <檔案>     搭配 --scan-work：改用現成的統計檔（公司電腦產生的 工作成果_*.xlsx 或 report.js --json 的 JSON），不需要統計工具
              --force            搭配 --scan-work：統計跟上次一樣時也重新請 AI 產生建議（預設沿用上次的建議，不呼叫 AI）

        後台（在電腦或手機上編輯履歷，儲存後自動重新產出網頁與 PDF）：
              --admin            啟動本機後台 http://localhost:5080
              --lan              允許同一個 Wi-Fi 的手機連線（終端機會顯示 QR code，掃描後才能進入）
              --port <埠號>      後台埠號（預設 5080）
              --reset-token      重新產生後台通行碼（讓已登入的裝置全部失效）
              --tab <分頁>       後台開啟時直接切到某個分頁，例如 --tab scan（掃描建議）

          -h, --help             顯示說明

        環境變數：
          GEMINI_API_KEY         Gemini API 金鑰（provider=gemini 時必填）
          ANTHROPIC_API_KEY      Claude API 金鑰（provider=claude 時必填）
          OPENAI_API_KEY         OpenAI 相容端點金鑰（選填）
          RSB_PROVIDER / RSB_MODEL / RSB_BASE_URL / RSB_PRIVACY_MODE  覆寫對應設定
        """);
    }
}

/// <summary>主控台輸出小工具（彩色、統一前綴）。</summary>
public static class ConsoleUi
{
    private static readonly object Gate = new();

    public static void Banner()
    {
        Write(ConsoleColor.Cyan, "\n╭──────────────────────────────────────────╮\n│  ResumeSiteBuilder · AI 履歷網站生成器   │\n╰──────────────────────────────────────────╯\n");
    }

    public static void Step(int n, int total, string text) => Write(ConsoleColor.Cyan, $"\n[{n}/{total}] {text}\n");
    public static void Info(string text) => Write(ConsoleColor.Gray, $"  · {text}\n");
    public static void Ok(string text) => Write(ConsoleColor.Green, $"  ✔ {text}\n");
    public static void Warn(string text) => Write(ConsoleColor.Yellow, $"  ⚠ {text}\n");
    public static void Error(string text) => Write(ConsoleColor.Red, $"  ✖ {text}\n");
    public static void Dim(string text) => Write(ConsoleColor.DarkGray, $"    {text}\n");

    private static int _progressLen;

    /// <summary>同一行覆寫的進度訊息（本機模型生成中）。</summary>
    public static void Progress(string text)
    {
        lock (Gate)
        {
            var line = "    " + text;
            var pad = Math.Max(0, _progressLen - line.Length);
            var old = Console.ForegroundColor;
            Console.ForegroundColor = ConsoleColor.DarkGray;
            Console.Write("\r" + line + new string(' ', pad));
            Console.ForegroundColor = old;
            _progressLen = line.Length;
        }
    }

    public static void ProgressDone()
    {
        lock (Gate)
        {
            if (_progressLen == 0) return;
            Console.Write("\r" + new string(' ', _progressLen) + "\r");
            _progressLen = 0;
        }
    }

    private static void Write(ConsoleColor color, string text)
    {
        lock (Gate)
        {
            var old = Console.ForegroundColor;
            Console.ForegroundColor = color;
            Console.Write(text);
            Console.ForegroundColor = old;
        }
    }
}
