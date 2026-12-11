using System.Text;
using System.Text.RegularExpressions;

namespace ResumeSiteBuilder.Services;

/// <summary>
/// 從專案文件（docs/*.md、docs/sql/*.sql）在本機整理出來的成果。
/// 數字（功能數、問題數、弱點數）只有數量、不含內容，會跟統計一起送給 AI；
/// 效能實測、查詢優化、新舊比對驗證的原句（Evidence）含單位、主機等資訊，只留在本機給本人參考，不送給 AI。
/// </summary>
public sealed class DocFacts
{
    /// <summary>Migration-Plan 進度表：要翻寫的功能數（不含「不翻寫」）</summary>
    public int FeaturesTotal { get; set; }
    /// <summary>其中已寫好（完成、待人工驗收、待審）的功能數</summary>
    public int FeaturesBuilt { get; set; }
    /// <summary>Issues.md 盤點的舊系統問題數</summary>
    public int Issues { get; set; }
    /// <summary>Security-Scan.md 摘要：嚴重度 → 件數</summary>
    public Dictionary<string, int> Security { get; set; } = new();
    /// <summary>Feature-Plan 功能清單（新開發）：項目數、已完成、進行中</summary>
    public int PlanTotal { get; set; }
    public int PlanDone { get; set; }
    public int PlanDoing { get; set; }
    /// <summary>Decisions.md 已採用的架構決策（ADR，ACCEPTED）</summary>
    public int Decisions { get; set; }
    /// <summary>docs/sql 的 CREATE TABLE（不重複）</summary>
    public int Tables { get; set; }
    /// <summary>新舊程式比對驗證的次數（同一句有「比對／驗證 N 組…0 差異／完全一致」）</summary>
    public int Verifications { get; set; }
    /// <summary>效能實測、查詢優化（改善前 → 改善後）與比對驗證的原句，只在本機顯示</summary>
    public List<string> Evidence { get; set; } = new();

    public int SecurityTotal => Security.Values.Sum();

    /// <summary>合併同一個專案各資料夾的數字（統計工具是一個資料夾一筆）</summary>
    public static DocFacts Merge(IEnumerable<DocFacts> parts)
    {
        var m = new DocFacts();
        foreach (var p in parts)
        {
            m.FeaturesTotal += p.FeaturesTotal; m.FeaturesBuilt += p.FeaturesBuilt;
            m.PlanTotal += p.PlanTotal; m.PlanDone += p.PlanDone; m.PlanDoing += p.PlanDoing;
            m.Decisions += p.Decisions; m.Tables += p.Tables; m.Issues += p.Issues; m.Verifications += p.Verifications;
            foreach (var (k, v) in p.Security ?? new()) m.Security[k] = m.Security.GetValueOrDefault(k) + v;
            m.Evidence.AddRange(p.Evidence ?? new());
        }
        m.Evidence = m.Evidence.Distinct().Take(WorkDocs.MaxEvidence).ToList();
        m.Security = m.Security.OrderBy(s => Array.IndexOf(["高", "中", "低", "資訊"], s.Key) is var i && i < 0 ? 99 : i).ToDictionary(s => s.Key, s => s.Value);
        return m;
    }
    public bool HasNumbers => Summary != "";

    /// <summary>送給 AI 的一段摘要：只有數字</summary>
    public string Summary
    {
        get
        {
            var parts = new List<string>();
            if (FeaturesTotal > 0) parts.Add($"翻寫進度表 {FeaturesTotal} 項功能，已寫好 {FeaturesBuilt} 項（含待驗收）");
            if (PlanTotal > 0) parts.Add($"規劃功能清單 {PlanTotal} 項");   // 完成數常沒更新、比實際少，不給 AI
            if (Decisions > 0) parts.Add($"已採用的架構決策（ADR）{Decisions} 項");
            if (Tables > 0) parts.Add($"資料庫腳本建立資料表 {Tables} 張");
            if (Issues > 0) parts.Add($"盤點舊系統問題 {Issues} 項");
            if (Verifications > 0) parts.Add($"新舊程式比對驗證 {Verifications} 次，結果皆 0 差異或完全一致");
            if (SecurityTotal > 0)
                parts.Add($"弱點檢測發現 {SecurityTotal} 項（{string.Join("、", Security.Select(s => $"{s.Key} {s.Value}"))}）");
            return parts.Count == 0 ? "" : "文件：" + string.Join("；", parts);
        }
    }
}

