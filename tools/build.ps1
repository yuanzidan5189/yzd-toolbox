# 构建维护助手（YzdDevice.exe）
#   用法：
#     powershell -ExecutionPolicy Bypass -File build.ps1            # 只构建
#     powershell -ExecutionPolicy Bypass -File build.ps1 -Test      # 构建 + 命令行自测
#   依赖：仅系统自带的 .NET Framework 4.x + Roslyn（本机 SDK 里的 csc.dll）
#   不依赖主程序、不依赖任何第三方包

param(
    [switch]$Test,
    [string]$OutFile = "C:\YZD\tools\YzdDevice.exe"
)

$ErrorActionPreference = "Stop"

$src     = "C:\YZD\tools\src\YzdDevice.cs"
$csc     = "C:\YZD\sdk\dotnet\sdk\8.0.404\Roslyn\bincore\csc.dll"
$dotnet  = "C:\YZD\sdk\dotnet\dotnet.exe"
$fw      = "C:\Windows\Microsoft.NET\Framework64\v4.0.30319"
$icon    = "C:\YZD\updater\icon_small.ico"

if (-not (Test-Path $src))  { throw "找不到源文件: $src" }
if (-not (Test-Path $csc))  { throw "找不到编译器: $csc" }
if (-not (Test-Path $dotnet)) { throw "找不到 dotnet: $dotnet" }

# 源码统一成 UTF-8 with BOM（csc 对无 BOM 的中文源码按 ANSI 解析）
$bytes = [System.IO.File]::ReadAllBytes($src)
$hasBom = ($bytes.Length -ge 3 -and $bytes[0] -eq 0xEF -and $bytes[1] -eq 0xBB -and $bytes[2] -eq 0xBF)
if (-not $hasBom) {
    $text = [System.Text.Encoding]::UTF8.GetString($bytes)
    [System.IO.File]::WriteAllText($src, $text, (New-Object System.Text.UTF8Encoding($true)))
    Write-Host "源码已补 UTF-8 BOM" -ForegroundColor Yellow
}

Get-Process YzdDevice -ErrorAction SilentlyContinue | ForEach-Object { $_.Kill() }
Start-Sleep -Milliseconds 500

$refs = @("mscorlib.dll","System.dll","System.Core.dll","System.Windows.Forms.dll",
          "System.Drawing.dll","System.IO.Compression.dll","System.IO.Compression.FileSystem.dll") |
        ForEach-Object { "/r:$fw\$_" }

$args = @(
    "/nologo", "/nostdlib+", "/target:winexe", "/optimize+", "/langversion:7.3",
    "/deterministic+", "/out:$OutFile"
)
if (Test-Path $icon) { $args += "/win32icon:$icon" }
$args += $refs
$args += $src

Write-Host "编译中…" -ForegroundColor Cyan
& $dotnet $csc @args
if ($LASTEXITCODE -ne 0) { throw "编译失败，退出码 $LASTEXITCODE" }

$f = Get-Item $OutFile
$md5 = (Get-FileHash $OutFile -Algorithm MD5).Hash.ToLower()
Write-Host ("完成: {0}  {1:N1} KB  MD5 {2}" -f $f.Name, ($f.Length/1KB), $md5) -ForegroundColor Green

if ($Test) {
    Write-Host "`n=== 命令行自测 ===" -ForegroundColor Cyan
    $tmp = Join-Path $env:TEMP ("yzd_test_" + [guid]::NewGuid().ToString("N") + ".txt")

    foreach ($mode in @("--text","--fix","--pkg","--diag")) {
        if (Test-Path $tmp) { Remove-Item $tmp -Force }
        & $OutFile $mode $tmp
        $deadline = (Get-Date).AddSeconds(120)
        $lastSize = -1
        while ((Get-Date) -lt $deadline) {
            Start-Sleep -Milliseconds 800
            if (Test-Path $tmp) {
                $sz = (Get-Item $tmp).Length
                if ($sz -gt 0 -and $sz -eq $lastSize) { break }
                $lastSize = $sz
            }
            if (-not (Get-Process YzdDevice -ErrorAction SilentlyContinue)) { Start-Sleep -Milliseconds 500; break }
        }
        $ok = (Test-Path $tmp) -and ((Get-Item $tmp).Length -gt 0)
        $size = if (Test-Path $tmp) { (Get-Item $tmp).Length } else { 0 }
        Write-Host ("  {0,-7} {1}  {2} 字节" -f $mode, $(if($ok){"PASS"}else{"FAIL"}), $size)
        if ($ok) { Get-Content $tmp -Encoding UTF8 -TotalCount 3 | ForEach-Object { "          " + $_ } }
    }
    if (Test-Path $tmp) { Remove-Item $tmp -Force }
}

Write-Host "`n源码: $src"
Write-Host "产物: $OutFile"
