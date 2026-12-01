using ResumeSiteBuilder.Models;

namespace ResumeSiteBuilder.Services;

/// <summary>
/// 結構驗證。Errors 會回饋給模型重試；Warnings 只提示（並自動清理不合法的連結），不消耗重試次數。
/// 錯誤訊息刻意寫成「欄位路徑 + 具體問題」，讓模型能精準修正。
/// </summary>
public static class ProfileValidator
{
    private static readonly HashSet<string> LinkTypes = ["github", "linkedin", "email", "website", "blog", "other"];

    public static (List<string> Errors, List<string> Warnings) Check(ResumeProfile p)
    {
        var errors = new List<string>();
        var warnings = new List<string>();

        void Required(string value, string path)
        {
            if (string.IsNullOrWhiteSpace(value)) errors.Add($"{path} 為必填欄位，不可為空字串。");
        }

        // 小模型偶爾把 basics.email 寫成 "mailto:xxx@..."，先去掉前綴，避免後面自動補連結時變成 mailto:mailto:
        p.Basics.Email = System.Text.RegularExpressions.Regex.Replace(p.Basics.Email ?? "", "^(mailto:)+", "", System.Text.RegularExpressions.RegexOptions.IgnoreCase).Trim();

        Required(p.Basics.Name, "basics.name");
        Required(p.Basics.Title, "basics.title");
        Required(p.Basics.Summary, "basics.summary");
        if (p.Basics.YearsOfExperience is < 0 or > 60)
            errors.Add($"basics.yearsOfExperience = {p.Basics.YearsOfExperience} 不合理，請填 0–60 的整數或 null。");

        if (p.SkillCategories.Count == 0)
            errors.Add("skillCategories 至少需要 1 組技能分類。");
        for (var i = 0; i < p.SkillCategories.Count; i++)
        {
            Required(p.SkillCategories[i].Category, $"skillCategories[{i}].category");
            if (p.SkillCategories[i].Skills.Count == 0) errors.Add($"skillCategories[{i}].skills 至少需要 1 項技能。");
        }

        if (p.Projects.Count == 0)
            errors.Add("projects 至少需要 1 個精選專案。");
        for (var i = 0; i < p.Projects.Count; i++)
        {
            var pr = p.Projects[i];
            Required(pr.Name, $"projects[{i}].name");
            Required(pr.Background, $"projects[{i}].background");
            if (pr.TechStack.Count == 0) errors.Add($"projects[{i}].techStack 至少需要 1 項技術（用於網站標籤篩選）。");
            if (pr.Achievements.Count == 0) warnings.Add($"專案「{pr.Name}」沒有量化成果，建議在履歷中補充具體數字。");
            if (!string.IsNullOrEmpty(pr.Link) && !IsSafeUrl(pr.Link))
            {
                warnings.Add($"專案「{pr.Name}」的連結不是合法的 http(s) 網址，已略過：{pr.Link}");
                pr.Link = "";
            }
        }

        for (var i = 0; i < p.Experience.Count; i++)
        {
            Required(p.Experience[i].Company, $"experience[{i}].company");
            Required(p.Experience[i].Title, $"experience[{i}].title");
        }
        if (p.Experience.Count == 0) warnings.Add("沒有工作經歷資料。");

        for (var i = 0; i < p.Education.Count; i++)
            Required(p.Education[i].School, $"education[{i}].school");

        // 連結：不合法的直接移除並警告（不值得浪費一次重試）
        for (var i = p.Links.Count - 1; i >= 0; i--)
        {
            var link = p.Links[i];
            if (!LinkTypes.Contains(link.Type)) link.Type = "other";
            link.Url = System.Text.RegularExpressions.Regex.Replace(link.Url, "^(mailto:)+", "mailto:", System.Text.RegularExpressions.RegexOptions.IgnoreCase); // 小模型偶爾會寫成 mailto:mailto:
            if (link.Type == "email" && !link.Url.Contains(':') && link.Url.Contains('@')) link.Url = "mailto:" + link.Url;
            if (!IsSafeUrl(link.Url))
            {
                warnings.Add($"連結「{link.Label}」不是 https / mailto 網址，已移除：{link.Url}");
                p.Links.RemoveAt(i);
            }
        }

        if (!string.IsNullOrEmpty(p.Basics.Email) && !p.Links.Any(l => l.Url.StartsWith("mailto:", StringComparison.OrdinalIgnoreCase)))
            p.Links.Add(new ContactLink { Type = "email", Label = "Email", Url = "mailto:" + p.Basics.Email });

        return (errors, warnings);
    }

    public static bool IsSafeUrl(string url)
        => Uri.TryCreate(url, UriKind.Absolute, out var u) &&
           (u.Scheme == Uri.UriSchemeHttps || u.Scheme == Uri.UriSchemeHttp || u.Scheme == Uri.UriSchemeMailto);
}
