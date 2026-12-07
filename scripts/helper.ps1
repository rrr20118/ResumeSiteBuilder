# 履歷小幫手：直接打「我要做什麼」，就幫你執行對應的動作（不用記指令，不需要 AI）
# 測試關鍵字比對：helper.ps1 -Test "我換了樣式","我要投職缺"
param([string[]]$Test)
[Console]::OutputEncoding = [Text.Encoding]::UTF8
$root = Split-Path $PSScriptRoot -Parent
Set-Location $root
$Host.UI.RawUI.WindowTitle = '履歷小幫手'
$ps = "$env:WINDIR\System32\WindowsPowerShell\v1.0\powershell.exe"
# 往上層資料夾找「工作成果統計」工具（專案可能被搬進子資料夾）
$hasWorkTool = $false
for ($d = Get-Item $root; $d; $d = $d.Parent) {
    if (Test-Path (Join-Path $d.FullName '工作成果統計\report.js')) { $hasWorkTool = $true; break }
}

$actions = @(
    @{ No = '1'; Name = '開後台改履歷';         Keys = '後台|修改|改履歷|編輯|手機|看一下|檢查';                Script = 'admin.ps1';         Busy = $false }
    @{ No = '2'; Name = '投遞職缺（專用 PDF）'; Keys = '投遞|職缺|應徵|面試|104|投履歷|投這';                  Script = 'admin.ps1';         Busy = $false; Args = '-Tab tailor' }
    @{ No = '3'; Name = '換新履歷';             Keys = '換.{0,4}履歷|新.{0,2}履歷|解析|匯入|導入|讀取|放好|放進去|上傳.{0,2}(履歷|PDF)|PDF';                  Script = 'parse-resume.ps1';   Busy = $true }
    @{ No = '4'; Name = '換樣式';               Keys = '樣式|版型|範本|風格|外觀|設計|style';                  Script = 'restyle.ps1';        Busy = $true }
    @{ No = '5'; Name = '發布網站';             Keys = '發布|上線|網站|pages|github|公開';                     Script = 'publish-site.ps1';   Busy = $false }
    @{ No = '8'; Name = '自訂 PDF 模板';        Keys = '模板|PDF.{0,4}(樣式|版型|範本|風格|外觀|設計)|(樣式|版型|風格|設計).{0,4}PDF'; Script = 'admin.ps1'; Busy = $false; Args = '-Tab site' }
    @{ No = '6'; Name = '更新工作成果';         Keys = '工作成果|統計|掃描|做很多|這禮拜|這週|最近做|更新履歷|更新專案'; Script = 'update-resume.ps1';  Busy = $true; NeedWorkTool = $true }
)
# 用文字比對時的優先順序（例如「更新履歷，並開後台給我檢查」要算更新工作成果，不是開後台）
$matchOrder = '6', '2', '8', '5', '4', '3', '1'
# 「重新設計」要排在「換樣式」前面判斷
$redesign = @{ No = '7'; Name = '重新設計版型（範本沒換）'; Keys = '重新設計|再設計|重做版型|重新做版型'; Script = 'restyle.ps1'; Busy = $true; Args = '-Force' }

function Find-Action([string]$text) {
    $t = $text.Trim()
    if ($t -eq '') { return $null }
    if ($t -eq $redesign.No) { return $redesign }
    foreach ($a in $actions) { if ($t -eq $a.No) { return $a } }
    if ($t -match $redesign.Keys) { return $redesign }
    foreach ($no in $matchOrder) { $a = $actions | Where-Object { $_.No -eq $no }; if ($t -match $a.Keys) { return $a } }
    return $null
}

