#Requires -Version 7.0
# 仅在一次性 Windows 测试环境执行，使用真实的安装目录和当前用户注册表。
$ErrorActionPreference = 'Stop'
$install = Join-Path $env:LOCALAPPDATA 'FLICK'
$config = Join-Path $env:APPDATA 'FLICK'
$link = Join-Path ([Environment]::GetFolderPath('Programs')) 'FLICK.lnk'
$key = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\FLICK'
$runKey = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Run'
if ($env:RUNNER_ENVIRONMENT -ne 'github-hosted' -or !$IsWindows) { throw '需要 GitHub 托管的 Windows 测试机' }
foreach ($path in $install, $config, $link, $key) {
    if (Test-Path -LiteralPath $path) { throw "已有安装或用户数据 $path" }
}
if ((Get-Item -LiteralPath $runKey -ErrorAction SilentlyContinue)?.GetValue('FLICK')) { throw '已有自启项' }

$repo = Split-Path -Parent $PSScriptRoot
$version = ([xml](Get-Content "$repo\src\Flick.App\Flick.App.csproj" -Raw)).Project.PropertyGroup.Version
$dist = "$repo\artifacts\v$version"
$setup = "$dist\FLICK-$version-win-x64-setup.exe"
$zip = "$dist\FLICK-$version-win-x64-portable.zip"
$portable = Join-Path $env:RUNNER_TEMP 'FLICK Portable'

function Invoke-ReleaseFile([string]$File, [string]$Arguments, [int]$Expected = 0) {
    $process = Start-Process -FilePath $File -ArgumentList $Arguments -WindowStyle Hidden -PassThru -Wait
    if ($process.ExitCode -ne $Expected) { throw "$File exit $($process.ExitCode), expected $Expected" }
}

function Test-FlickStartup([string]$Directory) {
    $app = Start-Process -FilePath "$Directory\Flick.exe" -WindowStyle Hidden -PassThru
    try {
        if (!$app.WaitForInputIdle(15000)) { throw "启动超时 $Directory" }
        if ($app.WaitForExit(1500)) { throw "启动后意外退出 $Directory" }
        Invoke-ReleaseFile $setup '/S' 1
    } finally {
        if (!$app.HasExited) {
            [void]$app.CloseMainWindow()
            if (!$app.WaitForExit(5000)) { $app.Kill(); $app.WaitForExit() }
        }
        $app.Dispose()
    }
}

$checks = Get-Content "$dist\SHA256SUMS.txt"
foreach ($file in $setup, $zip) {
    $hash = (Get-FileHash -LiteralPath $file).Hash
    if ($checks -notcontains "$hash  $(Split-Path -Leaf $file)") { throw "校验失败 $file" }
}
Expand-Archive -LiteralPath $zip -DestinationPath $portable
if (((Get-ChildItem -LiteralPath $portable -Name | Sort-Object) -join ',') -ne 'Flick.exe,Flick.portable,ThirdPartyNotices.txt') {
    throw '便携包内容不符'
}
# 参数不完整时提前返回 2，检查自包含程序是否能启动，不触发实际内存清理。
Invoke-ReleaseFile "$portable\Flick.exe" '--clean-run' 2
Write-Output 'PASS portable archive, checksums and startup'

$settings = '{"clipboardEnabled":false,"cleanMode":"gentle"}'
Set-Content "$portable\settings.json" $settings
Test-FlickStartup $portable
if (Test-Path -LiteralPath $install) { throw '运行中的应用未阻止安装' }
Invoke-ReleaseFile $setup '/S'
if ((Get-ItemPropertyValue $key DisplayVersion) -ne $version) { throw '卸载信息不符' }
if (!(Test-Path -LiteralPath $link) -or (New-Object -ComObject WScript.Shell).CreateShortcut($link).TargetPath -ne "$install\Flick.exe") {
    throw '快捷方式不符'
}
if ((Test-Path "$install\Flick.portable") -or (Get-FileHash "$install\Flick.exe").Hash -ne (Get-FileHash "$portable\Flick.exe").Hash) {
    throw '安装包和便携包程序内容不符'
}
Write-Output 'PASS active-instance guard, install, shortcut, registry and payload'

New-Item -Path $config -ItemType Directory -Force | Out-Null
Set-Content "$config\settings.json" $settings
Test-FlickStartup $install
Write-Output 'PASS both WPF applications reached input idle and stayed running'
Set-Content "$install\keep.txt" 'test'
if (!(Test-Path $runKey)) { New-Item -Path $runKey | Out-Null }
Set-ItemProperty $runKey -Name FLICK -Value ('"' + $install + '\Flick.exe"')
Invoke-ReleaseFile $setup '/S'
if ((Get-Content "$config\settings.json") -ne $settings -or !(Get-ItemPropertyValue $runKey FLICK)) { throw '升级后配置丢失' }
Invoke-ReleaseFile "$install\Uninstall.exe" '/S'
foreach ($path in $link, $key, "$install\Flick.exe", "$install\Uninstall.exe", "$install\ThirdPartyNotices.txt") {
    if (Test-Path -LiteralPath $path) { throw "卸载残留 $path" }
}
if ((Get-Item $runKey).GetValue('FLICK')) { throw '自启项未移除' }
if ((Get-Content "$config\settings.json") -ne $settings -or (Get-Content "$install\keep.txt") -ne 'test') { throw '卸载时误删用户数据' }
Write-Output 'PASS in-place update, uninstall, autostart cleanup and preference retention'
