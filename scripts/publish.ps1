# 构建「一隅 (Nook)」Windows 发布产物至 .\dist：
#   Nook-Setup.exe         – 安装版（总是弹出安装/更新对话框）
#   Nook.exe               – 单文件程序（放在安装目录外启动时会提示安装）
#   Nook-portable.zip      – 绿色便携版（附带 portable 标记文件，解压即用）
#   默认                   : 独立自包含单文件 exe（无需目标电脑预装 .NET）
#   -FrameworkDependent    : 精简 exe（需要已安装 .NET 10 Desktop Runtime）
# 用法（仓库根目录）: powershell -ExecutionPolicy Bypass -File scripts\publish.ps1
param(
    [string]$Runtime = "win-x64",
    [string]$Output = "dist",
    [switch]$FrameworkDependent
)
$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot

$extra = if ($FrameworkDependent) {
    @("--self-contained", "false")
} else {
    @("--self-contained", "true", "-p:EnableCompressionInSingleFile=true", "-p:IncludeNativeLibrariesForSelfExtract=true")
}

dotnet publish "$root\src\Shoji\Shoji.csproj" `
    -c Release -r $Runtime `
    -p:PublishSingleFile=true `
    -p:DebugType=none `
    -o "$root\$Output" @extra
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

Copy-Item "$root\$Output\Nook.exe" "$root\$Output\Nook-Setup.exe" -Force

$stage = Join-Path $env:TEMP "Nook-portable"
Remove-Item $stage -Recurse -Force -ErrorAction SilentlyContinue
New-Item -ItemType Directory -Path "$stage\Nook" | Out-Null
Copy-Item "$root\$Output\Nook.exe" "$stage\Nook\"
Set-Content "$stage\Nook\portable" "此文件使 一隅 (Nook) 以绿色便携模式运行：配置与日志保存在 exe 同级的 data 文件夹内。删除此文件则会改用 %APPDATA%\Nook。"
Compress-Archive -Path "$stage\Nook" -DestinationPath "$root\$Output\Nook-portable.zip" -Force
Remove-Item $stage -Recurse -Force

Write-Host ""
Write-Host "完成: $root\$Output\Nook-Setup.exe (安装版)" -ForegroundColor Green
Write-Host "      $root\$Output\Nook.exe (单文件版)" -ForegroundColor Green
Write-Host "      $root\$Output\Nook-portable.zip (便携版)" -ForegroundColor Green
