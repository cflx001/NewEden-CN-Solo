#Requires -Version 5.1

<#
.SYNOPSIS
    初始化 Eden 单机版本地配置（源码仓库与发布包通用）。

.DESCRIPTION
    - 源码仓库中：可选构建服务端、启动器与 GM 控制台，并写入 launcher\config.json。
    - 发布包中：直接写入包根目录的 config.json，探测包内自带的 Server\Eden.Server.exe。
    - 校验 Build 3662168 客户端关键文件，并生成通过 DPAPI 加密的本地管理员凭据。
    - 不会下载、复制或分发任何 EVE 客户端资产与游戏数据。
#>

[CmdletBinding()]
param(
    [string] $ClientRoot = '',
    [switch] $SkipBuild
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

function Get-ExistingValue {
    param(
        [string] $Name,
        $DefaultValue
    )

    if ($null -ne $script:existingConfig) {
        $property = $script:existingConfig.PSObject.Properties[$Name]
        if ($null -ne $property -and $null -ne $property.Value) {
            if ($property.Value -is [string]) {
                if (-not [string]::IsNullOrWhiteSpace($property.Value)) {
                    return $property.Value
                }
            }
            else {
                return $property.Value
            }
        }
    }

    return $DefaultValue
}

function Resolve-ConfigPath {
    param(
        [string] $BaseDirectory,
        [string] $Value,
        [string] $Name
    )

    if ([string]::IsNullOrWhiteSpace($Value)) {
        return ''
    }
    if ([System.IO.Path]::IsPathRooted($Value)) {
        return [System.IO.Path]::GetFullPath($Value)
    }
    return [System.IO.Path]::GetFullPath((Join-Path $BaseDirectory $Value))
}

function Resolve-Port {
    param(
        [string] $Name,
        [int] $DefaultValue
    )

    $raw = Get-ExistingValue $Name $DefaultValue
    $port = 0
    if (-not [int]::TryParse([string]$raw, [ref]$port) -or $port -lt 1 -or $port -gt 65535) {
        throw "config.json 中的 $Name 不是有效端口（1-65535）：$raw"
    }
    return $port
}

function Assert-ClientRoot {
    param([string] $Path)

    $tq = Join-Path $Path 'tq'
    $hashes = [ordered]@{
        'start.ini'           = '4F8216EF3873B779ACDCF414D6A061C61545FB2A489BB3288EF0CFD95B9965F0'
        'code.ccp'            = '37FB2AF4FA0EC5C8FA320F34CD28C8B7DBF4917418336B38CBA20A7860DB0368'
        'bin64\exefile.exe'   = '4C33AD1B4D95C80D2D314849FF6B577A27B6D2420D3CA52641EC3A354EA3D787'
        'bin64\blue.dll'      = 'BFC3C167D25A5BD2CFAF0EA8D60E25028E9F034380885746BCCCFB73645FC94A'
    }
    foreach ($entry in $hashes.GetEnumerator()) {
        $file = Join-Path $tq $entry.Key
        if (-not (Test-Path -LiteralPath $file -PathType Leaf)) {
            throw "客户端目录不完整（需要 Build 3662168）：缺少 tq\$($entry.Key)"
        }
        $actual = (Get-FileHash -LiteralPath $file -Algorithm SHA256).Hash
        if ($actual -ne $entry.Value) {
            throw "客户端版本不匹配（需要 Build 3662168）：tq\$($entry.Key) 的 SHA256 不一致。"
        }
    }

    $index = Join-Path $tq 'resfileindex.txt'
    if (-not (Test-Path -LiteralPath $index -PathType Leaf)) {
        throw '客户端目录不完整：缺少 tq\resfileindex.txt'
    }
    $resFiles = Join-Path $Path 'ResFiles'
    if (-not (Test-Path -LiteralPath $resFiles -PathType Container)) {
        throw '客户端目录不完整：缺少 ResFiles 目录'
    }
}

function Get-DefaultWorkingDir {
    param(
        [string] $ConfigDir,
        [string] $ServerExePath
    )

    $exeDir = Split-Path -Parent $ServerExePath
    if (-not [string]::IsNullOrWhiteSpace($exeDir) -and (Test-Path -LiteralPath $exeDir -PathType Container)) {
        $projectDir = [System.IO.Path]::GetFullPath((Join-Path $exeDir '..\..\..'))
        if (Test-Path -LiteralPath (Join-Path $projectDir 'Eden.Server.csproj') -PathType Leaf) {
            return $projectDir
        }
        return $exeDir
    }
    return [System.IO.Path]::GetFullPath($ConfigDir)
}

$scriptDir = (Resolve-Path -LiteralPath $PSScriptRoot).ProviderPath
$sourceRoot = Split-Path -Parent (Split-Path -Parent $scriptDir)
$serverProject = Join-Path $sourceRoot 'src\Eden.Server\Eden.Server.csproj'
$isSource = Test-Path -LiteralPath $serverProject -PathType Leaf

if ($isSource) {
    $repoRoot = $sourceRoot
    $configDir = Join-Path $repoRoot 'launcher'
    $defaultServerRel = '..\src\Eden.Server\bin\Release\net10.0\Eden.Server.exe'
}
else {
    $repoRoot = $scriptDir
    $configDir = $scriptDir
    $defaultServerRel = 'Server\Eden.Server.exe'
}

$configPath = Join-Path $configDir 'config.json'
$script:existingConfig = $null
if (Test-Path -LiteralPath $configPath -PathType Leaf) {
    try {
        $script:existingConfig = Get-Content -LiteralPath $configPath -Raw -Encoding UTF8 | ConvertFrom-Json
    }
    catch {
        throw "现有 config.json 无法解析：$configPath"
    }
}

if ($isSource -and -not $SkipBuild) {
    $dotnet = Get-Command dotnet -ErrorAction SilentlyContinue
    if ($null -eq $dotnet) {
        throw '找不到 dotnet。请安装 .NET 10 SDK，或使用发布包。'
    }
    $sdkVersion = (& $dotnet.Source --version 2>$null)
    if ($LASTEXITCODE -ne 0 -or $sdkVersion -notmatch '^10\.') {
        throw "需要 .NET 10 SDK（当前：$sdkVersion）。"
    }

    Write-Host '[1/4] 正在构建服务端、启动器与 GM 控制台（Release）...'
    $projects = @(
        @{ Name = 'Eden.Server'; Path = $serverProject }
        @{ Name = 'EdenControl'; Path = (Join-Path $repoRoot 'launcher\EdenControl\EdenControl.csproj') }
        @{ Name = 'EdenGM'; Path = (Join-Path $repoRoot 'launcher\EdenGM\EdenGM.csproj') }
    )
    foreach ($project in $projects) {
        Write-Host ("  构建 {0}..." -f $project.Name)
        & $dotnet.Source build $project.Path -c Release --nologo
        if ($LASTEXITCODE -ne 0) {
            throw "构建 $($project.Name) 失败。"
        }
    }
}
elseif ($isSource) {
    Write-Host '[1/4] 跳过构建（-SkipBuild）。'
}
else {
    Write-Host '[1/4] 发布包模式：跳过源码构建。'
}

$storedServerExe = Get-ExistingValue 'serverExe' $defaultServerRel
$serverExeFull = Resolve-ConfigPath $configDir $storedServerExe 'serverExe'
if (-not (Test-Path -LiteralPath $serverExeFull -PathType Leaf)) {
    throw "找不到服务端程序：$serverExeFull。请检查 config.json 的 serverExe，或先构建/重新打包。"
}

$storedWorkingDir = Get-ExistingValue 'serverWorkingDir' ''
$workingDirFull = if ([string]::IsNullOrWhiteSpace($storedWorkingDir)) {
    Get-DefaultWorkingDir $configDir $serverExeFull
}
else {
    Resolve-ConfigPath $configDir $storedWorkingDir 'serverWorkingDir'
}
if (-not (Test-Path -LiteralPath $workingDirFull -PathType Container)) {
    throw "服务端工作目录不存在：$workingDirFull"
}

$storedDataDir = Get-ExistingValue 'dataDir' ''
$dataDirFull = if ([string]::IsNullOrWhiteSpace($storedDataDir)) {
    Join-Path $workingDirFull 'data'
}
else {
    Resolve-ConfigPath $configDir $storedDataDir 'dataDir'
}

$effectiveClient = ''
if (-not [string]::IsNullOrWhiteSpace($ClientRoot)) {
    $clientItem = Get-Item -LiteralPath $ClientRoot -ErrorAction SilentlyContinue
    if ($null -eq $clientItem -or -not $clientItem.PSIsContainer) {
        throw "客户端目录不存在：$ClientRoot"
    }
    $effectiveClient = $clientItem.FullName
}
else {
    $storedClient = [string](Get-ExistingValue 'clientRoot' '')
    if (-not [string]::IsNullOrWhiteSpace($storedClient)) {
        $effectiveClient = Resolve-ConfigPath $configDir $storedClient 'clientRoot'
    }
}
if (-not [string]::IsNullOrWhiteSpace($effectiveClient)) {
    Write-Host '[2/4] 正在校验 Build 3662168 客户端文件...'
    Assert-ClientRoot $effectiveClient
}
else {
    Write-Host '[2/4] 未提供客户端目录：首次启动 EdenGM 时可在配置向导中选择。'
}

$dotnetRoot = [string](Get-ExistingValue 'dotnetRoot' '')
if (-not [string]::IsNullOrWhiteSpace($dotnetRoot)) {
    $dotnetRoot = Resolve-ConfigPath $configDir $dotnetRoot 'dotnetRoot'
}

$adminPort = Resolve-Port 'adminPort' 26003
$gamePort = Resolve-Port 'gamePort' 26000
$gatewayPort = Resolve-Port 'gatewayPort' 26001
$adminUser = [string](Get-ExistingValue 'adminUser' 'LocalAdmin')
$credentialValue = [string](Get-ExistingValue 'credentialFile' 'LocalAdmin.xml')
$credentialPath = Resolve-ConfigPath $configDir $credentialValue 'credentialFile'
$pilotName = [string](Get-ExistingValue 'pilotName' 'Pilot')
$defaultCharacterName = [string](Get-ExistingValue 'defaultCharacterName' 'Cantabile')

Write-Host '[3/4] 正在准备本地管理员凭据...'
New-Item -ItemType Directory -Path $dataDirFull -Force | Out-Null
if (-not (Test-Path -LiteralPath $credentialPath -PathType Leaf)) {
    if (-not [string]::IsNullOrWhiteSpace($dotnetRoot)) {
        $env:DOTNET_ROOT = $dotnetRoot
    }

    $alphabet = 'ABCDEFGHJKLMNPQRSTUVWXYZabcdefghijkmnopqrstuvwxyz23456789!@#$%^&*()-_=+'
    $bytes = New-Object byte[] 24
    $rng = [System.Security.Cryptography.RandomNumberGenerator]::Create()
    try {
        $rng.GetBytes($bytes)
    }
    finally {
        $rng.Dispose()
    }
    $chars = New-Object System.Text.StringBuilder
    foreach ($value in $bytes) {
        [void]$chars.Append($alphabet[$value % $alphabet.Length])
    }
    $password = $chars.ToString()

    $worldPath = Join-Path $dataDirFull 'world.sqlite'
    $provisionInput = "$password`n$password`n"
    $provisionExit = 1
    $provisionOutput = @()
    Push-Location -LiteralPath $workingDirFull
    try {
        $provisionOutput = $provisionInput | & $serverExeFull --world $worldPath --set-admin-password $adminUser --admin-password-stdin 2>&1
        $provisionExit = $LASTEXITCODE
    }
    finally {
        Pop-Location
    }
    if ($provisionExit -ne 0) {
        $details = ($provisionOutput | Out-String).Trim()
        throw "初始化本地管理员凭据失败：$details"
    }

    Add-Type -AssemblyName System.Security
    $plainBytes = [System.Text.Encoding]::Unicode.GetBytes($password)
    try {
        $protectedBytes = [System.Security.Cryptography.ProtectedData]::Protect(
            $plainBytes,
            $null,
            [System.Security.Cryptography.DataProtectionScope]::CurrentUser
        )
    }
    finally {
        [Array]::Clear($plainBytes, 0, $plainBytes.Length)
    }
    $hex = [System.BitConverter]::ToString($protectedBytes).Replace('-', '')
    $credentialDir = Split-Path -Parent $credentialPath
    if (-not [string]::IsNullOrWhiteSpace($credentialDir) -and -not (Test-Path -LiteralPath $credentialDir -PathType Container)) {
        New-Item -ItemType Directory -Path $credentialDir -Force | Out-Null
    }
    $credentialXml = "<Objs>`r`n  <SS>$hex</SS>`r`n</Objs>"
    [System.IO.File]::WriteAllText($credentialPath, $credentialXml, (New-Object System.Text.UTF8Encoding($false)))
    Write-Host '  已生成随机本地管理员密码，并使用当前 Windows 用户的 DPAPI 加密保存。'
}
else {
    Write-Host "  已存在凭据文件：$credentialPath（保持不变）。"
}

Write-Host '[4/4] 正在写入 config.json...'
$configObject = [ordered]@{
    clientRoot       = $effectiveClient
    serverExe        = $storedServerExe
    serverWorkingDir = $storedWorkingDir
    dataDir          = $storedDataDir
    dotnetRoot       = $dotnetRoot
    adminPort        = $adminPort
    gamePort         = $gamePort
    gatewayPort      = $gatewayPort
    adminUser        = $adminUser
    credentialFile       = $credentialValue
    pilotName            = $pilotName
    defaultCharacterName = $defaultCharacterName
}
$json = $configObject | ConvertTo-Json -Depth 4
[System.IO.File]::WriteAllText($configPath, $json + [Environment]::NewLine, (New-Object System.Text.UTF8Encoding($false)))

Write-Host ''
Write-Host '配置完成：'
Write-Host "  配置文件：$configPath"
Write-Host "  客户端目录：$(if ($effectiveClient) { $effectiveClient } else { '（未设置，使用 EdenGM 配置向导选择）' })"
Write-Host "  数据目录：$dataDirFull"
if (-not (Test-Path -LiteralPath (Join-Path $dataDirFull 'catalog.sqlite') -PathType Leaf)) {
    Write-Warning "数据目录缺少 catalog.sqlite：$dataDirFull"
    if ($isSource) {
        Write-Host '  可在仓库根目录使用 tools\DevelopmentClient.ps1 与 tools\Setup-Catalog.ps1 生成，详见 README。'
    }
    else {
        Write-Host '  请将已有 Eden 数据目录中的 catalog.sqlite（以及可选的 world.sqlite）复制到该位置，'
        Write-Host '  或在 config.json 中将 dataDir 指向已有的数据目录。'
    }
}

if ($isSource) {
    $launchExe = Join-Path $repoRoot 'launcher\EdenGM\bin\Release\net10.0-windows\EdenGM.exe'
}
else {
    $launchExe = Join-Path $scriptDir 'EdenGM.exe'
}
Write-Host "下一步：运行 $launchExe"
Write-Host '首次启动会自动打开 GM 管理页；在控制台点击「开服」完成世界初始化后再点击「启动游戏」。'
