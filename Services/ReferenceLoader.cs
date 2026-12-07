using System.Text;
using System.Text.RegularExpressions;

namespace ResumeSiteBuilder.Services;

/// <summary>使用者提供的設計參考：HTML 原始碼（含樣式表、框架頁）與 / 或截圖。</summary>
public sealed class DesignReference
{
    public string SourceLabel { get; init; } = "";
    public string? Html { get; set; }
    public List<ImageAttachment> Images { get; } = new();
    public List<string> Notes { get; } = new();
}

/// <summary>
/// 載入設計參考，支援：
///  - 網址（http/https）：下載 HTML，並一併抓取樣式表與 frame / iframe 子頁（老式 frameset 網站也能參考）
///  - .html / .htm 檔：同上，相對路徑的 CSS / 框架頁從本機讀取
///  - 截圖：.png / .jpg / .jpeg / .webp / .gif
///  - 資料夾：裡面的 HTML 與截圖全部一起當參考
/// 內容會先瘦身（移除 script 內容、SVG 路徑、base64、註解），避免浪費 token。
/// </summary>
public static class ReferenceLoader
{
    private const int MaxHtmlChars = 60_000;
    private const int MaxCssChars = 30_000;
    private const int MaxSubResources = 5;
    private const int MaxImages = 4;
    private const long MaxImageBytes = 5L * 1024 * 1024;
    private const RegexOptions I = RegexOptions.IgnoreCase;
    private const RegexOptions IS = RegexOptions.IgnoreCase | RegexOptions.Singleline;
    private static readonly string[] ImageExtensions = [".png", ".jpg", ".jpeg", ".webp", ".gif"];
    private static readonly string[] HtmlExtensions = [".html", ".htm"];

