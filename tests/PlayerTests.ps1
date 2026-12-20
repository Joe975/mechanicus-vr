# Disposable files and a private test key only. Never starts a game or changes the actual profile.
param([Parameter(Mandatory)][string]$App,[string]$Scratch=$env:TEMP)
$ErrorActionPreference='Stop'
. "$App\Setup.ps1"
$release=Read-Package $App
$id=[guid]::NewGuid().ToString('N')
$base=[IO.Path]::GetFullPath((Join-Path $Scratch "mech-test-$id"))
$state=Join-Path $base 'VR test'
$dest=Join-Path $state 'game'
$fake=Join-Path $base 'Fake Steam'
$root=Join-Path $fake 'steamapps\common\Mechanicus'
$DisplayKey="Software\MechanicusVrTest-$id"
$script:count=0
function Check([bool]$ok,[string]$case) { if (!$ok) { throw "FAIL $case" }; $script:count++ }
function Reject([scriptblock]$Action,[string]$Why) {
    $rejected=$false
    try { & $Action | Out-Null } catch { $rejected=$true }
    Check $rejected $Why
}
function Put([string]$file,[string]$value) {
    [void][IO.Directory]::CreateDirectory((Split-Path -Parent $file))
    [IO.File]::WriteAllText($file,$value)
}
try {
    $license=[IO.File]::ReadAllText((Join-Path (Split-Path -Parent $App) 'LICENSE')).Trim()
    Check ($license.StartsWith('MIT License') -and $license.EndsWith('SOFTWARE.')) 'MIT terms without other game notices'
    foreach ($item in $release.pins.PSObject.Properties) {
        $path=Join-Path $root $item.Name
        Put $path $item.Name
        $item.Value=Get-Sha256 $path
    }
    foreach ($file in $GameFiles) { if (!(Test-Path "$root\$file")) { Put "$root\$file" 'fixture' } }
    Put "$fake\steamapps\appmanifest_673880.acf" '"installdir" "Mechanicus"'
    Check ((Find-Game $fake) -eq $root) 'Steam library discovery'
    Check ((Get-GameBuild $root $release) -eq 14431362) 'all game pins'
    Put "$base\runtime\steamxr_win64.json" '{}'
    Check (!(Get-OpenXrLoader "$base\runtime\steamxr_win64.json").Ok) 'missing OpenXR loader'
    Put "$base\runtime\bin\win64\openxr_loader.dll" 'fake'
    Check (Get-OpenXrLoader "$base\runtime\steamxr_win64.json").Ok 'OpenXR fixture'
    Put "$base\payload\BepInEx\core\BepInEx.dll" 'test'
    Put "$base\payload\winhttp.dll" 'proxy'
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    [IO.Compression.ZipFile]::CreateFromDirectory("$base\payload","$base\loader.zip")
    $release.bepinex.sha256=Get-Sha256 "$base\loader.zip"
    Reject { Get-BepInEx "$state\dl" $release { param($url,$part) Put $part 'bad' } } 'wrong archive refused'
    $zip=Get-BepInEx "$state\dl" $release { param($url,$part) [IO.File]::Copy("$base\loader.zip",$part) }
    Check ((Get-BepInEx "$state\dl" $release {throw 'cache ignored'}) -eq $zip) 'verified cache'
    Reject { Install-VrCopy $root "$root\copy" $App $zip $release } 'Steam never modified'
    Put "$root\Mechanicus.exe" 'changed'
    Reject { Install-VrCopy $root $state $App $zip $release } 'new build refused'
    Check (!(Test-Path $dest)) 'no write after rejection'
    Put "$root\Mechanicus.exe" 'Mechanicus.exe'
    Install-VrCopy $root $state $App $zip $release
    Check (Test-CurrentCopy $dest $root $release) 'installed copy'
    Check (!(Test-Path "$root\winhttp.dll")) 'private proxy'
    $spec=Get-LaunchSpec $state $release
    Check ($spec.Arguments -eq '-screen-fullscreen 0 -screen-width 1280 -screen-height 720') 'tested arguments'
    Check ($spec.EnvironmentVariables['SteamAppId'] -eq '673880' -and $spec.EnvironmentVariables['SteamGameId'] -eq '673880') 'Steam environment'
    Check (!$spec.EnvironmentVariables.ContainsKey('MECHVR_RUN_DIR')) 'no driver'
    $options=[pscustomobject]@{turn='Snap';view='Standard'}
    Write-PlayerConfig $state $release $options
    $cfg=Join-Path $dest $ModConfig
    $text=[IO.File]::ReadAllText($cfg)
    Check ($text.Contains('HeadPath = None') -and $text.Contains('VirtualHands = false')) 'physical controls'
    Check ($text.Contains('HeightMetres = 0.45') -and $text.Contains('HudPitch = 19')) 'original seat'
    Set-BepInExSettings $cfg @('Panel.AnchorScale=1.1','Seated.TravelMetresPerSecond=0.4')
    Put "$dest\notes.txt" 'keep me'
    Put "$dest\$PluginFile" 'wrong build'
    Check (!(Test-CurrentCopy $dest $root $release)) 'changed plugin'
    Install-VrCopy $root $state $App $zip $release
    $release.settings.'Panel.AnchorScale'='0.85'
    $release.settings.'Panel.MoveLift'='0.03'
    $options.view='Raised'
    $options.turn='Smooth'
    Write-PlayerConfig $state $release $options
    $text=[IO.File]::ReadAllText($cfg)
    Check ($text.Contains('AnchorScale = 1.1') -and $text.Contains('TravelMetresPerSecond = 0.4')) 'player settings survive'
    Check ($text.Contains('MoveLift = 0.03')) 'new default'
    Check ($text.Contains('HeightMetres = 0.61') -and $text.Contains('ForwardMetres = 0.63') -and $text.Contains('HudPitch = 0')) 'raised preset'
    Check ($text.Contains('SmoothTurn = true')) 'turn choice'
    Check ((Get-ChildItem -Path "$state\previous-*\notes.txt").Count -eq 1) 'keep unknown files'
    Reject { Get-OwnedPath $dest '..\x' } 'path traversal'
    Reject { Get-OwnedPath $dest 'Mechanicus_Data\Managed\x.dll' } 'junction traversal'
    Reject { Get-OwnedPath $dest 'C:\x' } 'absolute path'
    Put "$base\saves\a\slot" 'slot'
    $backup=Backup-Saves "$base\saves" $state
    Check ([IO.File]::ReadAllText("$backup\a\slot") -eq 'slot') 'save backup'
    $k=[Microsoft.Win32.Registry]::CurrentUser.CreateSubKey($DisplayKey)
    $k.SetValue('Other',42)
    $k.SetValue('Settings_Fullscreen_h2532838880',1)
    $k.Close()
    Set-VrDisplay $state
    Check (Test-Path "$state\display.json") 'recovery file'
    Set-VrDisplay $state
    Restore-Display $state
    $k=[Microsoft.Win32.Registry]::CurrentUser.OpenSubKey($DisplayKey)
    Check ($k.GetValue('Other') -eq 42 -and $k.GetValue('Settings_Fullscreen_h2532838880') -eq 1 -and $k.ValueCount -eq 2) 'recovery and unrelated keys'
    $k.Close()
    Uninstall-Player $state
    Check (!(Test-Path $dest) -and (Test-Path "$state\config\local.mechanicus-vr.cfg")) 'uninstall and keep settings'
    Install-VrCopy $root $state $App $zip $release
    Check (Test-CurrentCopy $dest $root $release) 'reinstall'
    Uninstall-Player $state
    Check ((Get-GameBuild $root $release) -eq 14431362 -and (Test-Path "$backup\a\slot")) 'original files survive'
    Write-Output "PASS $script:count player checks"
} finally {
    [Microsoft.Win32.Registry]::CurrentUser.DeleteSubKey($DisplayKey,$false)
    # The fixture lives in its own unique scratch directory. Keep it for diagnosis.
}
