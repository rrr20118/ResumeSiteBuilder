using System.Diagnostics;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using ResumeSiteBuilder.Models;

namespace ResumeSiteBuilder.Services;

// ── 工作成果統計工具輸出的 JSON（node report.js --json）────────────────
public sealed class WorkStats
{
    public DateTime GeneratedAt { get; set; }
    public WorkTotals Totals { get; set; } = new();
    public List<WorkRepo> Projects { get; set; } = new();
    /// <summary>統計工具讀好的專案文件數字：資料夾相對路徑 → 數字（在家匯入統計檔時用）</summary>
    public Dictionary<string, DocFacts> Docs { get; set; } = new();
}

public sealed class WorkTotals
{
    public int Projects { get; set; }
    public int Commits { get; set; }
    public int NewPages { get; set; }
    public int ModifiedPages { get; set; }
    public int Pages { get; set; }
    public int Files { get; set; }
}

public sealed class WorkRepo
{
    public string Key { get; set; } = "";
    public string Name { get; set; } = "";
    public string PublicName { get; set; } = "";
    public string Type { get; set; } = "";
    public string First { get; set; } = "";
    public string Last { get; set; } = "";
    public int Commits { get; set; }
    public int NewPages { get; set; }
    public int ModifiedPages { get; set; }
    public int ProjectPages { get; set; }
    public int Partials { get; set; }
    public int BackendFiles { get; set; }
    public int DbFiles { get; set; }
    public List<string> Tech { get; set; } = new();
}

/// <summary>合併後的專案（同一個上層資料夾的主系統 + 子系統算一個）</summary>
public sealed class WorkGroup
{
    public string Id { get; set; } = "";
    public string PublicName { get; set; } = "";
    public List<string> Members { get; set; } = new();
    public List<string> Types { get; set; } = new();
    /// <summary>各性質的系統套數，例如 翻寫 → 5、既有系統修改 → 3</summary>
    public Dictionary<string, int> TypeCounts { get; set; } = new();
    public string First { get; set; } = "";
    public string Last { get; set; } = "";
    public bool Ongoing { get; set; }
    public string Period { get; set; } = "";
    public int Commits { get; set; }
    public int NewPages { get; set; }
    public int ModifiedPages { get; set; }
    public int Partials { get; set; }
    public int BackendFiles { get; set; }
    public int DbFiles { get; set; }
    public List<string> Tech { get; set; } = new();
    public double Score { get; set; }
    /// <summary>從專案文件整理的數字與效能實測（實測句子只在本機，不進 Summary）</summary>
    public DocFacts Docs { get; set; } = new();

    /// <summary>送給 AI、也顯示在後台的一行摘要（只有匿名名稱與數字）</summary>
    public string Summary =>
        $"{string.Join("／", Types)}｜{Period}｜{Commits} 筆 commit｜新增 {NewPages} 頁、修改既有 {ModifiedPages} 頁" +
        (Partials > 0 ? $"、共用檢視/報表範本 {Partials} 支" : "") + (BackendFiles > 0 ? $"｜後端檔 {BackendFiles} 支" : "") +
        (Members.Count > 1 ? $"｜共 {Members.Count} 套系統（含主系統；{string.Join("、", TypeCounts.Select(t => $"{t.Key} {t.Value} 套"))}）" : "") +
        (Docs.HasNumbers ? "｜" + Docs.Summary : "");
}

// ── 存在 data/work-suggestions.json、給後台勾選的建議 ─────────────────
public sealed class WorkSuggestions
{
    public DateTime GeneratedAt { get; set; }
    public string Source { get; set; } = "";
    public WorkTotals Totals { get; set; } = new();
    public List<ProjectSuggestion> Projects { get; set; } = new();
    /// <summary>個人專案（不屬於公司、不計入公司經歷的數字）</summary>
    public List<ProjectSuggestion> Personal { get; set; } = new();
    public List<OtherCandidate> Others { get; set; } = new();
    public ExperienceSuggestion? Experience { get; set; }
    public List<SkillCategory> Skills { get; set; } = new();
    public List<string> Warnings { get; set; } = new();
    /// <summary>統計的指紋：下次掃描一樣就沿用這份建議，不再呼叫 AI</summary>
    public string StatsHash { get; set; } = "";
    /// <summary>這次掃描的統計跟上次一樣，回傳的是上次的建議（不存檔，只給畫面用）</summary>
    public bool Unchanged { get; set; }
    /// <summary>最後一次在後台套用的時間</summary>
    public DateTime? AppliedAt { get; set; }
    /// <summary>套用過的專案：專案代號（Key）→ 放進履歷時的名稱。AI 每次可能把名稱潤飾得不一樣，靠這個認出同一個專案</summary>
    public Dictionary<string, string> AppliedNames { get; set; } = new();
}

public sealed class ProjectSuggestion
{
    public string Id { get; set; } = "";
    /// <summary>跨次掃描不變的代號：公司專案 c:對外名稱、個人專案 s:設定的名稱</summary>
    public string Key { get; set; } = "";
    public string Reason { get; set; } = "";
    public string Stats { get; set; } = "";
    public double Score { get; set; }
    public ProjectExperience Project { get; set; } = new();
    /// <summary>專案文件裡的效能實測原句（只在本機給本人參考，沒有送給 AI）</summary>
    public List<string> Evidence { get; set; } = new();
}

public sealed record OtherCandidate(string Id, string Name, string Stats, double Score);

/// <summary>個人專案在本機整理出來的事實（期間、技術、README 重點）</summary>
public sealed class PersonalFacts
{
    public string Id { get; set; } = "";
    public PersonalProjectSetting Setting { get; set; } = new();
    public string Period { get; set; } = "";
    public List<string> Tech { get; set; } = new();
    public string Readme { get; set; } = "";
}

public sealed class ExperienceSuggestion
{
    public int Index { get; set; }
    public string Company { get; set; } = "";
    public List<string> Current { get; set; } = new();
    public List<string> Suggested { get; set; } = new();
}

/// <summary>
/// 掃描工作成果 → 建議履歷修改。
///   1. 在本機執行「工作成果統計」工具（node report.js --json），取得每個 repo 的統計數字
///   2. 同一個上層資料夾的 repo 合併成一個專案，依貢獻度打分數
///   3. 只把「匿名名稱、性質、期間、技術、數字」送給 AI：挑出值得放的 3–5 個專案、寫成履歷條目、更新經歷數字
///      ——程式碼、commit 說明、資料庫都不會送出
///   4. 數字必須來自統計或原履歷，否則回饋給 AI 重寫
/// </summary>
public sealed class WorkScanner(AppSettings settings, string root)
{
    public string ToolDir => FindToolDir(root, settings.Work.StatsTool);

