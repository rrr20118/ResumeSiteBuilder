namespace ResumeSiteBuilder.Tests;

public class WorkDocsTests
{
    private static string TempDir() => Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "wdt-" + Guid.NewGuid().ToString("N"))).FullName;

    private const string Migration = """
        # Migration Plan
        # 7. Feature Migration Status

        | Feature | Coding | Status |
        | ------- | ------ | ------ |
        | 首頁 index.asp → Pages/Index | ✅ | COMPLETED |
        | 清單 list.asp → Pages/List | ✅ | NEEDS HUMAN REVIEW |
        | 報表 report.asp → Pages/Report | ✅ | 完成，待人工驗收 |
        | 匯出 export.asp | ⬜ | NOT STARTED |
        | 不翻寫：old_tool.asp | — | 不翻寫 |
        | 修正：清單頁打不開 | ✅ | COMPLETED |
        | 版面改寫：首頁 | ✅ | COMPLETED |

        # 8. Next
        | Something | X | COMPLETED |
        """;

    private const string Issues = """
        # 問題清單
        | ID | 問題 | 狀態 |
        |---|---|---|
        | ISS-001 ★ | 範例問題一 | KEEP |
        | ISS-002 | 範例問題二 | FIX |
        | ISS-002 | 重複列 | FIX |
        ## 新增紀錄
        | XY-7 | 子系統的問題 | KEEP |
        """;

    private const string Security = """
        # 弱點掃描
        ## 摘要
        | 嚴重度 | 件數 |
        |---|---|
        | 低 | 2 |
        | 高 | 3 |
        | 資訊 | 1 |
        ## 發現清單
        | 高 | 99 |
        """;

    [Fact]
    public void 讀出翻寫功能數_問題數_弱點數()
    {
        var dir = TempDir();
        try
        {
            var docs = Directory.CreateDirectory(Path.Combine(dir, "sys", "docs")).FullName;
            File.WriteAllText(Path.Combine(docs, "Migration-Plan.md"), Migration);
            File.WriteAllText(Path.Combine(docs, "Issues.md"), Issues);
            File.WriteAllText(Path.Combine(docs, "Security-Scan.md"), Security);
            File.WriteAllText(Path.Combine(docs, "Issues.bak_20260101.md"), Issues);   // 備份不算

            var f = WorkScanner.ReadDocs(dir, ["sys"], "sys");
            Assert.Equal(4, f.FeaturesTotal);    // 不翻寫、修正、版面改寫不算；下一節的表格不算
            Assert.Equal(3, f.FeaturesBuilt);
            Assert.Equal(3, f.Issues);           // ISS-001、ISS-002、XY-7（重複不算）
            Assert.Equal(6, f.SecurityTotal);    // 只算「摘要」那一節
            Assert.Equal(["高", "低", "資訊"], f.Security.Keys);
            Assert.Equal("文件：翻寫進度表 4 項功能，已寫好 3 項（含待驗收）；盤點舊系統問題 3 項；弱點檢測發現 6 項（高 3、低 2、資訊 1）", f.Summary);
        }
        finally { Directory.Delete(dir, true); }
    }

    [Fact]
    public void 子系統與上層資料夾的文件都會加總()
    {
        var dir = TempDir();
        try
        {
            foreach (var d in new[] { "grp/docs", "grp/sub/docs" })
                File.WriteAllText(Path.Combine(Directory.CreateDirectory(Path.Combine(dir, d)).FullName, "Security-Scan.md"), Security);
            var f = WorkScanner.ReadDocs(dir, ["grp/main", "grp/sub"], "grp");
            Assert.Equal(12, f.SecurityTotal);
            Assert.Equal("", WorkScanner.ReadDocs(null, ["grp/sub"], "grp").Summary);   // 沒有專案資料夾（在家用統計檔）就沒有
        }
        finally { Directory.Delete(dir, true); }
    }

    [Fact]
    public void 效能實測只抓改善前後的時間_設定值變更不算()
    {
        var lines = new[]
        {
            "- 實測：首頁第一次載入 8,531 ms → 295 ms，約 29 倍",
            "| D1 | 舊系統跑一次 9 分鐘（會查詢逾時），新頁面約 0.8 秒 | 完成 |",
            "- Session IdleTimeout 60 分鐘 → 8 小時",
            "- 登入閒置逾時 60 分鐘改 8 小時",
            "- 報表查詢約 3 秒",
            "- [ ] 清單載入 2 秒 → 1 秒（待測）",
        };
        var found = WorkDocs.FindEvidence(lines).ToList();
        Assert.Equal(["實測：首頁第一次載入 8,531 ms → 295 ms，約 29 倍", "舊系統跑一次 9 分鐘（會查詢逾時），新頁面約 0.8 秒"], found);
    }

    [Fact]
    public void 文件數字會進摘要_效能實測不會()
    {
        var g = new WorkGroup
        {
            PublicName = "範例系統", Types = ["翻寫"], Period = "2024/1~2024/6", Commits = 5, NewPages = 3,
            Docs = new DocFacts { Issues = 12, Evidence = ["範例：查詢 5 秒 → 1 秒"] },
        };
        Assert.Contains("盤點舊系統問題 12 項", g.Summary);
        Assert.DoesNotContain("5 秒", g.Summary);
    }
}

