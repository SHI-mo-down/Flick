# 把 FLICK 装到能用的位置并启动
#
# 为什么不能直接在仓库目录里跑：
#   在 C:\Users\35046\Desktop\workspace\ 下运行的进程会被 DSH 沙箱降权，
#   托盘图标 / 注册表自启 / %APPDATA% 写入全部被拒。
#   所以安装到 %LOCALAPPDATA%\FLICK 再从那里运行。

$ErrorActionPreference = 'Stop'
$repo   = Split-Path -Parent $PSScriptRoot
$proj   = Join-Path $repo 'src\Flick.App'
$out    = Join-Path $proj 'bin\Release\net10.0-windows'
$target = Join-Path $env:LOCALAPPDATA 'FLICK'

Write-Host '构建…'
& dotnet build $proj -c Release --nologo -v q | Out-Null
if ($LASTEXITCODE -ne 0) { throw '构建失败' }

Get-Process Flick -ErrorAction SilentlyContinue | Stop-Process -Force
Start-Sleep -Milliseconds 400

New-Item -ItemType Directory -Force -Path $target | Out-Null
Copy-Item (Join-Path $out '*') $target -Force

Write-Host "已安装到 $target"

# 第一次安装时 Windows 11 会把新图标藏进「隐藏的图标」，
# 这里把它提升到任务栏可见区（用户可以在 设置 → 个性化 → 任务栏 里改回去）
$exe = Join-Path $target 'Flick.exe'
$root = 'HKCU:\Control Panel\NotifyIconSettings'
if (Test-Path $root) {
    Get-ChildItem $root | ForEach-Object {
        $p = Get-ItemProperty $_.PSPath
        if ($p.ExecutablePath -eq $exe -and $p.IsPromoted -ne 1) {
            Set-ItemProperty -Path $_.PSPath -Name IsPromoted -Value 1 -Type DWord
            Write-Host '已把托盘图标设为常驻显示'
        }
    }
}

Start-Process $exe
Write-Host '已启动。'
