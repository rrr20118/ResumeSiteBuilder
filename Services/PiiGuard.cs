using System.Collections;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using ResumeSiteBuilder.Models;

namespace ResumeSiteBuilder.Services;

public enum PrivacyMode { Mask, Warn, Strict }

/// <summary>單筆個資發現。Masked 為遮罩後的值 —— 原始值永遠不會被印到主控台或寫入任何檔案。</summary>
public sealed record PiiFinding(string Kind, string Masked, string Location, string Action);

/// <summary>
/// 個資安全檢查：偵測台灣手機號碼與身分證 / 居留證字號，依模式遮罩、警告或阻擋。
/// 用在三個關卡：送出給 LLM 前的原文、LLM 產出的結構化資料、最終 HTML。
/// </summary>
public sealed class PiiGuard
{
    private sealed record Rule(string Kind, Regex Pattern, Func<string, string> Masker);

    private static readonly Rule[] Rules =
    [
        // 09xx-xxx-xxx、09xxxxxxxx、0912 345 678、+886-912-345-678、+886912345678
        new("台灣手機號碼",
            new Regex(@"(?<!\d)(?:\+886[\s-]?|0)9\d{2}[\s-]?\d{3}[\s-]?\d{3}(?!\d)", RegexOptions.Compiled),
            MaskMobile),
        // 身分證字號 A123456789；新式統一證號（居留證）第二碼 8/9
        new("身分證/居留證字號",
            new Regex(@"(?<![A-Za-z0-9])[A-Z][1289]\d{8}(?![A-Za-z0-9])", RegexOptions.Compiled),
            MaskId),
    ];

    public static PrivacyMode ParseMode(string? value) => (value ?? "mask").Trim().ToLowerInvariant() switch
    {
        "warn" or "warning" => PrivacyMode.Warn,
        "strict" or "block" => PrivacyMode.Strict,
        _ => PrivacyMode.Mask,
    };

    /// <summary>取出原文中第一支手機號碼（只在本機使用：存進 data/private.json 給投遞版 PDF，不會送給 AI）。</summary>
    public static string? FindFirstMobile(string text)
    {
        var m = Rules[0].Pattern.Match(text);
        return m.Success ? m.Value : null;
    }

    public static bool ContainsPii(string? text)
        => !string.IsNullOrEmpty(text) && Rules.Any(r => r.Pattern.IsMatch(text));

    /// <summary>只掃描不修改。location 會附上行號。</summary>
    public List<PiiFinding> Scan(string text, string location, string action = "僅警告")
    {
        var findings = new List<PiiFinding>();
        foreach (var rule in Rules)
            foreach (Match m in rule.Pattern.Matches(text))
                findings.Add(new PiiFinding(rule.Kind, rule.Masker(m.Value), WithLine(text, m.Index, location), action));
        return findings;
    }

    /// <summary>遮罩文字中的所有個資，並把結果加入 findings。</summary>
    public string MaskText(string text, string location, List<PiiFinding> findings, bool withLineNumber = true, Func<string, bool>? allow = null)
    {
        foreach (var rule in Rules)
        {
            var source = text;
            text = rule.Pattern.Replace(text, m =>
            {
                // 投遞版 PDF：只放行使用者自己填的手機（身分證字號永遠不放行）
                if (allow is not null && rule.Kind == "台灣手機號碼" && allow(m.Value)) return m.Value;
                var masked = rule.Masker(m.Value);
                findings.Add(new PiiFinding(rule.Kind, masked, withLineNumber ? WithLine(source, m.Index, location) : location, "已遮罩"));
                return masked;
            });
        }
        return text;
    }