public class DocOverClaimTests
{
    [Fact]
    public void 把發現的弱點寫成已修正會被擋下()
    {
        var docs = new DocFacts { Issues = 40, Security = new() { ["高"] = 3, ["低"] = 9 } };
        Assert.Single(WorkScanner.DocOverClaims(docs, ["完成 12 項弱點之分析與修正"]));
        Assert.Single(WorkScanner.DocOverClaims(docs, ["解決舊系統問題 40 項"]));
        Assert.Single(WorkScanner.DocOverClaims(docs, ["弱點檢測發現 12 項風險，進行追蹤與處置"]));
        Assert.Single(WorkScanner.DocOverClaims(docs, ["文件記錄已寫好 5 項功能"]));
        Assert.Empty(WorkScanner.DocOverClaims(docs, ["完成弱點檢測，找出 12 項風險（高風險 3 項）", "盤點舊系統問題 40 項", "修正 3 個頁面"]));
    }
}

public class WorkDocsNewProjectTests
{
    [Fact]
    public void 新開發專案_讀功能清單_架構決策_資料表()
    {
        var dir = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "wdn-" + Guid.NewGuid().ToString("N"))).FullName;
        try
        {
            var docs = Directory.CreateDirectory(Path.Combine(dir, "grp", "docs")).FullName;
            File.WriteAllText(Path.Combine(docs, "Feature-Plan.md"), """
                ## Phase 0
                | 項目 | 內容 | 狀態 | 備註 |
                |---|---|---|---|
                | F0-01 | 建立專案 | DONE | |
                | F0-02 | 共用元件 | IN PROGRESS（按鈕完成） | |
                | F0-03 | 匯出 | TODO | |

                ## Phase 1
                | 頁面 | 狀態 |
                |---|---|
                | 登入 | TODO |
                | 舊功能 | 取消 |
                """);
            File.WriteAllText(Path.Combine(docs, "Decisions.md"), """
                | 編號 | 決策 | 狀態 | 理由 |
                |---|---|---|---|
                | ADR-001 | 範例決策一 | ACCEPTED | 範例 |
                | ADR-002 | 範例決策二 | PROPOSED | 範例 |
                | ADR-003 | 範例決策三 | SUPERSEDED（→ ADR-004） | 範例 |
                | ADR-004 | 範例決策四 | ACCEPTED | 範例 |
                """);
            var sql = Directory.CreateDirectory(Path.Combine(docs, "sql")).FullName;
            File.WriteAllText(Path.Combine(sql, "001_Init.sql"), "CREATE TABLE [demo].[orders] (id int);\nCREATE TABLE demo.items (id int);");
            File.WriteAllText(Path.Combine(sql, "002_Fix.sql"), "DROP TABLE demo.items;\ncreate table demo.items (id int);\nCREATE TABLE #tmp (id int);");

            var f = WorkScanner.ReadDocs(dir, ["grp/web", "grp/db"], "grp");
            Assert.Equal((4, 1, 1), (f.PlanTotal, f.PlanDone, f.PlanDoing));   // 取消的不算
            Assert.Equal(2, f.Decisions);
            Assert.Equal(2, f.Tables);                                         // 重建的同一張表、暫存表不算
            Assert.Equal("文件：規劃功能清單 4 項；已採用的架構決策（ADR）2 項；資料庫腳本建立資料表 2 張", f.Summary);
        }
        finally { Directory.Delete(dir, true); }
    }
}

