# 一鍵更新履歷：掃描工作成果 → AI 建議 → 開啟後台的「掃描建議」分頁讓你勾選確認。
# 不會自動改履歷；要在後台勾選、按「套用」，再按「儲存並發布」才會生效。
# -Stats <檔案>：沒有統計工具的電腦，改用公司電腦產生的統計檔（工作成果_*.xlsx 或 JSON）
param([string]$Stats)
[Console]::OutputEncoding = [Text.Encoding]::UTF8
Set-Location (Split-Path $PSScriptRoot -Parent)
$Host.UI.RawUI.WindowTitle = '更新履歷（關閉此視窗即停止後台）'

Write-Host "`n步驟 1/2：掃描工作成果並請 AI 產生建議（約 1 分鐘）…" -ForegroundColor Cyan
if ($Stats) { dotnet run -- --scan-work --stats $Stats } else { dotnet run -- --scan-work }
if ($LASTEXITCODE -ne 0) {
    Write-Host "`n✖ 掃描失敗，請看上面的訊息。" -ForegroundColor Red
    Read-Host "`n按 Enter 關閉視窗"
    exit 1
}

Write-Host "`n步驟 2/2：開啟後台 → 「🔍 掃描建議」分頁，勾選要的項目後按「套用」，確認後按「儲存並發布」" -ForegroundColor Cyan
dotnet run -- --admin --lan --tab scan

Write-Host ''
Read-Host '後台已停止，按 Enter 關閉視窗'