    /// <summary>
    /// 走訪整個 ResumeProfile 的所有字串欄位。
    /// Mask：遮罩字串；含個資的聯絡連結（如 tel:09xx）整筆移除。Warn / Strict：只回報不修改。
    /// </summary>
    public List<PiiFinding> SanitizeProfile(ResumeProfile profile, PrivacyMode mode)
    {
        var findings = new List<PiiFinding>();
        var apply = mode == PrivacyMode.Mask;
        var reportAction = mode == PrivacyMode.Strict ? "已阻擋" : "僅警告";

        // 遮罩模式下，含個資的連結（例如 tel:09xx、wa.me/+886…）遮罩後也無法使用，直接整筆移除。
        // 警告 / 阻擋模式由下方 Walk 統一回報，避免重複計數。
        if (apply)
        {
            for (var i = profile.Links.Count - 1; i >= 0; i--)
            {
                var link = profile.Links[i];
                var combined = $"{link.Label} {link.Url}";
                if (!ContainsPii(combined)) continue;
                foreach (var f in Scan(combined, $"links[{i}]"))
                    findings.Add(f with { Location = $"links[{i}]", Action = "已移除整筆連結" });
                profile.Links.RemoveAt(i);
            }
        }

        Walk(profile, "", apply, reportAction, findings);
        return findings;
    }

    private void Walk(object node, string path, bool apply, string reportAction, List<PiiFinding> findings)
    {
        foreach (var prop in node.GetType().GetProperties(BindingFlags.Public | BindingFlags.Instance))
        {
            if (!prop.CanRead || prop.GetIndexParameters().Length > 0) continue;
            var name = path.Length == 0 ? Camel(prop.Name) : $"{path}.{Camel(prop.Name)}";
            switch (prop.GetValue(node))
            {
                case string s when prop.CanWrite:
                    prop.SetValue(node, Process(s, name, apply, reportAction, findings));
                    break;
                case List<string> list:
                    for (var i = 0; i < list.Count; i++) list[i] = Process(list[i], $"{name}[{i}]", apply, reportAction, findings);
                    break;
                case IEnumerable items and not string:
                    var idx = 0;
                    foreach (var item in items)
                    {
                        if (item is not null && IsModel(item.GetType())) Walk(item, $"{name}[{idx}]", apply, reportAction, findings);
                        idx++;
                    }
                    break;
                case { } child when IsModel(child.GetType()):
                    Walk(child, name, apply, reportAction, findings);
                    break;
            }
        }
    }

    private string Process(string value, string location, bool apply, string reportAction, List<PiiFinding> findings)
    {
        if (!ContainsPii(value)) return value;
        if (apply) return MaskText(value, location, findings, withLineNumber: false);
        findings.AddRange(Scan(value, location, reportAction).Select(f => f with { Location = location }));
        return value;
    }

    private static bool IsModel(Type t) => t.IsClass && t.Namespace == typeof(ResumeProfile).Namespace;
    private static string Camel(string s) => s.Length == 0 ? s : char.ToLowerInvariant(s[0]) + s[1..];

    private static string WithLine(string text, int index, string location)
    {
        var line = 1;
        for (var i = 0; i < index && i < text.Length; i++) if (text[i] == '\n') line++;
        return $"{location} 第 {line} 行";
    }

    /// <summary>0912-345-678 → 09**-***-678；+886-912-345-678 → +886-9**-***-678（保留分隔符號，只露出開頭與末 3 碼）</summary>
    private static string MaskMobile(string value)
    {
        var totalDigits = value.Count(char.IsDigit);
        var keepLeading = value.StartsWith('+') ? 4 : 2; // "8869" 或 "09"
        var sb = new StringBuilder(value.Length);
        var d = 0;
        foreach (var ch in value)
        {
            if (!char.IsDigit(ch)) { sb.Append(ch); continue; }
            sb.Append(d < keepLeading || d >= totalDigits - 3 ? ch : '*');
            d++;
        }
        return sb.ToString();
    }

    /// <summary>A123456789 → A*******89</summary>
    private static string MaskId(string value) => value[0] + new string('*', value.Length - 3) + value[^2..];
}
