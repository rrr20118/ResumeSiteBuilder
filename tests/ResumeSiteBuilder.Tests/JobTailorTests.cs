using System.Text.Json;
using static ResumeSiteBuilder.Services.JobTailor;

namespace ResumeSiteBuilder.Tests;

public class JobTailorTests
{
    private static ResumeProfile Profile()
    {
        var p = TestData.ValidProfile();
        p.Basics.Summary = "5 年後端經驗，負責 3 套系統翻寫。";
        p.Projects =
        [
            new ProjectExperience { Name = "訂單系統", Background = "B0", TechStack = ["C#"], Achievements = ["A0", "A1", "A2"] },
            new ProjectExperience { Name = "前台改版", Background = "B1", TechStack = ["Vue 3"], Achievements = ["V0"] },
            new ProjectExperience { Name = "報表工具", Background = "B2", TechStack = ["SQL"], Achievements = ["R0"] },
        ];
        p.SkillCategories =
        [
            new SkillCategory { Category = "後端", Skills = ["C#", "SQL"] },
            new SkillCategory { Category = "前端", Skills = ["JavaScript", "Vue 3", "CSS"] },
        ];
        p.Experience = [new WorkExperience { Company = "範例科技", Title = "工程師", Highlights = ["H0", "H1", "H2"] }];
        return p;
    }

    private static string AllText(ResumeProfile p) => JsonSerializer.Serialize(p);

    [Fact]
    public void 依AI的編號挑選與排序專案()
    {
        var ai = new AiTailor
        {
            Projects = [new() { Id = "P1", Reason = "用到 Vue 3" }, new() { Id = "P0", Reason = "後端", Achievements = [2, 0] }],
        };

        var r = Build(Profile(), ai);

        Assert.Equal(["前台改版", "訂單系統"], r.Profile.Projects.Select(x => x.Name));
        Assert.Equal(["用到 Vue 3", "後端"], r.ProjectReasons);
        Assert.Equal(["A2", "A0"], r.Profile.Projects[1].Achievements);
        Assert.Equal("報表工具", Assert.Single(r.DroppedProjects).Name);
    }

    [Fact]
    public void 不存在或重複的編號會被略過()
    {
        var ai = new AiTailor
        {
            Projects = [new() { Id = "P9" }, new() { Id = "X1" }, new() { Id = "2" }, new() { Id = "P2" }, new() { Id = "p0", Achievements = [7, -1] }],
        };

        var r = Build(Profile(), ai);

        Assert.Equal(["報表工具", "訂單系統"], r.Profile.Projects.Select(x => x.Name));
        Assert.Equal(["A0", "A1", "A2"], r.Profile.Projects[1].Achievements); // 編號全錯時保留原本全部成果
    }

    [Fact]
    public void AI沒有選出有效專案時維持原樣並警告()
    {
        var r = Build(Profile(), new AiTailor { Projects = [new() { Id = "P99" }] });
        Assert.Equal(3, r.Profile.Projects.Count);
        Assert.NotEmpty(r.Warnings);
    }

    [Fact]
    public void 技能與工作成果只調整順序_一個都不少()
    {
        var ai = new AiTailor
        {
            Projects = [new() { Id = "P0" }],
            SkillCategories = [new() { Id = "S1", Skills = ["vue 3", "不存在的技能"] }],
            Experience = [new() { Id = "E0", Highlights = [2] }],
        };

        var r = Build(Profile(), ai);

        Assert.Equal(["前端", "後端"], r.Profile.SkillCategories.Select(c => c.Category));
        Assert.Equal(["Vue 3", "JavaScript", "CSS"], r.Profile.SkillCategories[0].Skills);
        Assert.Equal(["H2", "H0", "H1"], r.Profile.Experience[0].Highlights);
    }

    [Fact]
    public void 不會出現原始履歷沒有的內容()
    {
        var original = Profile();
        var ai = new AiTailor
        {
            Projects = [new() { Id = "P0", Achievements = [0] }],
            SkillCategories = [new() { Id = "S0", Skills = ["Kubernetes"] }],
        };

        var r = Build(original, ai);

        Assert.DoesNotContain("Kubernetes", AllText(r.Profile));
        foreach (var pr in r.Profile.Projects)
            Assert.Contains(original.Projects, o => o.Name == pr.Name && pr.Achievements.All(o.Achievements.Contains));
    }

    [Fact]
    public void 簡介_數字都在履歷裡才採用()
    {
        var r = Build(Profile(), new AiTailor { Projects = [new() { Id = "P0" }], Summary = "負責 3 套系統翻寫的後端工程師，5 年經驗。" });
        Assert.True(r.SummaryChanged);
        Assert.Equal("負責 3 套系統翻寫的後端工程師，5 年經驗。", r.Profile.Basics.Summary);
        Assert.Equal("5 年後端經驗，負責 3 套系統翻寫。", r.OriginalSummary);
    }

