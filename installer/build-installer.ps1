# Builds a self-contained Windows installer (.msi) for Dakhl.
# WiX is pinned in .config/dotnet-tools.json (6.0.2); no global install needed.
param(
    [string]$Configuration = 'Release',
    [string]$Runtime = 'win-x64'
)

$ErrorActionPreference = 'Stop'
$root = [System.IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
$project = Join-Path $root 'src\Dakhl.Desktop\Dakhl.Desktop.csproj'
$publish = Join-Path $root 'artifacts\publish'
$artifacts = Join-Path $root 'artifacts'
$toolManifest = Join-Path $root '.config\dotnet-tools.json'

[xml]$projectXml = Get-Content $project
$version = ($projectXml.Project.PropertyGroup | Where-Object { $_.Version } | Select-Object -First 1).Version
if (-not $version) { $version = '1.1.0' }

function Find-SignTool {
    $configured = $env:DAKHL_SIGNTOOL
    if ($configured -and (Test-Path $configured)) { return $configured }

    $kits = Join-Path ${env:ProgramFiles(x86)} 'Windows Kits\10\bin'
    if (-not (Test-Path $kits)) { return $null }

    return (Get-ChildItem $kits -Filter 'signtool.exe' -Recurse -ErrorAction SilentlyContinue |
        Sort-Object FullName -Descending |
        Select-Object -First 1).FullName
}

function Sign-Installer([string]$MsiPath) {
    $thumbprint = $env:DAKHL_SIGN_THUMBPRINT
    $certPath = $env:DAKHL_SIGN_CERT_PATH
    if (-not $thumbprint -and -not $certPath) {
        Write-Output 'Signing skipped (no DAKHL_SIGN_THUMBPRINT or DAKHL_SIGN_CERT_PATH).'
        return
    }

    $signTool = Find-SignTool
    if (-not $signTool) {
        throw 'Code signing was requested but signtool.exe was not found. Set DAKHL_SIGNTOOL to its full path.'
    }

    $signArgs = @('sign', '/fd', 'SHA256', '/tr', 'http://timestamp.digicert.com', '/td', 'SHA256')
    if ($thumbprint) {
        $signArgs += @('/sha1', $thumbprint)
    }
    else {
        if (-not (Test-Path $certPath)) { throw "Signing certificate not found: $certPath" }
        $password = $env:DAKHL_SIGN_CERT_PASSWORD
        if (-not $password) { throw 'DAKHL_SIGN_CERT_PASSWORD must be set when signing with a PFX file.' }
        $signArgs += @('/f', $certPath, '/p', $password)
    }
    $signArgs += $MsiPath

    Write-Output "Signing $MsiPath..."
    & $signTool @signArgs
    if ($LASTEXITCODE -ne 0) { throw 'signtool sign failed.' }

    & $signTool verify /pa $MsiPath
    if ($LASTEXITCODE -ne 0) { throw 'signtool verify failed.' }
}

Write-Output 'Restoring pinned build tools...'
& dotnet tool restore --tool-manifest $toolManifest
if ($LASTEXITCODE -ne 0) { throw 'dotnet tool restore failed.' }

if (Test-Path $publish) { Remove-Item $publish -Recurse -Force }
New-Item -ItemType Directory -Force $publish | Out-Null

Write-Output "Publishing $version ($Runtime, self-contained)..."
dotnet publish $project -c $Configuration -r $Runtime --self-contained true `
    -p:PublishSingleFile=false -p:DebugType=None `
    -p:SatelliteResourceLanguages=en -o $publish -v minimal
if ($LASTEXITCODE -ne 0) { throw 'dotnet publish failed.' }

$filesFragment = Join-Path $PSScriptRoot 'AppFiles.wxs'
& (Join-Path $PSScriptRoot 'generate-files.ps1') -PublishDirectory $publish -Output $filesFragment
if ($LASTEXITCODE -ne 0) { throw 'Component generation failed.' }

$msi = Join-Path $artifacts "Dakhl-$version-$Runtime.msi"
$icon = Join-Path $root 'assets\dakhl.ico'
Write-Output "Building $msi..."
& dotnet wix build -d "Version=$version" -d "IconPath=$icon" `
    (Join-Path $PSScriptRoot 'Dakhl.wxs') $filesFragment -o $msi
if ($LASTEXITCODE -ne 0) { throw 'wix build failed.' }

Sign-Installer $msi
Write-Output "Installer ready: $msi"