public static class WorkDocs
{
    public const int MaxEvidence = 20;
    private static readonly string[] SeverityOrder = ["高", "中", "低", "資訊"];

    /// <summary>資料夾本身與 docs/ 底下的 .md、docs/sql 的 .sql（略過 .bak_ 備份）</summary>
    public static List<string> FindFiles(IEnumerable<string> dirs)
    {
        var files = new List<string>();
        foreach (var dir in dirs.Where(Directory.Exists))
        {
            foreach (var d in new[] { dir, Path.Combine(dir, "docs") }.Where(Directory.Exists))
                files.AddRange(Directory.EnumerateFiles(d, "*.md", SearchOption.TopDirectoryOnly)
                    .Where(f => !Path.GetFileName(f).Contains(".bak", StringComparison.OrdinalIgnoreCase)));
            var sql = Path.Combine(dir, "docs", "sql");
            if (Directory.Exists(sql)) files.AddRange(Directory.EnumerateFiles(sql, "*.sql", SearchOption.TopDirectoryOnly));
        }
        return files.Select(Path.GetFullPath).Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(f => f, StringComparer.Ordinal).ToList();
    }

    public static DocFacts Read(IEnumerable<string> files)
    {
        var facts = new DocFacts();
        var evidence = new List<string>();
        var verified = new List<string>();
        var tables = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var file in files)
        {
            string[] lines;
            try { lines = File.ReadAllLines(file, Encoding.UTF8); } catch (IOException) { continue; } catch (UnauthorizedAccessException) { continue; }
            var name = Path.GetFileNameWithoutExtension(file);
            if (file.EndsWith(".sql", StringComparison.OrdinalIgnoreCase))
            {
                foreach (Match m in CreateTable.Matches(string.Join('\n', lines))) tables.Add(m.Groups[1].Value.Replace("[", "").Replace("]", ""));
                continue;
            }
            if (name.Equals("Feature-Plan", StringComparison.OrdinalIgnoreCase) || name == "功能清單") ReadPlan(lines, facts);
            else if (name.Equals("Decisions", StringComparison.OrdinalIgnoreCase)) facts.Decisions += CountAccepted(lines);
            else if (name.Equals("Migration-Plan", StringComparison.OrdinalIgnoreCase)) ReadMigration(lines, facts);
            else if (name.Equals("Issues", StringComparison.OrdinalIgnoreCase)) facts.Issues += CountIds(lines);
            else if (name.Equals("Security-Scan", StringComparison.OrdinalIgnoreCase)) ReadSecurity(lines, facts);
            evidence.AddRange(FindEvidence(lines));
            verified.AddRange(FindVerifications(lines));
        }
        verified = verified.Distinct().ToList();
        facts.Verifications = verified.Count;
        // 改善前後的數字排前面，比對驗證接在後面
        facts.Evidence = evidence.Distinct().Concat(verified).Take(MaxEvidence).ToList();
        facts.Tables = tables.Count;
        facts.Security = facts.Security.OrderBy(s => Array.IndexOf(SeverityOrder, s.Key) is var i && i < 0 ? 99 : i)
            .ToDictionary(s => s.Key, s => s.Value);
        return facts;
    }

    // ── Migration-Plan：「Feature Migration Status」那一節的表格，最後一欄是狀態 ──
    private static readonly Regex Heading = new(@"^(#+)\s", RegexOptions.Compiled);
    private static readonly Regex StatusHeading = new(@"^#+\s.*(Migration Status|翻寫進度)", RegexOptions.Compiled | RegexOptions.IgnoreCase);
    private static readonly Regex Built = new("COMPLETED|REVIEW|DONE|完成|驗收|待審", RegexOptions.Compiled | RegexOptions.IgnoreCase);

    private static void ReadMigration(string[] lines, DocFacts facts)
    {
        var start = Array.FindIndex(lines, l => StatusHeading.IsMatch(l));
        if (start < 0) return;
        var level = Heading.Match(lines[start]).Groups[1].Length;
        var header = true;
        for (var i = start + 1; i < lines.Length; i++)
        {
            var h = Heading.Match(lines[i]);
            if (h.Success && h.Groups[1].Length <= level) break;
            var line = lines[i].Trim();
            if (!line.StartsWith('|')) continue;
            if (header) { header = false; continue; }                          // 表頭
            if (Regex.IsMatch(line, @"^\|[\s:\-|]+\|?$")) continue;            // 分隔線
            var cells = line.Trim('|').Split('|').Select(c => c.Trim()).ToArray();
            var status = cells[^1];
            // 不翻寫的、修正與版面調整不算一項功能
            if (status.Contains("不翻寫") || Regex.IsMatch(cells[0], @"^(不翻寫|修正|補|版面|改\s)")) continue;
            facts.FeaturesTotal++;
            if (Built.IsMatch(status)) facts.FeaturesBuilt++;
        }
    }

    // ── Feature-Plan：每個表格找「狀態／Status」欄 ──
    private static readonly Regex Separator = new(@"^\|[\s:\-|]+\|?$", RegexOptions.Compiled);
    private static string[] Cells(string line) => line.Trim().Trim('|').Split('|').Select(c => c.Trim()).ToArray();

    private static void ReadPlan(string[] lines, DocFacts facts)
    {
        var col = -1;
        for (var i = 0; i < lines.Length; i++)
        {
            var line = lines[i].Trim();
            if (!line.StartsWith('|')) { col = -1; continue; }
            if (i + 1 < lines.Length && Separator.IsMatch(lines[i + 1].Trim()))
            {
                col = Array.FindIndex(Cells(line), c => c is "狀態" or "進度" || c.Equals("Status", StringComparison.OrdinalIgnoreCase));
                i++;   // 跳過分隔線
                continue;
            }
            var cells = Cells(line);
            if (col < 0 || col >= cells.Length) continue;
            var status = cells[col].ToUpperInvariant();
            if (Regex.IsMatch(status, "^(取消|不做|N/A|CANCEL)")) continue;
            facts.PlanTotal++;
            if (Regex.IsMatch(status, "^(DONE|COMPLETED|完成|已完成)")) facts.PlanDone++;
            else if (Regex.IsMatch(status, "^(IN PROGRESS|DOING|進行中)")) facts.PlanDoing++;
        }
    }

    // ── Decisions：狀態是 ACCEPTED 的 ADR ──
    private static readonly Regex AdrRow = new(@"^\|\s*(ADR-\d+)\s*\|[^|]*\|\s*(ACCEPTED|已採用|採用)", RegexOptions.Compiled | RegexOptions.IgnoreCase);
    private static int CountAccepted(string[] lines)
        => lines.Select(l => AdrRow.Match(l.Trim())).Where(m => m.Success).Select(m => m.Groups[1].Value).Distinct().Count();

    private static readonly Regex CreateTable = new(@"CREATE\s+TABLE\s+(?:IF\s+NOT\s+EXISTS\s+)?([\[\]\w.]+)", RegexOptions.Compiled | RegexOptions.IgnoreCase);

    // ── Issues：表格第一欄的編號（ISS-001、FC-12…），不重複計 ──
    private static readonly Regex IdCell = new(@"^\|\s*([A-Z]{1,6}-\d+)", RegexOptions.Compiled);
    private static int CountIds(string[] lines)
        => lines.Select(l => IdCell.Match(l)).Where(m => m.Success).Select(m => m.Groups[1].Value).Distinct().Count();

    // ── Security-Scan：「摘要」裡的「| 高 | 8 |」──
    private static readonly Regex SeverityRow = new(@"^\|\s*(高|中|低|資訊)\s*\|\s*(\d+)\s*\|", RegexOptions.Compiled);
    private static void ReadSecurity(string[] lines, DocFacts facts)
    {
        var start = Array.FindIndex(lines, l => Regex.IsMatch(l, @"^#+\s*摘要"));
        if (start < 0) return;
        for (var i = start + 1; i < lines.Length && !Heading.IsMatch(lines[i]); i++)
        {
            var m = SeverityRow.Match(lines[i].Trim());
            if (!m.Success) continue;
            var key = m.Groups[1].Value;
            facts.Security[key] = facts.Security.GetValueOrDefault(key) + int.Parse(m.Groups[2].Value);
        }
    }

    // ── 效能實測：同一句裡有「改善前時間 → 改善後時間」「舊…時間…新…時間」或「新…時間…舊／逐筆…時間」──
    private const string Time = @"\d[\d,]*(?:\.\d+)?(?:\s*[～~\-]\s*\d[\d,]*(?:\.\d+)?)?\s*(?:秒|分鐘|毫秒|ms|小時)";
    private static readonly Regex Improve = new(
        Time + @".{0,40}?(?:→|->|⇒|降到|降為|縮短為|縮短到|變成).{0,20}?" + Time + "|舊.{0,60}?" + Time + ".{0,40}?新.{0,20}?" + Time
        + "|新.{0,30}?" + Time + ".{0,40}?(?:舊|逐|原本|原來).{0,30}?" + Time,
        RegexOptions.Compiled | RegexOptions.IgnoreCase);
    // 設定值的變更（逾時 60 分鐘 → 8 小時）不是效能改善
    private static readonly Regex Setting = new(@"timeout|lifetime|逾時|逾期|閒置|有效期", RegexOptions.Compiled | RegexOptions.IgnoreCase);

    // 查詢優化：「5 次 → 1 次」這種次數變少，而且是查詢、掃描這類動作（業務規則的「1 → 2」不算）
    private static readonly Regex QueryCount = new(@"\d[\d,]*\s*次.{0,12}?(?:→|->|⇒|降到|降為|減為|減少到|改為|變成)\s*\d[\d,]*", RegexOptions.Compiled);
    private static readonly Regex QueryWord = new(@"查詢|掃描|往返|讀取|呼叫|連線|query|SQL", RegexOptions.Compiled | RegexOptions.IgnoreCase);

    // 比對驗證：「比對／驗證 … N 組／列／次 … 0 差異／完全一致」
    private static readonly Regex Verify = new(
        @"(?:比對|驗證|核對).{0,40}?\d[\d,]*\s*(?:組|列|行|次|筆|個|頁|位|情境|種).{0,40}?(?:0\s*(?:筆)?(?:差異|不同|錯誤|失敗)|完全一致|全部一致|皆一致|完全相符|皆相符)",
        RegexOptions.Compiled);

    /// <summary>文件拆成一句一句（表格欄、句號、分號、★ 都算分隔），去掉 Markdown 符號</summary>
    private static IEnumerable<string> Segments(IEnumerable<string> lines)
    {
        foreach (var raw in lines)
            foreach (var part in raw.Replace("**", "").Replace("`", "").Split('|', '。', '；', '★'))
            {
                var seg = part.Trim().TrimStart('-', '*', '>', '#', ' ').Trim();
                if (seg.Length >= 8 && !seg.StartsWith('[')) yield return seg;   // [ ] 是還沒做的待辦
            }
    }

    private static string Short(string seg) => seg.Length > 120 ? seg[..120] + "…" : seg;

    /// <summary>效能實測與查詢優化：改善前 → 改善後</summary>
    public static IEnumerable<string> FindEvidence(IEnumerable<string> lines)
    {
        foreach (var seg in Segments(lines))
        {
            var time = Improve.IsMatch(seg) && !(Setting.IsMatch(seg) && !Regex.IsMatch(seg, "效能|載入|查詢|跑一次"));
            var query = QueryCount.IsMatch(seg) && QueryWord.IsMatch(seg);
            if (time || query) yield return Short(seg);
        }
    }

    /// <summary>新舊程式比對驗證</summary>
    public static IEnumerable<string> FindVerifications(IEnumerable<string> lines)
        => Segments(lines).Where(s => Verify.IsMatch(s) && !Improve.IsMatch(s)).Select(Short);
}