function Show-Menu {
    Clear-Host
    Write-Host ''
    Write-Host '  ╭────────────────────────────╮' -ForegroundColor Cyan
    Write-Host '  │   履歷小幫手 · 你想做什麼？│' -ForegroundColor Cyan
    Write-Host '  ╰────────────────────────────╯' -ForegroundColor Cyan
    Write-Host ''
    Write-Host '  直接打字就好，例如：「PDF 放好了，幫我匯入」「我換了樣式」「我要投這個職缺」' -ForegroundColor Gray
    Write-Host '  也可以打數字：' -ForegroundColor Gray
    Write-Host ''
    Write-Host '   1  開後台改履歷          （電腦、手機都能改）'
    Write-Host '   2  投遞職缺              （貼上 104 職缺說明，產生專用 PDF）'
    Write-Host '   3  換新履歷              （先把新的 PDF 放進 input 資料夾）'
    Write-Host '   4  換樣式                （先把參考範本放進 input\style 資料夾）'
    Write-Host '   5  發布網站              （更新 GitHub Pages）'
    if ($hasWorkTool) { Write-Host '   6  更新工作成果          （掃描這陣子做的專案，更新履歷）' }
    else { Write-Host '   6  更新工作成果          （用公司電腦產生的統計檔 工作成果_*.xlsx）' }
    Write-Host '   7  重新設計版型          （範本沒換，只是想讓 AI 再設計一次）'
    Write-Host '   8  自訂 PDF 模板         （上傳喜歡的履歷範本，AI 照著做）'
    Write-Host ''
    Write-Host '   0  離開' -ForegroundColor DarkGray
    Write-Host ''
}

function Confirm-Step([string]$question) {
    $ans = (Read-Host "  $question (Y/n)").Trim().ToLower()
    return $ans -eq '' -or $ans -eq 'y' -or $ans -eq 'yes' -or $ans -eq '好' -or $ans -eq '是'
}

if ($Test) { foreach ($x in $Test) { $a = Find-Action $x; Write-Output ('{0} → {1}' -f $x, $(if ($a) { $a.Name } else { '（看不懂）' })) }; exit 0 }

