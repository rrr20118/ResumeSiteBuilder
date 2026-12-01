# 啟動履歷後台（電腦 + 同一個 Wi-Fi 的手機）。關閉這個視窗就會停止後台。
[Console]::OutputEncoding = [Text.Encoding]::UTF8
Set-Location (Split-Path $PSScriptRoot -Parent)
$Host.UI.RawUI.WindowTitle = '履歷後台（關閉此視窗即停止）'

dotnet run -- --admin --lan

Write-Host ''
Read-Host '後台已停止，按 Enter 關閉視窗'