    public static async Task<DesignReference> LoadAsync(string source, string root, CancellationToken ct)
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance); // Shift_JIS、Big5 等老網站編碼

        if (Uri.TryCreate(source, UriKind.Absolute, out var uri) && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps))
            return await FromUrlAsync(uri, ct);

        var path = AppPaths.Resolve(root, source);
        if (Directory.Exists(path)) return await FromFolderAsync(path, ct);
        if (File.Exists(path))
        {
            var ext = Path.GetExtension(path).ToLowerInvariant();
            if (ImageExtensions.Contains(ext))
            {
                var r = new DesignReference { SourceLabel = Path.GetFileName(path) };
                AddImage(r, path);
                return r;
            }
            if (HtmlExtensions.Contains(ext)) return await FromHtmlFileAsync(path, ct);
            throw new IOException($"不支援的範本格式：{ext}（支援網址、.html、.png / .jpg / .webp / .gif 或資料夾）");
        }
        throw new FileNotFoundException($"找不到參考範本：{source}（支援網址、.html 檔、截圖或資料夾）");
    }

    /// <summary>後台上傳的 HTML：只看檔案本身，不讀取它引用的本機檔案或網址。</summary>
    public static DesignReference FromUpload(string? html, IEnumerable<ImageAttachment> images)
    {
        var r = new DesignReference { SourceLabel = "後台上傳" };
        if (!string.IsNullOrWhiteSpace(html)) r.Html = Shrink(html, r.Notes);
        r.Images.AddRange(images.Take(MaxImages));
        return r;
    }

    // ── 網址 ─────────────────────────────────────────────────────────
    private static async Task<DesignReference> FromUrlAsync(Uri uri, CancellationToken ct)
    {
        using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(20) };
        http.DefaultRequestHeaders.UserAgent.ParseAdd("Mozilla/5.0 (compatible; ResumeSiteBuilder/1.0)");

        async Task<string?> Get(Uri u)
        {
            try
            {
                using var resp = await http.GetAsync(u, ct);
                if (!resp.IsSuccessStatusCode) return null;
                var bytes = await resp.Content.ReadAsByteArrayAsync(ct);
                if (bytes.Length > 3_000_000) bytes = bytes[..3_000_000];
                return Decode(bytes, resp.Content.Headers.ContentType?.CharSet);
            }
            catch (Exception ex) when (ex is HttpRequestException || (ex is TaskCanceledException && !ct.IsCancellationRequested))
            {
                return null;
            }
        }

        var main = await Get(uri) ?? throw new IOException($"無法下載參考網址：{uri}（請確認網址可公開瀏覽，或改用「另存網頁」的 .html / 截圖）");
        var reference = new DesignReference { SourceLabel = uri.ToString() };
        var html = await ExpandAsync(main, rel =>
            Uri.TryCreate(uri, rel, out var abs) && (abs.Scheme == Uri.UriSchemeHttp || abs.Scheme == Uri.UriSchemeHttps)
                ? Get(abs) : Task.FromResult<string?>(null), reference.Notes, loadFrames: true);
        reference.Html = Shrink(html, reference.Notes);
        return reference;
    }

    // ── 本機 HTML ────────────────────────────────────────────────────
    private static async Task<DesignReference> FromHtmlFileAsync(string file, CancellationToken ct)
    {
        var dir = Path.GetDirectoryName(file)!;
        async Task<string?> Load(string rel)
        {
            if (Uri.TryCreate(rel, UriKind.Absolute, out var abs) && abs.Scheme != Uri.UriSchemeFile) return null; // 不從本機檔案觸發網路請求
            var clean = rel.Split('?', '#')[0];
            var p = Path.GetFullPath(Path.Combine(dir, Uri.UnescapeDataString(clean)));
            return File.Exists(p) ? Decode(await File.ReadAllBytesAsync(p, ct), null) : null;
        }

        var reference = new DesignReference { SourceLabel = Path.GetFileName(file) };
        var html = await ExpandAsync(Decode(await File.ReadAllBytesAsync(file, ct), null), Load, reference.Notes, loadFrames: true);
        reference.Html = Shrink(html, reference.Notes);
        return reference;
    }

    // ── 資料夾 ───────────────────────────────────────────────────────
    private static async Task<DesignReference> FromFolderAsync(string folder, CancellationToken ct)
    {
        var files = Directory.GetFiles(folder);
        var htmlFile = files.FirstOrDefault(f => Path.GetFileName(f).Equals("index.html", StringComparison.OrdinalIgnoreCase))
                       ?? files.FirstOrDefault(f => HtmlExtensions.Contains(Path.GetExtension(f).ToLowerInvariant()));
        var images = files.Where(f => ImageExtensions.Contains(Path.GetExtension(f).ToLowerInvariant()))
                          .OrderBy(f => f, StringComparer.OrdinalIgnoreCase).ToList();
        if (htmlFile is null && images.Count == 0)
            throw new IOException($"資料夾 {folder} 內沒有 .html 或截圖可當參考。");

        DesignReference reference;
        if (htmlFile is not null)
        {
            var fromHtml = await FromHtmlFileAsync(htmlFile, ct);
            reference = new DesignReference { SourceLabel = Path.GetFileName(folder) + "/", Html = fromHtml.Html };
            reference.Notes.AddRange(fromHtml.Notes);
        }
        else reference = new DesignReference { SourceLabel = Path.GetFileName(folder) + "/" };

        foreach (var img in images.Take(MaxImages)) AddImage(reference, img);
        if (images.Count > MaxImages) reference.Notes.Add($"截圖超過 {MaxImages} 張，只使用前 {MaxImages} 張。");
        return reference;
    }

    private static void AddImage(DesignReference r, string path)
    {
        var info = new FileInfo(path);
        if (info.Length > MaxImageBytes)
            throw new IOException($"截圖 {info.Name} 太大（{info.Length / 1024 / 1024.0:0.0} MB），請壓縮到 5 MB 以下（例如另存為 JPEG）。");
        var mediaType = Path.GetExtension(path).ToLowerInvariant() switch
        {
            ".png" => "image/png",
            ".webp" => "image/webp",
            ".gif" => "image/gif",
            _ => "image/jpeg",
        };
        r.Images.Add(new ImageAttachment(mediaType, File.ReadAllBytes(path), info.Name));
    }

    // ── 子資源展開：frame / iframe 子頁 + 外部樣式表 ─────────────────
    private static async Task<string> ExpandAsync(string html, Func<string, Task<string?>> load, List<string> notes, bool loadFrames)
    {
        var sb = new StringBuilder(html);

        if (loadFrames)
        {
            var frames = Regex.Matches(html, @"<i?frame\b[^>]*?\bsrc\s*=\s*[""']?([^""'\s>]+)", I)
                .Select(m => m.Groups[1].Value).Distinct().Take(MaxSubResources);
            foreach (var src in frames)
            {
                var content = await load(src);
                if (content is null) { notes.Add($"框架頁 {src} 無法載入，已略過"); continue; }
                sb.Append($"\n<!-- ===== 框架頁 frame src=\"{src}\" 的內容 ===== -->\n");
                sb.Append(await ExpandAsync(content, load, notes, loadFrames: false));
                notes.Add($"已載入框架頁 {src}");
            }
        }

        var cssLinks = Regex.Matches(html, @"<link\b[^>]*>", I)
            .Select(m => m.Value)
            .Where(tag => Regex.IsMatch(tag, @"\brel\s*=\s*[""']?stylesheet", I))
            .Select(tag => Regex.Match(tag, @"\bhref\s*=\s*[""']?([^""'\s>]+)", I).Groups[1].Value)
            .Where(href => href.Length > 0 && !href.Contains("fonts.googleapis", StringComparison.OrdinalIgnoreCase))
            .Distinct().Take(MaxSubResources);
        foreach (var href in cssLinks)
        {
            var css = await load(href);
            if (css is null) continue;
            sb.Append($"\n<style data-from=\"{href}\">\n{Truncate(css, MaxCssChars)}\n</style>");
            notes.Add($"已載入樣式表 {href}");
        }
        return sb.ToString();
    }

    /// <summary>移除對「看設計」沒幫助的內容，降低 token 用量。</summary>
    private static string Shrink(string html, List<string> notes)
    {
        html = Regex.Replace(html, @"<!--(?!\s*=====).*?-->", "", RegexOptions.Singleline);
        html = Regex.Replace(html, @"(<script\b[^>]*>).*?(</script>)", "$1/* 已省略 */$2", IS);
        html = Regex.Replace(html, @"<svg\b.*?</svg>", "<svg><!-- 圖示 --></svg>", IS);
        html = Regex.Replace(html, @"data:[a-z]+/[a-z0-9.+-]+;base64,[A-Za-z0-9+/=]+", "data:(省略)", I);
        html = Regex.Replace(html, @"[ \t]{2,}", " ");
        html = Regex.Replace(html, @"\n\s*\n+", "\n");
        if (html.Length > MaxHtmlChars)
        {
            notes.Add($"參考 HTML 過長（{html.Length:N0} 字元），只使用前 {MaxHtmlChars:N0} 字元。");
            html = html[..MaxHtmlChars] + "\n<!-- （以下省略） -->";
        }
        return html;
    }

    private static string Truncate(string s, int max) => s.Length <= max ? s : s[..max] + "\n/* （以下省略） */";

    private static string Decode(byte[] bytes, string? charset)
    {
        if (bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF)
            return Encoding.UTF8.GetString(bytes, 3, bytes.Length - 3);
        charset ??= SniffCharset(bytes);
        if (!string.IsNullOrWhiteSpace(charset))
        {
            try { return Encoding.GetEncoding(charset.Trim('"', '\'', ' ')).GetString(bytes); }
            catch (ArgumentException) { /* 未知編碼 → UTF-8 */ }
        }
        return Encoding.UTF8.GetString(bytes);
    }

    private static string? SniffCharset(byte[] bytes)
    {
        var head = Encoding.ASCII.GetString(bytes, 0, Math.Min(bytes.Length, 4096));
        var m = Regex.Match(head, @"charset\s*=\s*[""']?([A-Za-z0-9_\-]+)", I);
        return m.Success ? m.Groups[1].Value : null;
    }
}
