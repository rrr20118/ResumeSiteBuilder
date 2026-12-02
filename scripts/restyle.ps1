# 只換樣式：沿用目前的履歷資料（含後台的修改），依 input/style/ 的參考範本請 AI 重新設計版型
param([switch]$Force)   # -Force：範本沒換也重新設計一次
[Console]::OutputEncoding = [Text.Encoding]::UTF8
Set-Location (Split-Path $PSScriptRoot -Parent)
$Host.UI.RawUI.WindowTitle = '換樣式'

function Stop-WithMessage([string]$msg) {
    Write-Host "`n✖ $msg" -ForegroundColor Red
    Read-Host "`n按 Enter 關閉視窗"
    exit 1
}

if (-not (Test-Path 'data\profile.json')) { Stop-WithMessage '還沒有履歷資料，請先「換新履歷」解析一次。' }
$styleFiles = @(if (Test-Path 'input\style') { Get-ChildItem 'input\style' -Recurse -File | Where-Object { -not $_.Name.StartsWith('.') } })
if ($styleFiles.Count -eq 0) { Stop-WithMessage 'input\style\ 是空的。請把參考範本（網頁 HTML 或截圖）放進去再試一次。' }
if ($Force -and (Test-Path 'data\style.hash')) { Remove-Item 'data\style.hash' }

Write-Host "參考範本：$($styleFiles.Name -join '、')`n"
dotnet run -- --from-json data/profile.json

if ($LASTEXITCODE -eq 0) { Write-Host "`n✔ 完成。可以打開「履歷後台」看看新樣式，確認後再「發布網站」。" -ForegroundColor Green }
Read-Host "`n按 Enter 關閉視窗"