    [Fact]
    public void 簡介_出現編造的數字就改回原本()
    {
        var r = Build(Profile(), new AiTailor { Projects = [new() { Id = "P0" }], Summary = "8 年經驗，帶領 12 人團隊。" });
        Assert.False(r.SummaryChanged);
        Assert.Equal("5 年後端經驗，負責 3 套系統翻寫。", r.Profile.Basics.Summary);
        Assert.Contains(r.Warnings, w => w.Contains("8") && w.Contains("12"));
    }

    [Fact]
    public void 簡介_含個資就改回原本()
    {
        var r = Build(Profile(), new AiTailor { Projects = [new() { Id = "P0" }], Summary = "歡迎聯絡 0912-345-678" });
        Assert.False(r.SummaryChanged);
    }

    [Fact]
    public void 符合與缺少的清單會過濾個資和空白()
    {
        var r = Build(Profile(), new AiTailor { Projects = [new() { Id = "P0" }], Matched = ["會 Vue", "", "電話 0912345678"], Gaps = ["Docker", "Docker"] });
        Assert.Equal(["會 Vue"], r.Matched);
        Assert.Equal(["Docker"], r.Gaps);
    }

    [Fact]
    public void 不改到原始履歷()
    {
        var original = Profile();
        var before = AllText(original);
        Build(original, new AiTailor { Projects = [new() { Id = "P2" }], SkillCategories = [new() { Id = "S1" }], Summary = "負責 3 套系統。" });
        Assert.Equal(before, AllText(original));
    }

    [Fact]
    public void 解析AI回覆()
    {
        var (ai, errors) = Parse("```json\n{\"fit\":\"適合\",\"projects\":[{\"id\":\"P0\",\"achievements\":[1]}]}\n```");
        Assert.Empty(errors);
        Assert.Equal("P0", ai!.Projects[0].Id);

        Assert.NotEmpty(Parse("{\"fit\":\"適合\"}").Errors);   // 沒選專案
        Assert.NotEmpty(Parse("不是 JSON").Errors);
    }

    [Theory]
    [InlineData("範例科技", "前端工程師", "範例科技-前端工程師.pdf")]
    [InlineData("A/B:C", "x*y?", "A_B_C-x_y.pdf")]
    [InlineData("..\\..\\evil", "", "evil.pdf")]
    [InlineData("", "", "職缺.pdf")]
    public void PDF檔名安全(string company, string title, string expected)
    {
        var name = FileName(company, title);
        Assert.Equal(expected, name);
        Assert.True(IsSafePdfName(name));
    }

    [Theory]
    [InlineData("../profile.json")]
    [InlineData("..\\x.pdf")]
    [InlineData("a.b.pdf")]
    [InlineData("resume.json")]
    public void 拒絕可疑的檔名(string name) => Assert.False(IsSafePdfName(name));

    [Fact]
    public void 送給AI的履歷有編號()
    {
        var text = Describe(Profile());
        Assert.Contains("P1｜前台改版", text);
        Assert.Contains("S0｜後端", text);
        Assert.Contains("成果 2：H2", text);
    }
}

public class JobTailorNamingTests
{
    [Fact]
    public void 說明裡的編號換成名稱_但不動AWS_S3這類名稱()
    {
        var p = TestData.ValidProfile();
        var ai = new JobTailor.AiTailor
        {
            Projects = [new() { Id = "P0" }],
            Matched = ["要求 C# → 專案 P0 使用 C#", "要求穩定度 → 經歷 E0 的成果"],
            Gaps = ["職缺要求 AWS S3 與 E2E 測試"],
        };

        var r = JobTailor.Build(p, ai);

        Assert.Equal("要求 C# → 「訂單系統翻寫」使用 C#", r.Matched[0]);
        Assert.Equal("要求穩定度 → 「範例科技」的成果", r.Matched[1]);
        Assert.Equal("職缺要求 AWS S3 與 E2E 測試", r.Gaps[0]);
    }
}

public class JobTailorDuplicateNameTests
{
    [Theory]
    [InlineData("要求 C# → 專案 P0「訂單系統翻寫」導入", "要求 C# → 專案「訂單系統翻寫」導入")]
    [InlineData("要求 C# → 「訂單系統翻寫」P0 導入", "要求 C# → 「訂單系統翻寫」導入")]
    [InlineData("要求 C# → 訂單系統翻寫（P0）", "要求 C# → 訂單系統翻寫")]
    [InlineData("要求穩定度 → 「範例科技股份有限公司」E0「範例科技」", "要求穩定度 → 「範例科技股份有限公司」「範例科技」")]
    public void 名稱已經寫出來就只刪編號(string input, string expected)
    {
        var p = TestData.ValidProfile();
        p.Experience[0].Company = "範例科技股份有限公司";
        var r = JobTailor.Build(p, new JobTailor.AiTailor { Projects = [new() { Id = "P0" }], Matched = [input] });
        Assert.Equal(expected, r.Matched[0]);
    }
}

public class JobTailorGapTests
{
    [Theory]
    [InlineData("職缺要求 PHP 開發(PHP/Laravel/Lumen) → 履歷上無 PHP 經驗，僅有 .NET 後端開發經驗")]
    [InlineData("要求 AWS → 履歷沒有 AWS 經驗")]
    [InlineData("要求 Docker → 未提及 Docker")]
    [InlineData("要求 Go → 缺乏 Go 開發經驗")]
    [InlineData("要求 React -> 僅有 Vue 經驗")]
    public void 否定的說法算缺少(string line) => Assert.True(JobTailor.IsGap(line));

