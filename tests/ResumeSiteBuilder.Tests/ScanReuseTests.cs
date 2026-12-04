namespace ResumeSiteBuilder.Tests;

public class ScanReuseTests
{
    private static WorkGroup Group(string name, int pages) => new()
    {
        Id = "P1", PublicName = name, Types = ["翻寫"], Period = "2024/01 – 2024/06", Commits = 10, NewPages = pages, Tech = ["C#"],
    };

    private static (ProfileStore Store, string Dir) TempStore()
    {
        var dir = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "srt-" + Guid.NewGuid().ToString("N"))).FullName;
        return (new ProfileStore(dir, dir), dir);
    }

    [Fact]
    public void 統計一樣指紋就一樣_數字變了指紋就變()
    {
        var scanner = new WorkScanner(new AppSettings(), ".");
        var a = scanner.Fingerprint([Group("範例系統", 12)], []);
        Assert.Equal(a, scanner.Fingerprint([Group("範例系統", 12)], []));
        Assert.NotEqual(a, scanner.Fingerprint([Group("範例系統", 13)], []));
    }

    [Fact]
    public void 統計沒變沿用上次建議_強制時不沿用()
    {
        var (store, dir) = TempStore();
        try
        {
            Assert.Null(WorkScanner.ReuseIfUnchanged(store, "abc", false)); // 沒有上次的建議
            WorkScanner.SaveNew(store, new WorkSuggestions { Source = "測試" }, "abc");

            var same = WorkScanner.ReuseIfUnchanged(store, "abc", false);
            Assert.NotNull(same);
            Assert.True(same.Unchanged);
            Assert.Null(WorkScanner.ReuseIfUnchanged(store, "abc", true));
            Assert.Null(WorkScanner.ReuseIfUnchanged(store, "xyz", false));
        }
        finally { Directory.Delete(dir, true); }
    }

    [Fact]
    public void 套用紀錄在重新產生建議後保留()
    {
        var (store, dir) = TempStore();
        try
        {
            WorkScanner.SaveNew(store, new WorkSuggestions(), "h1");
            var marked = WorkScanner.MarkApplied(store, new() { ["c:範例系統"] = "範例系統（翻寫）" });
            Assert.NotNull(marked?.AppliedAt);

            WorkScanner.SaveNew(store, new WorkSuggestions(), "h2");
            var s = WorkScanner.Load(store)!;
            Assert.Equal("範例系統（翻寫）", s.AppliedNames["c:範例系統"]);
            Assert.Equal("h2", s.StatsHash);
            Assert.False(s.Unchanged);
        }
        finally { Directory.Delete(dir, true); }
    }
}
