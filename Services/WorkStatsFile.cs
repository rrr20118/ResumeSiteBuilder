using System.Globalization;
using System.IO.Compression;
using System.Text.Json;
using System.Xml.Linq;
using ResumeSiteBuilder.Models;

namespace ResumeSiteBuilder.Services;

/// <summary>
/// 讀取現成的工作成果統計檔（沒有統計工具的電腦用，例如在家）：
///   - report.js --json 產生的 JSON
///   - report.js 產生的 Excel（工作成果_*.xlsx）：只讀「總覽」工作表的數字欄位，
///     與「文件成果」工作表（專案文件的數字與效能實測），
///     不讀「經歷素材」「Commit明細」等含 commit 說明的工作表
/// </summary>
public static class WorkStatsFile
{
    public static WorkStats Load(string path)
    {
        if (!File.Exists(path)) throw new IOException($"找不到統計檔：{path}");
        var stats = Path.GetExtension(path).ToLowerInvariant() switch
        {
            ".json" => LoadJson(path),
            ".xlsx" => LoadXlsx(path),
            _ => throw new IOException("統計檔只支援 .xlsx（工作成果_*.xlsx）或 .json（report.js --json）。"),
        };
        if (stats.Projects.Count == 0) throw new IOException($"統計檔裡沒有任何專案：{Path.GetFileName(path)}");
        return stats;
    }

    private static WorkStats LoadJson(string path)
    {
        try
        {
            return JsonSerializer.Deserialize<WorkStats>(File.ReadAllText(path), ResumeJson.ReadOptions)
                   ?? throw new IOException("統計檔是空的。");
        }
        catch (JsonException ex) { throw new IOException($"統計檔不是 report.js 產生的 JSON：{ex.Message}"); }
    }

    // ── Excel（.xlsx 就是 zip 裡的 XML，不需要額外套件）──────────────
    private static readonly XNamespace S = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
    private static readonly XNamespace R = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
    private static readonly XNamespace Pkg = "http://schemas.openxmlformats.org/package/2006/relationships";

    private static WorkStats LoadXlsx(string path)
    {
        List<Dictionary<string, string>> rows, docRows;
        try
        {
            using var zip = ZipFile.OpenRead(path);
            rows = ReadSheet(zip, "總覽");
            docRows = HasSheet(zip, "文件成果") ? ReadSheet(zip, "文件成果") : new();
        }
        catch (InvalidDataException) { throw new IOException($"無法開啟 Excel 檔（{Path.GetFileName(path)}），請確認不是損毀或加密的檔案。"); }

        var stats = new WorkStats { GeneratedAt = File.GetLastWriteTime(path) };
        foreach (var r in rows)
        {
            var name = Get(r, "專案");
            if (name == "" || name == "合計") continue;
            var repo = new WorkRepo
            {
                Name = name,
                Key = Get(r, "路徑") is { Length: > 0 } p ? p : name,
                PublicName = Get(r, "對外名稱"),
                Type = Get(r, "性質"),
                First = Date(Get(r, "起")),
                Last = Date(Get(r, "迄")),
                Commits = Int(Get(r, "實質 commit 數")),
                NewPages = Int(Get(r, "新增頁面")),
                ModifiedPages = Int(Get(r, "修改既有頁面")),
                ProjectPages = Int(Get(r, "專案現有頁面總數")),
                Partials = Int(Get(r, "共用檢視/報表範本/元件")),
                BackendFiles = Int(Get(r, "後端檔(.cs)")),
                DbFiles = Int(Get(r, "SQL/資料模型")),
                Tech = Get(r, "技術").Split('、', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList(),
            };
            stats.Projects.Add(repo);
            stats.Totals.Files += Int(Get(r, "異動檔案總數"));
            stats.Totals.Pages += Int(Get(r, "頁面合計"));
        }
        foreach (var r in docRows)
        {
            var dir = Get(r, "資料夾");
            if (dir == "") continue;
            var f = new DocFacts
            {
                FeaturesTotal = Int(Get(r, "翻寫功能")), FeaturesBuilt = Int(Get(r, "翻寫已寫好")),
                PlanTotal = Int(Get(r, "功能清單")), PlanDone = Int(Get(r, "功能清單完成")), PlanDoing = Int(Get(r, "功能清單進行中")),
                Decisions = Int(Get(r, "已採用 ADR")), Tables = Int(Get(r, "資料表")), Issues = Int(Get(r, "盤點問題")),
                Verifications = Int(Get(r, "比對驗證")),
                // 舊版報表的欄名是「效能實測（改善前 → 改善後）」
                Evidence = (Get(r, "實測與驗證（改善前 → 改善後、新舊比對）") is { Length: > 0 } ev ? ev : Get(r, "效能實測（改善前 → 改善後）")).Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList(),
            };
            foreach (var s in new[] { "高", "中", "低", "資訊" })
                if (Int(Get(r, "弱點-" + s)) is > 0 and var n) f.Security[s] = n;
            stats.Docs[dir] = f;
        }
        stats.Totals.Projects = stats.Projects.Count;
        stats.Totals.Commits = stats.Projects.Sum(p => p.Commits);
        stats.Totals.NewPages = stats.Projects.Sum(p => p.NewPages);
        stats.Totals.ModifiedPages = stats.Projects.Sum(p => p.ModifiedPages);
        return stats;
    }

    private static string Get(Dictionary<string, string> r, string col) => r.TryGetValue(col, out var v) ? v.Trim() : "";
    private static int Int(string s) => double.TryParse(s, NumberStyles.Any, CultureInfo.InvariantCulture, out var d) ? (int)Math.Round(d) : 0;

    /// <summary>日期可能是文字（2025-03-01）或 Excel 序號</summary>
    private static string Date(string s)
    {
        if (double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var d) && d > 20000 && d < 80000)
            return DateTime.FromOADate(d).ToString("yyyy-MM-dd");
        return s;
    }

