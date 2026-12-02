namespace ResumeSiteBuilder.Tests;

public class SiteLinkTests
{
    private const string Site = "https://example.github.io/";

    [Theory]
    [InlineData("https://example.github.io/")]
    [InlineData("https://example.github.io")]
    [InlineData("http://example.github.io/")]
    [InlineData("https://www.example.github.io/")]
    [InlineData("https://EXAMPLE.github.io/index.html")]
    public void 不同寫法都認得是自己的網站(string url) => Assert.True(SiteLink.IsSelf(url, Site));

    [Theory]
    [InlineData("https://example.github.io/other/")]
    [InlineData("https://github.com/example")]
    [InlineData("mailto:test@example.com")]
    [InlineData("不是網址")]
    [InlineData(null)]
    public void 別的網址不算自己的網站(string? url) => Assert.False(SiteLink.IsSelf(url, Site));

    [Fact]
    public void 網頁版隱藏自己的連結_且不改到原資料()
    {
        var p = TestData.ValidProfile();
        p.Links.Add(new ContactLink { Type = "website", Label = "我的網站", Url = "https://example.github.io" });
        p.Links.Add(new ContactLink { Type = "github", Label = "GitHub", Url = "https://github.com/example" });

        var web = SiteLink.ForWeb(p, Site);

        Assert.Single(web.Links);
        Assert.Equal("GitHub", web.Links[0].Label);
        Assert.Equal(2, p.Links.Count); // 原資料不變
    }

    [Fact]
    public void 沒有設定網站時原樣輸出()
    {
        var p = TestData.ValidProfile();
        Assert.Same(p, SiteLink.ForWeb(p, null));
        Assert.Same(p, SiteLink.ForPdf(p, null, "個人網站"));
    }

    [Fact]
    public void PDF_履歷沒寫網站時自動補在第一個()
    {
        var p = TestData.ValidProfile();
        p.Links.Add(new ContactLink { Type = "github", Label = "GitHub", Url = "https://github.com/example" });

        var pdf = SiteLink.ForPdf(p, Site, "個人網站");

        Assert.Equal(2, pdf.Links.Count);
        Assert.Equal(("website", "個人網站", Site), (pdf.Links[0].Type, pdf.Links[0].Label, pdf.Links[0].Url));
        Assert.Single(p.Links); // 原資料不變
    }

    [Fact]
    public void PDF_已有網站時統一標籤並去掉重複()
    {
        var p = TestData.ValidProfile();
        p.Links.Add(new ContactLink { Type = "other", Label = "Portfolio", Url = "http://www.example.github.io/index.html" });
        p.Links.Add(new ContactLink { Type = "website", Label = "網站", Url = "https://example.github.io" });

        var pdf = SiteLink.ForPdf(p, Site, "個人網站");

        var link = Assert.Single(pdf.Links);
        Assert.Equal(("website", "個人網站", Site), (link.Type, link.Label, link.Url));
    }

    [Theory]
    [InlineData("https://github.com/example/example.github.io.git", "https://example.github.io/")]
    [InlineData("https://github.com/Example/resume", "https://example.github.io/resume/")]
    [InlineData("https://gitlab.com/example/resume", null)]
    public void 從發布設定推算網址(string repo, string? expected)
    {
        var dir = Directory.CreateTempSubdirectory("rsb-test-");
        try
        {
            File.WriteAllText(Path.Combine(dir.FullName, "pages-repo.txt"), repo + "\n");
            var store = new ProfileStore(dir.FullName, dir.FullName);
            Assert.Equal(expected, SiteLink.Resolve(new AppSettings(), store));
        }
        finally { dir.Delete(recursive: true); }
    }

    [Theory]
    [InlineData("https://resume.example.com/", "https://resume.example.com/")]
    [InlineData("javascript:alert(1)", null)]
    [InlineData("不是網址", null)]
    public void 自訂網址優先且必須是http網址(string configured, string? expected)
    {
        var settings = new AppSettings();
        settings.Site.PublicUrl = configured;
        var store = new ProfileStore(Path.GetTempPath(), Path.GetTempPath());
        Assert.Equal(expected, SiteLink.Resolve(settings, store));
    }
}
