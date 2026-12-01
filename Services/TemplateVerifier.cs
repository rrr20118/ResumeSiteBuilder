using System.Diagnostics;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using ResumeSiteBuilder.Models;

namespace ResumeSiteBuilder.Services;

public sealed record VerifyResult(bool Ran, List<string> Errors, string? Note = null);

/// <summary>
/// 用本機 Edge / Chrome 無頭模式實際渲染 AI 產出的版型：
///   - 注入錯誤探針，收集執行時 JavaScript 錯誤
///   - 移除 script / style 後檢查「畫面上」是否真的出現姓名、專案、經歷等關鍵內容
/// 找不到瀏覽器時自動略過（只做靜態檢查）。
/// </summary>
public sealed class TemplateVerifier(string? browserPath)
{
    public bool Available => browserPath is not null;
    public string? BrowserPath => browserPath;

    private const string ErrorProbe =
        "<script>(function(){function r(m){var a=document.documentElement;a.setAttribute('data-rsb-errors',(a.getAttribute('data-rsb-errors')||'')+m+'\\n');}" +
        "window.addEventListener('error',function(e){if(e.message&&e.message!=='Script error.')r(e.message+' (第 '+e.lineno+' 行)');});" +
        "window.addEventListener('unhandledrejection',function(e){r('未處理的 Promise 錯誤：'+((e.reason&&e.reason.message)||e.reason));});})();</script>";

    public async Task<VerifyResult> VerifyAsync(string template, ResumeProfile profile, CancellationToken ct)
    {
        if (browserPath is null) return new VerifyResult(false, new());
        var dir = Path.Combine(Path.GetTempPath(), "rsb-verify-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(dir);
        try
        {
            string html;
            try { html = new SiteGenerator().RenderText(template, profile, null); }
            catch (InvalidOperationException ex) { return new VerifyResult(true, [ex.Message]); }

            var file = Path.Combine(dir, "index.html");
            await File.WriteAllTextAsync(file, HtmlInject.AfterHead(html, ErrorProbe), new UTF8Encoding(false), ct);
            var dom = await HeadlessBrowser.RunAsync(browserPath!, ["--virtual-time-budget=8000", "--dump-dom", new Uri(file).AbsoluteUri], TimeSpan.FromSeconds(60), ct);
            if (string.IsNullOrWhiteSpace(dom))
                return new VerifyResult(false, new(), "瀏覽器驗證未完成（逾時或無法啟動），只做了靜態檢查。");

            var errors = new List<string>();
            var probe = Regex.Match(dom, @"data-rsb-errors=""([^""]*)""");
            if (probe.Success)
            {
                foreach (var line in WebUtility.HtmlDecode(probe.Groups[1].Value).Split('\n', StringSplitOptions.RemoveEmptyEntries).Distinct().Take(5))
                    errors.Add($"瀏覽器執行時發生 JavaScript 錯誤：{line}");
            }

            var visible = VisibleText(dom);
            void Expect(string? value, string what)
            {
                if (string.IsNullOrWhiteSpace(value)) return;
                if (!visible.Contains(Squash(value), StringComparison.Ordinal))
                    errors.Add($"瀏覽器實際渲染後，頁面中找不到{what}「{value}」—— 請確認有從 JSON 渲染這個欄位，而且 JS 沒有提早中斷。");
            }
            Expect(profile.Basics.Name, "姓名");
            Expect(profile.Basics.Title, "職稱");
            foreach (var p in profile.Projects.Take(6)) Expect(p.Name, "專案名稱");
            Expect(profile.Projects.FirstOrDefault()?.Achievements.FirstOrDefault(), "專案成果");
            foreach (var e in profile.Experience.Take(4)) Expect(e.Company, "公司名稱");
            Expect(profile.SkillCategories.FirstOrDefault()?.Skills.FirstOrDefault(), "技能");
            Expect(profile.Education.FirstOrDefault()?.School, "學校");
            return new VerifyResult(true, errors);
        }
        finally
        {
            try { Directory.Delete(dir, recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
    }

    /// <summary>DOM → 去掉 script/style/標籤後的純文字（移除所有空白，避免換行或排版造成誤判）。</summary>
    private static string VisibleText(string dom)
    {
        var t = Regex.Replace(dom, @"<(script|style|template|noscript)\b.*?</\1>", " ", RegexOptions.IgnoreCase | RegexOptions.Singleline);
        t = Regex.Replace(t, @"<[^>]+>", " ");
        return Squash(WebUtility.HtmlDecode(t));
    }

    private static string Squash(string s) => Regex.Replace(s, @"\s+", "");

}
