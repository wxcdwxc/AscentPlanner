# 编译一个 KSP 插件（.NET Framework 4.8 + KSP 引用），不需要装 Visual Studio。
# 用法:  powershell -NoProfile -ExecutionPolicy Bypass -File .\build.ps1
param(
    [string]$Ksp           = "D:\Epic\KerbalSpaceProgram\Simplified_Chinese",
    [string]$RefAsm        = "D:\mjbuild\refasm\",   # .NET Framework 4.8 引用程序集（NuGet 解包，放 D 盘）
    [string]$Configuration = "Release"
)

$ErrorActionPreference = "Stop"
$root = $PSScriptRoot
$proj = Join-Path $root "AscentPlanner.csproj"

Write-Host "== 编译 MyFirstMod ($Configuration) ==" -ForegroundColor Cyan
dotnet msbuild $proj /t:Rebuild `
    "/p:Configuration=$Configuration" `
    "/p:TargetFrameworkRootPath=$RefAsm" `
    "/p:KspManaged=$Ksp\KSP_x64_Data\Managed" `
    /v:m /nologo

if ($LASTEXITCODE -ne 0) { throw "编译失败，退出码 $LASTEXITCODE" }

$dll = Join-Path $root "bin\$Configuration\AscentPlanner.dll"
$dst = Join-Path $root "GameData\AscentPlanner\Plugins"
New-Item -ItemType Directory -Force -Path $dst | Out-Null
Copy-Item $dll $dst -Force

$info = [System.Diagnostics.FileVersionInfo]::GetVersionInfo($dll)
Write-Host "OK  ->  $dll  v$($info.FileVersion)  $((Get-Item $dll).Length) bytes" -ForegroundColor Green
Write-Host "已复制到 $dst" -ForegroundColor Green
