namespace ResumeSiteBuilder.Models;

/// <summary>
/// 履歷網站的強型別資料模型。LLM 必須回傳符合此結構（camelCase）的 JSON。
/// </summary>
public sealed class ResumeProfile
{
    public BasicInfo Basics { get; set; } = new();
    public List<SkillCategory> SkillCategories { get; set; } = new();
    public List<ProjectExperience> Projects { get; set; } = new();
    public List<WorkExperience> Experience { get; set; } = new();
    public List<Education> Education { get; set; } = new();
    public List<ContactLink> Links { get; set; } = new();

    /// <summary>把模型可能回傳的 null 轉成空值、修剪空白、移除空項目，讓後續驗證與渲染不必處處防 null。</summary>
    public void Normalize()
    {
        Basics ??= new BasicInfo();
        Basics.Normalize();
        SkillCategories = CleanItems(SkillCategories);
        SkillCategories.ForEach(x => x.Normalize());
        Projects = CleanItems(Projects);
        Projects.ForEach(x => x.Normalize());
        Experience = CleanItems(Experience);
        Experience.ForEach(x => x.Normalize());
        Education = CleanItems(Education);
        Education.ForEach(x => x.Normalize());
        Links = CleanItems(Links);
        Links.ForEach(x => x.Normalize());
    }

    internal static List<T> CleanItems<T>(List<T>? list) where T : class
        => list?.Where(x => x is not null).ToList() ?? new List<T>();

    internal static List<string> CleanStrings(List<string>? list)
        => list?.Where(s => !string.IsNullOrWhiteSpace(s)).Select(s => s.Trim()).Distinct().ToList() ?? new List<string>();

    internal static string T(string? s) => s?.Trim() ?? string.Empty;
}

/// <summary>基本資訊</summary>
public sealed class BasicInfo
{
    public string Name { get; set; } = "";
    public string Title { get; set; } = "";
    /// <summary>一句話個人標語</summary>
    public string Tagline { get; set; } = "";
    public string Summary { get; set; } = "";
    /// <summary>僅到城市層級，例如「台北市」</summary>
    public string Location { get; set; } = "";
    public string Email { get; set; } = "";
    public int? YearsOfExperience { get; set; }
    /// <summary>語言能力，例如「英文（TOEIC 905）」</summary>
    public List<string> Languages { get; set; } = new();

    internal void Normalize()
    {
        Name = ResumeProfile.T(Name);
        Title = ResumeProfile.T(Title);
        Tagline = ResumeProfile.T(Tagline);
        Summary = ResumeProfile.T(Summary);
        Location = ResumeProfile.T(Location);
        Email = ResumeProfile.T(Email);
        Languages = ResumeProfile.CleanStrings(Languages);
    }
}

/// <summary>技術棧分類（例如：後端與框架 → ASP.NET Core, gRPC…）</summary>
public sealed class SkillCategory
{
    public string Category { get; set; } = "";
    public List<string> Skills { get; set; } = new();

    internal void Normalize()
    {
        Category = ResumeProfile.T(Category);
        Skills = ResumeProfile.CleanStrings(Skills);
    }
}

/// <summary>精選專案經歷</summary>
public sealed class ProjectExperience
{
    public string Name { get; set; } = "";
    public string Role { get; set; } = "";
    public string Period { get; set; } = "";
    /// <summary>專案背景 / 要解決的問題</summary>
    public string Background { get; set; } = "";
    /// <summary>技術架構說明</summary>
    public string Architecture { get; set; } = "";
    /// <summary>使用技術（網站上作為篩選標籤）</summary>
    public List<string> TechStack { get; set; } = new();
    /// <summary>量化成果</summary>
    public List<string> Achievements { get; set; } = new();
    public string Link { get; set; } = "";

    internal void Normalize()
    {
        Name = ResumeProfile.T(Name);
        Role = ResumeProfile.T(Role);
        Period = ResumeProfile.T(Period);
        Background = ResumeProfile.T(Background);
        Architecture = ResumeProfile.T(Architecture);
        TechStack = ResumeProfile.CleanStrings(TechStack);
        Achievements = ResumeProfile.CleanStrings(Achievements);
        Link = ResumeProfile.T(Link);
    }
}

/// <summary>工作經歷</summary>
public sealed class WorkExperience
{
    public string Company { get; set; } = "";
    public string Title { get; set; } = "";
    public string Period { get; set; } = "";
    public string Location { get; set; } = "";
    public string Summary { get; set; } = "";
    public List<string> Highlights { get; set; } = new();
    public List<string> TechStack { get; set; } = new();

    internal void Normalize()
    {
        Company = ResumeProfile.T(Company);
        Title = ResumeProfile.T(Title);
        Period = ResumeProfile.T(Period);
        Location = ResumeProfile.T(Location);
        Summary = ResumeProfile.T(Summary);
        Highlights = ResumeProfile.CleanStrings(Highlights);
        TechStack = ResumeProfile.CleanStrings(TechStack);
    }
}

/// <summary>學歷</summary>
public sealed class Education
{
    public string School { get; set; } = "";
    public string Degree { get; set; } = "";
    public string Major { get; set; } = "";
    public string Period { get; set; } = "";
    public string Notes { get; set; } = "";

    internal void Normalize()
    {
        School = ResumeProfile.T(School);
        Degree = ResumeProfile.T(Degree);
        Major = ResumeProfile.T(Major);
        Period = ResumeProfile.T(Period);
        Notes = ResumeProfile.T(Notes);
    }
}

/// <summary>公開聯絡連結</summary>
public sealed class ContactLink
{
    /// <summary>github | linkedin | email | website | blog | other</summary>
    public string Type { get; set; } = "other";
    public string Label { get; set; } = "";
    public string Url { get; set; } = "";

    internal void Normalize()
    {
        Type = string.IsNullOrWhiteSpace(Type) ? "other" : Type.Trim().ToLowerInvariant();
        Label = ResumeProfile.T(Label);
        Url = ResumeProfile.T(Url);
    }
}
