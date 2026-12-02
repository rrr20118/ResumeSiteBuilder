# ResumeSiteBuilder · AI 履歷網站生成器

把一份履歷（PDF / Markdown / 純文字）丟進去，AI 會把它整理成結構化資料，再產出一個**個人履歷網站**和**兩份 A4 PDF 履歷**。還附一個只在自己電腦、手機上使用的**編輯後台**。

- 🤖 **AI 解析履歷**：自動抽出基本資料、技能、專案、經歷、學歷、連結，輸出結構固定的 JSON
- 🎨 **照你給的範本設計網頁**：丟一個網址、HTML 或截圖，AI 依它的風格做出版型，並用無頭瀏覽器實際渲染驗證
- 📄 **兩份 PDF**：公開版（放網站上下載，不含手機）與投遞版（含手機，只留在本機）
- 📱 **本機後台**：在電腦或手機上修改內容，按「發布」就重新產出網頁與 PDF
- 🔒 **個資保護**：送給 AI 之前、產出成品之前，都會掃描並遮罩台灣手機號碼與身分證字號
- 🔁 **自我修正**：AI 輸出格式不對時，把具體錯誤回饋給模型重試（最多 2 次）

支援的 AI：**Google Gemini**、**Anthropic Claude**、**本機 Ollama**（免費、資料不離開電腦），以及任何 OpenAI 相容端點。

---

## 在新電腦上使用（不需要寫程式、不需要 Claude）

1. 下載專案：在 GitHub 頁面按 **Code → Download ZIP** 解壓縮，或用 `git clone`
2. 雙擊資料夾裡的 **`第一次設定.cmd`**，它會依序：
   - 檢查 .NET 8，沒有的話會開下載頁面
   - 設定 Gemini 金鑰（輸入時不會顯示，只存在這台電腦）
   - 在桌面建立「履歷小幫手」捷徑
3. 把履歷 PDF 放進 `input` 資料夾

之後只要記一個：雙擊桌面的 **履歷小幫手**（或資料夾裡的 `履歷小幫手.cmd`），直接打你要做什麼就好，也可以打數字。它會先檢查（例如 input 有沒有放履歷、後台是不是還開著），再幫你執行。

| 你可以打 | 它會做 |
|---|---|
| 我要改履歷、用手機改 | 開後台（電腦、手機都能改） |
| 我要投這個職缺 | 開後台的「投遞專用」，產生這個職缺專用的 PDF |
| 我換了新履歷 | 用 AI 解析 `input` 裡的新履歷 |
| 我換了樣式 | 依 `input/style` 的參考範本重新設計版型（履歷內容不變） |
| 發布網站 | 把網頁推上 GitHub Pages |
| 我這禮拜做很多，幫我更新履歷 | 掃描工作成果並建議修改（只有放著「工作成果統計」工具的電腦能用） |

---

## 需求

