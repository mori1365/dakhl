# Generates a WiX component fragment for every file in the publish folder.
param(
    [Parameter(Mandatory = $true)][string]$PublishDirectory,
    [Parameter(Mandatory = $true)][string]$Output
)

$publish = [System.IO.Path]::GetFullPath($PublishDirectory)
if (-not (Test-Path $publish)) { throw "Publish directory not found: $publish" }

$md5 = [System.Security.Cryptography.MD5]::Create()
function New-StableGuid([string]$text) {
    $bytes = [System.Text.Encoding]::UTF8.GetBytes($text.ToLowerInvariant())
    return ([System.Guid]::new($md5.ComputeHash($bytes))).ToString().ToUpperInvariant()
}

$builder = New-Object System.Text.StringBuilder
[void]$builder.AppendLine('<?xml version="1.0" encoding="utf-8"?>')
[void]$builder.AppendLine('<Wix xmlns="http://wixtoolset.org/schemas/v4/wxs">')
[void]$builder.AppendLine('  <Fragment>')
[void]$builder.AppendLine('    <ComponentGroup Id="AppFiles" Directory="INSTALLFOLDER">')

$files = Get-ChildItem $publish -Recurse -File | Sort-Object FullName
foreach ($file in $files) {
    $relative = $file.FullName.Substring($publish.Length).TrimStart('\', '/')
    $guid = New-StableGuid $relative
    $id = $guid.Replace('-', '')
    $source = [System.Security.SecurityElement]::Escape($file.FullName)
    [void]$builder.AppendLine("      <Component Id=`"cmp_$id`" Guid=`"$guid`">")
    [void]$builder.AppendLine("        <File Id=`"fil_$id`" Source=`"$source`" KeyPath=`"no`" />")
    [void]$builder.AppendLine("        <RegistryValue Root=`"HKCU`" Key=`"Software\Dakhl\Components`" Name=`"cmp_$id`" Type=`"integer`" Value=`"1`" KeyPath=`"yes`" />")
    [void]$builder.AppendLine('      </Component>')
}

[void]$builder.AppendLine('    </ComponentGroup>')
[void]$builder.AppendLine('  </Fragment>')
[void]$builder.AppendLine('</Wix>')

$outputPath = [System.IO.Path]::GetFullPath($Output)
[System.IO.Directory]::CreateDirectory([System.IO.Path]::GetDirectoryName($outputPath)) | Out-Null
[System.IO.File]::WriteAllText($outputPath, $builder.ToString(), (New-Object System.Text.UTF8Encoding($false)))
Write-Output "Wrote $outputPath with $($files.Count) files"
