# 啟動履歷後台（電腦 + 同一個 Wi-Fi 的手機）。關閉這個視窗就會停止後台。
# -Tab tailor：直接開到「投遞專用」；-Tab scan：直接開到「掃描建議」
param([string]$Tab = '')
[Console]::OutputEncoding = [Text.Encoding]::UTF8
$root = Split-Path $PSScriptRoot -Parent
Set-Location $root
$Host.UI.RawUI.WindowTitle = '履歷後台（關閉此視窗即停止）'
if ($Tab -notmatch '^[a-z]{0,20}$') { $Tab = '' }

# 後台已經開著：直接用瀏覽器打開，不再啟動第二個
if (Get-Process ResumeSiteBuilder -ErrorAction SilentlyContinue) {
    $port = 5080
    $m = Select-String -Path 'appsettings.json' -Pattern '"Port"\s*:\s*(\d+)' | Select-Object -First 1
    if ($m) { $port = [int]$m.Matches[0].Groups[1].Value }
    $url = "http://localhost:$port/"
    if (Test-Path 'data\.admin-token') {
        $url = "http://localhost:$port/login?t=$((Get-Content 'data\.admin-token' -Raw).Trim())"
        if ($Tab) { $url += "&tab=$Tab" }
    }
    Start-Process $url
    Write-Host '後台已經開著了，已在瀏覽器打開。' -ForegroundColor Green
    Start-Sleep -Seconds 2
    exit 0
}

if ($Tab) { dotnet run -- --admin --lan --tab $Tab } else { dotnet run -- --admin --lan }

Write-Host ''
Read-Host '後台已停止，按 Enter 關閉視窗'
