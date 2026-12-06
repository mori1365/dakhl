# Builds a self-contained Windows installer (.msi) for Dakhl.
# Prerequisite: dotnet tool install --global wix
param(
    [string]$Configuration = 'Release',
    [string]$Runtime = 'win-x64'
)

$ErrorActionPreference = 'Stop'
$root = [System.IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
$project = Join-Path $root 'src\Dakhl.Desktop\Dakhl.Desktop.csproj'
$publish = Join-Path $root 'artifacts\publish'
$artifacts = Join-Path $root 'artifacts'

[xml]$projectXml = Get-Content $project
$version = ($projectXml.Project.PropertyGroup | Where-Object { $_.Version } | Select-Object -First 1).Version
if (-not $version) { $version = '1.1.0' }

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

if (-not (Get-Command wix -ErrorAction SilentlyContinue)) {
    throw 'WiX Toolset not found. Install it with: dotnet tool install --global wix'
}

$msi = Join-Path $artifacts "Dakhl-$version-$Runtime.msi"
$icon = Join-Path $root 'assets\dakhl.ico'
Write-Output "Building $msi..."
wix build -d Version=$version -d IconPath=$icon (Join-Path $PSScriptRoot 'Dakhl.wxs') $filesFragment -o $msi
if ($LASTEXITCODE -ne 0) { throw 'wix build failed.' }

Write-Output "Installer ready: $msi"
