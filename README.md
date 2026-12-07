# ResumeSiteBuilder · AI 履歷網站生成器

[![tests](https://github.com/rrr20118/ResumeSiteBuilder/actions/workflows/test.yml/badge.svg)](https://github.com/rrr20118/ResumeSiteBuilder/actions/workflows/test.yml)

把履歷 PDF 丟進去，AI 會整理成結構化資料，自動產出**個人履歷網站**和 **PDF 履歷**。

- 📄 **一份履歷，三種成品**：網站、公開版 PDF（不含手機）、投遞版 PDF（含手機，只留在本機）
- 📱 **手機也能改**：本機後台，電腦或同一個 Wi-Fi 的手機都能編輯、即時預覽
- 🎯 **針對職缺調整**：貼上 104 職缺說明，從現有經歷挑出最相關的內容，產生這個職缺專用的 PDF
- 🔍 **自動更新專案經歷**：讀取工作上的 git 統計，建議哪些專案值得放進履歷
- 🎨 **照範本設計版型**：給一個喜歡的網頁或截圖，AI 依它的風格設計
- 🚀 **一鍵發布**：推上 GitHub Pages，任何人都能用網址看

---

## 怎麼用

**第一次（每台電腦一次）**
1. 下載專案（**Code → Download ZIP**，或 `git clone`）
2. 雙擊 **`第一次設定.cmd`**：會檢查 .NET 8、設定 Gemini 金鑰、在桌面建立「履歷小幫手」
3. 把履歷 PDF 放進 `input` 資料夾

**之後只要記一個：雙擊「履歷小幫手」，打你要做什麼**

| 你可以打 | 它會做 |
|---|---|
| PDF 放好了，幫我匯入 | 用 AI 解析 `input` 裡的履歷 |
| 我要改履歷 | 開後台（電腦、手機都能改） |
| 我要投這個職缺 | 開後台的「投遞專用」，產生專用 PDF |
| 我換了樣式 | 依 `input/style` 的範本重新設計版型 |
| 自訂 PDF 模板 | 開後台，上傳喜歡的履歷範本，AI 照著做成 PDF 模板 |
| 發布網站 | 推上 GitHub Pages |
| 我這禮拜做很多，幫我更新履歷 | 掃描工作成果，建議要放的專案 |

打數字也可以。它會先幫你檢查（例如 input 有沒有放履歷、後台是不是還開著）再執行。

**也可以用 Docker 執行**（不用裝 .NET）

```powershell
docker compose up --build        # 開後台，登入網址會印在終端機
```

步驟與注意事項見 [docs/進階說明.md](docs/進階說明.md#用-docker-執行)。

---

## 設計重點

**不讓 AI 亂編**
- AI 輸出固定格式的 JSON，驗證不過就把具體錯誤回饋給 AI 重試
- 每個數字都要能在原始履歷找到，找不到就提醒確認
- 針對職缺調整時，AI 只回傳「挑哪些、怎麼排」的編號，內容由程式從原始履歷複製，**從設計上就編不出新經歷**
- AI 的建議都要在後台確認、按下套用才會生效

**保護個資**
- 手機、身分證字號在送給 AI 之前就遮罩，產出網頁和 PDF 前再掃一次
- 掃描工作成果只送統計數字，不送程式碼、commit 說明或客戶名稱
- `input/`、`data/` 不會上傳，網站只發布 `output/` 的成品

**穩定**
- AI 服務忙碌（503）時自動延長重試，必要時改用備用模型
- 支援 Gemini、Claude、本機 Ollama（免費、資料不離開電腦）
- 單元測試涵蓋個資遮罩、連結驗證、數字檢查、職缺調整，GitHub Actions 每次推送自動執行

---

## 技術

C# / .NET 8 · ASP.NET Core Minimal API · PdfPig · QRCoder · xUnit · GitHub Actions · Docker（多階段建置）· Edge / Chromium 無頭模式（PDF 產出與版型驗證）

本專案與 AI 程式助手協作開發；需求、規則設計與驗收由作者負責。

命令列參數、AI 設定、專案結構等細節：[docs/進階說明.md](docs/進階說明.md)
