#Requires -Version 7.0
# 在 Windows x64 上生成便携 ZIP、当前用户安装程序和 SHA-256 清单。
param(
    [string]$MakeNSIS = 'makensis.exe',
    [ValidatePattern('^[0-9a-fA-F]{40}$')][string]$CertificateThumbprint,
    [ValidatePattern('^https?://[a-zA-Z0-9.-]+(:[0-9]+)?(/[a-zA-Z0-9._/-]*)?$')][string]$TimestampUrl
)

$ErrorActionPreference = 'Stop'
$compiler = (Get-Command $MakeNSIS -CommandType Application -ErrorAction Stop).Source
$signOptions = @()
if ($CertificateThumbprint -or $TimestampUrl) {
    if (!$CertificateThumbprint -or !$TimestampUrl) { throw '签名需要同时指定证书指纹和 RFC 3161 时间戳地址' }
    $cert = Get-Item -LiteralPath "Cert:\CurrentUser\My\$CertificateThumbprint"
    if (!$cert.HasPrivateKey -or $cert.Subject -eq $cert.Issuer -or !$cert.Verify()) {
        throw '请选用具有私钥和有效信任链的发布证书'
    }
    $signTool = (Get-Command signtool.exe -CommandType Application -ErrorAction Stop).Source
    $signOptions = @("/DSIGNTOOL=$signTool", "/DTHUMBPRINT=$CertificateThumbprint", "/DTIMESTAMP_URL=$TimestampUrl")
} else {
    Write-Warning '本次生成未签名的发行包，Windows 可能提示未知发布者。'
}

function Set-ReleaseSignature([string]$File) {
    & $signTool sign /sha1 $CertificateThumbprint /fd SHA256 /tr $TimestampUrl /td SHA256 $File
    if ($LASTEXITCODE -ne 0) { throw "签名失败 $File" }
    $result = Get-AuthenticodeSignature -LiteralPath $File
    if ($result.Status -ne 'Valid' -or !$result.TimeStamperCertificate -or
        $result.SignerCertificate.Thumbprint -ne $CertificateThumbprint) {
        throw "签名或时间戳验证失败 $File"
    }
}

$repo = Split-Path -Parent $PSScriptRoot
$project = Join-Path $repo 'src\Flick.App'
$csproj = Join-Path $project 'Flick.App.csproj'
$version = ([xml](Get-Content -LiteralPath $csproj -Raw)).Project.PropertyGroup.Version
if ($version -notmatch '^\d+\.\d+\.\d+$') { throw '项目版本应为 major.minor.patch' }

$dist = Join-Path $repo "artifacts\v$version"
$stage = Join-Path $repo 'artifacts\build\win-x64'
New-Item -Path $dist, $stage -ItemType Directory -Force | Out-Null
$portable = Join-Path $dist "FLICK-$version-win-x64-portable.zip"
$setup = Join-Path $dist "FLICK-$version-win-x64-setup.exe"

& dotnet publish $csproj -c Release -r win-x64 --self-contained true -o $stage --nologo `
    -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true `
    -p:EnableCompressionInSingleFile=true -p:DebugType=None -p:UseSharedCompilation=false
if ($LASTEXITCODE -ne 0) { throw '发布应用失败' }
if ($CertificateThumbprint) { Set-ReleaseSignature (Join-Path $stage 'Flick.exe') }

# 从本次还原的运行时包读取许可，随两种发行包一起提供。
$assets = Get-Content (Join-Path $project 'obj\project.assets.json') -Raw | ConvertFrom-Json -AsHashtable
$notices = foreach ($name in 'Microsoft.NETCore.App', 'Microsoft.WindowsDesktop.App') {
    $dependency = $assets.project.frameworks.Values.downloadDependencies |
        Where-Object name -EQ "$name.Runtime.win-x64"
    $runtimeVersion = $dependency.version.TrimStart('[').Split(',')[0]
    $package = foreach ($root in $assets.packageFolders.Keys) {
        $path = Join-Path $root "$($dependency.name.ToLowerInvariant())\$runtimeVersion"
        if (Test-Path -LiteralPath $path) { $path; break }
    }
    if (!$package) { throw "未找到 $name $runtimeVersion" }
    "$name $runtimeVersion"
    if ($name -eq 'Microsoft.NETCore.App') {
        Get-Content (Join-Path $package 'LICENSE.TXT') -Raw
        Get-Content (Join-Path $package 'THIRD-PARTY-NOTICES.TXT') -Raw
    } else {
        Get-Content (Join-Path $package 'LICENSE') -Raw
    }
}
$notices | Set-Content -LiteralPath (Join-Path $stage 'ThirdPartyNotices.txt') -Encoding utf8
'请将此文件和 Flick.exe 保存在同一可写目录。便携版会把个人偏好保存在旁边的 settings.json。' |
    Set-Content -LiteralPath (Join-Path $stage 'Flick.portable') -Encoding utf8

# 只打包指定文件，避免将本机设置、符号文件或其他构建产物带入发行包。
$payload = 'Flick.exe', 'Flick.portable', 'ThirdPartyNotices.txt' | ForEach-Object { Join-Path $stage $_ }
Compress-Archive -LiteralPath $payload -DestinationPath $portable -Force
# NSIS 用临时文件映射完整的安装包，使用构建目录所在的本地卷。
$oldTemp, $oldTmp = $env:TEMP, $env:TMP
try {
    $env:TEMP = $env:TMP = $stage
    & $compiler /V2 /WX /INPUTCHARSET UTF8 @signOptions "/DVERSION=$version" "/DPAYLOAD=$stage" "/DOUTPUT=$setup" `
        (Join-Path $PSScriptRoot 'installer.nsi')
    if ($LASTEXITCODE -ne 0) { throw '编译安装程序失败' }
} finally {
    $env:TEMP, $env:TMP = $oldTemp, $oldTmp
}

if ($CertificateThumbprint) { Set-ReleaseSignature $setup }
Get-FileHash -LiteralPath $portable, $setup -Algorithm SHA256 |
    ForEach-Object { '{0}  {1}' -f $_.Hash.ToLowerInvariant(), (Split-Path -Leaf $_.Path) } |
    Set-Content -LiteralPath (Join-Path $dist 'SHA256SUMS.txt') -Encoding ascii
Get-ChildItem -LiteralPath $dist | Select-Object Name, Length
