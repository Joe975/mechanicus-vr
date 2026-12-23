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
    Write-PlayerConfig $state $release
    $cfg=Join-Path $dest $ModConfig
    $text=[IO.File]::ReadAllText($cfg)
    Check ($text.Contains('HeadPath = None') -and $text.Contains('VirtualHands = false')) 'physical controls'
    Check ($text.Contains('HudDistance = 0.96') -and $text.Contains('HudPitch = 19')) 'default HUD'
    $layout='v1|EndTurn,View,0.4,0,1,0,0,0,1,1|Skills,World,0,0,1,0,0,0,1,1.25'
    Set-BepInExSettings $cfg @('Panel.AnchorScale=1.1','Seated.TravelMetresPerSecond=0.4',"BattlePanels.Layout=$layout")
    Put "$dest\notes.txt" 'keep me'
    Put "$dest\$PluginFile" 'wrong build'
    Check (!(Test-CurrentCopy $dest $root $release)) 'changed plugin'
    Install-VrCopy $root $state $App $zip $release
    $release.settings.'Panel.AnchorScale'='0.85'
    $release.settings.'Panel.MoveLift'='0.03'
    Write-PlayerConfig $state $release
    $text=[IO.File]::ReadAllText($cfg)
    Check ($text.Contains('AnchorScale = 1.1') -and $text.Contains('TravelMetresPerSecond = 0.4')) 'player settings survive'
    Check ($text.Contains("Layout = $layout")) 'battle panels survive update and seat change'
    Check ($text.Contains('MoveLift = 0.03')) 'new default'
    # What Save writes for Raised and Smooth turn on the headset card. Launching
    # again, even twice, must not undo it.
    $own=@('Seated.SmoothTurn=true','Seated.HeightMetres=0.61','Seated.ForwardMetres=0.63','Panel.HudPitch=0','Panel.HudDistance=1.2')
    Set-BepInExSettings $cfg $own
    foreach ($run in 1..2) {
        Write-PlayerConfig $state $release
        $text=[IO.File]::ReadAllText($cfg)
        foreach ($s in $own) { Check ($text.Contains(($s -replace '^[^.]+\.','' -replace '=',' = '))) "headset setting $s survives launch $run" }
    }
    Set-BepInExSettings $cfg @('Panel.HudPitch=19','Panel.HudDistance=0.96')
    Write-PlayerConfig $state $release
    # A player updating from 0.0.2, whose launcher had written its Raised view.
    $merge="$state\config\defaults.json"
    $was=Get-Content $merge -Raw | ConvertFrom-Json
    $was.'Panel.HudDistance'='1.2'
    Put $merge ($was | ConvertTo-Json)
    Set-BepInExSettings $cfg @('Panel.HudPitch=0','Panel.HudDistance=1.2')
    foreach ($run in 1..2) {
        Write-PlayerConfig $state $release
        $text=[IO.File]::ReadAllText($cfg)
        Check ($text.Contains('HudDistance = 1.2') -and $text.Contains('HudPitch = 0')) "old raised view survives launch $run"
    }
    # The mod writes every setting it knows with its built-in default. A setting
    # added to the preset later must replace that, but not a player's own value.
    [IO.File]::AppendAllText($cfg,"`n[Later]`n# Default value: false`nFresh = false`n`n# Default value: 1`nTuned = 3`n")
    $release.settings | Add-Member -NotePropertyName 'Later.Fresh' -NotePropertyValue 'true'
    $release.settings | Add-Member -NotePropertyName 'Later.Tuned' -NotePropertyValue '2'
    Write-PlayerConfig $state $release
    $text=[IO.File]::ReadAllText($cfg)
    Check ($text.Contains('Fresh = true')) 'setting added to the preset replaces the built-in default'
    Check ($text.Contains('Tuned = 3')) 'setting added to the preset keeps a player value'
    Set-BepInExSettings $cfg @('Later.Fresh=false')
    Write-PlayerConfig $state $release
    Check ([IO.File]::ReadAllText($cfg).Contains('Fresh = false')) 'player can turn a preset setting back off'
    Check ((Get-ChildItem -Path "$state\previous-*\notes.txt").Count -eq 1) 'keep unknown files'
    Reject { Get-OwnedPath $dest '..\x' } 'path traversal'
    Reject { Get-OwnedPath $dest 'Mechanicus_Data\Managed\x.dll' } 'junction traversal'
    Reject { Get-OwnedPath $dest 'C:\x' } 'absolute path'
    Put "$base\saves\a\slot" 'slot'
    $backup=Backup-Saves "$base\saves" $state
    Check ([IO.File]::ReadAllText("$backup\a\slot") -eq 'slot') 'save backup'
    $before=(Get-ChildItem "$state\backups").Count
    $real=$release.pluginHash
    $release.pluginHash='A'*64
    foreach ($run in 1..2) { Backup-SavesOnce "$base\saves" $state $release; Start-Sleep -Milliseconds 5 }
    Check ((Get-ChildItem "$state\backups").Count -eq $before+1) 'one backup per build'
    $release.pluginHash='B'*64
    Backup-SavesOnce "$base\saves" $state $release
    Check ((Get-ChildItem "$state\backups").Count -eq $before+2) 'a new build with the same version backs up again'
    $release.pluginHash=$real
    $phase=Get-VrPhase @('hooks allowed') $false
    Check ($phase.Text -like 'Mod loaded*' -and !$phase.Seen) 'phase before VR'
    $phase=Get-VrPhase @('OpenXR session: eye 1','session state: Focused','noise') $false
    Check ($phase.Text -like 'VR focused*' -and $phase.Seen) 'phase in VR'
    Check (!(Get-VrPhase @('noise','[Error: something') $true).Text) 'an ordinary error in play says nothing'
    Check ((Get-VrPhase @('VR off: render thread still submitting after 500 ms; restarting','OpenXR session closed (stall).') $true).Text -like '*Starting it again*') 'stall restart shown'
    Check ((Get-VrPhase @('VR off: the OpenXR session ended (Exiting)') $true).Text -like 'VR has stopped*') 'VR stop shown'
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
