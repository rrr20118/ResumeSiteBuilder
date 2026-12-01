# 把 output/（網頁、公開版 PDF、照片）發布到 GitHub Pages。
# 第一次執行會詢問公開 repo 的網址，之後記在 data/pages-repo.txt。
# 只會發布 output/，不會碰到 data/ 與 input/ 的個資。
[Console]::OutputEncoding = [Text.Encoding]::UTF8
$Host.UI.RawUI.WindowTitle = '發布履歷網站'
$root = Split-Path $PSScriptRoot -Parent
$out  = Join-Path $root 'output'
$cfg  = Join-Path $root 'data\pages-repo.txt'
$site = Join-Path $root 'data\pages-site'     # 公開 repo 的本機副本（放在 data/ 底下，不會進程式碼 repo）

function Stop-WithMessage([string]$msg) {
    Write-Host "`n✖ $msg" -ForegroundColor Red
    Read-Host "`n按 Enter 關閉視窗"
    exit 1
}

function Invoke-Git {
    & git -C $site @args
    if ($LASTEXITCODE -ne 0) { Stop-WithMessage "git $($args -join ' ') 失敗（請看上面的訊息）。" }
}

if (-not (Test-Path (Join-Path $out 'index.html'))) {
    Stop-WithMessage '找不到 output\index.html。請先在後台按「發布」，或執行 dotnet run 產出網頁。'
}

# ── 最後一道個資檢查：網頁裡不應該出現手機號碼或身分證字號 ──
$html = Get-Content (Join-Path $out 'index.html') -Raw -Encoding UTF8
if ($html -match '(?<!\d)(?:\+886[\s-]?|0)9\d{2}[\s-]?\d{3}[\s-]?\d{3}(?!\d)' -or
    $html -cmatch '(?<![A-Za-z0-9])[A-Z][1289]\d{8}(?![A-Za-z0-9])') {
    Stop-WithMessage 'output\index.html 裡偵測到疑似手機號碼或身分證字號，已停止發布。請到後台檢查內容。'
}

# ── 公開 repo 網址 ──
$repo = if (Test-Path $cfg) { (Get-Content $cfg -Raw -Encoding UTF8).Trim() } else { '' }
if (-not $repo) {
    Write-Host '第一次發布，需要一個「公開」的 GitHub repo 來放網站：' -ForegroundColor Cyan
    Write-Host '  1. 到 https://github.com/new 建立 repo（選 Public，什麼都不要勾）'
    Write-Host '     名稱用「帳號.github.io」，網址會是 https://帳號.github.io'
    Write-Host '  2. 把 repo 網址貼在下面，例如 https://github.com/帳號/帳號.github.io.git'
    Write-Host ''
    $repo = (Read-Host 'repo 網址').Trim()
    if ($repo -notmatch '^https://github\.com/[^/]+/[^/]+?(\.git)?/?$') { Stop-WithMessage '網址格式不對，應該像 https://github.com/帳號/repo名稱.git' }
    New-Item -ItemType Directory -Force (Split-Path $cfg) | Out-Null
    [IO.File]::WriteAllText($cfg, $repo, [Text.UTF8Encoding]::new($false))
}

$null = $repo -match '^https://github\.com/(?<user>[^/]+)/(?<name>[^/]+?)(\.git)?/?$'
$user = $Matches.user; $name = $Matches.name
$pushUrl = "https://$user@github.com/$user/$name.git"   # 指定帳號，避免用到電腦上其他人的 GitHub 登入
$siteUrl = if ($name -ieq "$user.github.io") { "https://$user.github.io/" } else { "https://$user.github.io/$name/" }

# ── 準備公開 repo 的本機副本 ──
if (-not (Test-Path (Join-Path $site '.git'))) {
    New-Item -ItemType Directory -Force $site | Out-Null
    Invoke-Git init -q -b main
    Invoke-Git remote add origin $pushUrl
}
# 跟 GitHub 上的最新版本對齊（例如在別台電腦發布過），避免推送被拒絕
if (& git -C $site ls-remote --heads origin main 2>$null) {
    Invoke-Git fetch -q origin main
    Invoke-Git reset -q --soft origin/main
}

# 作者沿用程式碼 repo 的設定
$gitName  = (& git -C $root config user.name)
$gitEmail = (& git -C $root config user.email)
if ($gitName)  { Invoke-Git config user.name  $gitName }
if ($gitEmail) { Invoke-Git config user.email $gitEmail }

# ── 用 output/ 的內容取代網站內容 ──
Get-ChildItem $site -Force | Where-Object Name -ne '.git' | Remove-Item -Recurse -Force
Copy-Item (Join-Path $out '*') $site -Recurse -Force
New-Item -ItemType File -Force (Join-Path $site '.nojekyll') | Out-Null   # 讓 GitHub 原樣提供檔案

Invoke-Git add -A
if (-not (& git -C $site status --porcelain)) {
    Write-Host "`n✔ 網站內容沒有變動，不需要發布。" -ForegroundColor Green
    Write-Host "  網址：$siteUrl"
    Read-Host "`n按 Enter 關閉視窗"
    exit 0
}

Write-Host "`n要發布的檔案：" -ForegroundColor Cyan
& git -C $site status --short
Invoke-Git commit -q -m "更新履歷網站 $(Get-Date -Format 'yyyy-MM-dd HH:mm')"

Write-Host "`n推送到 GitHub（第一次會跳出登入視窗，請用 $user 登入）…" -ForegroundColor Cyan
Invoke-Git push -u origin main

Write-Host "`n✔ 已發布，約 1 分鐘後生效：$siteUrl" -ForegroundColor Green
Write-Host '  第一次發布請到 repo 的 Settings → Pages，確認 Source 是「Deploy from a branch」、分支 main、資料夾 / (root)。' -ForegroundColor DarkGray
Read-Host "`n按 Enter 關閉視窗"
