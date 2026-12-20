param([Parameter(Mandatory)][string]$GameDir)
$ErrorActionPreference='Stop'
$repo=Split-Path -Parent $PSScriptRoot
& "$repo\tests\SourceAudit.ps1" -Repo $repo
. "$repo\player\app\Setup.ps1"
$release=Get-Content -LiteralPath "$repo\player\app\launch.json" -Raw | ConvertFrom-Json
$GameDir=(Resolve-Path -LiteralPath $GameDir).Path
if (!(Get-GameBuild $GameDir $release)) { throw 'Expected a supported Steam installation.' }
$zip=Get-BepInEx "$repo\build\downloads" $release
$dir=Join-Path $repo ('build\release-'+[guid]::NewGuid().ToString('N'))
Add-Type -AssemblyName System.IO.Compression.FileSystem
[IO.Compression.ZipFile]::ExtractToDirectory($zip,"$dir\loader")
dotnet build "$repo\plugin" -c Release "-p:GameDir=$GameDir" "-p:BepInExCore=$dir\loader\BepInEx\core" -p:DebugType=None --nologo -v q
if ($LASTEXITCODE) { throw 'Plugin build failed.' }
dotnet test "$repo\tests\MechanicusVr.Tests" --nologo -v q
if ($LASTEXITCODE) { throw 'Core tests failed.' }
& "$repo\scripts\package-player.ps1" -Plugin "$repo\build\plugin\bin\Release\net35\MechanicusVr.dll" -Destination "$dir\package"
& "$repo\tests\PlayerTests.ps1" -App "$dir\package\MechanicusVR-$($release.version)\app" -Scratch $dir
Write-Output "Package in $dir\package"
