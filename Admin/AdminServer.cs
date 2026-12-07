using System.Diagnostics;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.StaticFiles;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using QRCoder;
using ResumeSiteBuilder.Models;
using ResumeSiteBuilder.Services;

namespace ResumeSiteBuilder;

/// <summary>
/// 本機後台（dotnet run -- --admin [--lan]）
///
/// 存取控制 —— 只有你的電腦與手機能進來：
///   · 不加 --lan：只綁定 127.0.0.1，只有這台電腦能連。
///   · 加 --lan：綁定區網，但每個請求都要帶通行碼 cookie；通行碼是 256 位元隨機值，
///     只透過終端機上的 QR code / 網址提供。沒掃過 QR code 的裝置一律 401。
///   · 會修改資料的請求另外要求自訂標頭 X-RSB-Admin，加上 SameSite=Lax cookie，防止其他網站偷偷送出請求（CSRF）。
///   · 預覽 iframe 以 sandbox 執行版型的 JS（不同來源），版型程式碼無法呼叫後台 API。
/// </summary>
public static class AdminServer
{
    private const string CookieName = "rsb_admin";
    private const string CsrfHeader = "X-RSB-Admin";

    private static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        NumberHandling = System.Text.Json.Serialization.JsonNumberHandling.AllowReadingFromString,
    };

    // localStorage 在 sandbox iframe（不同來源）中會丟錯，先墊一個假的，避免版型在預覽中壞掉
    private const string PreviewShim =
        "<script>try{window.localStorage.getItem('x')}catch(e){var m={};Object.defineProperty(window,'localStorage',{value:{getItem:function(k){return k in m?m[k]:null},setItem:function(k,v){m[k]=String(v)},removeItem:function(k){delete m[k]}}})}</script>";

    private sealed record EditBody(ResumeProfile? Profile, PrivateContact? Private, string? Template, string? Variant, bool? Force = null, string? PdfTemplate = null);
    private sealed record PdfDesignBody(ResumeProfile? Profile, List<string>? Images, string? Html, string? Label, string? Note);
    private sealed record AppliedBody(Dictionary<string, string>? Names);
    private sealed record TailorBody(ResumeProfile? Profile, PrivateContact? Private, string? JobDescription, string? Company, string? JobTitle, string? PdfTemplate = null);

    public static async Task<int> RunAsync(AppSettings settings, string root, CliOptions cli, ProfileStore store,
        string inputPath, string outputDir, CancellationToken ct)
    {
        var inputDir = Directory.Exists(inputPath) ? inputPath : (Path.GetDirectoryName(inputPath) ?? inputPath);
        Directory.CreateDirectory(inputDir);
        var token = LoadOrCreateToken(store.DataDir, cli.ResetToken);
        var port = cli.Port ?? settings.Admin.Port;
        var adminHtml = new[] { Path.Combine(root, "Admin", "admin.html"), Path.Combine(AppContext.BaseDirectory, "Admin", "admin.html") }
            .FirstOrDefault(File.Exists) ?? throw new FileNotFoundException("找不到 Admin/admin.html");
        var mode = PiiGuard.ParseMode(settings.Privacy.Mode);
        var publishLock = new SemaphoreSlim(1, 1);

        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { ContentRootPath = root, Args = [] });
        builder.Logging.ClearProviders();
        builder.WebHost.UseUrls(cli.Lan ? $"http://0.0.0.0:{port}" : $"http://127.0.0.1:{port}");
        builder.WebHost.ConfigureKestrel(k => k.Limits.MaxRequestBodySize = 20 * 1024 * 1024);
        var app = builder.Build();

        // ── 存取控制 ──────────────────────────────────────────────
        app.Use(async (ctx, next) =>
        {
            ctx.Response.Headers["X-Content-Type-Options"] = "nosniff";
            ctx.Response.Headers["Referrer-Policy"] = "no-referrer";
            ctx.Response.Headers["Cache-Control"] = "no-store";
            if (ctx.Request.Path.StartsWithSegments("/login")) { await next(); return; }

            if (!IsAuthed(ctx, token))
            {
                ctx.Response.StatusCode = 401;
                if (ctx.Request.Path.StartsWithSegments("/api")) await ctx.Response.WriteAsJsonAsync(new { error = "未登入：請在電腦終端機上掃描 QR code 或開啟登入網址。" });
                else await WriteHtml(ctx, "🔒 需要登入", "請在電腦的終端機上，用手機掃描 QR code（或開啟顯示的登入網址）。");
                return;
            }
            if (!HttpMethods.IsGet(ctx.Request.Method) && ctx.Request.Headers[CsrfHeader] != "1")
            {
                ctx.Response.StatusCode = 403;
                await ctx.Response.WriteAsJsonAsync(new { error = "缺少安全標頭，請從後台頁面操作。" });
                return;
            }
            await next();
        });

        app.MapGet("/login", (HttpContext ctx, string? t, string? tab) =>
        {
            if (t is null || !TokenEquals(t, token))
                return Results.Content(Page("連結無效", "通行碼不正確或已重設，請重新掃描終端機上的 QR code。"), "text/html; charset=utf-8", Encoding.UTF8, 401);
            ctx.Response.Cookies.Append(CookieName, token, new CookieOptions
            {
                HttpOnly = true,
                SameSite = SameSiteMode.Lax,
                MaxAge = TimeSpan.FromDays(30),
                Path = "/",
            });
            // tab 只接受英文小寫（例如 scan），避免被當成任意跳轉
            return Results.Redirect(tab is not null && System.Text.RegularExpressions.Regex.IsMatch(tab, "^[a-z]{1,20}$") ? "/#" + tab : "/");
        });

        app.MapGet("/", () => Results.File(adminHtml, "text/html; charset=utf-8"));

        // ── 讀取目前狀態 ──────────────────────────────────────────
        app.MapGet("/api/state", () =>
        {
            var current = store.LoadTemplateName() ?? ThemeFromPath(settings.Paths.Template);
            return Results.Json(new
            {
                profile = store.LoadProfile(),
                @private = store.LoadPrivate(),
                template = current,
                templates = ListTemplates(root),
                pdfTemplate = store.LoadPdfTemplateName() is { } pt && PdfTemplates.Exists(root, pt) ? pt : PdfTemplates.Default,
                pdfTemplates = PdfTemplates.List(root),
                hasPhoto = PhotoHelper.Find(inputDir) is not null,
                files = PublishedFiles(outputDir, store, settings),
                backups = store.ListBackups(),
                pdfEnabled = settings.Pdf.Enabled && HeadlessBrowser.Find(settings.Design.BrowserPath) is not null,
                privacyMode = mode.ToString(),
                maxProjects = Math.Clamp(settings.Work.MaxTotalProjects, 1, 20),
            }, Json);
        });

        app.MapGet("/api/sample", () =>
        {
            var p = ResumeParser.ParseAndValidate(MockLlmClient.SampleJson).Profile;
            return Results.Json(p, Json);
        });

        // ── 掃描工作成果 → 建議（只送統計數字給 AI；結果由前端勾選後才套用到編輯中的履歷）──
        app.MapGet("/api/suggestions", () => Results.Json(new { suggestions = WorkScanner.Load(store) }, Json));
        // 按「套用」後記下哪些專案放進履歷（下次掃描用來判斷「已在履歷上」）
        app.MapPost("/api/suggestions/applied", async (HttpContext ctx) =>
        {
            var body = await ReadJson<AppliedBody>(ctx);
            var s = WorkScanner.MarkApplied(store, body?.Names ?? new());
            return s is null ? Results.NotFound() : Results.Json(new { ok = true, suggestions = s }, Json);
        });
        var scanLock = new SemaphoreSlim(1, 1);
        app.MapPost("/api/scan", async (HttpContext ctx) =>
        {
            if (!await scanLock.WaitAsync(0, ct)) return Results.Json(new { ok = false, error = "已經在掃描中，請稍候。" }, Json, statusCode: 409);
            ILlmClient? client = null;
            try
            {
                var body = await ReadBody(ctx);
                var profile = body?.Profile ?? store.LoadProfile();
                if (profile is null) return Results.Json(new { ok = false, error = "還沒有履歷資料。" }, Json, statusCode: 400);
                profile.Normalize();
                ConsoleUi.Info($"[{DateTime.Now:HH:mm:ss}] 後台：掃描工作成果中…");
                client = LlmClientFactory.Create(settings, cli.Mock, cli.MockRetryDemo);
                var s = await new WorkScanner(settings, root).ScanAsync(client, profile, store, body?.Force == true, ct);
                ConsoleUi.Ok(s.Unchanged ? $"[{DateTime.Now:HH:mm:ss}] 後台：統計跟上次一樣，沿用上次的建議（沒有呼叫 AI）"
                                         : $"[{DateTime.Now:HH:mm:ss}] 後台：已產生 {s.Projects.Count} 個專案建議");
                return Results.Json(new { ok = true, suggestions = s }, Json);
            }
            catch (Exception ex) when (ex is IOException or LlmException or LlmConfigurationException or InvalidOperationException)
            {
                ConsoleUi.Warn($"後台掃描失敗：{ex.Message}");
                return Results.Json(new { ok = false, error = ex.Message }, Json, statusCode: 500);
            }
            finally
            {
                (client as IDisposable)?.Dispose();
                scanLock.Release();
            }
        });

        // ── 投遞專用：貼上職缺說明 → AI 挑選、排序既有內容 → 產生這個職缺專用的 PDF（存在 data/，不會發布）──
        app.MapGet("/api/tailor", () => Results.Json(new { last = JobTailor.LoadLast(store), pdfs = JobTailor.ListPdfs(store) }, Json));
        // 清空：只刪掉上一次的分析結果（貼過的職缺說明），已產生的 PDF 保留
        app.MapDelete("/api/tailor", () =>
        {
            JobTailor.ClearLast(store);
            return Results.Json(new { ok = true }, Json);
        });
        var tailorLock = new SemaphoreSlim(1, 1);
        app.MapPost("/api/tailor", async (HttpContext ctx) =>
        {
            if (!await tailorLock.WaitAsync(0, ct)) return Results.Json(new { ok = false, error = "已經在分析中，請稍候。" }, Json, statusCode: 409);
            ILlmClient? client = null;
            try
            {
                var body = await ReadJson<TailorBody>(ctx);
                var profile = body?.Profile ?? store.LoadProfile();
                if (profile is null) return Results.Json(new { ok = false, error = "還沒有履歷資料。" }, Json, statusCode: 400);
                profile.Normalize();
                ConsoleUi.Info($"[{DateTime.Now:HH:mm:ss}] 後台：分析職缺中…");
                client = LlmClientFactory.Create(settings, cli.Mock, cli.MockRetryDemo);
                var result = await new JobTailor(settings).AnalyzeAsync(client, profile, body?.JobDescription ?? "", body?.Company ?? "", body?.JobTitle ?? "", ct);
                JobTailor.SaveLast(store, result);
                ConsoleUi.Ok($"[{DateTime.Now:HH:mm:ss}] 後台：職缺分析完成（挑出 {result.Profile.Projects.Count} 個專案）");
                return Results.Json(new { ok = true, result }, Json);
            }
            catch (Exception ex) when (ex is IOException or LlmException or LlmConfigurationException or InvalidOperationException)
            {
                ConsoleUi.Warn($"職缺分析失敗：{ex.Message}");
                return Results.Json(new { ok = false, error = ex.Message }, Json, statusCode: 500);
            }
            finally
            {
                (client as IDisposable)?.Dispose();
                tailorLock.Release();
            }
        });
        app.MapPost("/api/tailor/pdf", async (HttpContext ctx) =>
        {
            var body = await ReadJson<TailorBody>(ctx);
            if (body?.Profile is null) return Results.Json(new { ok = false, errors = new[] { "沒有資料" } }, Json, statusCode: 400);
            var profile = body.Profile;
            profile.Normalize();
            var (errors, warnings) = ProfileValidator.Check(profile);
            if (errors.Count > 0) return Results.Json(new { ok = false, errors }, Json, statusCode: 400);
            var profileFindings = new PiiGuard().SanitizeProfile(profile, mode);
            if (mode == PrivacyMode.Strict && profileFindings.Count > 0)
                return Results.Json(new { ok = false, errors = profileFindings.Select(f => $"strict 模式：{f.Location} 含疑似個資（{f.Kind}）") }, Json, statusCode: 400);

            var name = JobTailor.FileName(body.Company ?? "", body.JobTitle ?? "");
            await publishLock.WaitAsync(ct);
            try
            {
                var contact = body.Private ?? store.LoadPrivate();
                var result = await new Publisher(settings, root).ExportTailoredPdfAsync(profile, contact, inputDir, outputDir, store, mode,
                    Path.Combine(JobTailor.Dir(store), name), ct, body.PdfTemplate);
                ConsoleUi.Ok($"[{DateTime.Now:HH:mm:ss}] 後台：已產生投遞專用 PDF {name}");
                return Results.Json(new
                {
                    ok = true,
                    name,
                    url = "/private/tailored/" + Uri.EscapeDataString(name),
                    warnings = warnings.Concat(result.Warnings),
                    findings = profileFindings.Concat(result.Findings).Select(f => $"[{f.Action}] {f.Kind}：{f.Masked}（{f.Location}）"),
                    pdfs = JobTailor.ListPdfs(store),
                }, Json);
            }
            catch (Exception ex) when (ex is PrivacyBlockedException or IOException or InvalidOperationException)
            {
                return Results.Json(new { ok = false, errors = new[] { ex.Message } }, Json, statusCode: 500);
            }
            finally { publishLock.Release(); }
        });
        app.MapGet("/private/tailored/{name}", (string name) =>
        {
            var path = Path.Combine(JobTailor.Dir(store), name);
            return JobTailor.IsSafePdfName(name) && File.Exists(path) ? Results.File(path, "application/pdf", name) : Results.NotFound();
        });
        app.MapDelete("/api/tailor/pdf/{name}", (string name) =>
        {
            var path = Path.Combine(JobTailor.Dir(store), name);
            if (!JobTailor.IsSafePdfName(name)) return Results.BadRequest();
            if (File.Exists(path)) File.Delete(path);
            return Results.Json(new { ok = true, pdfs = JobTailor.ListPdfs(store) }, Json);
        });

        // ── PDF 模板：上傳範本（圖片或 HTML；PDF 由瀏覽器先轉成圖片）→ AI 照風格設計 → 實際印成 PDF 檢查 ──
        var designLock = new SemaphoreSlim(1, 1);
        app.MapPost("/api/pdf-template", async (HttpContext ctx) =>
        {
            if (!await designLock.WaitAsync(0, ct)) return Results.Json(new { ok = false, error = "已經在設計中，請稍候。" }, Json, statusCode: 409);
            ILlmClient? client = null;
            try
            {
                var body = await ReadJson<PdfDesignBody>(ctx);
                var profile = body?.Profile ?? store.LoadProfile();
                if (body is null || profile is null) return Results.Json(new { ok = false, error = "還沒有履歷資料。" }, Json, statusCode: 400);
                profile.Normalize();
                var images = new List<ImageAttachment>();
                foreach (var url in body.Images ?? [])
                {
                    var m = System.Text.RegularExpressions.Regex.Match(url ?? "", "^data:(image/(?:jpeg|png|webp));base64,([A-Za-z0-9+/=]+)$");
                    if (!m.Success) return Results.Json(new { ok = false, error = "範本圖片格式不正確。" }, Json, statusCode: 400);
                    images.Add(new ImageAttachment(m.Groups[1].Value, Convert.FromBase64String(m.Groups[2].Value), $"範本 {images.Count + 1}"));
                }
                if (images.Count == 0 && string.IsNullOrWhiteSpace(body.Html) && string.IsNullOrWhiteSpace(body.Note))
                    return Results.Json(new { ok = false, error = "請先選擇範本檔案，或寫下想要的樣子。" }, Json, statusCode: 400);
                var browser = HeadlessBrowser.Find(settings.Design.BrowserPath)
                    ?? throw new InvalidOperationException("找不到 Edge / Chrome，無法產生 PDF。");

                ConsoleUi.Info($"[{DateTime.Now:HH:mm:ss}] 後台：設計 PDF 模板中…");
                client = LlmClientFactory.Create(settings, cli.Mock, cli.MockRetryDemo);
                var designer = new PdfTemplateDesigner(client, settings.Design, new PdfTemplateVerifier(browser), new TemplateVerifier(browser));
                designer.AttemptCompleted += r =>
                {
                    if (r.Success) return;
                    ConsoleUi.Warn($"第 {r.Attempt} 次沒通過檢查：{string.Join("；", r.Errors)}");
                };
                var design = await designer.DesignAsync(await File.ReadAllTextAsync(AppPaths.Resolve(root, settings.Pdf.Template), ct),
                    profile, ReferenceLoader.FromUpload(body.Html, images), body.Note, ct);
                if (!design.Success)
                    return Results.Json(new { ok = false, error = $"AI 試了 {design.Attempts.Count} 次都沒通過檢查，模板沒有儲存。最後的問題：\n" + string.Join("\n", design.Attempts[^1].Errors.Take(3)) }, Json, statusCode: 500);
                var name = PdfTemplates.Save(root, design.Template!, body.Label);
                ConsoleUi.Ok($"[{DateTime.Now:HH:mm:ss}] 後台：PDF 模板完成（Templates/pdf/{name}.template.html，第 {design.Attempts.Count} 次通過）");
                return Results.Json(new { ok = true, name, templates = PdfTemplates.List(root), warnings = design.Warnings }, Json);
            }
            catch (Exception ex) when (ex is IOException or FormatException or LlmException or LlmConfigurationException or InvalidOperationException)
            {
                ConsoleUi.Warn($"設計 PDF 模板失敗：{ex.Message}");
                return Results.Json(new { ok = false, error = ex.Message }, Json, statusCode: 500);
            }
            finally
            {
                (client as IDisposable)?.Dispose();
                designLock.Release();
            }
        });
        app.MapDelete("/api/pdf-template/{name}", (string name) =>
        {
            if (!PdfTemplates.Delete(root, name)) return Results.NotFound();
            if (store.LoadPdfTemplateName() == name) store.SavePdfTemplateName(PdfTemplates.Default);
            return Results.Json(new { ok = true, templates = PdfTemplates.List(root) }, Json);
        });

        app.MapGet("/api/backups/{name}", (string name) =>
            store.LoadBackup(name) is { } p ? Results.Json(p, Json) : Results.NotFound());

        // ── 即時預覽（不寫檔、不遮罩，只回傳 HTML 給 iframe）────────
        app.MapPost("/api/preview", async (HttpContext ctx) =>
        {
            var body = await ReadBody(ctx);
            if (body?.Profile is null) return Results.BadRequest();
            body.Profile.Normalize();
            var variant = body.Variant ?? "web";
            var templatePath = variant == "web"
                ? AppPaths.Resolve(root, CliOptions.ThemeToTemplate(SafeTheme(body.Template) ?? "retro"))
                : PdfTemplates.Resolve(settings, root, body.PdfTemplate ?? store.LoadPdfTemplateName());
            if (!File.Exists(templatePath)) return Results.BadRequest(new { error = "找不到版型" });

            var extra = new Dictionary<string, string> { ["PDF_URL"] = variant == "web" && settings.Pdf.Enabled ? "#" : "" };
            if (variant == "apply" && body.Private is { HasAny: true } pc)
                extra["PRIVATE_JSON"] = JsonSerializer.Serialize(pc, ResumeJson.CompactOptions).Replace("<", "\\u003c");

            var site = SiteLink.Resolve(settings, store);
            var shown = variant == "web" ? SiteLink.ForWeb(body.Profile, site) : SiteLink.ForPdf(body.Profile, site, settings.Site.SelfLinkLabel);
            var html = new SiteGenerator().Render(shown, templatePath, PhotoDataUri(inputDir), extra);
            return Results.Content(HtmlInject.AfterHead(html, PreviewShim), "text/html; charset=utf-8");
        });

        // ── 儲存並發布：驗證 → 個資檢查 → 產出網頁 + PDF ───────────
        app.MapPost("/api/publish", async (HttpContext ctx) =>
        {
            var body = await ReadBody(ctx);
            if (body?.Profile is null) return Results.BadRequest(new { ok = false, errors = new[] { "沒有資料" } });
            var profile = body.Profile;
            profile.Normalize();
            var (errors, warnings) = ProfileValidator.Check(profile);
            if (errors.Count > 0) return Results.Json(new { ok = false, errors }, Json, statusCode: 400);

            var theme = SafeTheme(body.Template) ?? "retro";
            var templatePath = AppPaths.Resolve(root, CliOptions.ThemeToTemplate(theme));
            if (!File.Exists(templatePath)) return Results.Json(new { ok = false, errors = new[] { $"找不到版型 {theme}" } }, Json, statusCode: 400);

            var profileFindings = new PiiGuard().SanitizeProfile(profile, mode);
            if (mode == PrivacyMode.Strict && profileFindings.Count > 0)
                return Results.Json(new { ok = false, errors = profileFindings.Select(f => $"strict 模式：{f.Location} 含疑似個資（{f.Kind}）") }, Json, statusCode: 400);

            await publishLock.WaitAsync(ct);
            try
            {
                var contact = body.Private ?? new PrivateContact();
                store.SavePrivate(contact);
                store.SaveTemplateName(theme);
                if (PdfTemplates.Exists(root, body.PdfTemplate)) store.SavePdfTemplateName(body.PdfTemplate!);
                var result = await new Publisher(settings, root).PublishAsync(profile, contact, templatePath, inputDir, outputDir, store, mode, ct);
                ConsoleUi.Ok($"[{DateTime.Now:HH:mm:ss}] 後台已發布：{profile.Basics.Name}（版型 {theme}）");
                return Results.Json(new
                {
                    ok = true,
                    profile,
                    warnings = warnings.Concat(result.Warnings),
                    findings = profileFindings.Concat(result.Findings).Select(f => $"[{f.Action}] {f.Kind}：{f.Masked}（{f.Location}）"),
                    files = PublishedFiles(outputDir, store, settings),
                    backups = store.ListBackups(),
                }, Json);
            }
            catch (PrivacyBlockedException ex)
            {
                return Results.Json(new { ok = false, errors = new[] { ex.Message } }, Json, statusCode: 400);
            }
            catch (IOException ex)
            {
                return Results.Json(new { ok = false, errors = new[] { ex.Message } }, Json, statusCode: 500);
            }
            finally { publishLock.Release(); }
        });

        // ── 大頭照（手機可直接拍照上傳）────────────────────────────
        app.MapGet("/api/photo", () => PhotoHelper.Find(inputDir) is { } p ? Results.File(p, ContentType(p)) : Results.NotFound());
        app.MapPost("/api/photo", async (HttpRequest req) =>
        {
            if (!req.HasFormContentType) return Results.BadRequest();
            var file = (await req.ReadFormAsync(ct)).Files.GetFile("photo");
            var ext = Path.GetExtension(file?.FileName ?? "").ToLowerInvariant();
            if (file is null || file.Length == 0 || ext is not (".jpg" or ".jpeg" or ".png" or ".webp"))
                return Results.BadRequest(new { error = "請上傳 JPG / PNG / WebP 圖片" });
            if (file.Length > 10 * 1024 * 1024) return Results.BadRequest(new { error = "照片請小於 10 MB" });
            DeletePhotos(inputDir);
            await using (var fs = File.Create(Path.Combine(inputDir, "photo" + (ext == ".jpeg" ? ".jpg" : ext))))
                await file.CopyToAsync(fs, ct);
            return Results.Ok(new { ok = true });
        });
        app.MapDelete("/api/photo", () => { DeletePhotos(inputDir); DeletePhotos(outputDir); return Results.Ok(new { ok = true }); });

        // ── 已發布的檔案 ────────────────────────────────────────────
        app.MapGet("/files/{**path}", (string path) =>
        {
            var full = Path.GetFullPath(Path.Combine(outputDir, path));
            if (!full.StartsWith(Path.GetFullPath(outputDir) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase) || !File.Exists(full))
                return Results.NotFound();
            return Results.File(full, ContentType(full));
        });
        app.MapGet("/private/apply.pdf", () =>
        {
            var p = Path.Combine(store.DataDir, settings.Pdf.ApplyFileName);
            return File.Exists(p) ? Results.File(p, "application/pdf", settings.Pdf.ApplyFileName) : Results.NotFound();
        });

        try
        {
            await app.StartAsync(ct);
        }
        catch (IOException ex)
        {
            ConsoleUi.Error($"無法啟動後台（埠 {port} 可能被占用）：{ex.Message}。可改用 --port 5081");
            return 1;
        }

        PrintAccessInfo(port, token, cli.Lan, store.DataDir);
        if (store.LoadProfile() is null)
            ConsoleUi.Warn("data/profile.json 還不存在：可先執行 dotnet run（或 dotnet run -- --mock）產生，或在後台選「用範例資料開始」。");
        TryOpenBrowser($"http://localhost:{port}/login?t={token}" + (cli.Tab is null ? "" : "&tab=" + Uri.EscapeDataString(cli.Tab)));

        try { await app.WaitForShutdownAsync(ct); }
        catch (OperationCanceledException) { }
        ConsoleUi.Info("後台已關閉。");
        return 0;
    }

    // ── 通行碼 ──────────────────────────────────────────────────────
    private static string LoadOrCreateToken(string dataDir, bool reset)
    {
        Directory.CreateDirectory(dataDir);
        var path = Path.Combine(dataDir, ".admin-token");
        if (!reset && File.Exists(path))
        {
            var existing = File.ReadAllText(path).Trim();
            if (existing.Length >= 40) return existing;
        }
        var token = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)).TrimEnd('=').Replace('+', '-').Replace('/', '_');
        File.WriteAllText(path, token);
        if (reset) ConsoleUi.Warn("已重設後台通行碼：之前登入過的裝置都需要重新掃描 QR code。");
        return token;
    }

    private static bool IsAuthed(HttpContext ctx, string token)
        => ctx.Request.Cookies.TryGetValue(CookieName, out var v) && TokenEquals(v, token);

    private static bool TokenEquals(string a, string b)
        => CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(a), Encoding.UTF8.GetBytes(b));

    // ── 顯示連線方式 + QR code ──────────────────────────────────────
    private static void PrintAccessInfo(int port, string token, bool lan, string dataDir)
    {
        Console.WriteLine();
        ConsoleUi.Ok($"後台已啟動（Ctrl+C 結束）");
        ConsoleUi.Info($"電腦：http://localhost:{port}（已自動開啟瀏覽器）");
        if (!lan)
        {
            ConsoleUi.Info("要用手機編輯：改用 dotnet run -- --admin --lan（手機與電腦需在同一個 Wi-Fi）");
            return;
        }

        // Docker 容器裡看到的是容器自己的 IP，手機連不到；改成提示用電腦的網址
        if (AppPaths.InContainer)
        {
            Console.WriteLine();
            ConsoleUi.Info("🐳 在 Docker 容器裡執行。用電腦的瀏覽器開這個網址登入：");
            ConsoleUi.Info($"   http://localhost:{port}/login?t={token}");
            ConsoleUi.Dim("手機：把 localhost 換成這台電腦的區網 IP（PowerShell 輸入 ipconfig，看「IPv4 位址」），手機要和電腦在同一個 Wi-Fi。");
            ConsoleUi.Warn("這個網址等同鑰匙，請勿分享。");
            return;
        }

        var ips = LanAddresses().ToList();
        if (ips.Count == 0) { ConsoleUi.Warn("找不到區網 IP，請確認電腦已連上 Wi-Fi / 網路。"); return; }
        var url = $"http://{ips[0]}:{port}/login?t={token}";
        Console.WriteLine();
        ConsoleUi.Info("📱 用手機相機掃描下方 QR code 登入（只需一次，30 天內有效）：");
        Console.WriteLine();
        using var data = new QRCodeGenerator().CreateQrCode(url, QRCodeGenerator.ECCLevel.L);
        Console.WriteLine(RenderQr(data));
        var png = Path.Combine(dataDir, "admin-qr.png");
        File.WriteAllBytes(png, new PngByteQRCode(data).GetGraphic(8));
        ConsoleUi.Dim($"掃不到？開啟圖片 {png}，或在手機瀏覽器輸入：");
        ConsoleUi.Dim(url);
        foreach (var other in ips.Skip(1)) ConsoleUi.Dim($"其他網路介面：http://{other}:{port}/login?t=…（同一組通行碼）");
        ConsoleUi.Warn("這個網址等同鑰匙，請勿分享。重設：dotnet run -- --admin --lan --reset-token");
        ConsoleUi.Dim("第一次啟動時 Windows 防火牆可能詢問是否允許，請選「私人網路」。");
    }

    /// <summary>用半格方塊字元畫 QR code（假設終端機是深色背景：淺色方塊 = █）。</summary>
    private static string RenderQr(QRCodeData data)
    {
        var m = data.ModuleMatrix;
        var sb = new StringBuilder();
        for (var y = 0; y < m.Count; y += 2)
        {
            sb.Append("  ");
            for (var x = 0; x < m[y].Length; x++)
            {
                var topLight = !m[y][x];
                var bottomLight = y + 1 < m.Count && !m[y + 1][x];
                sb.Append((topLight, bottomLight) switch
                {
                    (true, true) => '█',
                    (true, false) => '▀',
                    (false, true) => '▄',
                    _ => ' ',
                });
            }
            sb.Append('\n');
        }
        return sb.ToString();
    }

    private static IEnumerable<string> LanAddresses()
        => NetworkInterface.GetAllNetworkInterfaces()
            .Where(n => n.OperationalStatus == OperationalStatus.Up && n.NetworkInterfaceType != NetworkInterfaceType.Loopback)
            .OrderByDescending(n => n.GetIPProperties().GatewayAddresses.Any(g => g.Address.AddressFamily == AddressFamily.InterNetwork))
            .SelectMany(n => n.GetIPProperties().UnicastAddresses)
            .Select(a => a.Address)
            .Where(a => a.AddressFamily == AddressFamily.InterNetwork && !IPAddress.IsLoopback(a) && !a.ToString().StartsWith("169.254."))
            .Select(a => a.ToString())
            .Distinct();

    // ── 小工具 ──────────────────────────────────────────────────────
    private static Task<EditBody?> ReadBody(HttpContext ctx) => ReadJson<EditBody>(ctx);

    private static async Task<T?> ReadJson<T>(HttpContext ctx) where T : class
    {
        try { return await JsonSerializer.DeserializeAsync<T>(ctx.Request.Body, Json, ctx.RequestAborted); }
        catch (JsonException) { return null; }
    }

    private static string? SafeTheme(string? t)
        => t is not null && System.Text.RegularExpressions.Regex.IsMatch(t, "^[a-z0-9][a-z0-9_-]{0,40}$") ? t : null;

    private static string ThemeFromPath(string templatePath)
    {
        var name = Path.GetFileName(templatePath).Replace(".template.html", "", StringComparison.OrdinalIgnoreCase);
        return name == "index" ? "modern" : name;
    }

    private static List<object> ListTemplates(string root)
    {
        var dir = Path.Combine(root, "Templates");
        if (!Directory.Exists(dir)) return new();
        return Directory.GetFiles(dir, "*.template.html")
            .Select(f => ThemeFromPath(f))
            .Where(n => n != "print")
            .OrderBy(n => n switch { "retro" => 0, "modern" => 1, _ => 2 }).ThenBy(n => n)
            .Select(n => (object)new { name = n, label = n switch { "retro" => "懷舊個人首頁", "modern" => "現代風（Tailwind）", _ => $"自訂：{n}" } })
            .ToList();
    }

    private static object PublishedFiles(string outputDir, ProfileStore store, AppSettings s) => new
    {
        index = File.Exists(Path.Combine(outputDir, "index.html")) ? "/files/index.html" : null,
        pdf = File.Exists(Path.Combine(outputDir, s.Pdf.PublicFileName)) ? "/files/" + s.Pdf.PublicFileName : null,
        apply = File.Exists(Path.Combine(store.DataDir, s.Pdf.ApplyFileName)) ? "/private/apply.pdf" : null,
        updatedAt = File.Exists(Path.Combine(outputDir, "index.html")) ? File.GetLastWriteTime(Path.Combine(outputDir, "index.html")).ToString("yyyy-MM-dd HH:mm") : null,
    };

    private static string? PhotoDataUri(string inputDir)
    {
        var p = PhotoHelper.Find(inputDir);
        return p is null ? null : $"data:{ContentType(p)};base64,{Convert.ToBase64String(File.ReadAllBytes(p))}";
    }

    private static void DeletePhotos(string dir)
    {
        foreach (var ext in new[] { "jpg", "jpeg", "png", "webp", "gif" })
        {
            var p = Path.Combine(dir, "photo." + ext);
            if (File.Exists(p)) File.Delete(p);
        }
    }

    private static string ContentType(string path)
        => new FileExtensionContentTypeProvider().TryGetContentType(path, out var t) ? t : "application/octet-stream";

    private static Task WriteHtml(HttpContext ctx, string title, string message)
    {
        ctx.Response.ContentType = "text/html; charset=utf-8";
        return ctx.Response.WriteAsync(Page(title, message));
    }

    private static string Page(string title, string message) =>
        $"<!doctype html><meta charset=utf-8><meta name=viewport content='width=device-width,initial-scale=1'><title>{WebUtility.HtmlEncode(title)}</title>" +
        $"<body style='font-family:system-ui,sans-serif;max-width:420px;margin:15vh auto;padding:0 20px;text-align:center;color:#334155'>" +
        $"<h2>{WebUtility.HtmlEncode(title)}</h2><p>{WebUtility.HtmlEncode(message)}</p></body>";

    private static void TryOpenBrowser(string url)
    {
        if (Environment.GetEnvironmentVariable("RSB_NO_BROWSER") is not null) return;
        try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException) { }
    }
}
