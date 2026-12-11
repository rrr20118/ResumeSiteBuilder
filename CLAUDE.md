# ResumeSiteBuilder：給 Claude 的操作說明

使用者記不住指令，會用口語提出需求。請依下表直接執行，不要叫使用者自己打指令。
沒有 Claude 的時候（例如家裡），使用者用桌面的「履歷小幫手」（`scripts/helper.ps1`）打字操作；新增功能時記得同步更新它的選單與關鍵字，並用 `helper.ps1 -Test "說法1","說法2"` 確認比對結果。

## 口語需求 → 要做的事

| 使用者可能會說 | 執行 |
|---|---|
| 「我這禮拜做很多，幫我更新履歷」「掃描我的工作成果」「更新專案經歷」 | 先 `dotnet run -- --scan-work`，再於背景執行 `dotnet run -- --admin --lan --tab scan` |
| 「我有統計檔」「用這份報表更新履歷」（沒有統計工具的電腦） | `dotnet run -- --scan-work --stats <檔案>`（公司電腦產生的 `工作成果_*.xlsx` 或 `report.js --json` 的 JSON），之後同上開後台。沒給檔案時沿用上次匯入的 `data/work-stats.json` |
| 「開後台」「我要改履歷」「用手機改」 | 背景執行 `dotnet run -- --admin --lan` |
| 「發布網站」「更新 GitHub Pages」 | `powershell -ExecutionPolicy Bypass -File scripts\publish-site.ps1`（第一次會詢問公開 repo 網址，需要使用者回答） |
| 「我要投這個職缺」「幫我針對這個職缺調整履歷」「做一份投 XX 的履歷」 | 背景執行 `dotnet run -- --admin --lan --tab tailor`，請使用者把 104 職缺說明貼到「🎯 投遞專用」分頁 |
| 「我要換 PDF 樣式」「自訂 PDF 模板」 | 背景執行 `dotnet run -- --admin --lan --tab site`，請使用者在「PDF 模板」上傳範本（PDF、截圖、HTML）。模板存在 `Templates/pdf/`，只含設計、不含履歷內容 |
| 「重新解析履歷」「我換了新履歷」 | `dotnet run`（履歷放在 `input/`） |
| 「我換了樣式」「換版型範本」 | `dotnet run -- --from-json data/profile.json`（沿用目前資料，只依 `input/style/` 重新設計版型；不要用 `dotnet run`，會重新解析履歷、蓋掉後台的修改） |
| 「重新設計版型」（範本沒換、想再設計一次） | 刪除 `data/style.hash` 後 `dotnet run -- --from-json data/profile.json` |

### 更新履歷（掃描工作成果）的流程

1. `dotnet run -- --scan-work`：
   - 在本機執行 `工作成果統計/report.js --json`（先找 `../工作成果統計`，找不到會往更上層資料夾找）
   - 合併、排名專案
   - 讀各專案 `docs/` 的 `Migration-Plan.md`（翻寫功能數）、`Issues.md`（盤點問題數）、`Security-Scan.md`（弱點數），新開發專案的 `Feature-Plan.md`（功能清單項目數）、`Decisions.md`（ACCEPTED 的 ADR 數）、`docs/sql/*.sql`（CREATE TABLE 數）；只有數量會送給 AI。新舊程式比對驗證（「比對 N 組…0 差異／完全一致」）送次數。文件裡「改善前 → 改善後」的效能實測、查詢優化（「5 次 → 1 次」）與比對驗證的原句只留在本機，在後台專案建議下按「＋ 加入」才會放進成果，提醒使用者改寫掉單位、人名、主機名稱。統計工具的 `docs.js` 用同樣規則把這些數字寫進報表的「文件成果」工作表與 JSON，所以在家用 `--stats` 匯入也有；改規則時 `Services/WorkDocs.cs` 與 `docs.js` 要一起改
   - Gemini 產生建議，存到 `data/work-suggestions.json`
   - 統計跟上次掃描一樣時，沿用上次的建議，不呼叫 AI。這時要告訴使用者「這段期間沒有新進度」。使用者堅持要重寫才加 `--force`
   - 後台會跟目前的履歷比對：已在履歷上、數字沒變的項目預設不勾選；全部都沒變時顯示「履歷已是最新」
2. 把終端機印出的建議摘要給使用者看。至少包含：挑了哪些專案、理由、經歷與技能的變更、警告。
3. 背景啟動後台 `dotnet run -- --admin --lan --tab scan`。瀏覽器會自動開到「🔍 掃描建議」分頁。
4. 提醒使用者三件事：
   - 勾選要的項目後按「套用」，確認無誤再按「儲存並發布」，履歷才會更新
   - 手機要用的話，掃描終端機上的 QR code
   - 改完之後可以說「發布網站」，更新 GitHub Pages
5. **不要**直接改 `data/profile.json`。一律讓使用者在後台確認。

「這禮拜」只是口語。掃描一律統計全部期間，因為履歷要放的是累計成果。

## 執行前檢查

- 金鑰從使用者環境變數讀取：`$env:GEMINI_API_KEY = [Environment]::GetEnvironmentVariable('GEMINI_API_KEY','User')`。**不要印出金鑰。**
- 如果 `dotnet run` 因為 exe 被鎖住而 build 失敗，表示後台已經在執行。請使用者關掉舊的後台視窗，或先用 `Get-Process ResumeSiteBuilder` 確認。
- 後台會一直執行，請用背景執行，不要讓前景卡住。
- 改完程式後先跑 `dotnet test tests/ResumeSiteBuilder.Tests`，全部通過才提交。測試只能用虛構資料。

## 隱私規則（不可違反）

- 掃描工作成果時，只送匿名專案名稱（`publicName`）、性質、期間、技術清單、統計數字（含專案文件的功能數、問題數、弱點數）給 AI。不可送出程式碼、commit 說明、資料庫內容、客戶名稱、專案文件的內容。
- `input/`、`data/` 含個資，不可 commit、不可發布。`input/style/index.html` 含真實個資。
- 發布到 GitHub Pages 只能放 `output/` 的內容。

## Git

- 這個 repo 的作者身分是 `rrr20118 <rrr20118@gmail.com>`（只設在本 repo，不要動全域的 Rosa 設定）。
- **commit 不要加 `Co-Authored-By` 或任何 Claude 署名。**
- 只有使用者要求時才 commit / push。
