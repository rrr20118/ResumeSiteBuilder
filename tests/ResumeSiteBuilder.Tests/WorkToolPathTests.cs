namespace ResumeSiteBuilder.Tests;

public class WorkToolPathTests
{
    [Fact]
    public void 專案搬進子資料夾後仍找得到統計工具()
    {
        var top = Path.Combine(Path.GetTempPath(), "wtp-" + Guid.NewGuid().ToString("N"));
        try
        {
            var tool = Directory.CreateDirectory(Path.Combine(top, "統計工具")).FullName;
            File.WriteAllText(Path.Combine(tool, "report.js"), "");
            var root = Directory.CreateDirectory(Path.Combine(top, "外層", "專案")).FullName;

            Assert.Equal(tool, WorkScanner.FindToolDir(root, "../統計工具"));
        }
        finally { Directory.Delete(top, true); }
    }

    [Fact]
    public void 設定的路徑存在時直接使用()
    {
        var top = Path.Combine(Path.GetTempPath(), "wtp-" + Guid.NewGuid().ToString("N"));
        try
        {
            var tool = Directory.CreateDirectory(Path.Combine(top, "統計工具")).FullName;
            File.WriteAllText(Path.Combine(tool, "report.js"), "");
            var root = Directory.CreateDirectory(Path.Combine(top, "專案")).FullName;

            Assert.Equal(tool, WorkScanner.FindToolDir(root, "../統計工具"));
        }
        finally { Directory.Delete(top, true); }
    }
}
