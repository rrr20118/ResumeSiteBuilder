namespace ResumeSiteBuilder.Tests;

/// <summary>測試用的假履歷（全部是虛構資料，不可放真實個資）。</summary>
internal static class TestData
{
    public static ResumeProfile ValidProfile() => new()
    {
        Basics = new BasicInfo
        {
            Name = "王小明",
            Title = "後端工程師",
            Summary = "負責 3 套系統翻寫，新增 120 頁。",
            Email = "test@example.com",
            YearsOfExperience = 5,
        },
        SkillCategories = [new SkillCategory { Category = "後端", Skills = ["C#", "ASP.NET Core"] }],
        Projects =
        [
            new ProjectExperience
            {
                Name = "訂單系統翻寫",
                Background = "舊系統改寫為 .NET 8",
                TechStack = ["C#"],
                Achievements = ["新增 120 頁"],
            },
        ],
        Experience = [new WorkExperience { Company = "範例科技", Title = "工程師" }],
        Education = [new Education { School = "範例大學" }],
    };
}
