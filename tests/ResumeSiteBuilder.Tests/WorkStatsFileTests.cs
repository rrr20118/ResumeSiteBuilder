using System.IO.Compression;
using System.Security;
using System.Text;

namespace ResumeSiteBuilder.Tests;

public class WorkStatsFileTests
{
    private static string TempDir() => Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "wsf-" + Guid.NewGuid().ToString("N"))).FullName;

    /// <summary>做一個跟 report.js 同結構的 xlsx（共用字串），只放虛構資料</summary>
    private static string MakeXlsx(string dir, string sheetName, string[][] rows)
    {
        var shared = new List<string>();
        int Idx(string s) { var i = shared.IndexOf(s); if (i < 0) { shared.Add(s); i = shared.Count - 1; } return i; }
        var sheet = new StringBuilder("<?xml version=\"1.0\" encoding=\"UTF-8\"?><worksheet xmlns=\"http://schemas.openxmlformats.org/spreadsheetml/2006/main\"><sheetData>");
        for (var r = 0; r < rows.Length; r++)
        {
            sheet.Append($"<row r=\"{r + 1}\">");
            for (var c = 0; c < rows[r].Length; c++)
            {
                var v = rows[r][c];
                var col = ((char)('A' + c)).ToString();
                if (v == "") continue;
                if (r > 0 && double.TryParse(v, out _)) sheet.Append($"<c r=\"{col}{r + 1}\"><v>{v}</v></c>");
                else sheet.Append($"<c r=\"{col}{r + 1}\" t=\"s\"><v>{Idx(v)}</v></c>");
            }
            sheet.Append("</row>");
        }
        sheet.Append("</sheetData></worksheet>");

        var path = Path.Combine(dir, "工作成果_test.xlsx");
        using var zip = ZipFile.Open(path, ZipArchiveMode.Create);
        void Put(string name, string xml) { using var w = new StreamWriter(zip.CreateEntry(name).Open(), new UTF8Encoding(false)); w.Write(xml); }
        Put("xl/workbook.xml", $"<?xml version=\"1.0\" encoding=\"UTF-8\"?><workbook xmlns=\"http://schemas.openxmlformats.org/spreadsheetml/2006/main\" xmlns:r=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships\"><sheets><sheet name=\"說明\" sheetId=\"1\" r:id=\"rId1\"/><sheet name=\"{sheetName}\" sheetId=\"2\" r:id=\"rId2\"/></sheets></workbook>");
        Put("xl/_rels/workbook.xml.rels", "<?xml version=\"1.0\" encoding=\"UTF-8\"?><Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\"><Relationship Id=\"rId1\" Type=\"x\" Target=\"worksheets/sheet1.xml\"/><Relationship Id=\"rId2\" Type=\"x\" Target=\"worksheets/sheet2.xml\"/></Relationships>");
        Put("xl/worksheets/sheet1.xml", "<?xml version=\"1.0\" encoding=\"UTF-8\"?><worksheet xmlns=\"http://schemas.openxmlformats.org/spreadsheetml/2006/main\"><sheetData/></worksheet>");
        Put("xl/worksheets/sheet2.xml", sheet.ToString());
        Put("xl/sharedStrings.xml", "<?xml version=\"1.0\" encoding=\"UTF-8\"?><sst xmlns=\"http://schemas.openxmlformats.org/spreadsheetml/2006/main\">"
            + string.Concat(shared.Select(s => $"<si><t>{SecurityElement.Escape(s)}</t></si>")) + "</sst>");
        return path;
    }

    private static readonly string[] Header =
        ["專案", "對外名稱", "性質", "起", "迄", "實質 commit 數", "新增頁面", "修改既有頁面", "頁面合計", "專案現有頁面總數", "動到頁面占比",
         "共用檢視/報表範本/元件", "後端檔(.cs)", "CSS/JS/TS", "SQL/資料模型", "設定/圖片/其他", "異動檔案總數", "新增行數", "刪除行數", "技術", "路徑"];

    [Fact]
    public void 讀取Excel總覽_略過合計列()
    {
        var dir = TempDir();
        try
        {
            var path = MakeXlsx(dir, "總覽",
            [
                Header,
                ["範例系統A", "電商後台", "翻寫", "2024-01-05", "2024-06-30", "40", "12", "8", "20", "50", "0.4", "3", "15", "2", "4", "1", "60", "3000", "500", "C#、ASP.NET Core", @"D:\repo\甲\A"],
                ["範例系統B", "會員系統", "既有系統修改", "45300", "2024-09-01", "10", "1", "5", "6", "30", "0.2", "0", "4", "1", "0", "0", "12", "400", "100", "jQuery", @"D:\repo\甲\B"],
                ["合計", "", "", "", "", "50", "13", "13", "26", "80", "", "3", "19", "3", "4", "1", "72", "3400", "600", "", ""],
            ]);
            var s = WorkStatsFile.Load(path);

            Assert.Equal(2, s.Projects.Count);
            Assert.Equal(2, s.Totals.Projects);
            Assert.Equal(50, s.Totals.Commits);
            Assert.Equal(13, s.Totals.NewPages);
            Assert.Equal(72, s.Totals.Files);
            var a = s.Projects[0];
            Assert.Equal("電商後台", a.PublicName);
            Assert.Equal(@"D:\repo\甲\A", a.Key);
            Assert.Equal("2024-01-05", a.First);
            Assert.Equal(15, a.BackendFiles);
            Assert.Equal(["C#", "ASP.NET Core"], a.Tech);
            Assert.Equal("2024-01-09", s.Projects[1].First); // Excel 日期序號 45300
        }
        finally { Directory.Delete(dir, true); }
    }

    [Fact]
    public void 沒有總覽工作表時說明原因()
    {
        var dir = TempDir();
        try
        {
            var path = MakeXlsx(dir, "別的表", [Header]);
            var ex = Assert.Throws<IOException>(() => WorkStatsFile.Load(path));
            Assert.Contains("總覽", ex.Message);
        }
        finally { Directory.Delete(dir, true); }
    }

    [Fact]
    public void 讀取ReportJs的JSON()
    {
        var dir = TempDir();
        try
        {
            var path = Path.Combine(dir, "work-stats.json");
            File.WriteAllText(path, """
                { "generatedAt": "2025-01-01T00:00:00Z", "totals": { "projects": 1, "commits": 9 },
                  "projects": [ { "key": "x", "name": "範例", "publicName": "範例系統", "commits": 9, "tech": ["Vue"] } ] }
                """);
            var s = WorkStatsFile.Load(path);
            Assert.Equal("範例系統", Assert.Single(s.Projects).PublicName);
            Assert.Equal(9, s.Totals.Commits);
        }
        finally { Directory.Delete(dir, true); }
    }

    [Fact]
    public void 不支援的副檔名()
    {
        var dir = TempDir();
        try
        {
            var path = Path.Combine(dir, "stats.csv");
            File.WriteAllText(path, "a,b");
            Assert.Throws<IOException>(() => WorkStatsFile.Load(path));
        }
        finally { Directory.Delete(dir, true); }
    }
}
