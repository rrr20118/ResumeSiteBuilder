using System.Text;
using UglyToad.PdfPig;
using UglyToad.PdfPig.DocumentLayoutAnalysis.TextExtractor;

namespace ResumeSiteBuilder.Services;

/// <summary>
/// 讀取履歷：支援 .md / .txt / .pdf。
/// PDF 在本機轉成文字後才送給 AI —— 這樣個資遮罩才能在送出前生效，且 Claude / Ollama 都能用。
/// </summary>
public static class ResumeReader
{
    private static readonly string[] TextExtensions = [".md", ".markdown", ".txt"];

    /// <summary>
    /// 傳入檔案就直接用；傳入資料夾則自動挑選：
    /// 有 PDF 優先用 PDF（範例 resume.md 不會蓋過你的 PDF），否則用 resume.md / 其他 .md / .txt。
    /// </summary>
    public static string Resolve(string path)
    {
        if (File.Exists(path)) return path;
        if (!Directory.Exists(path))
        {
            // 舊設定指向 input/resume.md 但檔案不在 → 改掃描其所在資料夾
            var dir = Path.GetDirectoryName(path);
            if (dir is null || !Directory.Exists(dir)) throw new FileNotFoundException($"找不到履歷檔案或資料夾：{path}");
            path = dir;
        }

        var files = Directory.GetFiles(path);
        var pdfs = files.Where(f => f.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase)).ToArray();
        if (pdfs.Length == 1) return pdfs[0];
        if (pdfs.Length > 1)
            throw new IOException(
                $"資料夾 {path} 內有 {pdfs.Length} 個 PDF，無法判斷要用哪一個：\n" +
                string.Join("\n", pdfs.Select(p => "      - " + Path.GetFileName(p))) +
                "\n    請只留一個，或用 --input <檔案路徑> 指定。");

        var text = files.Where(f => TextExtensions.Contains(Path.GetExtension(f).ToLowerInvariant()))
            .OrderByDescending(f => Path.GetFileNameWithoutExtension(f).Equals("resume", StringComparison.OrdinalIgnoreCase))
            .ThenBy(f => f, StringComparer.OrdinalIgnoreCase)
            .FirstOrDefault();
        return text ?? throw new FileNotFoundException($"資料夾 {path} 內找不到履歷（支援 .pdf / .md / .txt）。");
    }

    public static async Task<string> ReadAsync(string file, CancellationToken ct)
    {
        if (!file.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase))
            return await File.ReadAllTextAsync(file, ct);

        var text = await Task.Run(() => ExtractPdfText(file), ct);
        // 掃描檔（整頁都是圖片）抽不出文字
        if (text.Count(c => !char.IsWhiteSpace(c)) < 80)
            throw new InvalidOperationException(
                "PDF 幾乎抽不出文字，可能是掃描檔或圖片轉成的 PDF。\n" +
                "    請改用 Word / Google Docs 匯出的 PDF，或先用 OCR 轉成文字後存成 input/resume.md。");
        return text;
    }

    /// <summary>
    /// PDF 字型常把「小、工、用」等字對應成康熙部首 / 部首補充區的相似字（⼩ ⼯ ⽤，U+2E80–U+2FDF），
    /// 看起來一樣但無法被搜尋。只針對這兩個區段做 NFKC 轉回一般漢字，不動全形標點。
    /// </summary>
    private static string NormalizeCjkRadicals(string text)
    {
        var sb = new StringBuilder(text.Length);
        foreach (var ch in text)
        {
            if (ch is < '⺀' or > '⿟') { sb.Append(ch); continue; }
            sb.Append(RadicalFallback.TryGetValue(ch, out var mapped) ? mapped : ch.ToString().Normalize(NormalizationForm.FormKC));
        }
        return sb.ToString();
    }

    // 部首補充區中沒有 Unicode 相容分解、但常出現在 PDF 的字
    private static readonly Dictionary<char, string> RadicalFallback = new()
    {
        ['⻑'] = "長", ['⻘'] = "青", ['⻝'] = "食", ['⻄'] = "西",
        ['⻆'] = "角", ['⻤'] = "鬼", ['⺠'] = "民", ['⺼'] = "肉",
    };

    private static string ExtractPdfText(string file)
    {
        try
        {
            using var doc = PdfDocument.Open(file);
            var sb = new StringBuilder();
            foreach (var page in doc.GetPages())
            {
                sb.AppendLine($"<!-- 第 {page.Number} 頁 -->");
                sb.AppendLine(ContentOrderTextExtractor.GetText(page));
                sb.AppendLine();
            }
            return NormalizeCjkRadicals(sb.ToString());
        }
        catch (Exception ex) when (ex is not InvalidOperationException)
        {
            throw new InvalidOperationException($"無法讀取 PDF（{Path.GetFileName(file)}）：{ex.Message}。若 PDF 有設定密碼，請先移除密碼。", ex);
        }
    }
}
