using System.Diagnostics;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using ResumeSiteBuilder;
using ResumeSiteBuilder.Models;
using ResumeSiteBuilder.Services;

// 流程：讀檔 → 個資前置遮罩 → AI 解析（自我修正重試）→ 結構驗證 → 個資檢查
//       →（有 --style 時）AI 依參考範本設計版型 + 瀏覽器實際渲染驗證 → 渲染網頁 → 最終 HTML 掃描 → 輸出與摘要
Console.OutputEncoding = Encoding.UTF8;

var cli = CliOptions.Parse(args);
if (cli.ShowHelp) { CliOptions.PrintHelp(); return 0; }
if (cli.Error is not null) { ConsoleUi.Error(cli.Error); CliOptions.PrintHelp(); return 1; }

using var cts = new CancellationTokenSource();
Console.CancelKeyPress += (_, e) => { e.Cancel = true; cts.Cancel(); };

var stopwatch = Stopwatch.StartNew();
var root = AppPaths.ResolveRoot();
var totalSteps = 5;
ILlmClient? llm = null;

try
{
    ConsoleUi.Banner();
    var settings = AppSettings.Load(root);
    cli.ApplyTo(settings);

    var inputPath = AppPaths.Resolve(root, cli.Input ?? settings.Paths.Input);
    var outputDir = AppPaths.Resolve(root, cli.Output ?? settings.Paths.Output);
    var templatePath = AppPaths.Resolve(root, settings.Paths.Template);
    var privacyMode = PiiGuard.ParseMode(settings.Privacy.Mode);
    var guard = new PiiGuard();
    var store = new ProfileStore(AppPaths.Resolve(root, settings.Paths.Data), outputDir);

    if (cli.Admin)
        return await AdminServer.RunAsync(settings, root, cli, store, inputPath, outputDir, cts.Token);

    // 沒指定 --theme 時，沿用後台最後選的版型（data/site.json）
    if (cli.Theme is null && store.LoadTemplateName() is { } savedTheme)
    {
        var saved = AppPaths.Resolve(root, CliOptions.ThemeToTemplate(savedTheme));
        if (File.Exists(saved)) templatePath = saved;
    }

    // 參考範本：--style 優先；沒指定時自動找 input/style/。
    // 內容沒變（data/style.hash 相同）就直接沿用上次 AI 設計好的版型，不重跑（本機模型設計一次要十幾分鐘）。
    var style = cli.Style;
    string? autoStyleHash = null;
    var styleHashFile = Path.Combine(AppPaths.Resolve(root, settings.Paths.Data), "style.hash");
    var styleSaveName = (cli.TemplateName ?? "custom").Trim().ToLowerInvariant();
    if (style is null && cli.Theme is null && !cli.Mock && !cli.ScanWork && !cli.Admin)
    {
        var styleDir = Path.Combine(Directory.Exists(inputPath) ? inputPath : Path.GetDirectoryName(inputPath) ?? inputPath, "style");
        var styleFiles = Directory.Exists(styleDir)
            ? Directory.EnumerateFiles(styleDir, "*", SearchOption.AllDirectories)
                .Where(f => !Path.GetFileName(f).StartsWith('.'))   // 忽略 .gitkeep 等隱藏檔，空資料夾不觸發設計
                .Order(StringComparer.Ordinal).ToList()
            : [];
        if (styleFiles.Count > 0)
        {
            using var sha = System.Security.Cryptography.SHA256.Create();
            foreach (var f in styleFiles)
            {
                var rel = Encoding.UTF8.GetBytes(Path.GetRelativePath(styleDir, f) + "\n");
                sha.TransformBlock(rel, 0, rel.Length, null, 0);
                var bytes = File.ReadAllBytes(f);
                sha.TransformBlock(bytes, 0, bytes.Length, null, 0);
            }
            sha.TransformFinalBlock([], 0, 0);
            autoStyleHash = Convert.ToHexString(sha.Hash!);

            var designed = AppPaths.Resolve(root, $"Templates/{styleSaveName}.template.html");
            if (File.Exists(styleHashFile) && File.ReadAllText(styleHashFile).Trim() == autoStyleHash && File.Exists(designed))
            {
                templatePath = designed;
                ConsoleUi.Info($"input/style/ 沒有變動，沿用上次 AI 設計的版型 {AppPaths.Display(root, designed)}（要重新設計請刪除 data/style.hash）");
                autoStyleHash = null;
            }
            else
            {
                style = styleDir;
                ConsoleUi.Info($"偵測到參考範本 {AppPaths.Display(root, styleDir)}，會請 AI 依它設計版型");
            }
        }
    }
    if (style is not null) totalSteps = 6;

    // 第一次需要時才建立（缺 API Key 會丟 LlmConfigurationException）
    ILlmClient Llm()
    {
        if (llm is not null) return llm;
        llm = LlmClientFactory.Create(settings, cli.Mock, cli.MockRetryDemo);
        ConsoleUi.Ok($"推論服務：{llm.DisplayName}");
        return llm;
    }

    // ── 掃描工作成果 → 建議（到後台勾選套用）────────────────────────
    if (cli.ScanWork)
    {
        var current = store.LoadProfile() ?? throw new InvalidOperationException("還沒有履歷資料：請先執行 dotnet run 解析履歷，再掃描工作成果。");
        var scanner = new WorkScanner(settings, root);

        ConsoleUi.Step(1, 3, cli.StatsFile is null && scanner.HasTool ? "執行工作成果統計（只在本機，不會送出程式碼）" : "讀取工作成果統計檔（只在本機，不會送出程式碼）");
        WorkStats stats;
        try
        {
            (stats, var source) = await scanner.GetStatsAsync(Path.Combine(store.DataDir, "work-stats.json"), cli.StatsFile, cts.Token);
            ConsoleUi.Info($"來源：{source}");
        }
        catch (IOException ex) { ConsoleUi.Error(ex.Message); return 1; }
        var groups = scanner.Group(stats);
        ConsoleUi.Ok($"{stats.Totals.Projects} 個 repo → 合併為 {groups.Count} 個專案｜{stats.Totals.Commits} 筆 commit｜新增 {stats.Totals.NewPages} 頁、修改既有 {stats.Totals.ModifiedPages} 頁");
        foreach (var g in groups) ConsoleUi.Dim($"{g.Id}  {g.Score,6:0.0} 分  {g.PublicName}｜{g.Summary}");
        var evidenceCount = groups.Sum(g => g.Docs.Evidence.Count);
        if (evidenceCount > 0) ConsoleUi.Info($"專案文件裡找到 {evidenceCount} 筆效能實測與比對驗證（只在本機，不送給 AI），可在後台的專案建議裡加進成果。");

        ConsoleUi.Step(2, 3, "AI 挑選值得放的專案並撰寫條目（只送匿名名稱與統計數字）");
        var gatherWarnings = new List<string>();
        var personal = scanner.GatherPersonal(gatherWarnings);
        foreach (var p in personal) ConsoleUi.Dim($"{p.Id}  個人專案  {p.Setting.Name}｜{(p.Period == "" ? "期間未知" : p.Period)}｜不計入公司經歷");
        var hash = scanner.Fingerprint(groups, personal);
        if (WorkScanner.ReuseIfUnchanged(store, hash, cli.Force) is { } same)
        {
            WorkScanner.AttachEvidence(store, same, groups);
            ConsoleUi.Ok($"統計跟上次掃描（{same.GeneratedAt:yyyy-MM-dd HH:mm}）一樣，這段期間沒有新進度：沿用上次的建議，不呼叫 AI。");
            ConsoleUi.Dim(same.AppliedAt is { } at ? $"上次的建議已在 {at:yyyy-MM-dd HH:mm} 套用過。" : "上次的建議還沒套用，可以到後台「掃描建議」勾選。");
            ConsoleUi.Dim("一定要請 AI 重新寫一次：dotnet run -- --scan-work --force");
            return 0;
        }
        var suggestions = await scanner.SuggestAsync(Llm(), current, stats, groups, personal, cts.Token);
        suggestions.Warnings.InsertRange(0, gatherWarnings);

        ConsoleUi.Step(3, 3, "儲存建議");
        WorkScanner.SaveNew(store, suggestions, hash);
        foreach (var p in suggestions.Projects) ConsoleUi.Ok($"{p.Project.Name}（{p.Project.Period}）— {p.Reason}");
        foreach (var p in suggestions.Personal) ConsoleUi.Ok($"[個人專案] {p.Project.Name}（{p.Project.Period}）— {p.Reason}");
        if (suggestions.Experience is not null) ConsoleUi.Info($"經歷「{suggestions.Experience.Company}」：建議 {suggestions.Experience.Suggested.Count} 項成果");
        foreach (var c in suggestions.Skills) ConsoleUi.Info($"技能「{c.Category}」新增：{string.Join("、", c.Skills)}");
        foreach (var w in suggestions.Warnings) ConsoleUi.Warn(w);
        ConsoleUi.Ok($"已存到 {AppPaths.Display(root, WorkScanner.SuggestionsPath(store))}");
        Console.WriteLine("\n  還沒有套用到履歷。請開後台的「掃描建議」分頁逐項勾選：dotnet run -- --admin");
        return 0;
    }

    ResumeProfile profile;
    var warnings = new List<string>();
    var inputFindings = new List<PiiFinding>();
    var allAttempts = new List<AttemptRecord>();
    string sourceLabel;
    string attemptsLabel = "—";
    string designLabel = "—";

    if (cli.FromJson is not null)
    {
        // ── 直接使用既有 JSON（不呼叫 AI 解析）────────────────────
        var jsonPath = AppPaths.Resolve(root, cli.FromJson);
        ConsoleUi.Step(1, totalSteps, "讀取既有結構化資料");
        if (!File.Exists(jsonPath)) { ConsoleUi.Error($"找不到 JSON 檔案：{jsonPath}"); return 1; }
        var parsed = ResumeParser.ParseAndValidate(await File.ReadAllTextAsync(jsonPath, cts.Token));
        if (parsed.Profile is null)
        {
            ConsoleUi.Error("JSON 未通過結構驗證：");
            foreach (var e in parsed.Errors) ConsoleUi.Dim("- " + e);
            return 3;
        }
        profile = parsed.Profile;
        warnings.AddRange(parsed.Warnings);
        sourceLabel = $"既有 JSON（{AppPaths.Display(root, jsonPath)}，未呼叫 AI 解析）";
        ConsoleUi.Ok($"已載入 {AppPaths.Display(root, jsonPath)}");
        ConsoleUi.Step(2, totalSteps, "略過連接推論服務（--from-json）");
        ConsoleUi.Step(3, totalSteps, "略過 AI 解析，結構驗證通過");
    }
    else
    {
        // ── 1. 讀取履歷 ────────────────────────────────────────────
        ConsoleUi.Step(1, totalSteps, "讀取履歷檔案");
        string resumeText;
        try
        {
            inputPath = ResumeReader.Resolve(inputPath);
            resumeText = await ResumeReader.ReadAsync(inputPath, cts.Token);
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException)
        {
            ConsoleUi.Error(ex.Message);
            ConsoleUi.Dim("請把履歷（.pdf / .md / .txt）放到 input/ 資料夾，或用 --input <路徑> 指定。");
            return 1;
        }
        if (string.IsNullOrWhiteSpace(resumeText)) { ConsoleUi.Error("履歷檔案是空的。"); return 1; }
        var isPdf = inputPath.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase);
        ConsoleUi.Ok($"已讀取 {AppPaths.Display(root, inputPath)}（{(isPdf ? "PDF 已轉為文字，" : "")}{resumeText.Length:N0} 字元）");
        if (isPdf && PhotoHelper.ExtractFromPdf(inputPath, Path.GetDirectoryName(inputPath)!) is { } extracted)
            ConsoleUi.Ok($"已從 PDF 取出大頭照 → {AppPaths.Display(root, extracted)}（不滿意可以換成自己的 photo.jpg）");

        // 送出前個資檢查：避免手機 / 身分證字號被傳到外部推論服務
        // 履歷裡的手機只存在本機 data/private.json，給「投遞版 PDF」用；不會送給 AI、不會出現在網站
        if (PiiGuard.FindFirstMobile(resumeText) is { } mobile && string.IsNullOrEmpty(store.LoadPrivate().Phone))
        {
            var c = store.LoadPrivate();
            c.Phone = mobile;
            store.SavePrivate(c);
            ConsoleUi.Info("已把履歷中的手機存到 data/private.json（只用於投遞版 PDF，可在後台修改）");
        }

        if (settings.Privacy.MaskBeforeLlm)
        {
            resumeText = guard.MaskText(resumeText, AppPaths.Display(root, inputPath), inputFindings);
            if (inputFindings.Count > 0)
            {
                ConsoleUi.Warn($"原文偵測到 {inputFindings.Count} 筆疑似敏感個資，已在送出給 AI 前遮罩：");
                foreach (var f in inputFindings) ConsoleUi.Dim($"- {f.Kind}：{f.Masked}（{f.Location}）");
            }
            else ConsoleUi.Ok("原文個資檢查：未發現手機號碼 / 身分證字號");
        }
        else
        {
            inputFindings = guard.Scan(resumeText, AppPaths.Display(root, inputPath));
            if (inputFindings.Count > 0)
                ConsoleUi.Warn($"原文含 {inputFindings.Count} 筆疑似個資，且 Privacy.MaskBeforeLlm = false，將以原文送出給推論服務！");
        }

        if (cli.ExtractOnly)
        {
            Console.WriteLine("\n──────── 擷取到的文字（送給 AI 的內容）────────");
            Console.WriteLine(resumeText);
            Console.WriteLine("────────────────────────────────────────────────");
            ConsoleUi.Info("--extract-only：未呼叫 AI、未輸出網頁。");
            return 0;
        }

        // ── 2. 連接推論服務 ────────────────────────────────────────
        ConsoleUi.Step(2, totalSteps, "連接推論服務");
        var client = Llm();

        // ── 3. AI 解析 + 自我修正迴圈 ──────────────────────────────
        var maxAttempts = Math.Max(0, settings.Llm.MaxRetries) + 1;
        ConsoleUi.Step(3, totalSteps, $"AI 解析履歷為結構化 JSON（最多嘗試 {maxAttempts} 次）");
        var parser = new ResumeParser(client, settings.Llm.MaxRetries);
        parser.AttemptCompleted += r => PrintAttempt(r, maxAttempts, "通過結構驗證");
        var outcome = await parser.ParseAsync(resumeText, cts.Token);
        allAttempts.AddRange(outcome.Attempts);

        if (!outcome.Success)
        {
            var dumpPath = await DumpAsync(outputDir, "last-llm-response.txt", outcome.LastRawResponse, guard, cts.Token);
            ConsoleUi.Error($"已嘗試 {outcome.Attempts.Count} 次仍無法取得合格的結構化資料，為避免產出壞掉的網頁，已停止輸出。");
            ConsoleUi.Dim($"模型最後一次的原始回應已存到 {AppPaths.Display(root, dumpPath)}，可用來除錯。");
            return 3;
        }

        profile = outcome.Profile!;
        warnings.AddRange(outcome.Warnings);
        sourceLabel = client.DisplayName;
        attemptsLabel = $"{outcome.Attempts.Count} / {maxAttempts}" + (outcome.Attempts.Count > 1 ? "（自我修正成功）" : "");
    }

    // ── 4. 結構化資料個資檢查 ──────────────────────────────────────
    ConsoleUi.Step(4, totalSteps, $"個資安全檢查（模式：{privacyMode}）");
    var profileFindings = guard.SanitizeProfile(profile, privacyMode);
    ReportFindings(profileFindings, "結構化資料");
    if (privacyMode == PrivacyMode.Strict && profileFindings.Count > 0)
    {
        ConsoleUi.Error("strict 模式：偵測到個資，已中止輸出。請先移除履歷中的敏感資料，或改用 --privacy mask。");
        return 4;
    }

    // ── 5.（選用）AI 依參考範本設計版型 ─────────────────────────────
    if (style is not null)
    {
        var designAttempts = Math.Max(0, settings.Design.MaxRetries) + 1;
        ConsoleUi.Step(5, totalSteps, $"AI 依參考範本設計網頁版型（最多嘗試 {designAttempts} 次）");

        var saveName = styleSaveName;
        if (!Regex.IsMatch(saveName, "^[a-z0-9][a-z0-9_-]{0,40}$") || saveName is "index" or "retro" or "modern")
        {
            ConsoleUi.Error($"--save-as 名稱「{saveName}」不合法：只能用英數字、-、_，且不可覆蓋內建版型（index / retro / modern）。");
            return 1;
        }

        var reference = await ReferenceLoader.LoadAsync(style, root, cts.Token);
        var refParts = new List<string>();
        if (reference.Html is not null) refParts.Add($"HTML {reference.Html.Length:N0} 字元");
        if (reference.Images.Count > 0) refParts.Add($"{reference.Images.Count} 張截圖");
        ConsoleUi.Ok($"參考範本：{reference.SourceLabel}（{string.Join("、", refParts)}）");
        foreach (var n in reference.Notes) ConsoleUi.Dim(n);
        if (!string.IsNullOrWhiteSpace(cli.StyleNote)) ConsoleUi.Info($"額外要求：{cli.StyleNote}");

        var browser = settings.Design.VerifyInBrowser ? HeadlessBrowser.Find(settings.Design.BrowserPath) : null;
        ConsoleUi.Info(browser is null
            ? "找不到 Edge / Chrome（或已停用），只做靜態檢查，略過瀏覽器實際渲染驗證"
            : $"自我驗證：用 {Path.GetFileNameWithoutExtension(browser)} 無頭模式實際渲染，檢查 JS 錯誤與內容是否顯示");

        var client = Llm();
        if (reference.Images.Count > 0 && !settings.Llm.IsCloud && !cli.Mock)
            ConsoleUi.Warn("使用截圖當參考時，本機模型必須支援視覺輸入（例如 qwen2.5vl、llava、gemma3），否則會看不到圖片。");

        var designer = new TemplateDesigner(client, settings.Design, new TemplateVerifier(browser));
        designer.AttemptCompleted += r => PrintAttempt(r, designAttempts, "版型通過檢查" + (browser is null ? "" : "與瀏覽器渲染驗證"));
        var design = await designer.DesignAsync(profile, reference, cli.StyleNote, cts.Token);
        allAttempts.AddRange(design.Attempts);

        if (!design.Success)
        {
            var dumpPath = await DumpAsync(outputDir, "last-design-response.html", design.LastRawResponse, guard, cts.Token);
            ConsoleUi.Error($"已嘗試 {design.Attempts.Count} 次仍無法產出合格的版型，已停止輸出。");
            ConsoleUi.Dim($"模型最後一次的回應已存到 {AppPaths.Display(root, dumpPath)}，可用來除錯。");
            return 3;
        }
        foreach (var w in design.Warnings) warnings.Add("版型：" + w);

        var savePath = AppPaths.Resolve(root, $"Templates/{saveName}.template.html");
        Directory.CreateDirectory(Path.GetDirectoryName(savePath)!);
        if (File.Exists(savePath))
        {
            var prev = Path.ChangeExtension(savePath, ".prev.html");
            File.Copy(savePath, prev, overwrite: true);
            ConsoleUi.Dim($"舊版型已備份為 {AppPaths.Display(root, prev)}");
        }
        await File.WriteAllTextAsync(savePath, design.Template, new UTF8Encoding(false), cts.Token);
        templatePath = savePath;
        store.SaveTemplateName(saveName);
        if (autoStyleHash is not null)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(styleHashFile)!);
            await File.WriteAllTextAsync(styleHashFile, autoStyleHash, cts.Token);
        }
        designLabel = $"{reference.SourceLabel} → {AppPaths.Display(root, savePath)}（{design.Attempts.Count} / {designAttempts} 次"
                      + (design.BrowserVerified ? "，已通過瀏覽器驗證）" : "，僅靜態檢查）");
        ConsoleUi.Ok($"已儲存版型 {AppPaths.Display(root, savePath)}（之後用 --theme {saveName} 即可重複使用，不再呼叫 AI）");
    }

    // ── 最後一步：產出網頁 + PDF（每個成品輸出前都再跑一次個資掃描）─────
    ConsoleUi.Step(totalSteps, totalSteps, settings.Pdf.Enabled ? "產出網頁與 PDF" : "渲染網頁並輸出");
    ConsoleUi.Info($"網頁版型：{AppPaths.Display(root, templatePath)}");
    var inputDir = Directory.Exists(inputPath) ? inputPath : Path.GetDirectoryName(inputPath)!;
    var contact = store.LoadPrivate();
    PublishResult published;
    try
    {
        published = await new Publisher(settings, root).PublishAsync(profile, contact, templatePath, inputDir, outputDir, store, privacyMode, cts.Token);
        // 明確指定的版型記下來，後台與下次執行都沿用（新電腦沒有 data/site.json 時特別需要）
        if (cli.Theme is not null) store.SaveTemplateName(cli.Theme.Trim().ToLowerInvariant());
    }
    catch (PrivacyBlockedException ex)
    {
        ConsoleUi.Error(ex.Message);
        return 4;
    }

    if (published.PhotoSource is not null)
        ConsoleUi.Ok($"大頭照：{AppPaths.Display(root, published.PhotoSource)}" + (published.PhotoMetadataStripped ? "（已移除 EXIF，例如 GPS 位置；若照片方向不對，請先旋轉後另存）" : ""));
    else ConsoleUi.Info($"未找到大頭照（可放 {AppPaths.Display(root, Path.Combine(inputDir, "photo.jpg"))}，會顯示在首頁）");
    ReportFindings(published.Findings, "最終輸出");
    ConsoleUi.Ok($"網頁        {AppPaths.Display(root, published.IndexPath)}");
    if (published.PublicPdfPath is not null) ConsoleUi.Ok($"公開版 PDF  {AppPaths.Display(root, published.PublicPdfPath)}（網站上可下載，不含手機）");
    if (published.ApplyPdfPath is not null) ConsoleUi.Ok($"投遞版 PDF  {AppPaths.Display(root, published.ApplyPdfPath)}（含手機，只存在本機，不會被部署）");
    ConsoleUi.Ok($"資料        {AppPaths.Display(root, store.ProfilePath)}（可用後台編輯：dotnet run -- --admin）");
    warnings.AddRange(published.Warnings);
    foreach (var w in warnings) ConsoleUi.Warn(w);

    // ── 執行摘要 ──────────────────────────────────────────────────
    stopwatch.Stop();
    var inSum = allAttempts.Sum(a => a.InputTokens ?? 0);
    var outSum = allAttempts.Sum(a => a.OutputTokens ?? 0);
    var size = new FileInfo(published.IndexPath).Length / 1024.0;
    Console.WriteLine();
    Console.WriteLine("══════════════════ 執行摘要 ══════════════════");
    Console.WriteLine($"  資料來源   ：{sourceLabel}");
    Console.WriteLine($"  解析嘗試   ：{attemptsLabel}");
    if (style is not null) Console.WriteLine($"  版型設計   ：{designLabel}");
    Console.WriteLine($"  Token 用量 ：{(inSum + outSum > 0 ? $"輸入 {inSum:N0} / 輸出 {outSum:N0}" : "—")}");
    Console.WriteLine($"  內容       ：{profile.Basics.Name}｜{profile.SkillCategories.Count} 類技能、{profile.Projects.Count} 個專案、{profile.Experience.Count} 段經歷、{profile.Education.Count} 筆學歷、{profile.Links.Count} 個連結");
    Console.WriteLine($"  個資檢查   ：送出前 {inputFindings.Count} 筆｜結構化資料 {profileFindings.Count} 筆｜最終輸出 {published.Findings.Count} 筆（模式：{privacyMode}）");
    Console.WriteLine($"  PDF        ：{(published.PublicPdfPath is null ? "未產出" : "公開版 ✔")}{(published.ApplyPdfPath is null ? "" : "、投遞版 ✔")}");
    Console.WriteLine($"  警告       ：{warnings.Count} 則");
    Console.WriteLine($"  輸出       ：{published.IndexPath}（{size:0.0} KB）");
    Console.WriteLine($"  耗時       ：{stopwatch.Elapsed.TotalSeconds:0.0} 秒");
    Console.WriteLine("═══════════════════════════════════════════════");
    Console.WriteLine($"\n  用瀏覽器開啟預覽：start \"\" \"{published.IndexPath}\"");
    Console.WriteLine("  在電腦 / 手機上編輯：dotnet run -- --admin --lan\n");
    return 0;
}
catch (OperationCanceledException) when (cts.IsCancellationRequested)
{
    ConsoleUi.Warn("已取消執行。");
    return 130;
}
catch (LlmConfigurationException ex)
{
    ConsoleUi.Error(ex.Message);
    return 2;
}
catch (LlmException ex)
{
    ConsoleUi.Error(ex.Message);
    return 1;
}
catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
{
    ConsoleUi.Error(ex.Message);
    return 1;
}
finally
{
    (llm as IDisposable)?.Dispose();
}

