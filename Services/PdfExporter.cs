using System.Text;

namespace ResumeSiteBuilder.Services;

/// <summary>用 Edge / Chrome 的「列印成 PDF」把列印版型轉成 PDF（A4 尺寸由版型的 @page 決定）。</summary>
public sealed class PdfExporter(string browser)
{
    /// <param name="assetDir">照片等相對路徑資源所在的資料夾</param>
    public async Task ExportAsync(string html, string pdfPath, string assetDir, CancellationToken ct)
    {
        var tempDir = Path.Combine(Path.GetTempPath(), "rsb-pdf-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(tempDir);
        try
        {
            var baseHref = new Uri(Path.GetFullPath(assetDir).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar).AbsoluteUri;
            var htmlPath = Path.Combine(tempDir, "print.html");
            await File.WriteAllTextAsync(htmlPath, HtmlInject.AfterHead(html, $"<base href=\"{baseHref}\">"), new UTF8Encoding(false), ct);

            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(pdfPath))!);
            var tempPdf = Path.Combine(tempDir, "out.pdf");
            await HeadlessBrowser.RunAsync(browser,
                ["--no-pdf-header-footer", "--virtual-time-budget=6000", $"--print-to-pdf={tempPdf}", new Uri(htmlPath).AbsoluteUri],
                TimeSpan.FromSeconds(90), ct);

            if (!File.Exists(tempPdf) || new FileInfo(tempPdf).Length < 1000)
                throw new IOException($"PDF 產生失敗（{Path.GetFileName(pdfPath)}）：瀏覽器沒有輸出檔案。");
            File.Copy(tempPdf, pdfPath, overwrite: true);
        }
        finally
        {
            try { Directory.Delete(tempDir, recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
    }
}