public class ImportedDocsTests
{
    [Fact]
    public void 在家匯入統計檔_用工具讀好的文件數字並合併子系統()
    {
        var dir = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "wdi-" + Guid.NewGuid().ToString("N"))).FullName;
        try
        {
            var path = Path.Combine(dir, "work-stats.json");
            File.WriteAllText(path, """
                { "totals": { "projects": 2, "commits": 5 },
                  "projects": [ { "key": "grp/main", "name": "主", "commits": 3 }, { "key": "grp/sub", "name": "子", "commits": 2 } ],
                  "docs": {
                    "grp": { "featuresTotal": 10, "featuresBuilt": 9, "issues": 20, "security": { "低": 2, "高": 1 }, "evidence": ["範例：查詢 5 秒 → 1 秒"] },
                    "grp/sub": { "featuresTotal": 3, "featuresBuilt": 3, "decisions": 4, "security": { "高": 2 }, "evidence": ["範例：查詢 5 秒 → 1 秒", "範例：首頁 900 ms → 90 ms"] },
                    "other": { "issues": 99 }
                  } }
                """);
            var s = WorkStatsFile.Load(path);
            var f = WorkScanner.ReadDocs(null, ["grp/main", "grp/sub"], "grp", s.Docs);
            Assert.Equal((13, 12, 20, 4), (f.FeaturesTotal, f.FeaturesBuilt, f.Issues, f.Decisions));   // other 不屬於這個專案
            Assert.Equal(["高", "低"], f.Security.Keys);
            Assert.Equal(3, f.Security["高"]);
            Assert.Equal(2, f.Evidence.Count);                                                          // 重複的只留一筆
        }
        finally { Directory.Delete(dir, true); }
    }
}

public class WorkDocsVerifyTests
{
    [Fact]
    public void 查詢次數變少_新舊時間反過來寫_都算實測_業務規則的箭頭不算()
    {
        var found = WorkDocs.FindEvidence(
        [
            "- 範例表 5 次整表掃描→1 次，範例檔 13→3 次",
            "- 改為批次（看全部 1,000 人：新版 2 次查詢約 1.5 秒，逐人查詢約 20 秒）",
            "| 範例刪除 | 到課確認 1 → 2、請假 → 刪除 |",
            "- 狀態 3 次 → 4 次提醒",
        ]).ToList();
        Assert.Equal(2, found.Count);
        Assert.StartsWith("範例表 5 次整表掃描", found[0]);
        Assert.StartsWith("改為批次", found[1]);
    }

    [Fact]
    public void 比對驗證算次數_原句接在實測後面()
    {
        var dir = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "wdv-" + Guid.NewGuid().ToString("N"))).FullName;
        try
        {
            var docs = Directory.CreateDirectory(Path.Combine(dir, "sys", "docs")).FullName;
            File.WriteAllText(Path.Combine(docs, "Migration-Plan.md"), """
                - 範例：與舊程式比對 133 組 8,182 列 0 差異
                - 範例：比對新舊演算法 192 次（98 次有提醒）結果完全一致
                - 範例：與舊程式比對 133 組 8,182 列 0 差異
                - 範例：比對結果有 3 組不同
                - 範例：首頁 900 ms → 90 ms
                """);
            var f = WorkScanner.ReadDocs(dir, ["sys"], "sys");
            Assert.Equal(2, f.Verifications);   // 重複的只算一次，有差異的不算
            Assert.Equal(["範例：首頁 900 ms → 90 ms", "範例：與舊程式比對 133 組 8,182 列 0 差異", "範例：比對新舊演算法 192 次（98 次有提醒）結果完全一致"], f.Evidence);
            Assert.Contains("新舊程式比對驗證 2 次", f.Summary);
        }
        finally { Directory.Delete(dir, true); }
    }
}
