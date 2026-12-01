# 第一次設定（在新電腦上 clone 之後執行一次）：
#   1. 檢查 .NET 8 與 Edge / Chrome
#   2. 設定 Gemini API 金鑰（存在這台電腦的使用者環境變數，不會寫進任何檔案）
#   3. 在桌面建立捷徑
#   4. 先編譯一次
[Console]::OutputEncoding = [Text.Encoding]::UTF8
$Host.UI.RawUI.WindowTitle = '履歷網站：第一次設定'
$root = Split-Path $PSScriptRoot -Parent
Set-Location $root

function Stop-Setup([string]$msg) {
    Write-Host "`n✖ $msg" -ForegroundColor Red
    Read-Host "`n按 Enter 關閉視窗"
    exit 1
}

Write-Host "`n【1/4】檢查需要的軟體" -ForegroundColor Cyan
$runtimes = try { & dotnet --list-runtimes 2>$null } catch { $null }
if (-not ($runtimes -match '^Microsoft\.NETCore\.App 8\.')) {
    Write-Host '  還沒安裝 .NET 8。即將開啟下載頁面，請下載「.NET 8.0 SDK」(Windows x64) 安裝，' -ForegroundColor Yellow
    Write-Host '  裝好後重新雙擊「第一次設定」。'
    Start-Process 'https://dotnet.microsoft.com/download/dotnet/8.0'
    Stop-Setup '需要先安裝 .NET 8'
}
Write-Host '  ✔ .NET 8' -ForegroundColor Green

$browser = @("${env:ProgramFiles(x86)}\Microsoft\Edge\Application\msedge.exe", "$env:ProgramFiles\Microsoft\Edge\Application\msedge.exe",
             "$env:ProgramFiles\Google\Chrome\Application\chrome.exe", "$env:LOCALAPPDATA\Google\Chrome\Application\chrome.exe") | Where-Object { Test-Path $_ } | Select-Object -First 1
if ($browser) { Write-Host '  ✔ 瀏覽器（產生 PDF 用）' -ForegroundColor Green }
else { Write-Host '  ⚠ 找不到 Edge / Chrome：網頁可以產出，但不會產生 PDF' -ForegroundColor Yellow }

Write-Host "`n【2/4】Gemini API 金鑰" -ForegroundColor Cyan
if ([Environment]::GetEnvironmentVariable('GEMINI_API_KEY', 'User')) {
    Write-Host '  ✔ 已經設定過了（要換金鑰請在下面輸入 y）' -ForegroundColor Green
    $change = (Read-Host '  要換新的金鑰嗎？(y/N)').Trim().ToLower() -eq 'y'
} else { $change = $true }
if ($change) {
    Write-Host '  到 https://aistudio.google.com/apikey 建立金鑰，複製後貼在下面（輸入時不會顯示）。'
    Write-Host '  只想手動編輯、不需要 AI 的話，直接按 Enter 略過。'
    $secure = Read-Host '  金鑰' -AsSecureString
    $key = [Runtime.InteropServices.Marshal]::PtrToStringBSTR([Runtime.InteropServices.Marshal]::SecureStringToBSTR($secure)).Trim()
    if ($key) {
        [Environment]::SetEnvironmentVariable('GEMINI_API_KEY', $key, 'User')
        Write-Host '  ✔ 已存到這台電腦的環境變數' -ForegroundColor Green
    } else { Write-Host '  · 略過（之後可以再執行一次設定）' -ForegroundColor DarkGray }
}

Write-Host "`n【3/4】建立桌面捷徑" -ForegroundColor Cyan
$desk = [Environment]::GetFolderPath('Desktop')
$ps = "$env:WINDIR\System32\WindowsPowerShell\v1.0\powershell.exe"
$ws = New-Object -ComObject WScript.Shell
$items = @(
    @{ Name = '解析履歷';     Script = 'parse-resume.ps1';  Icon = 3 },
    @{ Name = '履歷後台';     Script = 'admin.ps1';         Icon = 109 },
    @{ Name = '發布履歷網站'; Script = 'publish-site.ps1';  Icon = 175 }
)
# 掃描工作成果需要「工作成果統計」工具（通常只在公司電腦）
if (Test-Path (Join-Path $root '..\工作成果統計\report.js')) { $items += @{ Name = '更新履歷'; Script = 'update-resume.ps1'; Icon = 228 } }
foreach ($it in $items) {
    $lnk = $ws.CreateShortcut((Join-Path $desk "$($it.Name).lnk"))
    $lnk.TargetPath = $ps
    $lnk.Arguments = "-NoProfile -ExecutionPolicy Bypass -File `"$root\scripts\$($it.Script)`""
    $lnk.WorkingDirectory = $root
    $lnk.IconLocation = "$env:WINDIR\System32\imageres.dll,$($it.Icon)"
    $lnk.Save()
    Write-Host "  ✔ $($it.Name)" -ForegroundColor Green
}

Write-Host "`n【4/4】編譯程式（第一次約 1 分鐘）" -ForegroundColor Cyan
& dotnet build -nologo -v q
if ($LASTEXITCODE -ne 0) { Stop-Setup '編譯失敗，請看上面的訊息' }
Write-Host '  ✔ 完成' -ForegroundColor Green

Write-Host "`n全部設定好了！" -ForegroundColor Green
Write-Host '  · 把履歷（PDF）放進 input 資料夾，雙擊「解析履歷」' -ForegroundColor Gray
Write-Host '  · 雙擊「履歷後台」修改內容（手機掃 QR code 也能改）' -ForegroundColor Gray
Write-Host '  · 改完按「儲存並發布」，再雙擊「發布履歷網站」更新 GitHub Pages' -ForegroundColor Gray
Read-Host "`n按 Enter 關閉視窗"