    /// <summary>
    /// 先用設定的路徑；找不到 report.js 時，往上層資料夾找同名資料夾
    /// （例如專案被搬進子資料夾後，「../工作成果統計」其實在「../../工作成果統計」）。
    /// </summary>
    public static string FindToolDir(string root, string configured)
    {
        var dir = AppPaths.Resolve(root, configured);
        if (File.Exists(Path.Combine(dir, "report.js")) || Path.IsPathRooted(configured)) return dir;
        var name = Path.GetFileName(dir);
        for (var p = new DirectoryInfo(root); p is not null; p = p.Parent)
        {
            var candidate = Path.Combine(p.FullName, name);
            if (File.Exists(Path.Combine(candidate, "report.js"))) return candidate;
        }
        return dir;
    }

    public bool HasTool => File.Exists(Path.Combine(ToolDir, "report.js"));

    /// <summary>統計工具掃描的專案根目錄（config.json 的 root，預設工具的上一層）；這台電腦沒有工具時為 null</summary>
    public string? ProjectsRoot()
    {
        if (!HasTool) return null;
        var rel = "..";
        try
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(ToolDir, "config.json")));
            if (doc.RootElement.TryGetProperty("root", out var r) && r.ValueKind == JsonValueKind.String && r.GetString() is { Length: > 0 } v) rel = v;
        }
        catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException) { }
        var dir = Path.GetFullPath(Path.Combine(ToolDir, rel));
        return Directory.Exists(dir) ? dir : null;
    }

    /// <summary>一個專案的文件：每個 repo 與它的 docs/，加上合併用的上層資料夾（例如 electswap/docs）</summary>
    /// <summary>這台電腦有專案資料夾就直接讀；沒有（在家匯入統計檔）就用統計檔裡工具讀好的數字</summary>
    public static DocFacts ReadDocs(string? projectsRoot, IEnumerable<string> repoKeys, string groupKey, Dictionary<string, DocFacts>? imported = null)
    {
        if (projectsRoot is null)
        {
            var keys = repoKeys.ToList();
            if (keys.Any(k => k.Contains('/'))) keys.Add(groupKey);
            return DocFacts.Merge(keys.Distinct().Select(k => imported?.GetValueOrDefault(k)).OfType<DocFacts>());
        }
        var dirs = repoKeys.Select(k => Path.Combine(projectsRoot, k)).ToList();
        if (repoKeys.Any(k => k.Contains('/'))) dirs.Add(Path.Combine(projectsRoot, groupKey));
        return WorkDocs.Read(WorkDocs.FindFiles(dirs));
    }

    /// <summary>
    /// 取得統計：有指定統計檔就讀檔（存一份到 jsonOut，之後後台重新掃描也能用）；
    /// 否則執行統計工具；這台電腦沒有工具時，沿用上次匯入的 jsonOut。
    /// </summary>
    public async Task<(WorkStats Stats, string Source)> GetStatsAsync(string jsonOut, string? statsFile, CancellationToken ct)
    {
        if (!string.IsNullOrWhiteSpace(statsFile))
        {
            var full = Path.GetFullPath(statsFile.Trim().Trim('"'));
            var stats = WorkStatsFile.Load(full);
            Directory.CreateDirectory(Path.GetDirectoryName(jsonOut)!);
            await File.WriteAllTextAsync(jsonOut, JsonSerializer.Serialize(stats, ResumeJson.WriteOptions), new UTF8Encoding(false), ct);
            return (stats, $"統計檔 {full}");
        }
        if (!HasTool && File.Exists(jsonOut))
            return (WorkStatsFile.Load(jsonOut), $"上次匯入的統計（{File.GetLastWriteTime(jsonOut):yyyy-MM-dd HH:mm}）");
        if (!HasTool)
            throw new IOException("這台電腦沒有工作成果統計工具。請在公司電腦產生報表（工作成果_*.xlsx），帶回來後用 --stats <檔案> 匯入。");
        return (await RunStatsToolAsync(jsonOut, ct), $"工具 {ToolDir}");
    }

    public async Task<WorkStats> RunStatsToolAsync(string jsonOut, CancellationToken ct)
    {
        var tool = ToolDir;
        if (!File.Exists(Path.Combine(tool, "report.js")))
            throw new IOException($"找不到工作成果統計工具：{tool}\\report.js（可在 appsettings.json 的 Work.StatsTool 修改路徑）");
        if (!Directory.Exists(Path.Combine(tool, "node_modules")))
            throw new IOException($"工作成果統計工具還沒安裝套件，請先在 {tool} 執行一次「產生報表.bat」或 npm install。");

        var psi = new ProcessStartInfo("node") { WorkingDirectory = tool, RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false,
            StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8 };
        psi.ArgumentList.Add("report.js");
        psi.ArgumentList.Add("--json");
        psi.ArgumentList.Add(jsonOut);

        Process proc;
        try { proc = Process.Start(psi) ?? throw new IOException("無法啟動 node"); }
        catch (System.ComponentModel.Win32Exception) { throw new IOException("找不到 node：請先安裝 Node.js（https://nodejs.org）。"); }
        using (proc)
        {
            var stdout = proc.StandardOutput.ReadToEndAsync(ct);
            var stderr = proc.StandardError.ReadToEndAsync(ct);
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TimeSpan.FromMinutes(5));
            try { await proc.WaitForExitAsync(timeout.Token); }
            catch (OperationCanceledException) { try { proc.Kill(true); } catch { } throw new IOException("工作成果統計超過 5 分鐘沒有完成，已停止。"); }
            if (proc.ExitCode != 0 || !File.Exists(jsonOut))
                throw new IOException($"工作成果統計執行失敗（代碼 {proc.ExitCode}）：{(await stderr).Trim()} {(await stdout).Trim()}".Trim());
        }

        return JsonSerializer.Deserialize<WorkStats>(await File.ReadAllTextAsync(jsonOut, ct), ResumeJson.ReadOptions)
               ?? throw new IOException("工作成果統計的輸出是空的。");
    }

    // ── 合併 + 打分數 ───────────────────────────────────────────────
    private static readonly Regex MainSuffix = new(@"\s*[（(]\s*主系統\s*[)）]\s*$", RegexOptions.Compiled);

    public List<WorkGroup> Group(WorkStats stats)
    {
        var now = stats.GeneratedAt == default ? DateTime.Now : stats.GeneratedAt.ToLocalTime();
        var projectsRoot = ProjectsRoot();
        var keyOf = (WorkRepo r) => settings.Work.GroupByFolder && r.Key.Contains('/') ? r.Key[..r.Key.IndexOf('/')] : r.Key;

        var groups = stats.Projects
            .Where(r => r.Commits > 0)
            .GroupBy(keyOf)
            .Select(g =>
            {
                var repos = g.ToList();
                var main = repos.FirstOrDefault(r => MainSuffix.IsMatch(r.PublicName))
                           ?? repos.OrderByDescending(r => r.NewPages + r.ModifiedPages).First();
                var name = MainSuffix.Replace(Display(main), "");
                var first = repos.Select(r => r.First).Where(d => d != "").DefaultIfEmpty("").Min()!;
                var last = repos.Select(r => r.Last).Where(d => d != "").DefaultIfEmpty("").Max()!;
                var ongoing = DateTime.TryParse(last, out var lastDate) && (now - lastDate).TotalDays <= settings.Work.OngoingDays;
                var w = new WorkGroup
                {
                    PublicName = name,
                    Members = repos.Select(Display).ToList(),
                    Types = repos.Select(r => r.Type).Where(t => t != "").Distinct().ToList(),
                    TypeCounts = repos.Where(r => r.Type != "").GroupBy(r => r.Type).ToDictionary(t => t.Key, t => t.Count()),
                    First = first, Last = last, Ongoing = ongoing,
                    Period = $"{Ym(first)}~{(ongoing ? "仍在進行" : Ym(last))}",
                    Commits = repos.Sum(r => r.Commits),
                    NewPages = repos.Sum(r => r.NewPages),
                    ModifiedPages = repos.Sum(r => r.ModifiedPages),
                    Partials = repos.Sum(r => r.Partials),
                    BackendFiles = repos.Sum(r => r.BackendFiles),
                    DbFiles = repos.Sum(r => r.DbFiles),
                    Tech = repos.SelectMany(r => r.Tech).Distinct(StringComparer.OrdinalIgnoreCase).ToList(),
                    Docs = ReadDocs(projectsRoot, repos.Select(r => r.Key), g.Key, stats.Docs),
                };
                // 頁面是最直接的產出；新增頁面、翻寫與新開發比單純修改更有份量
                var weight = w.Types.Any(t => t.Contains("翻寫") || t.Contains("新開發")) ? 1.3 : 1.0;
                w.Score = Math.Round((w.NewPages * 2 + w.ModifiedPages + w.Partials * 0.5 + w.BackendFiles * 0.5 + w.Commits) * weight, 1);
                return w;
            })
            .OrderByDescending(w => w.Score)
            .ToList();

        for (var i = 0; i < groups.Count; i++) groups[i].Id = $"P{i + 1}";
        return groups;
    }

    private static string Display(WorkRepo r) => string.IsNullOrWhiteSpace(r.PublicName) ? r.Name : r.PublicName;
    private static string Ym(string ymd) => DateTime.TryParse(ymd, out var d) ? $"{d.Year}/{d.Month}" : ymd;

    // ── 交給 AI 挑選與撰寫 ───────────────────────────────────────────
    private const string SystemPrompt = """
        你是台灣科技業的資深履歷顧問。你會收到一位工程師的「工作成果統計」（只有匿名專案名稱與數字）和他目前的履歷重點，
        請幫他挑出最值得放進履歷的專案，並寫成精簡有力的繁體中文履歷條目。只輸出一個 JSON 物件，不要任何說明文字。

        JSON 結構：
        {
          "picks": [
            { "id": "P1", "reason": "為什麼值得放（一句話，給本人看）", "name": "專案名稱", "role": "擔任角色",
              "background": "背景與要解決的問題（≤80 字）", "architecture": "技術架構（≤60 字，可留空）",
              "techStack": ["…"], "achievements": ["量化成果，一句一項，2–4 項"] }
          ],
          "experienceHighlights": ["目前任職公司的主要成果，一句一項，4–6 項"],
          "skillAdditions": [ { "category": "既有或新的技能分類", "skills": ["…"] } ],
          "personal": [
            { "id": "S1", "reason": "放進履歷的好處（一句話，給本人看）", "background": "要解決的問題（≤80 字）",
              "architecture": "技術架構（≤60 字）", "techStack": ["…"], "achievements": ["做了什麼，一句一項，3–4 項"] }
          ]
        }

        規則：
        1. picks 挑 3 到 {MAX} 個，依值得放的程度排序。優先：規模大、新增頁面多、翻寫或新開發、技術較新、時間較長；
           只改少量頁面的小型修改不要選。id 必須是統計中出現的 id。
        2. name 用統計提供的專案名稱（已匿名化），可以稍微潤飾，但不可加入客戶名稱或程式代號。
        3. 所有數字都必須直接來自統計或目前的履歷，不可自行換算、加總、四捨五入或推估。沒有數字的成果就寫質化描述。
        4. 履歷要寫「做了什麼、規模多大」，不是統計報表：achievements 用頁面數、系統套數這類讀者看得懂的數字，
           每項最多 1–2 個數字；不要寫 commit 數、後端檔案數、共用檢視數、行數。
        4-1. 統計裡的「文件：」是專案文件整理出來的數字，比頁面數更能說明做了什麼，有的話優先用：
           翻寫的功能數、盤點舊系統問題數、弱點檢測發現數、架構決策數、資料表數、功能清單項目數、新舊程式比對驗證次數。用語要精確：
           「已寫好（含待驗收）」不可寫成已上線或已驗收；弱點是「檢測發現」，不可寫成已全部修正；
           問題是「盤點、分析」，不可寫成已全部解決。不要寫「文件記錄」「進度表」這種字，直接寫做了什麼，
           例如「將 87 項功能由 Classic ASP 翻寫為 .NET」「盤點並記錄舊系統問題 434 項」「完成弱點檢測，找出 107 項風險（高風險 23 項）」
           「制定 49 項架構決策（ADR）」「設計 37 張資料表」「規劃 50 項功能」
           「以舊程式逐筆比對驗證翻寫結果 52 次，皆 0 差異」（比對驗證是確保翻寫後行為與舊系統一致，不是效能）。
           功能清單只有規劃的總項目數，不可自行推測完成了幾項。
           性質含「共同」的專案，文件數字是整個團隊的：要寫「參與」「共同」，不可寫成一個人完成。
        5. 統計只有數量，沒有功能細節；不要捏造具體功能。可以沿用「目前的履歷重點」裡已寫過的功能描述。
           技術清單是「整個專案用到的技術」，不代表本人做過：不可寫「導入 / 實作 / 建置 某技術」，除非原履歷已經這樣寫。
        5-1. techStack 只能從該專案統計的技術清單中挑，3–6 項。
        6. experienceHighlights 改寫目前任職公司的成果，用統計中的總數（專案數、新增與修改頁面數），保留原履歷中仍然正確的重點。
        7. skillAdditions 只放「統計或個人專案的技術清單中有、但目前技能清單沒有」的技術；沒有就給空陣列。
           LLM 相關（Gemini API、Claude API、Ollama、Prompt 設計）請放在名為「AI 應用」的分類。
        8. personal：每個【個人專案】都要輸出一筆，id 用提供的 S 編號；沒有個人專案就給空陣列。
           個人專案是業餘作品、不屬於任何公司：不可寫進 experienceHighlights，也不可計入公司的專案數。
           這些專案是與 AI 協作開發的，要誠實呈現：寫本人負責的需求規劃、架構與安全設計、驗證與整合，
           不可暗示所有程式碼都由本人獨立撰寫。不可寫行數、檔案數、commit 數；功能只能來自提供的 README 重點，
           techStack 只能從提供的技術清單與 README 中挑，3–6 項；技術清單前面的（例如 LLM API、Prompt 設計、測試、CI）優先。
           README 標示「尚未執行」「尚未完成」的部分（例如訓練、壓測）只能寫「設計 / 建置流程」，不可寫成已完成，也不可寫成效或效能。
           如果技術清單有 LLM API，成果要有一條寫出 LLM 串接與防止 AI 亂編的設計（結構化輸出、驗證重試、數字檢查等，以 README 為準）。
        """;

    public async Task<WorkSuggestions> SuggestAsync(ILlmClient client, ResumeProfile profile, WorkStats stats, List<WorkGroup> groups,
        List<PersonalFacts> personal, CancellationToken ct)
    {
        if (groups.Count == 0) throw new InvalidOperationException("統計中沒有你的 commit，無法產生建議（請確認工作成果統計 config.json 的 authors）。");
        var max = Math.Clamp(settings.Work.MaxProjects, 3, 8);
        var exp = profile.Experience.FirstOrDefault();

        var facts = new StringBuilder();
        facts.AppendLine($"【工作成果總計】{stats.Totals.Projects} 個專案｜{stats.Totals.Commits} 筆 commit｜新增 {stats.Totals.NewPages} 頁、修改既有 {stats.Totals.ModifiedPages} 頁");
        facts.AppendLine("【各專案統計】（已依貢獻度排序；同一系統的主系統與子系統已合併）");
        foreach (var g in groups)
        {
            facts.AppendLine($"- {g.Id}｜{g.PublicName}｜{g.Summary}｜技術：{string.Join("、", g.Tech)}");
            if (g.Members.Count > 1) facts.AppendLine($"  包含：{string.Join("、", g.Members)}");
        }

        // 個人專案：自己的作品，送 README 重點（不含公司程式碼）
        var personalText = new StringBuilder();
        foreach (var p in personal)
        {
            personalText.AppendLine($"【個人專案 {p.Id}】{p.Setting.Name}｜角色：{p.Setting.Role}｜期間：{(p.Period == "" ? "未知" : p.Period)}");
            personalText.AppendLine($"技術：{string.Join("、", p.Tech)}");
            personalText.AppendLine("README 重點：");
            personalText.AppendLine(p.Readme);
        }

        var current = new StringBuilder();
        if (exp is not null)
        {
            current.AppendLine($"【目前任職】{exp.Company}｜{exp.Title}｜{exp.Period}");
            foreach (var h in exp.Highlights) current.AppendLine($"- {h}");
        }
        if (profile.Projects.Count > 0)
        {
            current.AppendLine("【履歷上現有的專案】");
            foreach (var p in profile.Projects) current.AppendLine($"- {p.Name}：{p.Background}");
        }
        current.AppendLine("【目前的技能清單】" + string.Join("；", profile.SkillCategories.Select(c => $"{c.Category}：{string.Join("、", c.Skills)}")));

        // 履歷內容送出前一樣遮罩手機 / 身分證
        var findings = new List<PiiFinding>();
        var currentText = new PiiGuard().MaskText(current.ToString(), "目前履歷", findings, withLineNumber: false);
        var factText = facts.ToString();
        var personalBlock = new PiiGuard().MaskText(personalText.ToString(), "個人專案", findings, withLineNumber: false);

        var known = KnownNumbers(factText + "\n" + currentText + "\n" + personalBlock);
        var messages = new List<ChatMessage> { new("user", factText + "\n" + personalBlock + "\n" + currentText + $"\n請挑 3 到 {max} 個公司專案，個人專案每個都寫一筆，輸出 JSON。") };
        var system = SystemPrompt.Replace("{MAX}", max.ToString());
        var totalAttempts = Math.Max(0, settings.Llm.MaxRetries) + 1;
        var warnings = new List<string>();

        for (var attempt = 1; attempt <= totalAttempts; attempt++)
        {
            var response = await client.CompleteAsync(system, messages, null, ct);
            var (result, errors, numberIssues) = Parse(response.Text, groups, personal, known, max);
            if (response.Truncated) errors.Insert(0, "輸出被截斷，請精簡文字並輸出完整的 JSON。");

            var last = attempt == totalAttempts;
            if (errors.Count == 0 && (numberIssues.Count == 0 || last))
            {
                warnings.AddRange(numberIssues.Select(n => "AI 的寫法沒通過檢查：" + n));
                return Build(result!, profile, stats, groups, personal, exp, warnings, client.DisplayName);
            }
            if (last) throw new LlmException($"AI 嘗試 {totalAttempts} 次仍無法產生合格的建議：{string.Join("；", errors.Take(3))}");

            ConsoleUi.Warn($"第 {attempt} 次建議未通過檢查，回饋給 AI 修正：{string.Join("；", errors.Concat(numberIssues).Take(3))}");
            messages.Add(new ChatMessage("assistant", string.IsNullOrWhiteSpace(response.Text) ? "（空白回應）" : response.Text));
            messages.Add(new ChatMessage("user", "上一次的輸出有以下問題，請修正後重新輸出完整 JSON：\n- " + string.Join("\n- ", errors.Concat(numberIssues))));
        }
        throw new LlmException("AI 沒有產生建議。");
    }

    private sealed class AiResult
    {
        public List<AiPick> Picks { get; set; } = new();
        public List<string> ExperienceHighlights { get; set; } = new();
        public List<SkillCategory> SkillAdditions { get; set; } = new();
        public List<AiPick> Personal { get; set; } = new();
    }

    private sealed class AiPick
    {
        public string Id { get; set; } = "";
        public string Reason { get; set; } = "";
        public string Name { get; set; } = "";
        public string Role { get; set; } = "";
        public string Background { get; set; } = "";
        public string Architecture { get; set; } = "";
        public List<string> TechStack { get; set; } = new();
        public List<string> Achievements { get; set; } = new();
    }

    private const string NotDoneMarker = "【注意：以下部分還沒做，不可寫成已完成】";
    private static readonly Regex DoneWords = new("完成|執行|實現|達成|成功|提升", RegexOptions.Compiled);

    /// <summary>README 標示有「尚未執行」的個人專案，找出把它寫成已完成的句子</summary>
    public static List<string> OverClaims(string readme, IEnumerable<string?> texts)
        => readme.Contains(NotDoneMarker) ? texts.Where(t => DoneWords.IsMatch(t ?? "")).Select(t => t!).ToList() : new();

    private static readonly Regex FixWords = new("修正|修補|修復|解決|處理|處置|排除|改善|消除", RegexOptions.Compiled);

    /// <summary>把文件裡「發現的弱點數、盤點的問題數」寫成已修正、已解決的句子</summary>
    public static List<string> DocOverClaims(DocFacts docs, IEnumerable<string?> texts)
    {
        var bad = new List<string>();
        foreach (var t in texts.Where(t => !string.IsNullOrWhiteSpace(t)).Select(t => t!))
        {
            var nums = NumberPattern.Matches(t).Select(m => m.Value.Replace(",", "")).ToHashSet();
            if (docs.SecurityTotal > 0 && nums.Contains(docs.SecurityTotal.ToString()) && FixWords.IsMatch(t))
                bad.Add($"「{t}」：{docs.SecurityTotal} 項是弱點檢測「發現」的數量，文件沒有說全部修正，請改成「找出／檢測出」。");
            if (docs.Issues > 0 && nums.Contains(docs.Issues.ToString()) && FixWords.IsMatch(t))
                bad.Add($"「{t}」：{docs.Issues} 項是盤點出來的舊系統問題，不代表全部解決，請改成「盤點／分析」。");
            if (t.Contains("文件記錄") || t.Contains("進度表"))
                bad.Add($"「{t}」：不要寫「文件記錄」「進度表」，直接寫做了什麼。");
        }
        return bad;
    }

    private static readonly Regex NumberPattern = new(@"\d[\d,]*(?:\.\d+)?", RegexOptions.Compiled);
    private static HashSet<string> KnownNumbers(string text) => NumberPattern.Matches(text).Select(m => m.Value.Replace(",", "")).ToHashSet();

    private static (AiResult? Result, List<string> Errors, List<string> NumberIssues) Parse(string raw, List<WorkGroup> groups, List<PersonalFacts> personal, HashSet<string> known, int max)
    {
        var errors = new List<string>();
        var numbers = new List<string>();
        AiResult? r;
        try { r = JsonSerializer.Deserialize<AiResult>(ResumeJson.ExtractJsonObject(raw), ResumeJson.ReadOptions); }
        catch (JsonException ex) { return (null, [$"JSON 無法解析：{ex.Message}"], numbers); }
        if (r is null) return (null, ["沒有輸出 JSON 物件"], numbers);
        r.Picks ??= new(); r.ExperienceHighlights ??= new(); r.SkillAdditions ??= new(); r.Personal ??= new();

        if (r.Picks.Count < Math.Min(3, groups.Count) || r.Picks.Count > max) errors.Add($"picks 要有 3 到 {max} 個（目前 {r.Picks.Count} 個）。");
        var ids = groups.Select(g => g.Id).ToHashSet();
        foreach (var p in r.Picks)
        {
            p.TechStack ??= new(); p.Achievements ??= new();
            if (!ids.Contains(p.Id)) errors.Add($"picks 的 id「{p.Id}」不在統計中。");
            if (string.IsNullOrWhiteSpace(p.Name)) errors.Add($"{p.Id} 缺少 name。");
            if (string.IsNullOrWhiteSpace(p.Background)) errors.Add($"{p.Id} 缺少 background。");
            if (p.TechStack.Count == 0) errors.Add($"{p.Id} 的 techStack 至少要 1 項。");
            foreach (var t in p.Achievements.Append(p.Background).Append(p.Name))
                Check(t, $"{p.Id}「{t}」");
            if (groups.FirstOrDefault(g => g.Id == p.Id) is { } pg)
                numbers.AddRange(DocOverClaims(pg.Docs, p.Achievements.Append(p.Background)).Select(m => $"{p.Id}：{m}"));
        }
        if (r.Picks.Select(p => p.Id).Distinct().Count() != r.Picks.Count) errors.Add("picks 有重複的 id。");
        foreach (var h in r.ExperienceHighlights) Check(h, $"經歷「{h}」");
        foreach (var g in groups) numbers.AddRange(DocOverClaims(g.Docs, r.ExperienceHighlights).Select(m => "經歷：" + m));
        foreach (var pf in personal)
        {
            var x = r.Personal.FirstOrDefault(p => p.Id == pf.Id);
            if (x is null) { errors.Add($"personal 缺少個人專案 {pf.Id}（{pf.Setting.Name}）。"); continue; }
            x.TechStack ??= new(); x.Achievements ??= new();
            if (string.IsNullOrWhiteSpace(x.Background)) errors.Add($"{pf.Id} 缺少 background。");
            if (x.Achievements.Count == 0) errors.Add($"{pf.Id} 的 achievements 至少要 1 項。");
            foreach (var t in x.Achievements.Append(x.Background)) Check(t, $"{pf.Id}「{t}」");
            foreach (var t in OverClaims(pf.Readme, x.Achievements.Append(x.Background).Append(x.Architecture)))
                numbers.Add($"{pf.Id}「{t}」：README 標示訓練或測試尚未執行，請改寫成「設計 / 規劃 / 撰寫…流程」，不要用「完成、執行、實現、達成、成功、提升」。");
        }
        return (r, errors, numbers);

        void Check(string? text, string where)
        {
            var bad = NumberPattern.Matches(text ?? "").Select(m => m.Value.Replace(",", "")).Where(n => !known.Contains(n)).Distinct().ToList();
            if (bad.Count > 0) numbers.Add($"{where} 的數字 {string.Join("、", bad)} 在統計與原履歷中找不到，請只用提供的數字。");
        }
    }

    private static WorkSuggestions Build(AiResult r, ResumeProfile profile, WorkStats stats, List<WorkGroup> groups,
        List<PersonalFacts> personal, WorkExperience? exp, List<string> warnings, string source)
    {
        var byId = groups.ToDictionary(g => g.Id);
        var picked = r.Picks.Where(p => byId.ContainsKey(p.Id)).ToList();
        var s = new WorkSuggestions
        {
            GeneratedAt = DateTime.Now,
            Source = source,
            Totals = stats.Totals,
            Warnings = warnings,
            Projects = picked.Select(p =>
            {
                var g = byId[p.Id];
                var project = new ProjectExperience
                {
                    Name = p.Name, Role = p.Role, Period = g.Period,            // 期間一律用統計算出來的，不讓 AI 改
                    Background = p.Background, Architecture = p.Architecture,
                    TechStack = p.TechStack.Where(t => g.Tech.Contains(t, StringComparer.OrdinalIgnoreCase)).DefaultIfEmpty(g.Tech.FirstOrDefault() ?? "").ToList(),
                    Achievements = p.Achievements,
                };
                project.Normalize();
                return new ProjectSuggestion { Id = g.Id, Key = "c:" + g.PublicName, Reason = p.Reason.Trim(), Stats = g.Summary, Score = g.Score, Project = project, Evidence = g.Docs.Evidence };
            }).ToList(),
            Others = groups.Where(g => picked.All(p => p.Id != g.Id)).Select(g => new OtherCandidate(g.Id, g.PublicName, g.Summary, g.Score)).ToList(),
        };

        // 個人專案：名稱、角色、期間、連結一律用設定與 git 紀錄，不讓 AI 改
        foreach (var pf in personal)
        {
            var x = r.Personal.FirstOrDefault(p => p.Id == pf.Id);
            if (x is null) continue;
            var project = new ProjectExperience
            {
                Name = pf.Setting.Name, Role = pf.Setting.Role, Period = pf.Period, Link = pf.Setting.Link,
                Background = x.Background, Architecture = x.Architecture,
                TechStack = x.TechStack.Take(6).ToList(), Achievements = x.Achievements,
            };
            project.Normalize();
            s.Personal.Add(new ProjectSuggestion
            {
                Id = pf.Id, Key = "s:" + pf.Setting.Name, Reason = x.Reason.Trim(), Project = project,
                Stats = $"個人專案（不計入公司經歷）｜{(pf.Period == "" ? "期間未知" : pf.Period)}",
            });
        }

        if (exp is not null && r.ExperienceHighlights.Count > 0)
            s.Experience = new ExperienceSuggestion
            {
                Index = 0, Company = exp.Company, Current = exp.Highlights.ToList(),
                Suggested = ResumeProfile.CleanStrings(r.ExperienceHighlights),
            };

        // 技能：只保留真的是新的技術
        var existing = profile.SkillCategories.SelectMany(c => c.Skills).Select(Canon).ToHashSet();
        // 個人專案偵測到的技術（例如 Gemini API）也算數：那是你真的用過的
        var allTech = groups.SelectMany(g => g.Tech).Concat(personal.SelectMany(p => p.Tech)).Select(Canon).ToHashSet();
        foreach (var c in r.SkillAdditions ?? new())
        {
            c.Normalize();
            c.Skills = c.Skills.Where(x => !existing.Contains(Canon(x)) && allTech.Contains(Canon(x))).ToList();
            if (c.Skills.Count > 0 && c.Category != "") s.Skills.Add(c);
        }
        return s;

        static string Canon(string x) => Regex.Replace(x.ToLowerInvariant(), @"[\s\-_.]", "");
    }

    // ── 個人專案：在本機整理事實（git 期間、專案檔的技術、README 重點）────────
    public List<PersonalFacts> GatherPersonal(List<string> warnings)
    {
        var list = new List<PersonalFacts>();
        var now = DateTime.Now;
        foreach (var setting in settings.Work.PersonalProjects ?? new())
        {
            if (string.IsNullOrWhiteSpace(setting.Name)) continue;
            var dir = AppPaths.Resolve(root, setting.Path);
            if (!Directory.Exists(dir)) { warnings.Add($"找不到個人專案資料夾：{dir}（{setting.Name}），已略過。"); continue; }

            // 期間：git 第一筆與最後一筆 commit（不分作者，因為是自己的專案）
            var dates = Git(dir, "log", "--all", "--format=%ad", "--date=short")?
                .Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Where(d => DateTime.TryParse(d, out _)).Select(DateTime.Parse).ToList() ?? new();
            var period = "";
            if (dates.Count > 0)
            {
                var first = dates.Min(); var last = dates.Max();
                var ongoing = (now - last).TotalDays <= settings.Work.OngoingDays;
                period = $"{first.Year}/{first.Month}~{(ongoing ? "仍在進行" : $"{last.Year}/{last.Month}")}";
            }

            list.Add(new PersonalFacts
            {
                Id = $"S{list.Count + 1}", Setting = setting, Period = period,
                Tech = DetectTech(dir), Readme = ReadmeHighlights(dir),
            });
        }
        return list;
    }

    // 直接用 HTTP 呼叫的服務（沒有套件可以偵測），看程式碼裡連到哪裡
    private static readonly (string Tech, Regex Pattern)[] ServiceSignals =
    [
        ("Gemini API", new(@"generativelanguage\.googleapis\.com", RegexOptions.IgnoreCase)),
        ("Claude API", new(@"api\.anthropic\.com", RegexOptions.IgnoreCase)),
        ("OpenAI 相容 API", new(@"/chat/completions|api\.openai\.com", RegexOptions.IgnoreCase)),
        ("Ollama", new(@"/api/chat\b|localhost:11434", RegexOptions.IgnoreCase)),
    ];

    /// <summary>
    /// 從專案檔、套件與程式碼判斷用了哪些技術。
    /// 重要的放前面（LLM、CI、測試），因為履歷上的技術標籤只會取前幾個。
    /// </summary>
    public static List<string> DetectTech(string dir)
    {
        var important = new List<string>();
        var code = Directory.EnumerateFiles(dir, "*.cs", SearchOption.AllDirectories)
            .Concat(Directory.EnumerateFiles(dir, "*.js", SearchOption.AllDirectories))
            .Concat(Directory.EnumerateFiles(dir, "*.py", SearchOption.AllDirectories))
            .Concat(Directory.EnumerateFiles(dir, "appsettings*.json", SearchOption.TopDirectoryOnly))
            .Where(f => !Regex.IsMatch(f, @"[\\/](bin|obj|node_modules|\.git|\.?venv|site-packages|data|output|input)[\\/]", RegexOptions.IgnoreCase))
            .Take(400).ToList();
        var texts = code.Select(f => { try { return File.ReadAllText(f); } catch (IOException) { return ""; } }).ToList();
        foreach (var (name, pattern) in ServiceSignals)
            if (texts.Any(t => pattern.IsMatch(t))) important.Add(name);
        // 有串接 LLM、而且程式裡有寫給模型的指示（system prompt），就是有做 Prompt 設計
        if (important.Count > 0 && texts.Any(t => Regex.IsMatch(t, @"system\s*prompt|SystemPrompt|""role""\s*:\s*""system""\s*,\s*""content""\s*:\s*(f?""[^""]|[\w.]*(prompt|system))", RegexOptions.IgnoreCase)))
            important.Add("Prompt 設計");
        if (Directory.Exists(Path.Combine(dir, ".github", "workflows"))
            && Directory.EnumerateFiles(Path.Combine(dir, ".github", "workflows"), "*.y*ml").Any())
            important.Add("GitHub Actions");
        if (File.Exists(Path.Combine(dir, "Dockerfile")) || File.Exists(Path.Combine(dir, "docker-compose.yml")) || File.Exists(Path.Combine(dir, "compose.yaml")))
            important.Add("Docker");

        var tech = new List<string>();
        foreach (var proj in Directory.EnumerateFiles(dir, "*.csproj", SearchOption.AllDirectories)
                     .Where(f => !Regex.IsMatch(f, @"[\\/](bin|obj)[\\/]", RegexOptions.IgnoreCase)).Take(5))
        {
            var xml = File.ReadAllText(proj);
            // 測試專案只記測試框架，不把測試用套件（Test.Sdk 之類）列成技術
            if (Regex.IsMatch(xml, @"<IsTestProject>\s*true", RegexOptions.IgnoreCase) || Regex.IsMatch(xml, @"Include=""xunit""", RegexOptions.IgnoreCase))
            {
                if (Regex.IsMatch(xml, @"Include=""xunit""", RegexOptions.IgnoreCase)) important.Add("xUnit");
                else if (Regex.IsMatch(xml, @"Include=""NUnit""", RegexOptions.IgnoreCase)) important.Add("NUnit");
                else if (Regex.IsMatch(xml, @"Include=""MSTest", RegexOptions.IgnoreCase)) important.Add("MSTest");
                continue;
            }
            var m = Regex.Match(xml, @"<TargetFramework>\s*net(\d+)\.\d+", RegexOptions.IgnoreCase);
            if (m.Success) tech.Add($".NET {m.Groups[1].Value}");
            if (Regex.IsMatch(xml, @"FrameworkReference\s+Include=""Microsoft\.AspNetCore\.App""", RegexOptions.IgnoreCase)) tech.Add("ASP.NET Core");
            tech.AddRange(Regex.Matches(xml, @"<PackageReference\s+Include=""([^""]+)""", RegexOptions.IgnoreCase).Select(x => x.Groups[1].Value));
        }
        var pkg = Path.Combine(dir, "package.json");
        if (File.Exists(pkg))
        {
            try
            {
                using var doc = JsonDocument.Parse(File.ReadAllText(pkg));
                foreach (var section in new[] { "dependencies", "devDependencies" })
                    if (doc.RootElement.TryGetProperty(section, out var deps) && deps.ValueKind == JsonValueKind.Object)
                        tech.AddRange(deps.EnumerateObject().Select(p => p.Name));
            }
            catch (JsonException) { }
        }
        tech.AddRange(DetectPython(dir, code));
        return important.Concat(tech).Distinct(StringComparer.OrdinalIgnoreCase).Take(20).ToList();
    }

    // Python 套件 → 履歷上的寫法；沒列在這裡的（numpy、httpx 之類）不當成技術標籤
    private static readonly (string Package, string Tech)[] PythonTech =
    [
        ("langgraph", "LangGraph"), ("mcp", "MCP"), ("qdrant-client", "Qdrant"), ("fastapi", "FastAPI"),
        ("torch", "PyTorch"), ("transformers", "Transformers"), ("peft", "PEFT"), ("llama-cpp-python", "llama.cpp"),
        ("fastembed", "FastEmbed"), ("langchain", "LangChain"), ("django", "Django"), ("flask", "Flask"), ("pytest", "pytest"),
    ];

    /// <summary>Python 專案：看 requirements*.txt（含一層子資料夾）與程式碼的 import</summary>
    private static List<string> DetectPython(string dir, List<string> code)
    {
        var scripts = code.Where(f => f.EndsWith(".py", StringComparison.OrdinalIgnoreCase)).ToList();
        if (scripts.Count == 0) return new();
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var f in Directory.EnumerateFiles(dir, "requirements*.txt", new EnumerationOptions { RecurseSubdirectories = true, MaxRecursionDepth = 1 }))
            foreach (var line in File.ReadLines(f))
                if (Regex.Match(line, @"^\s*([A-Za-z0-9][A-Za-z0-9._-]*)") is { Success: true } m) names.Add(m.Groups[1].Value);
        foreach (var f in scripts)
            foreach (Match m in Regex.Matches(File.ReadAllText(f), @"^\s*(?:import|from)\s+([A-Za-z0-9_]+)", RegexOptions.Multiline))
                names.Add(m.Groups[1].Value);
        return PythonTech.Where(p => names.Contains(p.Package)).Select(p => p.Tech).Prepend("Python").ToList();
    }

    /// <summary>
    /// README 的開頭簡介、標題與條列重點（略過程式碼區塊、表格、徽章），最多約 2500 字。
    /// 標示「尚未執行 / 尚未完成」的地方一定附上，避免 AI 把還沒做的寫成已完成。
    /// </summary>
    public static string ReadmeHighlights(string dir)
    {
        var path = Directory.EnumerateFiles(dir, "README*", SearchOption.TopDirectoryOnly).FirstOrDefault();
        if (path is null) return "（沒有 README）";
        var sb = new StringBuilder();
        var pending = new List<string>();
        bool inCode = false, intro = true, full = false;
        foreach (var raw in File.ReadLines(path))
        {
            var t = raw.Trim().TrimStart('>').TrimStart();   // 引言區塊（> …）的內容也算
            if (t.StartsWith("```")) { inCode = !inCode; continue; }
            if (inCode || t == "" || t.StartsWith('|') || t.StartsWith("[![") || t.StartsWith("<!--")) continue;
            if (Regex.IsMatch(t, "^(尚未執行|尚未完成|尚未實作)")) { pending.Add(t); continue; }
            if (t.StartsWith("## ")) intro = false;
            if (full || !(intro || t.StartsWith('#') || t.StartsWith("- ") || t.StartsWith("* ") || Regex.IsMatch(t, @"^\d+\. "))) continue;
            sb.AppendLine(t);
            if (sb.Length > 2500) { sb.AppendLine("…"); full = true; }
        }
        if (pending.Count > 0) sb.AppendLine(NotDoneMarker).AppendJoin('\n', pending.Distinct().Take(10));
        return sb.ToString().Trim();
    }

    private static string? Git(string dir, params string[] args)
    {
        try
        {
            var psi = new ProcessStartInfo("git") { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, StandardOutputEncoding = Encoding.UTF8 };
            psi.ArgumentList.Add("-C"); psi.ArgumentList.Add(dir);
            foreach (var a in args) psi.ArgumentList.Add(a);
            using var p = Process.Start(psi);
            if (p is null) return null;
            var output = p.StandardOutput.ReadToEnd();
            p.WaitForExit(15000);
            return p.ExitCode == 0 ? output : null;
        }
        catch (System.ComponentModel.Win32Exception) { return null; }
    }

    // ── 存取 ──────────────────────────────────────────────────────
    public static string SuggestionsPath(ProfileStore store) => Path.Combine(store.DataDir, "work-suggestions.json");

    public static WorkSuggestions? Load(ProfileStore store)
    {
        var p = SuggestionsPath(store);
        try { return File.Exists(p) ? JsonSerializer.Deserialize<WorkSuggestions>(File.ReadAllText(p), ResumeJson.ReadOptions) : null; }
        catch (JsonException) { return null; }
    }

    public static void Save(ProfileStore store, WorkSuggestions s)
    {
        Directory.CreateDirectory(store.DataDir);
        File.WriteAllText(SuggestionsPath(store), JsonSerializer.Serialize(s, ResumeJson.WriteOptions), new UTF8Encoding(false));
    }

    /// <summary>
    /// 統計的指紋：各專案的匿名名稱、數字摘要、技術，加上個人專案的期間、技術、README 與專案數上限。
    /// 一樣代表這段期間沒有新進度，不必再請 AI 寫一次。
    /// </summary>
    public string Fingerprint(List<WorkGroup> groups, List<PersonalFacts> personal)
    {
        var sb = new StringBuilder($"max={settings.Work.MaxProjects}\n");
        foreach (var g in groups.OrderBy(g => g.PublicName, StringComparer.Ordinal))
            sb.Append(g.PublicName).Append('|').Append(g.Summary).Append('|').AppendJoin('、', g.Tech).Append('\n');
        foreach (var p in personal.OrderBy(p => p.Setting.Name, StringComparer.Ordinal))
            sb.Append("s:").Append(p.Setting.Name).Append('|').Append(p.Period).Append('|').AppendJoin('、', p.Tech).Append('|').Append(p.Readme).Append('\n');
        return Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes(sb.ToString())))[..16];
    }

    /// <summary>沿用上次的建議時，效能實測換成這次文件裡的並存檔（實測不送 AI，文件改了不必重寫建議）</summary>
    public static void AttachEvidence(ProfileStore store, WorkSuggestions s, List<WorkGroup> groups)
    {
        foreach (var p in s.Projects)
            if (groups.FirstOrDefault(g => "c:" + g.PublicName == p.Key) is { } g) p.Evidence = g.Docs.Evidence;
        var unchanged = s.Unchanged;
        s.Unchanged = false;
        Save(store, s);
        s.Unchanged = unchanged;
    }

    /// <summary>統計跟上次一樣（且不是強制重新產生）時，回傳上次的建議並標記 Unchanged</summary>
    public static WorkSuggestions? ReuseIfUnchanged(ProfileStore store, string hash, bool force)
    {
        if (force) return null;
        var prev = Load(store);
        if (prev is null || prev.StatsHash == "" || prev.StatsHash != hash) return null;
        prev.Unchanged = true;
        return prev;
    }

    /// <summary>存新的建議，沿用上次套用過的專案名稱對照</summary>
    public static void SaveNew(ProfileStore store, WorkSuggestions s, string hash)
    {
        s.StatsHash = hash;
        if (Load(store) is { } prev)
        {
            s.AppliedNames = prev.AppliedNames;
            s.AppliedAt = prev.AppliedAt;
        }
        Save(store, s);
    }

    /// <summary>後台按「套用」後記下：哪些專案（Key）以什麼名稱放進履歷</summary>
    public static WorkSuggestions? MarkApplied(ProfileStore store, Dictionary<string, string> names)
    {
        var s = Load(store);
        if (s is null) return null;
        foreach (var (k, v) in names)
            if (!string.IsNullOrWhiteSpace(k) && !string.IsNullOrWhiteSpace(v)) s.AppliedNames[k] = v.Trim();
        s.AppliedAt = DateTime.Now;
        s.Unchanged = false;
        Save(store, s);
        return s;
    }

    /// <summary>完整流程：跑統計 → 合併打分 →（統計有變才）AI 建議 → 存檔。後台用。</summary>
    public async Task<WorkSuggestions> ScanAsync(ILlmClient client, ResumeProfile profile, ProfileStore store, bool force, CancellationToken ct)
    {
        var json = Path.Combine(store.DataDir, "work-stats.json");
        Directory.CreateDirectory(store.DataDir);
        var (stats, _) = await GetStatsAsync(json, null, ct);
        var groups = Group(stats);
        var gatherWarnings = new List<string>();
        var personal = GatherPersonal(gatherWarnings);
        var hash = Fingerprint(groups, personal);
        if (ReuseIfUnchanged(store, hash, force) is { } same) { AttachEvidence(store, same, groups); return same; }

        var s = await SuggestAsync(client, profile, stats, groups, personal, ct);
        s.Warnings.InsertRange(0, gatherWarnings);
        SaveNew(store, s, hash);
        return s;
    }
}
