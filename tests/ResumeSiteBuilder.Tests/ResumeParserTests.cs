namespace ResumeSiteBuilder.Tests;

public class ResumeParserTests
{
    [Fact]
    public void 數字檢查_抓出原文沒有的數字()
    {
        var p = TestData.ValidProfile();
        p.Projects[0].Achievements = ["效能提升 85%", "新增 120 頁"];
        const string source = "負責 3 套系統翻寫，舊系統改寫為 .NET 8，新增 120 頁。";

        var warnings = ResumeParser.NumberFidelityWarnings(p, source);

        var w = Assert.Single(warnings);
        Assert.Contains("85", w);
        Assert.Contains("訂單系統翻寫", w);
    }

    [Fact]
    public void 數字檢查_千分位寫法不同也算同一個數字()
    {
        var p = TestData.ValidProfile();
        p.Basics.Summary = "服務 12000 位使用者";
        p.Projects[0].Achievements = [];
        p.Projects[0].Background = "";

        Assert.Empty(ResumeParser.NumberFidelityWarnings(p, "服務 12,000 位使用者"));
    }

    [Theory]
    [InlineData("""{"a":1}""")]
    [InlineData("這是結果：\n```json\n{\"a\":1}\n```\n以上")]
    [InlineData("<think>先想一下 {x}</think>{\"a\":1}")]
    [InlineData("好的！{\"a\":1} 希望有幫助")]
    public void 從模型回覆中取出JSON(string raw) => Assert.Equal("""{"a":1}""", ResumeJson.ExtractJsonObject(raw));

    [Fact]
    public void 解析並驗證_壞掉的JSON回傳可修正的錯誤()
    {
        var result = ResumeParser.ParseAndValidate("{\"basics\": {\"name\": ");
        Assert.Null(result.Profile);
        Assert.Contains(result.Errors, e => e.Contains("JSON 無法解析"));
    }

    [Fact]
    public void 解析並驗證_空白回覆()
    {
        var result = ResumeParser.ParseAndValidate("  ");
        Assert.Null(result.Profile);
        Assert.NotEmpty(result.Errors);
    }
}
