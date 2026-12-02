namespace ResumeSiteBuilder.Tests;

public class ProfileValidatorTests
{
    [Fact]
    public void 合格的履歷沒有錯誤()
    {
        var (errors, _) = ProfileValidator.Check(TestData.ValidProfile());
        Assert.Empty(errors);
    }

    [Fact]
    public void 缺少必填欄位時指出欄位路徑()
    {
        var p = TestData.ValidProfile();
        p.Basics.Name = "";
        p.Projects[0].TechStack.Clear();
        p.SkillCategories.Clear();

        var (errors, _) = ProfileValidator.Check(p);

        Assert.Contains(errors, e => e.StartsWith("basics.name"));
        Assert.Contains(errors, e => e.StartsWith("projects[0].techStack"));
        Assert.Contains(errors, e => e.StartsWith("skillCategories"));
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(99)]
    public void 年資不合理時報錯(int years)
    {
        var p = TestData.ValidProfile();
        p.Basics.YearsOfExperience = years;
        Assert.Contains(ProfileValidator.Check(p).Errors, e => e.Contains("yearsOfExperience"));
    }

    [Fact]
    public void Email_去掉mailto前綴_避免變成mailto_mailto()
    {
        var p = TestData.ValidProfile();
        p.Basics.Email = "mailto:mailto:test@example.com";

        ProfileValidator.Check(p);

        Assert.Equal("test@example.com", p.Basics.Email);
        var link = Assert.Single(p.Links);
        Assert.Equal("mailto:test@example.com", link.Url);
    }

    [Fact]
    public void 連結裡的mailto_mailto也會修正_且不重複補Email()
    {
        var p = TestData.ValidProfile();
        p.Links.Add(new ContactLink { Type = "email", Label = "Email", Url = "mailto:mailto:test@example.com" });

        ProfileValidator.Check(p);

        var link = Assert.Single(p.Links);
        Assert.Equal("mailto:test@example.com", link.Url);
    }

    [Fact]
    public void 只有地址的Email連結自動補mailto()
    {
        var p = TestData.ValidProfile();
        p.Links.Add(new ContactLink { Type = "email", Label = "Email", Url = "test@example.com" });

        ProfileValidator.Check(p);

        Assert.Equal("mailto:test@example.com", Assert.Single(p.Links).Url);
    }

    [Theory]
    [InlineData("javascript:alert(1)")]
    [InlineData("file:///C:/secret.txt")]
    [InlineData("不是網址")]
    public void 危險或無效的連結會被移除並警告(string url)
    {
        var p = TestData.ValidProfile();
        p.Basics.Email = "";
        p.Links.Add(new ContactLink { Type = "website", Label = "壞連結", Url = url });

        var (_, warnings) = ProfileValidator.Check(p);

        Assert.Empty(p.Links);
        Assert.Contains(warnings, w => w.Contains("壞連結"));
    }

    [Fact]
    public void 專案的危險連結會被清空()
    {
        var p = TestData.ValidProfile();
        p.Projects[0].Link = "javascript:alert(1)";
        ProfileValidator.Check(p);
        Assert.Equal("", p.Projects[0].Link);
    }

    [Fact]
    public void 未知的連結類型改成other()
    {
        var p = TestData.ValidProfile();
        p.Links.Add(new ContactLink { Type = "facebook", Label = "FB", Url = "https://facebook.com/example" });
        ProfileValidator.Check(p);
        Assert.Equal("other", p.Links[0].Type);
    }
}
