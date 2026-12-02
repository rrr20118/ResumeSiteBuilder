using System.Diagnostics;
using System.Text;
using System.Text.RegularExpressions;

namespace ResumeSiteBuilder.Services;

/// <summary>本機 Edge / Chrome 無頭模式：版型渲染驗證（--dump-dom）與轉 PDF（--print-to-pdf）共用。</summary>
public static class HeadlessBrowser
{
    public static string? Find(string? configured)
    {
        if (!string.IsNullOrWhiteSpace(configured)) return File.Exists(configured) ? configured : null;
        string Env(string n) => Environment.GetEnvironmentVariable(n) ?? "";
        var candidates = new[]
        {
            Path.Combine(Env("ProgramFiles(x86)"), @"Microsoft\Edge\Application\msedge.exe"),
            Path.Combine(Env("ProgramFiles"), @"Microsoft\Edge\Application\msedge.exe"),
            Path.Combine(Env("ProgramFiles"), @"Google\Chrome\Application\chrome.exe"),
            Path.Combine(Env("ProgramFiles(x86)"), @"Google\Chrome\Application\chrome.exe"),
            Path.Combine(Env("LOCALAPPDATA"), @"Google\Chrome\Application\chrome.exe"),
            "/Applications/Google Chrome.app/Contents/MacOS/Google Chrome",
            "/Applications/Microsoft Edge.app/Contents/MacOS/Microsoft Edge",
            "/usr/bin/google-chrome", "/usr/bin/chromium", "/usr/bin/chromium-browser", "/usr/bin/microsoft-edge",
        };
        return candidates.FirstOrDefault(p => p.Length > 0 && File.Exists(p));
    }

    /// <summary>執行瀏覽器並回傳 stdout；逾時回傳 null。每次使用獨立的暫存設定檔，不影響你平常開著的瀏覽器。</summary>
    public static async Task<string?> RunAsync(string browser, IEnumerable<string> args, TimeSpan timeout, CancellationToken ct)
    {
        var profileDir = Path.Combine(Path.GetTempPath(), "rsb-browser-" + Guid.NewGuid().ToString("N")[..8]);
        var psi = new ProcessStartInfo(browser)
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
            StandardOutputEncoding = Encoding.UTF8,
        };
        // 容器裡：Chromium 的沙箱需要容器沒有的系統權限；/dev/shm 預設只有 64 MB，大頁面會當掉
        var containerArgs = AppPaths.InContainer ? new[] { "--no-sandbox", "--disable-dev-shm-usage" } : [];
        foreach (var a in new[] { "--headless=new", "--disable-gpu", "--no-first-run", "--no-default-browser-check", "--disable-extensions", $"--user-data-dir={profileDir}" }.Concat(containerArgs).Concat(args))
            psi.ArgumentList.Add(a);

        try
        {
            using var process = Process.Start(psi);
            if (process is null) return null;
            var stdout = process.StandardOutput.ReadToEndAsync(ct);
            _ = process.StandardError.ReadToEndAsync(ct); // 讀掉 stderr，避免緩衝區塞滿卡住
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(timeout);
            try
            {
                await process.WaitForExitAsync(cts.Token);
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested)
            {
                try { process.Kill(entireProcessTree: true); } catch (InvalidOperationException) { }
                return null;
            }
            return await stdout;
        }
        finally
        {
            try { Directory.Delete(profileDir, recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
    }
}

public static class HtmlInject
{
    /// <summary>插在 &lt;head&gt; 之後（沒有 head 就插在 &lt;html&gt; 之後或最前面），單行插入不影響原本的行號。</summary>
    public static string AfterHead(string html, string snippet)
    {
        var head = Regex.Match(html, @"<head\b[^>]*>", RegexOptions.IgnoreCase);
        if (head.Success) return html.Insert(head.Index + head.Length, snippet);
        var tag = Regex.Match(html, @"<html\b[^>]*>", RegexOptions.IgnoreCase);
        return tag.Success ? html.Insert(tag.Index + tag.Length, snippet) : snippet + html;
    }
}