| 項目 | 說明 |
|---|---|
| [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0) | 必要 |
| Microsoft Edge 或 Google Chrome | 產出 PDF、驗證 AI 設計的版型（Windows 內建 Edge 即可） |
| AI 推論來源（擇一） | Gemini API Key / Claude API Key / 本機 [Ollama](https://ollama.com/) |

## 快速開始

```powershell
git clone https://github.com/<你的帳號>/ResumeSiteBuilder.git
cd ResumeSiteBuilder

# 不需要任何 API Key，用內建範例資料看看效果
dotnet run -- --mock
start output\index.html
```

### 用自己的履歷

1. 把履歷放進 `input/` 資料夾（支援 `.pdf`、`.md`、`.txt`；資料夾裡只能有一個 PDF）
2. 設定 AI 金鑰（見下一節）
3. 執行：

```powershell
dotnet run
```

產出結果：

| 檔案 | 內容 | 可以公開嗎 |
|---|---|---|
| `output/index.html` | 履歷網站 | ✅ |
| `output/resume.pdf` | 公開版 PDF（不含手機） | ✅ |
| `data/resume-apply.pdf` | 投遞版 PDF（含手機） | ❌ 只留在本機 |
| `data/profile.json` | 結構化履歷資料 | ❌ 只留在本機 |

> 💡 PDF 轉文字不確定有沒有轉對？先跑 `dotnet run -- --extract-only` 看看送給 AI 的文字內容。

## 設定 AI 推論來源

在 `appsettings.json` 的 `Llm.Provider` 選擇，或執行時用 `--provider` 覆寫。**金鑰一律從環境變數讀取，不要寫進任何檔案。**

### Gemini（預設）

到 [Google AI Studio](https://aistudio.google.com/apikey) 建立金鑰，然後：

```powershell
setx GEMINI_API_KEY "你的金鑰"    # 設定後請重新開一個 PowerShell 視窗
dotnet run
```

模型在 `appsettings.json` 的 `Llm.Gemini.Model` 修改（預設 `gemini-3.5-flash`）。Google 會淘汰舊型號，如果出現 404，換成目前可用的型號即可。

> ⚠️ Gemini 免費方案的條款允許 Google 使用送出的內容改善產品。程式會先遮罩手機與身分證字號，但姓名、經歷等內容仍會送出。

### Claude

```powershell
setx ANTHROPIC_API_KEY "sk-ant-..."
dotnet run -- --provider claude
```

### 本機 Ollama（免費、履歷不離開電腦）

```powershell
ollama pull qwen3.5:4b
dotnet run -- --provider ollama --model qwen3.5:4b
```

只用 CPU 時約 7–8 tokens/秒，解析一份履歷約 4 分鐘；AI 設計版型可能要 10–20 分鐘，小模型也比較容易失敗，建議版型設計改用雲端模型。

### OpenAI 相容端點（vLLM、LM Studio、內網閘道…）

```powershell
$env:RSB_PROVIDER = "openai"
$env:RSB_BASE_URL = "http://10.0.0.5:8000/v1"
$env:RSB_MODEL    = "your-model"
$env:OPENAI_API_KEY = "..."   # 端點需要時才設定
dotnet run
```

## 照範本設計網頁

把你喜歡的網站範本放進 `input/style/`（`.html`，或 `.png` / `.jpg` / `.webp` 截圖），再打開履歷小幫手打「我換了樣式」。
不用小幫手的話，執行 `dotnet run -- --from-json data/profile.json`：沿用目前的履歷資料，只重新設計版型。直接 `dotnet run` 也會重新設計，但會順便重新解析 PDF，後台改過的內容會被取代。

流程：

1. AI 依範本風格設計版型，存成 `Templates/custom.template.html`
2. 用無頭瀏覽器實際渲染，檢查有沒有 JS 錯誤、內容有沒有顯示，不合格就把錯誤回饋給 AI 重做
3. 之後只要 `input/style/` 沒有變動，就直接沿用，不再呼叫 AI（範本沒換但想再設計一次：小幫手打「重新設計版型」）

也可以直接指定網址或檔案：

```powershell
dotnet run -- --style https://example.com --style-note "主色改成深綠、專案用卡片排列" --save-as green
dotnet run -- --theme green      # 之後重複使用
```

內建版型：`retro`（懷舊個人首頁風）、`modern`（Tailwind 現代風）。

版型只會從內嵌的 JSON 用 `textContent` 填入資料，不會把履歷內容當成 HTML 執行。

## 編輯後台（電腦 / 手機）

```powershell
dotnet run -- --admin          # 只有這台電腦能用：http://localhost:5080
dotnet run -- --admin --lan    # 同一個 Wi-Fi 的手機也能用
```

加上 `--lan` 時，終端機會顯示 QR code（也存在 `data/admin-qr.png`），用手機相機掃描即可登入。第一次執行時 Windows 防火牆會詢問，請只允許「私人網路」。

- 分頁編輯：基本資料、技能、專案、經歷、學歷、連結、投遞用聯絡方式、版型與照片
- 即時預覽網頁版、公開版 PDF、投遞版 PDF
- 每次發布自動備份（保留最近 30 份），可以還原
- 安全性：
  - 256 位元隨機通行碼
  - HttpOnly Cookie
  - 防 CSRF 標頭
  - 預覽 iframe 沙箱
  - 防路徑穿越
- 覺得通行碼外洩時：`dotnet run -- --admin --reset-token`，所有已登入的裝置會失效

後台只在你的電腦上執行，關掉終端機視窗就停止，不會放到網路上。

### 🎯 投遞專用：針對職缺調整履歷

在後台「🎯 投遞專用」分頁貼上 104 的職缺說明，AI 會從你**現有的**履歷裡：

- 挑出和職缺最相關的專案、調整排序，列出「符合的條件」與「職缺要求但履歷上沒有的」
- 技能和每份工作的成果依相關程度重新排序（內容不變、一項都不少）
- 個人簡介可以改寫成先講相關經驗；數字必須都來自原本的履歷，不然自動改回原文

AI 只回傳「挑哪些、排什麼順序」的編號，內容由程式從原始履歷複製，所以不會出現履歷上沒有的經歷。確認後按「產生這個職缺的 PDF」，會用投遞版版型（含手機）存到 `data/tailored/公司-職缺.pdf`。主履歷和網站都不會被改到。

直接開到這個分頁：`dotnet run -- --admin --lan --tab tailor`

## 個資保護

| 時機 | 做什麼 |
|---|---|
| 送給 AI 之前 | 遮罩手機號碼、身分證字號 |
| AI 回傳之後 | 再掃一次結構化資料 |
| 產出網頁 / 公開版 PDF 之前 | 最後掃描，發現就遮罩或中止 |

模式用 `--privacy` 切換：`mask`（遮罩，預設）、`warn`（只警告）、`strict`（發現個資就中止）。

手機號碼只會出現在 `data/resume-apply.pdf`（投遞版），這是你自己在後台「投遞用聯絡」填寫的。

另外會做**數字忠實度檢查**：AI 輸出裡出現、但原文找不到的數字（例如自行換算或捏造的成果）會列為警告，請到後台確認。

## 部署到 GitHub Pages

`output/` 裡的檔案就是一個完整的靜態網站（`index.html`、`resume.pdf`、照片）。免費方案的 GitHub Pages 需要**公開** repo，所以請另外建一個只放網站的公開 repo（建議命名為 `帳號.github.io`），程式碼 repo 維持私人。

```powershell
powershell -ExecutionPolicy Bypass -File scripts\publish-site.ps1
```

`scripts/publish-site.ps1` 的流程：
1. 第一次執行時詢問公開 repo 網址，之後記在 `data/pages-repo.txt`
2. 發布前再掃一次網頁，有手機號碼或身分證字號就停止
3. 把 `output/` 推上去，沒有變動就不推

設定好網址之後：
- 網頁版會自動隱藏「連到自己」的連結
- PDF 會保留這個連結，並標成「個人網站」；履歷裡沒寫也會自動補上，方便拿到 PDF 的人點過去
- 有自訂網域的話，填在 `appsettings.json` 的 `Site.PublicUrl`

這些動作都可以從履歷小幫手執行（打「發布網站」「我要改履歷」），不用記腳本名稱。

**不要部署 `data/` 和 `input/`**，裡面有你的手機與原始履歷。本 repo 的 `.gitignore` 已排除這兩個資料夾和 `output/`。

## 命令列參數

```
dotnet run -- [選項]

  --mock                 不呼叫 AI，用內建範例資料產出網頁
  --mock-retry-demo      同 --mock，並模擬一次失敗，展示自我修正重試
  -i, --input <路徑>     履歷檔案或資料夾（預設 input/）
  -o, --output <資料夾>  輸出資料夾（預設 output/）
  -p, --provider <名稱>  gemini | claude | ollama | openai
  -m, --model <模型>     覆寫模型名稱
      --from-json <路徑> 跳過 AI 解析，用既有的 profile.json 重新產出
      --extract-only     只印出 PDF 轉出來的文字，不呼叫 AI
  -s, --style <參考>     網址 / .html / 截圖 / 資料夾，AI 依它設計版型
      --style-note <文字> 額外的設計要求
      --save-as <名稱>   版型存檔名稱（預設 custom）
  -t, --theme <版型>     retro | modern | 自訂版型名稱
      --privacy <模式>   mask | warn | strict
      --no-pdf           不產出 PDF
      --admin            啟動本機後台
      --lan              允許同一個 Wi-Fi 的手機連線
      --port <埠號>      後台埠號（預設 5080）
      --reset-token      重新產生後台通行碼
  -h, --help             顯示說明
```

環境變數：`GEMINI_API_KEY`、`ANTHROPIC_API_KEY`、`OPENAI_API_KEY`，以及 `RSB_PROVIDER` / `RSB_MODEL` / `RSB_BASE_URL` / `RSB_PRIVACY_MODE`（覆寫對應設定）。

## 專案結構

```
├── Program.cs              主流程：讀取 → AI 解析 → 個資檢查 → （設計版型）→ 產出
├── CliOptions.cs           命令列參數、主控台輸出
├── AppSettings.cs          設定檔與環境變數
├── appsettings.json        設定（推論來源、模型、路徑、PDF、個資模式）
├── Models/                 ResumeProfile（履歷結構）、PrivateContact（投遞用聯絡）
├── Services/
│   ├── ClaudeClient.cs     Claude Messages API
│   ├── OllamaClient.cs     Ollama /api/chat（串流）與 OpenAI 相容端點（Gemini 也走這裡）
│   ├── ResumeReader.cs     讀取 PDF（PdfPig）/ Markdown / 純文字
│   ├── ResumeParser.cs     結構化解析 + 自我修正迴圈 + 數字忠實度檢查
│   ├── ProfileValidator.cs 必填欄位與連結驗證
│   ├── PiiGuard.cs         手機 / 身分證偵測與遮罩
│   ├── TemplateDesigner.cs AI 依範本設計版型 + 靜態檢查
│   ├── TemplateVerifier.cs 無頭瀏覽器實際渲染驗證
│   ├── PdfExporter.cs      Edge / Chrome 列印成 A4 PDF
│   ├── WorkScanner.cs      掃描工作成果 → AI 建議要放的專案（只送統計數字）
│   ├── JobTailor.cs        針對職缺挑選、排序既有內容（投遞專用 PDF）
│   ├── SiteLink.cs         自己網站的連結：網頁隱藏、PDF 保留
│   └── Publisher.cs        產出網頁、兩份 PDF 與投遞專用 PDF
├── Admin/                  本機後台（ASP.NET Core minimal API + 單頁編輯器）
├── Templates/              網頁版型與 A4 列印版型
├── scripts/                履歷小幫手（helper.ps1）與它呼叫的腳本：解析、換樣式、後台、發布、掃描、第一次設定
├── tests/                  單元測試（xUnit），GitHub Actions 每次推送自動執行
├── input/                  放你的履歷與 style/ 範本（不會上傳）
├── data/                   私人資料（不會上傳）
└── output/                 產出的網站（不會上傳）
```

## 自動測試

個資遮罩、網址判斷、連結驗證、數字忠實度檢查這些關鍵邏輯都有單元測試（只用虛構資料）：

```powershell
dotnet test tests/ResumeSiteBuilder.Tests
```

每次推送到 GitHub，`.github/workflows/test.yml` 也會在雲端自動跑一次，結果顯示在 commit 旁邊（✅ / ❌）。

## 結束代碼

| 代碼 | 意義 |
|---|---|
| 0 | 成功 |
| 1 | 一般錯誤（讀檔失敗、AI 呼叫失敗、結構驗證重試後仍失敗） |
| 2 | 設定錯誤（例如沒有設定 API Key） |
| 3 | AI 設計版型重試後仍失敗 |
| 4 | `strict` 模式下偵測到個資而中止 |
