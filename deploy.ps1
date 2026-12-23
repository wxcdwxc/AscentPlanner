# 把 GameData\AscentPlanner 镜像进 KSP 的 GameData\AscentPlanner（不碰别的 mod）。
# 保留运行期生成的数据：Plugins\PluginData\（窗口设置、参数预设、弹道文件、调试 CSV）。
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

if (-not (Test-Path $dst)) { New-Item -ItemType Directory -Path $dst | Out-Null }

foreach ($item in Get-ChildItem $dst -Force) {
    if ($item.PSIsContainer -and $item.Name -eq "Plugins") {
        Get-ChildItem $item.FullName -Force |
            Where-Object { $_.Name -ne "PluginData" } |
            ForEach-Object { Remove-Item $_.FullName -Recurse -Force }
    }
    else {
        Remove-Item $item.FullName -Recurse -Force
    }
}

# 复制"内容"而不是文件夹本身，否则 $dst 已存在时会变成 $dst\MyFirstMod\...
Copy-Item (Join-Path $src "*") $dst -Recurse -Force

Write-Host "已部署到 $dst" -ForegroundColor Green
Get-ChildItem $dst -Recurse -File |
    Where-Object { $_.DirectoryName -notlike "*TrajectoryDebug*" } |
    ForEach-Object { "  " + $_.FullName.Substring($dst.Length + 1) }