    private static bool HasSheet(ZipArchive zip, string name)
        => zip.GetEntry("xl/workbook.xml") is { } e && XDocument.Load(e.Open()).Descendants(S + "sheet").Any(x => (string?)x.Attribute("name") == name);

    /// <summary>讀出指定工作表：第一列是標題，之後每列轉成「標題 → 值」</summary>
    private static List<Dictionary<string, string>> ReadSheet(ZipArchive zip, string sheetName)
    {
        XDocument Xml(string entry) => XDocument.Load((zip.GetEntry(entry) ?? throw new IOException($"Excel 檔缺少 {entry}")).Open());

        var sheet = Xml("xl/workbook.xml").Descendants(S + "sheet").FirstOrDefault(e => (string?)e.Attribute("name") == sheetName)
                    ?? throw new IOException($"Excel 檔裡沒有「{sheetName}」工作表，請用工作成果統計產生的 工作成果_*.xlsx。");
        var rid = (string?)sheet.Attribute(R + "id");
        var target = Xml("xl/_rels/workbook.xml.rels").Descendants(Pkg + "Relationship")
                         .FirstOrDefault(e => (string?)e.Attribute("Id") == rid)?.Attribute("Target")?.Value
                     ?? throw new IOException("Excel 檔格式不正確（找不到工作表）。");
        var sheetPath = target.StartsWith('/') ? target.TrimStart('/') : "xl/" + target;

        var shared = zip.GetEntry("xl/sharedStrings.xml") is null ? new List<string>()
            : Xml("xl/sharedStrings.xml").Root!.Elements(S + "si").Select(si => string.Concat(si.Descendants(S + "t").Select(t => t.Value))).ToList();

        string CellText(XElement c)
        {
            var t = (string?)c.Attribute("t");
            if (t == "inlineStr") return string.Concat(c.Descendants(S + "t").Select(x => x.Value));
            var v = c.Element(S + "v")?.Value ?? "";
            return t == "s" && int.TryParse(v, out var i) && i >= 0 && i < shared.Count ? shared[i] : v;
        }
        static string Column(string cellRef) => new(cellRef.TakeWhile(char.IsLetter).ToArray());

        var result = new List<Dictionary<string, string>>();
        Dictionary<string, string>? headers = null;   // 欄位字母 → 標題
        foreach (var row in Xml(sheetPath).Descendants(S + "row"))
        {
            var cells = row.Elements(S + "c").ToDictionary(c => Column((string?)c.Attribute("r") ?? ""), CellText);
            if (headers is null) { headers = cells.Where(kv => kv.Value.Trim() != "").ToDictionary(kv => kv.Key, kv => kv.Value.Trim()); continue; }
            result.Add(cells.Where(kv => headers.ContainsKey(kv.Key)).ToDictionary(kv => headers[kv.Key], kv => kv.Value));
        }
        return result;
    }
}
