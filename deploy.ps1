# 把 GameData\AscentPlanner 镜像进 KSP 的 GameData\AscentPlanner（不碰别的 mod）。
# 保留运行期生成的两样东西：settings.cfg（窗口位置）和 TrajectoryDebug\*.csv（调试日志，可能正被 Excel 打开）。
# 用法:  powershell -NoProfile -ExecutionPolicy Bypass -File .\deploy.ps1
param(
    [string]$Ksp = "D:\Epic\KerbalSpaceProgram\Simplified_Chinese"
)

$ErrorActionPreference = "Stop"
$src = Join-Path $PSScriptRoot "GameData\AscentPlanner"
$dst = Join-Path $Ksp "GameData\AscentPlanner"

if (-not (Test-Path (Join-Path $src "Plugins\AscentPlanner.dll"))) {
    throw "还没编译：先跑 build.ps1"
}

if (Get-Process -Name "KSP_x64", "KSP" -ErrorAction SilentlyContinue) {
    throw "KSP 正在运行，先退出游戏再部署（Windows 会锁住已加载的 dll）"
}

$keepNames = @("settings.cfg", "TrajectoryDebug")

$settingsSaved = $null
$settingsPath  = Join-Path $dst "settings.cfg"
if (Test-Path $settingsPath) { $settingsSaved = Get-Content $settingsPath -Raw }

if (-not (Test-Path $dst)) { New-Item -ItemType Directory -Path $dst | Out-Null }

Get-ChildItem $dst -Force |
    Where-Object { $keepNames -notcontains $_.Name } |
    ForEach-Object { Remove-Item $_.FullName -Recurse -Force }

# 复制"内容"而不是文件夹本身，否则 $dst 已存在时会变成 $dst\MyFirstMod\...
Copy-Item (Join-Path $src "*") $dst -Recurse -Force

if ($settingsSaved) { Set-Content -Path $settingsPath -Value $settingsSaved -Encoding UTF8 }

$debugDir = Join-Path $dst "TrajectoryDebug"
if (-not (Test-Path $debugDir)) { New-Item -ItemType Directory -Path $debugDir | Out-Null }

Write-Host "已部署到 $dst" -ForegroundColor Green
Get-ChildItem $dst -Recurse -File |
    Where-Object { $_.DirectoryName -notlike "*TrajectoryDebug*" } |
    ForEach-Object { "  " + $_.FullName.Substring($dst.Length + 1) }
