using System.Text.Json;
using System.Text.RegularExpressions;
using ResumeSiteBuilder.Models;

namespace ResumeSiteBuilder.Services;

/// <summary>
/// data/ 資料夾 = 私人區（不部署）：
///   profile.json   履歷結構化資料（唯一資料來源，後台編輯的就是它）
///   private.json   投遞版 PDF 用的手機 / Email
///   site.json      目前使用的網頁版型與 PDF 模板
///   backups/       每次內容變更前自動備份 profile.json（保留最近 30 份）
///   resume-apply.pdf  投遞版 PDF
/// output/ 資料夾 = 公開區（index.html、resume.pdf、photo.*）
/// </summary>
public sealed class ProfileStore(string dataDir, string outputDir)
{
    private const int MaxBackups = 30;
    private static readonly Regex BackupName = new(@"^profile-\d{8}-\d{6}\.json$", RegexOptions.Compiled);

    public string DataDir => dataDir;
    public string ProfilePath => Path.Combine(dataDir, "profile.json");
    private string PrivatePath => Path.Combine(dataDir, "private.json");
    private string SitePath => Path.Combine(dataDir, "site.json");
    private string BackupDir => Path.Combine(dataDir, "backups");

    public ResumeProfile? LoadProfile()
    {
        var path = File.Exists(ProfilePath) ? ProfilePath : Path.Combine(outputDir, "profile.json"); // 舊版輸出位置
        if (!File.Exists(path)) return null;
        var p = JsonSerializer.Deserialize<ResumeProfile>(File.ReadAllText(path), ResumeJson.ReadOptions);
        p?.Normalize();
        return p;
    }

    /// <summary>儲存；內容有變更時先備份舊檔。</summary>
    public void SaveProfile(ResumeProfile profile)
    {
        Directory.CreateDirectory(dataDir);
        var json = JsonSerializer.Serialize(profile, ResumeJson.WriteOptions);
        if (File.Exists(ProfilePath))
        {
            var old = File.ReadAllText(ProfilePath);
            if (old == json) return;
            Directory.CreateDirectory(BackupDir);
            File.WriteAllText(Path.Combine(BackupDir, $"profile-{DateTime.Now:yyyyMMdd-HHmmss}.json"), old);
            foreach (var extra in ListBackups().Skip(MaxBackups)) File.Delete(Path.Combine(BackupDir, extra));
        }
        File.WriteAllText(ProfilePath, json);
    }

    public PrivateContact LoadPrivate()
    {
        if (!File.Exists(PrivatePath)) return new PrivateContact();
        var p = JsonSerializer.Deserialize<PrivateContact>(File.ReadAllText(PrivatePath), ResumeJson.ReadOptions) ?? new PrivateContact();
        p.Normalize();
        return p;
    }

    public void SavePrivate(PrivateContact contact)
    {
        Directory.CreateDirectory(dataDir);
        contact.Normalize();
        File.WriteAllText(PrivatePath, JsonSerializer.Serialize(contact, ResumeJson.WriteOptions));
    }

    public string? LoadTemplateName() => LoadSite().GetValueOrDefault("template");
    public void SaveTemplateName(string name) => SaveSite("template", name);
    public string? LoadPdfTemplateName() => LoadSite().GetValueOrDefault("pdfTemplate");
    public void SavePdfTemplateName(string name) => SaveSite("pdfTemplate", name);

    private Dictionary<string, string?> LoadSite()
        => File.Exists(SitePath) ? JsonSerializer.Deserialize<Dictionary<string, string?>>(File.ReadAllText(SitePath)) ?? new() : new();

    private void SaveSite(string key, string value)
    {
        var site = LoadSite();
        site[key] = value;
        Directory.CreateDirectory(dataDir);
        File.WriteAllText(SitePath, JsonSerializer.Serialize(site, ResumeJson.WriteOptions));
    }

    /// <summary>新到舊排序</summary>
    public List<string> ListBackups()
        => Directory.Exists(BackupDir)
            ? Directory.GetFiles(BackupDir).Select(Path.GetFileName).OfType<string>().Where(n => BackupName.IsMatch(n)).OrderByDescending(n => n).ToList()
            : new List<string>();

    public ResumeProfile? LoadBackup(string name)
    {
        if (!BackupName.IsMatch(name)) return null; // 防止路徑穿越
        var path = Path.Combine(BackupDir, name);
        if (!File.Exists(path)) return null;
        var p = JsonSerializer.Deserialize<ResumeProfile>(File.ReadAllText(path), ResumeJson.ReadOptions);
        p?.Normalize();
        return p;
    }
}