while ($true) {
    Show-Menu
    $text = Read-Host '  請輸入'
    if ($text.Trim() -match '^(0|q|exit|離開|結束|關閉|掰|bye)$') { break }

    $a = Find-Action $text
    if (-not $a) {
        Write-Host "`n  看不懂「$text」，可以換個說法，或直接打數字 1～8。" -ForegroundColor Yellow
        Read-Host "`n  按 Enter 回到選單"
        continue
    }
    Write-Host "`n  ➜ $($a.Name)" -ForegroundColor Green

    # 前置檢查
    $runArgs = $a.Args
    if ($a.NeedWorkTool -and -not $hasWorkTool) {
        # 沒有統計工具：改用公司電腦產生的統計檔
        $latest = @(Get-ChildItem 'input' -File -ErrorAction SilentlyContinue |
            Where-Object { $_.Name -like '工作成果*.xlsx' -or $_.Name -like '*work-stats*.json' } |
            Sort-Object LastWriteTime -Descending) | Select-Object -First 1
        Write-Host '  這台電腦沒有「工作成果統計」工具，可以改用公司電腦產生的統計檔（工作成果_*.xlsx 或 JSON）。'
        Write-Host '  把檔案拖曳到這個視窗後按 Enter（或貼上檔案路徑）。' -ForegroundColor Gray
        if ($latest) { Write-Host "  直接按 Enter：用 input 資料夾裡的「$($latest.Name)」" -ForegroundColor Gray }
        elseif (Test-Path 'data\work-stats.json') { Write-Host '  直接按 Enter：沿用上次匯入的統計' -ForegroundColor Gray }
        $statsFile = (Read-Host '  統計檔').Trim().Trim('"').Trim("'").Trim()
        if ($statsFile -eq '' -and $latest) { $statsFile = $latest.FullName }
        if ($statsFile -eq '' -and -not (Test-Path 'data\work-stats.json')) {
            Write-Host '  沒有統計檔。請在公司電腦執行「工作成果統計」的「產生報表.bat」，把 報表\工作成果_*.xlsx 帶回來放進 input 資料夾。' -ForegroundColor Yellow
            Read-Host "`n  按 Enter 回到選單"
            continue
        }
        if ($statsFile -ne '') {
            if (-not (Test-Path -LiteralPath $statsFile -PathType Leaf) -or ([IO.Path]::GetExtension($statsFile) -notin '.xlsx', '.json')) {
                Write-Host "  找不到檔案，或不是 .xlsx / .json：$statsFile" -ForegroundColor Yellow
                Read-Host "`n  按 Enter 回到選單"
                continue
            }
            $runArgs = "-Stats `"$statsFile`""
        }
    }
    if ($a.Busy -and (Get-Process ResumeSiteBuilder -ErrorAction SilentlyContinue)) {
        Write-Host '  後台還開著，請先關掉「履歷後台」那個黑色視窗，再試一次。' -ForegroundColor Yellow
        Read-Host "`n  按 Enter 回到選單"
        continue
    }
    # 上一個「換履歷 / 換樣式 / 更新工作成果」還在跑（編譯中還看不到後台程式，另外記著視窗）
    if ($a.Busy -and $script:busyJob -and -not $script:busyJob.HasExited) {
        Write-Host "  「$($script:busyName)」還在執行，等那個視窗跑完再試一次。" -ForegroundColor Yellow
        Read-Host "`n  按 Enter 回到選單"
        continue
    }
    if ($a.Script -eq 'parse-resume.ps1') {
        $resumes = @(Get-ChildItem 'input' -File -ErrorAction SilentlyContinue | Where-Object { $_.Extension -in '.pdf', '.md', '.txt' })
        $pdfs = @($resumes | Where-Object { $_.Extension -eq '.pdf' })
        if ($resumes.Count -eq 0) {
            Write-Host '  input 資料夾裡沒有履歷。已幫你打開資料夾，把新的 PDF 放進去再試一次。' -ForegroundColor Yellow
            Start-Process explorer.exe (Join-Path $root 'input')
            Read-Host "`n  按 Enter 回到選單"
            continue
        }
        if ($pdfs.Count -gt 1) {
            Write-Host "  input 資料夾裡有 $($pdfs.Count) 個 PDF：$($pdfs.Name -join '、')" -ForegroundColor Yellow
            Write-Host '  請只留下新的那一個（舊的刪掉或移走）。已幫你打開資料夾。' -ForegroundColor Yellow
            Start-Process explorer.exe (Join-Path $root 'input')
            Read-Host "`n  按 Enter 回到選單"
            continue
        }
        $file = if ($pdfs.Count -eq 1) { $pdfs[0].Name } else { $resumes[0].Name }
        Write-Host "  要解析的履歷：$file"
        Write-Host '  注意：會用這份履歷重新產生內容，之前在後台改過的地方會被取代（舊版會自動備份）。' -ForegroundColor Yellow
        if (-not (Confirm-Step '確定要繼續嗎？')) { continue }
    }
    if ($a.Script -eq 'restyle.ps1' -and -not $a.Args) {
        $styleFiles = @(if (Test-Path 'input\style') { Get-ChildItem 'input\style' -Recurse -File | Where-Object { -not $_.Name.StartsWith('.') } })
        if ($styleFiles.Count -eq 0) {
            Write-Host '  input\style 資料夾是空的。已幫你打開資料夾，把參考範本（網頁 HTML 或截圖）放進去再試一次。' -ForegroundColor Yellow
            New-Item -ItemType Directory -Force (Join-Path $root 'input\style') | Out-Null
            Start-Process explorer.exe (Join-Path $root 'input\style')
            Read-Host "`n  按 Enter 回到選單"
            continue
        }
        Write-Host "  參考範本：$($styleFiles.Name -join '、')（履歷內容不會變，後台改過的地方會保留）"
    }

    # 在新視窗執行；需要等的就等它結束再回到選單
    $argList = "-NoProfile -ExecutionPolicy Bypass -File `"$root\scripts\$($a.Script)`""
    if ($runArgs) { $argList += " $runArgs" }
    # 一律在新視窗執行，小幫手馬上回到選單，可以繼續輸入
    $job = Start-Process $ps -ArgumentList $argList -WorkingDirectory $root -PassThru
    if ($a.Busy) { $script:busyJob = $job; $script:busyName = $a.Name }
    $msg = switch ($a.Script) {
        'admin.ps1'         { '已在新視窗開啟後台，瀏覽器會自動打開。改完後關掉那個黑色視窗就會停止後台。' }
        'update-resume.ps1' { '已在新視窗開始掃描（約 1 分鐘），跑完會自動開後台的「掃描建議」。' }
        'publish-site.ps1'  { '已在新視窗開始發布，第一次會問 repo 網址，請到那個視窗回答。' }
        default             { '已在新視窗執行，進度請看那個視窗。' }
    }
    Write-Host "  $msg" -ForegroundColor Gray
    Write-Host '  這裡可以繼續輸入下一件事。' -ForegroundColor Gray
    Read-Host "`n  按 Enter 回到選單"
}
