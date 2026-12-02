# 解析 input/ 裡的履歷 → 產出網頁與 PDF（換新履歷、或在新電腦第一次使用時執行）
[Console]::OutputEncoding = [Text.Encoding]::UTF8
Set-Location (Split-Path $PSScriptRoot -Parent)
$Host.UI.RawUI.WindowTitle = '解析履歷'

# input/style/ 有參考範本：交給程式判斷（範本換了就請 AI 重新設計，沒換就沿用上次的版型）
# 沒有範本、但之前設計過版型（例如新電腦剛 clone 下來）：直接用那個版型
$hasStyle = (Test-Path 'input\style') -and @(Get-ChildItem 'input\style' -Recurse -File | Where-Object { -not $_.Name.StartsWith('.') }).Count -gt 0
if (-not $hasStyle -and (Test-Path 'Templates\custom.template.html')) { dotnet run -- --theme custom } else { dotnet run }

if ($LASTEXITCODE -eq 0) { Write-Host "`n✔ 完成。接著可以雙擊「履歷後台」修改內容。" -ForegroundColor Green }
Read-Host "`n按 Enter 關閉視窗"
