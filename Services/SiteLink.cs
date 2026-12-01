using System.Text.Json;
using System.Text.RegularExpressions;
using ResumeSiteBuilder.Models;

namespace ResumeSiteBuilder.Services;

/// <summary>
/// 自己的網站網址（GitHub Pages 或自訂網域）：
///   · 網頁版：移除「連到自己」的連結（在自己的網站上沒有意義）
///   · PDF：保留並統一標成「個人網站」；履歷沒寫的話自動補上，讓拿到 PDF 的人能點過去
/// 只在產出時處理，不會改到 data/profile.json。
/// </summary>
public static class SiteLink
{
    private static readonly Regex PagesRepo = new(@"^https://github\.com/(?<user>[^/]+)/(?<name>[^/]+?)(\.git)?/?$", RegexOptions.IgnoreCase);

    /// <summary>appsettings.json 的 Site.PublicUrl 優先；沒填就從發布腳本記住的 repo（data/pages-repo.txt）推算。</summary>
    public static string? Resolve(AppSettings settings, ProfileStore store)
    {
        var configured = settings.Site.PublicUrl?.Trim();
        if (!string.IsNullOrEmpty(configured))
            return Uri.TryCreate(configured, UriKind.Absolute, out var u) && u.Scheme is "https" or "http" ? configured : null;

        var cfg = Path.Combine(store.DataDir, "pages-repo.txt");
        if (!File.Exists(cfg)) return null;
        var m = PagesRepo.Match(File.ReadAllText(cfg).Trim());
        if (!m.Success) return null;
        var user = m.Groups["user"].Value.ToLowerInvariant();
        var name = m.Groups["name"].Value;
        return name.Equals($"{user}.github.io", StringComparison.OrdinalIgnoreCase)
            ? $"https://{user}.github.io/"
            : $"https://{user}.github.io/{name}/";
    }

    /// <summary>是否就是自己的網站（不分 http/https、www、結尾斜線、大小寫）</summary>
    public static bool IsSelf(string? url, string site)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var a) || !Uri.TryCreate(site, UriKind.Absolute, out var b)) return false;
        if (a.Scheme is not ("http" or "https")) return false;
        static string Host(Uri u) => u.Host.StartsWith("www.", StringComparison.OrdinalIgnoreCase) ? u.Host[4..] : u.Host;
        static string PathOf(Uri u) => u.AbsolutePath.TrimEnd('/').Replace("/index.html", "", StringComparison.OrdinalIgnoreCase);
        return Host(a).Equals(Host(b), StringComparison.OrdinalIgnoreCase)
               && PathOf(a).Equals(PathOf(b), StringComparison.OrdinalIgnoreCase);
    }

    public static ResumeProfile ForWeb(ResumeProfile profile, string? site)
    {
        if (site is null || !profile.Links.Any(l => IsSelf(l.Url, site))) return profile;
        var copy = Clone(profile);
        copy.Links.RemoveAll(l => IsSelf(l.Url, site));
        return copy;
    }

    public static ResumeProfile ForPdf(ResumeProfile profile, string? site, string label)
    {
        if (site is null) return profile;
        var copy = Clone(profile);
        var self = copy.Links.Where(l => IsSelf(l.Url, site)).ToList();
        if (self.Count == 0)
        {
            copy.Links.Insert(0, new ContactLink { Type = "website", Label = label, Url = site });
        }
        else
        {
            foreach (var extra in self.Skip(1)) copy.Links.Remove(extra);   // 重複的只留一個
            self[0].Type = "website";
            self[0].Label = label;
            self[0].Url = site;
        }
        return copy;
    }

    private static ResumeProfile Clone(ResumeProfile p)
        => JsonSerializer.Deserialize<ResumeProfile>(JsonSerializer.Serialize(p, ResumeJson.CompactOptions), ResumeJson.ReadOptions)!;
}
