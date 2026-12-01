using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;
using ResumeSiteBuilder.Models;

namespace ResumeSiteBuilder.Services;

/// <summary>
/// 把 ResumeProfile 套進 HTML 版型。資料以 JSON 嵌入 &lt;script type="application/json"&gt;，
/// 由版型內的原生 JS 以 textContent 渲染（不使用 innerHTML 插入資料），避免 LLM 產出的內容造成 XSS。
/// 佔位符：PAGE_TITLE、META_DESCRIPTION、GENERATED_AT、PHOTO_URL、PDF_URL、PROFILE_JSON、PRIVATE_JSON（僅列印版型）
/// </summary>
public sealed class SiteGenerator
{
    private static readonly Regex Placeholder = new(@"\{\{([A-Z_]+)\}\}", RegexOptions.Compiled);

    public string Render(ResumeProfile profile, string templatePath, string? photoUrl = null, Dictionary<string, string>? extra = null)
    {
        if (!File.Exists(templatePath))
            throw new FileNotFoundException($"找不到版型：{templatePath}", templatePath);
        return RenderText(File.ReadAllText(templatePath), profile, photoUrl, extra);
    }

    /// <param name="extra">PDF_URL（純文字，會 HTML 編碼）、PRIVATE_JSON（已序列化的 JSON，原樣放入）</param>
    public string RenderText(string template, ResumeProfile profile, string? photoUrl = null, Dictionary<string, string>? extra = null)
    {
        if (!template.Contains("{{PROFILE_JSON}}", StringComparison.Ordinal))
            throw new InvalidOperationException("版型缺少 {{PROFILE_JSON}} 佔位符。");

        // "<" 轉成 <：JSON 仍然合法，但不可能出現 </script> 或 <!-- 提早結束 script 區塊
        var json = JsonSerializer.Serialize(profile, ResumeJson.CompactOptions).Replace("<", "\u003c");

        var b = profile.Basics;
        var values = new Dictionary<string, string>
        {
            ["PAGE_TITLE"] = WebUtility.HtmlEncode(string.IsNullOrEmpty(b.Title) ? b.Name : $"{b.Name}｜{b.Title}"),
            ["META_DESCRIPTION"] = WebUtility.HtmlEncode(Truncate(string.IsNullOrEmpty(b.Tagline) ? b.Summary : b.Tagline, 160)),
            ["GENERATED_AT"] = DateTime.Now.ToString("yyyy-MM-dd"),
            ["PHOTO_URL"] = WebUtility.HtmlEncode(photoUrl ?? ""),
            ["PDF_URL"] = WebUtility.HtmlEncode(extra?.GetValueOrDefault("PDF_URL") ?? ""),
            ["PRIVATE_JSON"] = extra?.GetValueOrDefault("PRIVATE_JSON") ?? "{}",
            ["PROFILE_JSON"] = json,
        };

        // 單次替換，避免資料內容中剛好含有 {{...}} 被二次替換
        return Placeholder.Replace(template, m => values.TryGetValue(m.Groups[1].Value, out var v) ? v : m.Value);
    }

    private static string Truncate(string s, int max) => s.Length <= max ? s : s[..(max - 1)] + "…";
}
