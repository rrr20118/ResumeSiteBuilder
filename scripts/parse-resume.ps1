# 解析 input/ 裡的履歷 → 產出網頁與 PDF（換新履歷、或在新電腦第一次使用時執行）
[Console]::OutputEncoding = [Text.Encoding]::UTF8
Set-Location (Split-Path $PSScriptRoot -Parent)
$Host.UI.RawUI.WindowTitle = '解析履歷'

# 有 AI 設計的版型就沿用，沒有就用預設版型
if (Test-Path 'Templates\custom.template.html') { dotnet run -- --theme custom } else { dotnet run }

if ($LASTEXITCODE -eq 0) { Write-Host "`n✔ 完成。接著可以雙擊「履歷後台」修改內容。" -ForegroundColor Green }
Read-Host "`n按 Enter 關閉視窗"
