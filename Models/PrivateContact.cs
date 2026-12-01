namespace ResumeSiteBuilder.Models;

/// <summary>
/// 只用於「投遞版 PDF」的私人聯絡資料，存在 data/private.json（不在 output/ 內，不會被部署）。
/// 網站與公開版 PDF 永遠不會使用這裡的資料。
/// </summary>
public sealed class PrivateContact
{
    public string Phone { get; set; } = "";
    /// <summary>投遞用 Email；留空則使用公開 Email</summary>
    public string Email { get; set; } = "";

    [System.Text.Json.Serialization.JsonIgnore]
    public bool HasAny => !string.IsNullOrWhiteSpace(Phone) || !string.IsNullOrWhiteSpace(Email);

    public void Normalize()
    {
        Phone = Phone?.Trim() ?? "";
        Email = Email?.Trim() ?? "";
    }
}
