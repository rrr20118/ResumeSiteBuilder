using System.Text;
using System.Text.Json;
using ResumeSiteBuilder.Models;

namespace ResumeSiteBuilder.Services;

public sealed class PrivacyBlockedException(string message) : Exception(message);

public sealed class PublishResult
{
    public string IndexPath { get; set; } = "";
    public string? PublicPdfPath { get; set; }
    public string? ApplyPdfPath { get; set; }
    public string? PhotoSource { get; set; }
    public bool PhotoMetadataStripped { get; set; }
    public List<PiiFinding> Findings { get; } = new();
    public List<string> Warnings { get; } = new();
}

/// <summary>
/// 產出所有成品（CLI 與後台共用）：
///   output/index.html   網頁（公開）
///   output/resume.pdf   公開版 PDF（不含手機）
///   data/resume-apply.pdf 投遞版 PDF（含 data/private.json 的手機 / Email，不會被部署）
/// 每個成品輸出前都會再跑一次個資掃描；投遞版只放行你自己填的那支手機號碼。
/// </summary>
public sealed class Publisher(AppSettings settings, string root)
{
    private readonly PiiGuard _guard = new();
    private readonly SiteGenerator _generator = new();

    public async Task<PublishResult> PublishAsync(ResumeProfile profile, PrivateContact contact, string templatePath,
        string inputDir, string outputDir, ProfileStore store, PrivacyMode mode, CancellationToken ct, bool makePdf = true)
    {
        var result = new PublishResult();
        var site = SiteLink.Resolve(settings, store);
        var pdfProfile = SiteLink.ForPdf(profile, site, settings.Site.SelfLinkLabel);
        var webProfile = SiteLink.ForWeb(profile, site);
        Directory.CreateDirectory(outputDir);

        // 大頭照
        string? photoName = null;
        var photo = PhotoHelper.Find(inputDir);
        if (photo is not null)
        {
            var (name, stripped) = PhotoHelper.CopyToOutput(photo, outputDir);
            photoName = name;
            result.PhotoSource = photo;
            result.PhotoMetadataStripped = stripped;
        }

        // PDF（先做，網頁才知道要不要顯示「下載 PDF」）
        var pdfUrl = "";
        if (makePdf && settings.Pdf.Enabled)
        {
            var browser = HeadlessBrowser.Find(settings.Design.BrowserPath);
            if (browser is null)
            {
                result.Warnings.Add("找不到 Edge / Chrome，略過 PDF 產出。");
            }
            else
            {
                var printTemplate = PdfTemplates.Resolve(settings, root, store.LoadPdfTemplateName());
                var exporter = new PdfExporter(browser);

                var publicHtml = _generator.Render(pdfProfile, printTemplate, photoName);
                publicHtml = Guard(publicHtml, "公開版 PDF", mode, allowedPhone: null, result);
                var publicPath = Path.Combine(outputDir, settings.Pdf.PublicFileName);
                await exporter.ExportAsync(publicHtml, publicPath, outputDir, ct);
                result.PublicPdfPath = publicPath;
                pdfUrl = settings.Pdf.PublicFileName;

                if (contact.HasAny)
                {
                    var privateJson = JsonSerializer.Serialize(contact, ResumeJson.CompactOptions).Replace("<", "\\u003c");
                    var applyHtml = _generator.Render(pdfProfile, printTemplate, photoName, new() { ["PRIVATE_JSON"] = privateJson });
                    applyHtml = Guard(applyHtml, "投遞版 PDF", mode, contact.Phone, result);
                    var applyPath = Path.Combine(store.DataDir, settings.Pdf.ApplyFileName);
                    await exporter.ExportAsync(applyHtml, applyPath, outputDir, ct);
                    result.ApplyPdfPath = applyPath;
                }
                else result.Warnings.Add("沒有填投遞用手機 / Email，略過投遞版 PDF（可在後台「投遞用聯絡」填寫）。");
            }
        }

        // 網頁
        var html = _generator.Render(webProfile, templatePath, photoName, new() { ["PDF_URL"] = pdfUrl });
        html = Guard(html, "index.html", mode, allowedPhone: null, result);
        result.IndexPath = Path.Combine(outputDir, "index.html");
        await File.WriteAllTextAsync(result.IndexPath, html, new UTF8Encoding(false), ct);

        // 舊版會把 profile.json 放在 output/（會被部署），改存到 data/
        var legacy = Path.Combine(outputDir, "profile.json");
        if (File.Exists(legacy)) File.Delete(legacy);
        store.SaveProfile(profile);
        return result;
    }

    /// <summary>
    /// 投遞專用 PDF（針對某個職缺調整過的履歷）：用投遞版版型，含 private.json 的手機 / Email。
    /// 存在 data/tailored/，不會被部署；一樣經過個資檢查，只放行你自己填的手機。
    /// </summary>
    public async Task<PublishResult> ExportTailoredPdfAsync(ResumeProfile profile, PrivateContact contact, string inputDir,
        string outputDir, ProfileStore store, PrivacyMode mode, string pdfPath, CancellationToken ct, string? pdfTemplate = null)
    {
        var result = new PublishResult();
        var browser = HeadlessBrowser.Find(settings.Design.BrowserPath)
            ?? throw new InvalidOperationException("找不到 Edge / Chrome，無法產生 PDF。");
        Directory.CreateDirectory(outputDir);
        Directory.CreateDirectory(Path.GetDirectoryName(pdfPath)!);

        string? photoName = null;
        if (PhotoHelper.Find(inputDir) is { } photo) photoName = PhotoHelper.CopyToOutput(photo, outputDir).FileName;

        var site = SiteLink.Resolve(settings, store);
        var pdfProfile = SiteLink.ForPdf(profile, site, settings.Site.SelfLinkLabel);
        var extra = new Dictionary<string, string>();
        if (contact.HasAny) extra["PRIVATE_JSON"] = JsonSerializer.Serialize(contact, ResumeJson.CompactOptions).Replace("<", "\\u003c");
        else result.Warnings.Add("沒有填投遞用手機 / Email，PDF 上只會有公開 Email（可在後台「投遞用聯絡」填寫）。");

        var html = _generator.Render(pdfProfile, PdfTemplates.Resolve(settings, root, pdfTemplate ?? store.LoadPdfTemplateName()), photoName, extra);
        html = Guard(html, "投遞專用 PDF", mode, contact.Phone, result);
        await new PdfExporter(browser).ExportAsync(html, pdfPath, outputDir, ct);
        result.ApplyPdfPath = pdfPath;
        return result;
    }

    private string Guard(string html, string stage, PrivacyMode mode, string? allowedPhone, PublishResult result)
    {
        var allowedDigits = Digits(allowedPhone);
        bool Allowed(string v) => allowedDigits.Length >= 8 && Digits(v).EndsWith(allowedDigits[^8..], StringComparison.Ordinal);

        if (mode == PrivacyMode.Mask)
            return _guard.MaskText(html, stage, result.Findings, allow: Allowed);

        var found = _guard.Scan(html, stage, mode == PrivacyMode.Strict ? "已阻擋" : "僅警告").ToList();
        result.Findings.AddRange(found);
        if (mode == PrivacyMode.Strict && found.Count > 0)
            throw new PrivacyBlockedException($"strict 模式：{stage} 含 {found.Count} 筆疑似個資，已中止輸出。");
        return html;
    }

    private static string Digits(string? s) => new((s ?? "").Where(char.IsDigit).ToArray());
}
