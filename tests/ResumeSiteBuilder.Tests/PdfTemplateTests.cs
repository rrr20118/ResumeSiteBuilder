using ResumeSiteBuilder;

namespace ResumeSiteBuilder.Tests;

public sealed class PdfTemplateTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "rsb-test-" + Guid.NewGuid().ToString("N"));
    private static readonly string BuiltIn = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Templates", "print.template.html"));

    public PdfTemplateTests() => Directory.CreateDirectory(_root);
    public void Dispose() => Directory.Delete(_root, recursive: true);

    [Fact]
    public void 內建列印模板通過靜態檢查() => Assert.Empty(PdfTemplates.Check(BuiltIn, TestData.ValidProfile()));

    [Theory]
    [InlineData("<script src=\"https://evil.example/x.js\"></script>")]
    [InlineData("<style>@import 'x.css';</style>")]
    [InlineData("<script>fetch('/x')</script>")]
    [InlineData("<script>document.body.innerHTML = '1'</script>")]
    [InlineData("<script>location.href = 'x'</script>")]
    [InlineData("<p>王小明</p>")]
    [InlineData("<p>someone@example.com</p>")]
    [InlineData("<p>0912-345-678</p>")]
    [InlineData("<p>{{NAME}}</p>")]
    public void 外部資源_連網_寫死個資都會被擋(string bad)
        => Assert.NotEmpty(PdfTemplates.Check(BuiltIn.Replace("</body>", bad + "</body>"), TestData.ValidProfile()));

    [Fact]
    public void 缺少投遞版資料區塊會被擋()
        => Assert.Contains(PdfTemplates.Check(BuiltIn.Replace("{{PRIVATE_JSON}}", "{}")), e => e.Contains("private-data"));

    [Fact]
    public void 儲存_列出_選用_刪除()
    {
        var settings = new AppSettings();
        var a = PdfTemplates.Save(_root, BuiltIn, "深綠 \"雙欄\"");
        var b = PdfTemplates.Save(_root, BuiltIn, null);
        Assert.NotEqual(a, b);
        Assert.Equal(["正式 A4（內建）", "深綠 \"雙欄\"", "自訂 2"], PdfTemplates.List(_root).Select(t => t.Label));
        Assert.EndsWith(a + ".template.html", PdfTemplates.Resolve(settings, _root, a));

        Assert.True(PdfTemplates.Delete(_root, a));
        Assert.EndsWith("print.template.html", PdfTemplates.Resolve(settings, _root, a));   // 被刪掉就用內建的
        Assert.False(PdfTemplates.Delete(_root, PdfTemplates.Default));
        Assert.False(PdfTemplates.Exists(_root, "../print"));
    }

    [Fact]
    public void 網頁版型與PDF模板分開記錄_互不覆蓋()
    {
        var store = new ProfileStore(Path.Combine(_root, "data"), Path.Combine(_root, "output"));
        store.SavePdfTemplateName("t20260101-000000");
        store.SaveTemplateName("custom");
        Assert.Equal("t20260101-000000", store.LoadPdfTemplateName());
        Assert.Equal("custom", store.LoadTemplateName());
    }

    [Fact]
    public void 安全標頭會取代模板自己寫的()
    {
        var html = PdfTemplates.Secure("<html><head><base href=\"https://x.example/\"><meta http-equiv=\"refresh\" content=\"0\"></head></html>");
        Assert.DoesNotContain("x.example", html);
        Assert.DoesNotContain("refresh", html);
        Assert.Contains("default-src 'none'", html);
    }

    /// <summary>需要 Edge / Chrome；沒有瀏覽器的環境略過。</summary>
    [Fact]
    public async Task 不合格會退回重做_實際列印檢查通過才算完成()
    {
        var browser = HeadlessBrowser.Find(null);
        if (browser is null || Environment.GetEnvironmentVariable("CI") is not null) return;
        var fake = new FakeClient(
            BuiltIn.Replace("section('學歷'", "section('學歷', null) || section('x'").Replace("edu.length ?", "false ?"),   // 少了學歷
            BuiltIn);
        var designer = new PdfTemplateDesigner(fake, new DesignSettings(), new PdfTemplateVerifier(browser), new TemplateVerifier(browser));
        var profile = TestData.ValidProfile();
        profile.Basics.Name = "趙測試";
        profile.Projects[0].Name = "不可外流的專案";
        var result = await designer.DesignAsync(BuiltIn, profile, ReferenceLoader.FromUpload("<html></html>", []), "深綠色", default);

        Assert.True(result.Success);
        Assert.Equal(2, result.Attempts.Count);
        Assert.Contains(result.Attempts[0].Errors, e => e.Contains("學校"));
        Assert.Empty(result.Warnings);
        Assert.DoesNotContain("趙測試", fake.Sent);          // 使用者的履歷內容不會送給 AI
        Assert.DoesNotContain("不可外流的專案", fake.Sent);
    }

    /// <summary>實際發生過：預覽正常，但 @page 的漸層沒印出來，側欄白字變成白底白字。</summary>
    [Fact]
    public async Task 深色底沒印出來_白字看不到會被擋()
    {
        var browser = HeadlessBrowser.Find(null);
        if (browser is null || Environment.GetEnvironmentVariable("CI") is not null) return;
        var dark = BuiltIn.Replace("@page { size: A4;", "@page { background: linear-gradient(to right, #134e2a, #134e2a); size: A4;")
            .Replace("@media print { body { background: #fff; } .sheet {", "@media print { body { background: transparent; } .sheet { background: transparent;")
            .Replace("</style>", "* { color: #fff !important; }</style>");
        var verifier = new PdfTemplateVerifier(browser);
        var (errors, _) = await verifier.VerifyAsync(PdfTemplates.Secure(dark), TestData.ValidProfile(), 9, default);
        Assert.Contains(errors, e => e.Contains("淺色文字"));
        (errors, _) = await verifier.VerifyAsync(PdfTemplates.Secure(dark.Replace("linear-gradient(to right, #134e2a, #134e2a)", "#134e2a")), TestData.ValidProfile(), 9, default);
        Assert.Empty(errors);
    }

    private sealed class FakeClient(params string[] replies) : ILlmClient
    {
        private int _n;
        public string Sent = "";
        public string DisplayName => "fake";
        public Task<LlmResponse> CompleteAsync(string systemPrompt, IReadOnlyList<ChatMessage> messages, LlmRequestOptions? options = null, CancellationToken ct = default)
        {
            Sent += systemPrompt + string.Concat(messages.Select(m => m.Content));
            return Task.FromResult(new LlmResponse(replies[_n++], false));
        }
    }
}
