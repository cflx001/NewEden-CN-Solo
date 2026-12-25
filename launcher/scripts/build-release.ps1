#Requires -Version 5.1

<#
.SYNOPSIS
    构建 Eden 单机版 Windows 发布包（自包含或依赖框架）。

.DESCRIPTION
    在源码仓库根目录之外的任意位置运行均可。只生成 zip 压缩包，
    不包含任何游戏数据、存档、客户端资产、凭据或配置文件；不会执行 git push。
#>

[CmdletBinding()]
param(
    [ValidateSet('win-x64')]
    [string] $Runtime = 'win-x64',
    [switch] $FrameworkDependent,
    [string] $Version = '0.0.0',
    [string] $OutputDirectory = '',
    [switch] $KeepStaging
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

$scriptDir = (Resolve-Path -LiteralPath $PSScriptRoot).ProviderPath
$repoRoot = Split-Path -Parent (Split-Path -Parent $scriptDir)
$serverProject = Join-Path $repoRoot 'src\Eden.Server\Eden.Server.csproj'
$controlProject = Join-Path $repoRoot 'launcher\EdenControl\EdenControl.csproj'
$gmProject = Join-Path $repoRoot 'launcher\EdenGM\EdenGM.csproj'
foreach ($required in @($serverProject, $controlProject, $gmProject)) {
    if (-not (Test-Path -LiteralPath $required -PathType Leaf)) {
        throw "build-release.ps1 只能在源码仓库中运行（缺少 $required）。"
    }
}

if ([string]::IsNullOrWhiteSpace($Version)) {
    $Version = '0.0.0'
}
if ($Version -notmatch '^[A-Za-z0-9._-]+$') {
    throw "版本号只能包含字母、数字、点、下划线与连字符：$Version"
}

$dotnet = Get-Command dotnet -ErrorAction SilentlyContinue
if ($null -eq $dotnet) {
    throw '找不到 dotnet。请安装 .NET 10 SDK。'
}
$sdkVersion = (& $dotnet.Source --version 2>$null)
if ($LASTEXITCODE -ne 0 -or $sdkVersion -notmatch '^10\.') {
    throw "需要 .NET 10 SDK（当前：$sdkVersion）。"
}

$variant = if ($FrameworkDependent) { 'framework-dependent' } else { 'self-contained' }
$packageName = "NewEden-CN-Solo-$Version-$Runtime-$variant"
$outDir = if ([string]::IsNullOrWhiteSpace($OutputDirectory)) {
    [System.IO.Path]::GetFullPath((Join-Path $repoRoot 'release-dist'))
}
else {
    [System.IO.Path]::GetFullPath($OutputDirectory)
}
New-Item -ItemType Directory -Path $outDir -Force | Out-Null

$stagingRoot = Join-Path ([System.IO.Path]::GetTempPath()) ("neweden-cn-solo-build-{0}-{1}" -f $PID, [guid]::NewGuid().ToString('N').Substring(0, 8))
$packageDir = Join-Path $stagingRoot $packageName
$serverOut = Join-Path $stagingRoot 'publish\Server'
$controlOut = Join-Path $stagingRoot 'publish\Control'
$gmOut = Join-Path $stagingRoot 'publish\EdenGM'
$selfContained = if ($FrameworkDependent) { 'false' } else { 'true' }
$commonProps = @(
    '-c', 'Release',
    '--nologo',
    '-r', $Runtime,
    '--self-contained', $selfContained,
    '-p:DebugType=None',
    '-p:DebugSymbols=false',
    '-p:Deterministic=true',
    '-p:ContinuousIntegrationBuild=true',
    '-p:IncludeSourceRevisionInInformationalVersion=false',
    "-p:PathMap=$repoRoot=/src"
)

$oldTelemetry = $env:DOTNET_CLI_TELEMETRY_OPTOUT
$oldNoLogo = $env:DOTNET_NOLOGO
$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
$env:DOTNET_NOLOGO = '1'

try {
    Write-Host "[1/4] 发布 Eden.Server、EdenControl、EdenGM（$Runtime / $variant）..."
    & $dotnet.Source publish $serverProject @commonProps --output $serverOut
    if ($LASTEXITCODE -ne 0) { throw '发布 Eden.Server 失败。' }
    & $dotnet.Source publish $controlProject @commonProps --output $controlOut
    if ($LASTEXITCODE -ne 0) { throw '发布 EdenControl 失败。' }
    & $dotnet.Source publish $gmProject @commonProps --output $gmOut
    if ($LASTEXITCODE -ne 0) { throw '发布 EdenGM 失败。' }

    Write-Host '[2/4] 组装发布目录...'
    New-Item -ItemType Directory -Path $packageDir -Force | Out-Null
    Copy-Item -LiteralPath $serverOut -Destination (Join-Path $packageDir 'Server') -Recurse -Force
    Copy-Item -LiteralPath $controlOut -Destination (Join-Path $packageDir 'Control') -Recurse -Force
    Copy-Item -Path (Join-Path $gmOut '*') -Destination $packageDir -Recurse -Force

    foreach ($doc in @('README.md', 'LICENSE', 'THIRD_PARTY_NOTICES.md')) {
        $sourceDoc = Join-Path $repoRoot $doc
        if (-not (Test-Path -LiteralPath $sourceDoc -PathType Leaf)) {
            throw "缺少发布文档：$doc"
        }
        Copy-Item -LiteralPath $sourceDoc -Destination (Join-Path $packageDir $doc) -Force
    }
    $licensesDir = Join-Path $repoRoot 'licenses'
    if (-not (Test-Path -LiteralPath $licensesDir -PathType Container)) {
        throw '缺少第三方许可目录：licenses'
    }
    Copy-Item -LiteralPath $licensesDir -Destination (Join-Path $packageDir 'licenses') -Recurse -Force
    Copy-Item -LiteralPath (Join-Path $repoRoot 'launcher\config.example.json') -Destination (Join-Path $packageDir 'config.example.json') -Force
    Copy-Item -LiteralPath (Join-Path $repoRoot 'launcher\scripts\setup.ps1') -Destination (Join-Path $packageDir 'setup.ps1') -Force

    foreach ($expected in @(
            (Join-Path $packageDir 'EdenGM.exe'),
            (Join-Path $packageDir 'zh.js'),
            (Join-Path $packageDir 'default-portrait.jpg'),
            (Join-Path $packageDir 'Control\EdenControl.exe'),
            (Join-Path $packageDir 'Server\Eden.Server.exe')
        )) {
        if (-not (Test-Path -LiteralPath $expected -PathType Leaf)) {
            throw "发布目录缺少必要文件：$expected"
        }
    }

    Write-Host '[3/4] 清理调试符号并检查敏感文件...'
    Get-ChildItem -LiteralPath $packageDir -Recurse -File -Filter '*.pdb' | Remove-Item -Force
    $forbidden = Get-ChildItem -LiteralPath $packageDir -Recurse -Force | Where-Object {
        $name = $_.Name
        $name -match '(?i)\.(sqlite|sqlite-wal|sqlite-shm|sqlite-journal|pickle|ccp|pfx|key|pem|log)$' -or
        $name -in @('config.json', 'LocalAdmin.xml', 'administrators.json', 'data', 'Profile', 'Backups')
    }
    if ($forbidden) {
        throw ("发布目录包含不应分发的文件：`n{0}" -f (($forbidden | ForEach-Object FullName) -join "`n"))
    }
    $pdbRemaining = Get-ChildItem -LiteralPath $packageDir -Recurse -File -Filter '*.pdb'
    if ($pdbRemaining) {
        throw ("发布目录仍包含 PDB：`n{0}" -f (($pdbRemaining | ForEach-Object FullName) -join "`n"))
    }

    Write-Host '[4/4] 生成 zip 与校验值...'
    $zipPath = Join-Path $outDir ($packageName + '.zip')
    if (Test-Path -LiteralPath $zipPath) {
        Remove-Item -LiteralPath $zipPath -Force
    }
    Add-Type -AssemblyName System.IO.Compression
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    $fixedEntryTime = [DateTimeOffset]::new(2000, 1, 1, 0, 0, 0, [TimeSpan]::Zero)
    $zipStream = [System.IO.File]::Open($zipPath, [System.IO.FileMode]::CreateNew)
    try {
        $archive = [System.IO.Compression.ZipArchive]::new(
            $zipStream,
            [System.IO.Compression.ZipArchiveMode]::Create,
            $false
        )
        try {
            $files = Get-ChildItem -LiteralPath $packageDir -Recurse -File |
                Sort-Object { $_.FullName.Substring($packageDir.Length + 1).Replace('\', '/') }
            foreach ($file in $files) {
                $relative = $file.FullName.Substring($packageDir.Length + 1).Replace('\', '/')
                $entry = $archive.CreateEntry(
                    "$packageName/$relative",
                    [System.IO.Compression.CompressionLevel]::Optimal
                )
                $entry.LastWriteTime = $fixedEntryTime
                $input = [System.IO.File]::OpenRead($file.FullName)
                try {
                    $output = $entry.Open()
                    try {
                        $input.CopyTo($output)
                    }
                    finally {
                        $output.Dispose()
                    }
                }
                finally {
                    $input.Dispose()
                }
            }
        }
        finally {
            $archive.Dispose()
        }
    }
    finally {
        $zipStream.Dispose()
    }
    $hash = (Get-FileHash -LiteralPath $zipPath -Algorithm SHA256).Hash.ToLowerInvariant()
    $size = (Get-Item -LiteralPath $zipPath).Length
    Write-Host ''
    Write-Host "发布包：$zipPath"
    Write-Host "大小：$size 字节"
    Write-Host "SHA256：$hash"
}
finally {
    if ($KeepStaging) {
        Write-Host "暂存目录保留于：$stagingRoot"
    }
    else {
        if (Test-Path -LiteralPath $stagingRoot) {
            Remove-Item -LiteralPath $stagingRoot -Recurse -Force -ErrorAction SilentlyContinue
        }
    }
    $env:DOTNET_CLI_TELEMETRY_OPTOUT = $oldTelemetry
    $env:DOTNET_NOLOGO = $oldNoLogo
}
