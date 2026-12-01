using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using ResumeSiteBuilder.Models;

namespace ResumeSiteBuilder.Services;

public static class ResumeJson
{
    /// <summary>寬鬆讀取：容忍大小寫差異、尾逗號、註解、數字以字串表示（地端小模型常見）。</summary>
    public static readonly JsonSerializerOptions ReadOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        NumberHandling = JsonNumberHandling.AllowReadingFromString,
        AllowTrailingCommas = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
    };

    public static readonly JsonSerializerOptions WriteOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    public static readonly JsonSerializerOptions CompactOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    private static readonly Regex Fence = new(@"```(?:json|JSON)?\s*(.*?)```", RegexOptions.Singleline | RegexOptions.Compiled);
    private static readonly Regex Think = new(@"<think>.*?</think>", RegexOptions.Singleline | RegexOptions.Compiled);

    /// <summary>從模型輸出中取出 JSON 物件：移除推理標籤、程式碼區塊與前後說明文字。</summary>
    public static string ExtractJsonObject(string raw)
    {
        var text = Think.Replace(raw ?? "", "").Trim();
        var fence = Fence.Match(text);
        if (fence.Success) text = fence.Groups[1].Value.Trim();
        var start = text.IndexOf('{');
        var end = text.LastIndexOf('}');
        return start >= 0 && end > start ? text[start..(end + 1)] : text;
    }
}

public sealed record AttemptRecord(int Attempt, bool Success, IReadOnlyList<string> Errors, int? InputTokens, int? OutputTokens);

public sealed class ParseOutcome
{
    public bool Success => Profile is not null;
    public ResumeProfile? Profile { get; init; }
    public List<string> Warnings { get; init; } = new();
    public List<AttemptRecord> Attempts { get; init; } = new();
    public string? LastRawResponse { get; init; }
}

/// <summary>
/// 結構化解析 + 自我修正迴圈：
///   呼叫模型 → 取出 JSON → 反序列化 → 必填欄位驗證
///   失敗時把「模型原輸出 + 具體錯誤清單」加入對話回饋給模型重試，最多 MaxRetries 次。
/// </summary>
public sealed class ResumeParser(ILlmClient client, int maxRetries)
{
    public event Action<AttemptRecord>? AttemptCompleted;

    public async Task<ParseOutcome> ParseAsync(string resumeText, CancellationToken ct)
    {
        var messages = new List<ChatMessage> { new("user", ResumePrompts.BuildUserPrompt(resumeText)) };
        var attempts = new List<AttemptRecord>();
        var totalAttempts = Math.Max(0, maxRetries) + 1;
        string? lastRaw = null;

        for (var attempt = 1; attempt <= totalAttempts; attempt++)
        {
            var response = await client.CompleteAsync(ResumePrompts.SystemPrompt, messages, null, ct);
            lastRaw = response.Text;

            var result = ParseAndValidate(response.Text);
            var errors = result.Errors.ToList();
            if (response.Truncated)
                errors.Insert(0, "輸出因長度上限被截斷導致 JSON 不完整。請精簡文字（summary ≤150 字、background ≤120 字、每項成果一句），確保輸出完整的 JSON。");

            var record = new AttemptRecord(attempt, errors.Count == 0, errors, response.InputTokens, response.OutputTokens);
            attempts.Add(record);
            AttemptCompleted?.Invoke(record);

            if (errors.Count == 0)
            {
                result.Warnings.AddRange(NumberFidelityWarnings(result.Profile!, resumeText));
                return new ParseOutcome { Profile = result.Profile, Warnings = result.Warnings, Attempts = attempts, LastRawResponse = lastRaw };
            }

            if (attempt == totalAttempts) break;

            messages.Add(new ChatMessage("assistant", string.IsNullOrWhiteSpace(response.Text) ? "（空白回應）" : response.Text));
            messages.Add(new ChatMessage("user", ResumePrompts.BuildCorrectionPrompt(attempt, errors)));
        }

        return new ParseOutcome { Profile = null, Attempts = attempts, LastRawResponse = lastRaw };
    }

    private static readonly Regex NumberPattern = new(@"\d[\d,]*(?:\.\d+)?", RegexOptions.Compiled);

    /// <summary>
    /// 數字忠實度檢查：AI 輸出中出現、但原文找不到的數字（可能是模型自行換算或捏造的成果）。
    /// 只提示不重試 —— 在本機 CPU 上重試一次要好幾分鐘，交給使用者到後台確認更實際。
    /// </summary>
    public static List<string> NumberFidelityWarnings(ResumeProfile p, string source)
    {
        static string Norm(string n) => n.Replace(",", "");
        var known = NumberPattern.Matches(source).Select(m => Norm(m.Value)).ToHashSet();
        var texts = new List<(string Where, string Text)> { ("個人簡介", p.Basics.Summary), ("標語", p.Basics.Tagline) };
        foreach (var pr in p.Projects)
            texts.AddRange(pr.Achievements.Append(pr.Background).Select(t => ($"專案「{pr.Name}」", t)));
        foreach (var x in p.Experience)
            texts.AddRange(x.Highlights.Append(x.Summary).Select(t => ($"經歷「{x.Company}」", t)));

        var warnings = new List<string>();
        foreach (var (where, text) in texts)
        {
            var missing = NumberPattern.Matches(text ?? "").Select(m => Norm(m.Value)).Where(n => !known.Contains(n)).Distinct().ToList();
            if (missing.Count > 0)
                warnings.Add($"{where}：「{text}」中的數字 {string.Join("、", missing)} 在原文找不到，可能是 AI 自行換算或捏造，請到後台確認。");
        }
        return warnings;
    }

    public sealed record ValidatedResult(ResumeProfile? Profile, IReadOnlyList<string> Errors, List<string> Warnings);

    /// <summary>反序列化 + 正規化 + 驗證。也用於 --from-json。</summary>
    public static ValidatedResult ParseAndValidate(string raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
            return new(null, ["模型回傳空白內容，請輸出完整的 JSON 物件。"], new());

        var json = ResumeJson.ExtractJsonObject(raw);
        ResumeProfile? profile;
        try
        {
            profile = JsonSerializer.Deserialize<ResumeProfile>(json, ResumeJson.ReadOptions);
        }
        catch (JsonException ex)
        {
            var where = ex.Path is null ? "" : $"（位置：{ex.Path}，第 {ex.LineNumber + 1} 行）";
            return new(null, [$"JSON 無法解析{where}：{ex.Message}"], new());
        }

        if (profile is null)
            return new(null, ["JSON 內容為 null，請輸出一個 JSON 物件。"], new());

        profile.Normalize();
        var (errors, warnings) = ProfileValidator.Check(profile);
        return new(errors.Count == 0 ? profile : null, errors, warnings);
    }
}
