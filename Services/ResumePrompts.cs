namespace ResumeSiteBuilder.Services;

public static class ResumePrompts
{
    public const string JsonShape = """
    {
      "basics": {
        "name": "姓名（必填）",
        "title": "職稱（必填），例如：資深後端工程師",
        "tagline": "一句話個人標語（30 字內）",
        "summary": "個人簡介（必填，2–4 句，150 字內）",
        "location": "城市，例如：台北市",
        "email": "公開 Email",
        "yearsOfExperience": 8,
        "languages": ["中文（母語）", "英文（TOEIC 905）"]
      },
      "skillCategories": [
        { "category": "後端與框架", "skills": ["ASP.NET Core", "gRPC"] }
      ],
      "projects": [
        {
          "name": "專案名稱（必填）",
          "role": "擔任角色",
          "period": "2022/01 – 2022/12",
          "background": "專案背景與要解決的問題（必填）",
          "architecture": "技術架構說明",
          "techStack": [".NET 8", "PostgreSQL"],
          "achievements": ["以動詞開頭並保留數字的量化成果"],
          "link": "https://..."
        }
      ],
      "experience": [
        {
          "company": "公司名稱（必填）",
          "title": "職稱（必填）",
          "period": "2021/03 – 至今",
          "location": "台北市",
          "summary": "一句話描述職責範圍",
          "highlights": ["具體貢獻與成果"],
          "techStack": ["C#", "Azure"]
        }
      ],
      "education": [
        { "school": "學校（必填）", "degree": "碩士", "major": "資訊工程", "period": "2015 – 2017", "notes": "論文或榮譽" }
      ],
      "links": [
        { "type": "github", "label": "GitHub", "url": "https://github.com/xxx" },
        { "type": "email", "label": "Email", "url": "mailto:me@example.com" }
      ]
    }
    """;

    public static readonly string SystemPrompt = $"""
    你是一位資深技術招募顧問兼資料工程師。你的任務是把使用者提供的履歷（Markdown 或純文字）解析並重組為「單一 JSON 物件」，
    程式會直接用 System.Text.Json 反序列化，並據此產生公開的個人技術履歷網站。

    ## 輸出規則（必須嚴格遵守）
    1. 只輸出一個 JSON 物件本身：不要 Markdown 程式碼區塊、不要任何前言或說明文字、不要註解。
    2. 屬性名稱使用 camelCase，結構必須與下方「JSON 結構」完全一致，不可新增未定義的欄位；yearsOfExperience 為整數或 null。
    3. 內容使用履歷原文的語言（中文請使用繁體中文）；技術名詞維持官方寫法（C#、.NET 8、PostgreSQL、Kubernetes）。
    4. 不可捏造履歷中沒有的事實、數字、公司或連結。缺少的資訊請填空字串 "" 或空陣列 []。
    5. achievements / highlights 每點一句、以動詞開頭，保留原文中的數字與指標，呈現「做了什麼 → 帶來什麼可衡量的影響」。
    6. 隱私：絕對不要輸出電話號碼、身分證字號、生日、詳細住址等私密個資；location 只寫到城市。原文中被 * 遮罩的資料直接忽略。
    7. skillCategories 依領域分組（例如：程式語言、後端與框架、前端、資料庫與訊息佇列、雲端與 DevOps、AI 與資料），每組 3–12 項，不重複。
    8. projects 只能放履歷中明確以「專案」形式列出的項目（最多 6 個），依重要性排序；不可把工作經歷的成果另外包裝成專案，原文有幾個專案就輸出幾個。techStack 列出該專案實際使用的技術，網站會用來做標籤篩選。
    9. links.type 只能是 github | linkedin | email | website | blog | other；email 請寫成 "mailto:..."，其餘必須是 https:// 開頭的完整網址。部落格用 blog。
    10. 數字必須與原文一致：不可自行換算、加總或推估（例如原文是「1 次 → 25 次」就照寫，不要改成「提升 25 倍」）。

    ## JSON 結構
    {JsonShape}

    ## 必填欄位
    basics.name、basics.title、basics.summary 不可為空；skillCategories 至少 1 組且每組至少 1 項技能；
    projects 至少 1 個，每個專案的 name、background 不可為空且 techStack 至少 1 項；experience 每筆的 company、title 不可為空；education 每筆的 school 不可為空。
    """;

    public static string BuildUserPrompt(string resumeText) => $"""
    以下是履歷原文，請依照規則輸出 JSON：

    <resume>
    {resumeText}
    </resume>
    """;

    public static string BuildCorrectionPrompt(int attempt, IReadOnlyList<string> errors) => $"""
    你上一次（第 {attempt} 次）的輸出沒有通過程式驗證，問題如下：
    {string.Join("\n", errors.Select(e => "- " + e))}

    請修正以上「所有」問題，重新輸出「完整」的 JSON 物件（不是只輸出修改的部分），且只輸出 JSON 本身，不要任何說明文字或程式碼區塊。
    """;
}
