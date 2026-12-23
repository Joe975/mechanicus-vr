param([Parameter(Mandatory)][string]$Plugin,[Parameter(Mandatory)][string]$Destination)
$ErrorActionPreference='Stop'
$repo=Split-Path -Parent $PSScriptRoot
. "$repo\player\app\Setup.ps1"
$release=Get-Content "$repo\player\app\launch.json" -Raw | ConvertFrom-Json
# The mod reports this version in its log and reports. It must match the package.
$source=[IO.File]::ReadAllText("$repo\plugin\Plugin.cs")
if ($source -notmatch 'const string Version = "([^"]+)"' -or $Matches[1] -ne $release.version) { throw 'Plugin.cs and launch.json have different versions.' }
$name="MechanicusVR-$($release.version)"
$top=Join-Path $Destination $name
if (Test-Path -LiteralPath $Destination) { throw 'Use a fresh package destination.' }
New-Item -ItemType Directory -Path "$top\app" | Out-Null
Copy-Item -LiteralPath "$repo\LICENSE","$repo\player\MechanicusVR.cmd","$repo\player\README.txt","$repo\player\THIRD_PARTY_NOTICES.txt" -Destination $top
$hashes=[ordered]@{}
foreach ($file in 'Setup.ps1','Play.ps1','Window.ps1','launch.json','MechanicusVr.dll') {
    $inputPath=if ($file -eq 'MechanicusVr.dll') { $Plugin } else { "$repo\player\app\$file" }
    [IO.File]::Copy($inputPath,"$top\app\$file")
    $hashes[$file]=Get-Sha256 "$top\app\$file"
}
[IO.File]::WriteAllText("$top\app\files.json",($hashes | ConvertTo-Json))
$null=Read-Package "$top\app"
$zip = Join-Path $Destination "$name.zip"
# Not Compress-Archive: on Windows PowerShell 5.1 it writes backslashes into entry names, which
# the ZIP format doesn't allow and some extractors and mod managers turn into odd file names.
Add-Type -AssemblyName System.IO.Compression, System.IO.Compression.FileSystem
$archive = [IO.Compression.ZipFile]::Open($zip, [IO.Compression.ZipArchiveMode]::Create)
try {
    foreach ($f in Get-ChildItem -LiteralPath $top -Recurse -File | Sort-Object FullName) {
        $entry = "$name/" + $f.FullName.Substring($top.Length + 1).Replace('\', '/')
        [void][IO.Compression.ZipFileExtensions]::CreateEntryFromFile($archive, $f.FullName, $entry, [IO.Compression.CompressionLevel]::Optimal)
    }
} finally { $archive.Dispose() }

$sha=Get-Sha256 $zip
[IO.File]::WriteAllText("$zip.sha256","$sha  $name.zip"+[Environment]::NewLine)
Write-Output "$zip  $sha"