    [Theory]
    [InlineData("要求 Vue 3 → 「前台改版」用 Vue 3 重寫前台")]
    [InlineData("要求高可用 → 「訂單系統」雙 11 零停機、無縫切換")]
    [InlineData("要求無障礙網頁 → 「前台改版」符合無障礙規範")]
    [InlineData("要求 Serverless → 「報表工具」使用無伺服器架構")]
    [InlineData("要求有 on-call 經驗 → 「範例科技」建立 on-call 制度")]
    public void 真的符合的不會被移走(string line) => Assert.False(JobTailor.IsGap(line));

    [Fact]
    public void 放錯的符合條件會移到缺少的()
    {
        var r = JobTailor.Build(TestData.ValidProfile(), new JobTailor.AiTailor
        {
            Projects = [new() { Id = "P0" }],
            Matched = ["要求 C# → 「訂單系統翻寫」使用 C#", "職缺要求 PHP → 履歷上無 PHP 經驗，僅有 .NET 後端開發經驗"],
            Gaps = ["職缺要求 Docker"],
        });

        Assert.Equal(["要求 C# → 「訂單系統翻寫」使用 C#"], r.Matched);
        Assert.Equal(2, r.Gaps.Count);
        Assert.Contains(r.Gaps, g => g.Contains("PHP"));
    }
}

public class DetectTechTests
{
    private static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "ResumeSiteBuilder.csproj"))) dir = dir.Parent;
        return dir?.FullName ?? throw new DirectoryNotFoundException("找不到專案根目錄");
    }

    [Fact]
    public void 偵測得到直接用HTTP呼叫的LLM_以及測試與CI()
    {
        var tech = WorkScanner.DetectTech(RepoRoot());

        foreach (var t in new[] { "Gemini API", "Claude API", "Ollama", "Prompt 設計", "GitHub Actions", "Docker", "xUnit", ".NET 8", "ASP.NET Core", "PdfPig" })
            Assert.Contains(t, tech);
        Assert.DoesNotContain("Microsoft.NET.Test.Sdk", tech);   // 測試用套件不算技術
        Assert.True(tech.IndexOf("Gemini API") < tech.IndexOf("PdfPig"));   // 重要的排前面
    }

    [Fact]
    public void 沒有串接LLM的專案不會被誤判()
    {
        var dir = Directory.CreateTempSubdirectory("rsb-tech-");
        try
        {
            File.WriteAllText(Path.Combine(dir.FullName, "App.csproj"),
                "<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><TargetFramework>net8.0</TargetFramework></PropertyGroup></Project>");
            File.WriteAllText(Path.Combine(dir.FullName, "Program.cs"), "Console.WriteLine(\"hello\");");
            var tech = WorkScanner.DetectTech(dir.FullName);
            Assert.Equal([".NET 8"], tech);
        }
        finally { dir.Delete(recursive: true); }
    }

    [Fact]
    public void 偵測得到Python專案的技術()
    {
        var dir = Directory.CreateTempSubdirectory("rsb-py-");
        try
        {
            File.WriteAllText(Path.Combine(dir.FullName, "requirements.txt"), "# 註解\nfastapi>=0.1\nqdrant-client>=1\nnumpy\n");
            File.WriteAllText(Path.Combine(dir.CreateSubdirectory("deploy").FullName, "requirements.txt"), "llama-cpp-python[server]>=0.3\n");
            File.WriteAllText(Path.Combine(dir.FullName, "train.py"), "import torch\nfrom peft import LoraConfig\n");
            Assert.Equal(["Python", "Qdrant", "FastAPI", "PyTorch", "PEFT", "llama.cpp"], WorkScanner.DetectTech(dir.FullName));
        }
        finally { dir.Delete(recursive: true); }
    }

    [Fact]
    public void README尚未執行的部分一定會附上()
    {
        var dir = Directory.CreateTempSubdirectory("rsb-readme-");
        try
        {
            File.WriteAllText(Path.Combine(dir.FullName, "README.md"),
                "# 範例\n[![CI](x)](y)\n這是簡介。\n## 功能\n" + string.Concat(Enumerable.Repeat("- 一個很長的功能說明\n", 400)) + "## 成效\n> 尚未執行：訓練\n");
            var text = WorkScanner.ReadmeHighlights(dir.FullName);
            Assert.Contains("這是簡介。", text);
            Assert.DoesNotContain("[![", text);
            Assert.Contains("尚未執行：訓練", text);
            Assert.Equal(["完成模型微調"], WorkScanner.OverClaims(text, ["完成模型微調", "設計微調流程", null]));
            Assert.Empty(WorkScanner.OverClaims("# 一般專案", ["完成模型微調"]));
            Assert.True(text.Length < 2700);
        }
        finally { dir.Delete(recursive: true); }
    }
}
