namespace ResumeSiteBuilder.Tests;

public class PiiGuardTests
{
    private readonly PiiGuard _guard = new();

    [Theory]
    [InlineData("0912345678")]
    [InlineData("0912-345-678")]
    [InlineData("0912 345 678")]
    [InlineData("+886-912-345-678")]
    [InlineData("+886912345678")]
    [InlineData("電話：0912-345-678，歡迎來電")]
    public void 偵測各種手機寫法(string text) => Assert.True(PiiGuard.ContainsPii(text));

    [Theory]
    [InlineData("A123456789")]
    [InlineData("身分證 F223456789")]
    [InlineData("A812345678")] // 新式居留證
    public void 偵測身分證與居留證(string text) => Assert.True(PiiGuard.ContainsPii(text));

    [Theory]
    [InlineData("02-2345-6789")]          // 市話
    [InlineData("新增 196 頁、修改 273 頁")]
    [InlineData("2026/12~仍在進行")]
    [InlineData("09123456789")]           // 11 碼，不是手機
    [InlineData("訂單編號 1234567890")]
    [InlineData("AB123456789")]           // 前面多一個字母，不是身分證
    [InlineData("A323456789")]            // 第二碼不是 1/2/8/9
    [InlineData("")]
    [InlineData(null)]
    public void 一般數字不誤判(string? text) => Assert.False(PiiGuard.ContainsPii(text));

    [Theory]
    [InlineData("0912-345-678", "09**-***-678")]
    [InlineData("0912345678", "09*****678")]
    [InlineData("+886-912-345-678", "+886-9**-***-678")]
    [InlineData("A123456789", "A*******89")]
    public void 遮罩格式只露出開頭與結尾(string input, string expected)
    {
        var findings = new List<PiiFinding>();
        Assert.Equal(expected, _guard.MaskText(input, "測試", findings));
        Assert.Single(findings);
        Assert.DoesNotContain(input, findings[0].Masked); // 紀錄裡也不能有原始值
    }

    [Fact]
    public void 遮罩後文字不再含個資()
    {
        var text = "手機 0912-345-678\n身分證 A123456789\n共 196 頁";
        var masked = _guard.MaskText(text, "原文", new List<PiiFinding>());
        Assert.False(PiiGuard.ContainsPii(masked));
        Assert.Contains("共 196 頁", masked);
    }

    [Fact]
    public void 放行清單只放行手機_身分證永遠遮罩()
    {
        var findings = new List<PiiFinding>();
        var result = _guard.MaskText("0912-345-678 A123456789", "投遞版", findings, allow: _ => true);
        Assert.Contains("0912-345-678", result);
        Assert.DoesNotContain("A123456789", result);
        Assert.Single(findings);
    }

    [Fact]
    public void 找出第一支手機()
    {
        Assert.Equal("0912-345-678", PiiGuard.FindFirstMobile("聯絡：0912-345-678 或 0987-654-321"));
        Assert.Null(PiiGuard.FindFirstMobile("沒有電話"));
    }

    [Fact]
    public void 遮罩模式_移除電話連結並遮罩所有欄位()
    {
        var p = TestData.ValidProfile();
        p.Basics.Summary = "請打 0912-345-678";
        p.Projects[0].Achievements.Add("客服專線 0912345678");
        p.Links.Add(new ContactLink { Type = "other", Label = "電話", Url = "tel:0912345678" });
        p.Links.Add(new ContactLink { Type = "github", Label = "GitHub", Url = "https://github.com/example" });

        var findings = _guard.SanitizeProfile(p, PrivacyMode.Mask);

        Assert.Equal(3, findings.Count);
        Assert.DoesNotContain(p.Links, l => l.Url.StartsWith("tel:"));
        Assert.Single(p.Links);
        Assert.False(PiiGuard.ContainsPii(p.Basics.Summary));
        Assert.False(PiiGuard.ContainsPii(p.Projects[0].Achievements[1]));
    }

    [Theory]
    [InlineData(PrivacyMode.Warn, "僅警告")]
    [InlineData(PrivacyMode.Strict, "已阻擋")]
    public void 警告與阻擋模式只回報不修改(PrivacyMode mode, string action)
    {
        var p = TestData.ValidProfile();
        p.Basics.Summary = "請打 0912-345-678";

        var findings = _guard.SanitizeProfile(p, mode);

        Assert.Equal("請打 0912-345-678", p.Basics.Summary);
        var f = Assert.Single(findings);
        Assert.Equal(action, f.Action);
        Assert.Equal("basics.summary", f.Location);
    }

    [Theory]
    [InlineData(null, PrivacyMode.Mask)]
    [InlineData("WARN", PrivacyMode.Warn)]
    [InlineData(" strict ", PrivacyMode.Strict)]
    [InlineData("block", PrivacyMode.Strict)]
    [InlineData("亂打", PrivacyMode.Mask)] // 打錯時用最安全的遮罩模式
    public void 解析隱私模式(string? value, PrivacyMode expected) => Assert.Equal(expected, PiiGuard.ParseMode(value));
}