static void PrintAttempt(AttemptRecord r, int maxAttempts, string okText)
{
    var tokens = r.InputTokens is null ? "" : $"（tokens：輸入 {r.InputTokens:N0} / 輸出 {r.OutputTokens:N0}）";
    if (r.Success) { ConsoleUi.Ok($"第 {r.Attempt} 次：{okText}{tokens}"); return; }
    ConsoleUi.Warn($"第 {r.Attempt} 次：未通過，{r.Errors.Count} 個問題{tokens}");
    foreach (var e in r.Errors.Take(8)) ConsoleUi.Dim("- " + e);
    if (r.Errors.Count > 8) ConsoleUi.Dim($"…另有 {r.Errors.Count - 8} 個問題");
    if (r.Attempt < maxAttempts) ConsoleUi.Info("已將錯誤回饋給模型，自動重試…");
}

static async Task<string> DumpAsync(string outputDir, string fileName, string? content, PiiGuard guard, CancellationToken ct)
{
    Directory.CreateDirectory(outputDir);
    var path = Path.Combine(outputDir, fileName);
    // 寫出前再遮罩一次，確保除錯檔也不含個資
    await File.WriteAllTextAsync(path, guard.MaskText(content ?? "", "dump", new()), ct);
    return path;
}

static void ReportFindings(List<PiiFinding> findings, string stage)
{
    if (findings.Count == 0) { ConsoleUi.Ok($"{stage}：未發現手機號碼 / 身分證字號"); return; }
    ConsoleUi.Warn($"{stage}：發現 {findings.Count} 筆疑似個資");
    foreach (var f in findings) ConsoleUi.Dim($"- [{f.Action}] {f.Kind}：{f.Masked}（{f.Location}）");
}
