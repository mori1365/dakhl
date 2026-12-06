# Verifies that the light and dark palettes expose exactly the same resource keys
# and that every DynamicResource referenced by the UI resolves to a definition.
$ErrorActionPreference = 'Stop'

$root = Split-Path -Parent $PSScriptRoot
$desktop = Join-Path $root 'src\Dakhl.Desktop'
$lightPath = Join-Path $desktop 'Themes\Palette.Light.xaml'
$darkPath = Join-Path $desktop 'Themes\Palette.Dark.xaml'
$themePath = Join-Path $desktop 'Themes\Theme.xaml'

function Get-Keys([string]$path) {
    $text = [System.IO.File]::ReadAllText($path)
    $keys = [regex]::Matches($text, 'x:Key="([^"]+)"') | ForEach-Object { $_.Groups[1].Value }
    return [System.Collections.Generic.HashSet[string]]::new([string[]]$keys, [StringComparer]::Ordinal)
}

$light = Get-Keys $lightPath
$dark = Get-Keys $darkPath
$theme = Get-Keys $themePath

$missingInDark = $light | Where-Object { -not $dark.Contains($_) }
$missingInLight = $dark | Where-Object { -not $light.Contains($_) }
$errors = @()
foreach ($key in $missingInDark) { $errors += "Palette.Dark.xaml is missing '$key'" }
foreach ($key in $missingInLight) { $errors += "Palette.Light.xaml is missing '$key'" }

$known = [System.Collections.Generic.HashSet[string]]::new([string[]]($light + $theme), [StringComparer]::Ordinal)
$files = Get-ChildItem $desktop -Recurse -Filter *.xaml |
    Where-Object { $_.FullName -notlike '*\Themes\Palette.*' }
foreach ($file in $files) {
    $text = [System.IO.File]::ReadAllText($file.FullName)
    foreach ($match in [regex]::Matches($text, '\{DynamicResource ([^}]+)\}')) {
        $key = $match.Groups[1].Value.Trim()
        if (-not $known.Contains($key)) {
            $relative = $file.FullName.Substring($root.Length + 1)
            $errors += "$relative references undefined DynamicResource '$key'"
        }
    }
}

if ($errors.Count -gt 0) {
    $errors | ForEach-Object { Write-Host "THEME-ERROR: $_" -ForegroundColor Red }
    exit 1
}

Write-Host "THEME-OK: $($light.Count) palette keys, light/dark parity and all DynamicResource references resolve." -ForegroundColor Green
