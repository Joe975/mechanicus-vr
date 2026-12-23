# Steam discovery and runtime checks adapted from Dawn of War IV VR (MIT).
$ErrorActionPreference = 'Stop'
$AppId = '673880'
$PluginFile = 'BepInEx\plugins\MechanicusVr\MechanicusVr.dll'
$ModConfig = 'BepInEx\config\local.mechanicus-vr.cfg'
$GameFiles = @('Mechanicus.exe','UnityPlayer.dll','Galaxy64.dll','GalaxyCSharpGlue.dll','steam_api64.dll')
function Get-Sha256([string]$Path) {
    $stream = [IO.File]::OpenRead($Path)
    try {
        $sha = [Security.Cryptography.SHA256]::Create()
        -join ($sha.ComputeHash($stream) | ForEach-Object { $_.ToString('X2') })
    } finally { $stream.Dispose() }
}


# Steam library folders from libraryfolders.vdf, then the one holding the game's app manifest.
function Find-Game([string]$SteamPath) {
    if (!$SteamPath) {
        $SteamPath = (Get-ItemProperty -Path 'HKCU:\Software\Valve\Steam' -Name SteamPath -ErrorAction SilentlyContinue).SteamPath
    }
    if (!$SteamPath) { return $null }
    $libraries = @($SteamPath)
    $vdf = Join-Path $SteamPath 'steamapps\libraryfolders.vdf'
    if (Test-Path -LiteralPath $vdf) {
        foreach ($m in [regex]::Matches([IO.File]::ReadAllText($vdf), '"path"\s+"([^"]+)"')) {
            $libraries += $m.Groups[1].Value -replace '\\\\', '\'
        }
    }
    foreach ($library in ($libraries | Select-Object -Unique)) {
        $manifest = Join-Path $library "steamapps\appmanifest_$AppId.acf"
        if (!(Test-Path -LiteralPath $manifest)) { continue }
        $dir = [regex]::Match([IO.File]::ReadAllText($manifest), '"installdir"\s+"([^"]+)"').Groups[1].Value
        $root = Join-Path $library "steamapps\common\$dir"
        if (Test-GameRoot $root) { return [IO.Path]::GetFullPath($root) }
    }
    return $null
}


function Test-GameRoot([string]$Root) {
    $Root -and (Test-Path -LiteralPath "$Root\Mechanicus.exe" -PathType Leaf) -and
        (Test-Path -LiteralPath "$Root\Mechanicus_Data\Managed\Assembly-CSharp.dll" -PathType Leaf)
}

function Get-GameBuild([string]$Root,$Release) {
    if (!(Test-GameRoot $Root)) { return 0 }
    foreach ($item in $Release.pins.PSObject.Properties) {
        $p = Join-Path $Root $item.Name
        if (!(Test-Path -LiteralPath $p -PathType Leaf) -or (Get-Sha256 $p) -ne $item.Value) { return 0 }
    }
    return [int]$Release.build
}
# SteamVR must be the active OpenXR runtime. The plugin loads SteamVR's own OpenXR loader.
function Get-OpenXrLoader([string]$RuntimeJson) {
    if (!$RuntimeJson) { $RuntimeJson = $env:XR_RUNTIME_JSON }
    if (!$RuntimeJson) {
        $RuntimeJson = (Get-ItemProperty -Path 'HKLM:\SOFTWARE\Khronos\OpenXR\1' -Name ActiveRuntime -ErrorAction SilentlyContinue).ActiveRuntime
    }
    if (!$RuntimeJson -or !(Test-Path -LiteralPath $RuntimeJson)) { return @{ Ok = $false; Why = 'No OpenXR runtime is set. Open SteamVR settings and make SteamVR the OpenXR runtime.' } }
    if ((Split-Path -Leaf $RuntimeJson) -notlike 'steamxr*') { return @{ Ok = $false; Why = "The OpenXR runtime is $RuntimeJson. Make SteamVR the OpenXR runtime in SteamVR settings." } }
    $loader = Join-Path (Split-Path -Parent $RuntimeJson) 'bin\win64\openxr_loader.dll'
    if (!(Test-Path -LiteralPath $loader)) { return @{ Ok = $false; Why = "SteamVR is missing $loader. Repair SteamVR in Steam." } }
    return @{ Ok = $true; Loader = $loader }
}

# BepInEx 5.4.23.2 downloaded once into the cache and checked against its pinned hash.
function Get-BepInEx([string]$Cache, $Release, [scriptblock]$Download) {
    $zip = Join-Path $Cache $Release.bepinex.file
    if ((Test-Path -LiteralPath $zip) -and (Get-Sha256 $zip) -eq $Release.bepinex.sha256) { return $zip }
    New-Item -ItemType Directory -Force -Path $Cache | Out-Null
    $part = "$zip.part"
    if ($Download) { & $Download $Release.bepinex.url $part }
    else {
        [Net.ServicePointManager]::SecurityProtocol = [Net.SecurityProtocolType]::Tls12
        (New-Object Net.WebClient).DownloadFile($Release.bepinex.url, $part)
    }
    if ((Get-Sha256 $part) -ne $Release.bepinex.sha256) { Remove-Item -LiteralPath $part; throw 'BepInEx download did not match its pinned hash. Try again later.' }
    Move-Item -LiteralPath $part -Destination $zip -Force
    return $zip
}



function Read-Package([string]$App) {
    $files = Get-Content -LiteralPath "$App\files.json" -Raw | ConvertFrom-Json
    foreach ($file in 'MechanicusVr.dll','Setup.ps1','Play.ps1','Window.ps1','launch.json') {
        if (!$files.$file -or (Get-Sha256 "$App\$file") -ne $files.$file) {
            throw "Package mismatch in $file. Extract a fresh release ZIP."
        }
    }
    $release = Get-Content -LiteralPath "$App\launch.json" -Raw | ConvertFrom-Json
    $release | Add-Member -NotePropertyName pluginHash -NotePropertyValue $files.'MechanicusVr.dll'
    $release
}

function Assert-GameClosed {
    if (Get-Process Mechanicus -ErrorAction SilentlyContinue) { throw 'Quit Mechanicus first.' }
}

function Assert-Plain([string]$Path) {
    $item = Get-Item -LiteralPath $Path -Force -ErrorAction SilentlyContinue
    if ($item -and ($item.Attributes -band [IO.FileAttributes]::ReparsePoint)) { throw "Unexpected link at $Path" }
}

function Get-OwnedPath([string]$Dest,[string]$Name) {
    if (!$Name -or ($Name -notmatch '^[A-Za-z0-9_\-. ]+(\\[A-Za-z0-9_\-. ]+)*$')) { throw "Unsafe item $Name" }
    $path = [IO.Path]::GetFullPath($Dest)
    Assert-Plain $path
    foreach ($part in $Name.Split('\')) {
        if ($part.EndsWith('.') -or $part.EndsWith(' ')) { throw "Unsafe item $Name" }
        $path = Join-Path $path $part
        Assert-Plain $path
    }
    return $path
}

function Get-InstallRecord([string]$Dest) {
    $p = Get-OwnedPath $Dest 'owned.json'
    if (!(Test-Path -LiteralPath $p -PathType Leaf)) { return $null }
    $rec = Get-Content -LiteralPath $p -Raw | ConvertFrom-Json
    if ($rec.product -ne 'MechanicusVR' -or !$rec.files -or !$rec.root) { throw 'Unrecognised install record.' }
    return $rec
}

function Test-CurrentCopy([string]$Dest,[string]$Root,$Release) {
    $rec = Get-InstallRecord $Dest
    if (!$rec -or $rec.root -ne $Root -or $rec.version -ne $Release.version -or
        !(Get-GameBuild $Root $Release) -or !(Get-GameBuild $Dest $Release)) { return $false }
    $link = Get-Item -LiteralPath "$Dest\Mechanicus_Data" -Force
    if ($link.LinkType -ne 'Junction' -or @($link.Target)[0].TrimEnd('\') -ne (Join-Path $Root 'Mechanicus_Data')) { return $false }
    foreach ($f in $rec.files.PSObject.Properties) {
        $path = Get-OwnedPath $Dest $f.Name
        if (!(Test-Path -LiteralPath $path -PathType Leaf) -or (Get-Sha256 $path) -ne $f.Value) { return $false }
    }
    $dll = Get-OwnedPath $Dest $PluginFile
    return ((Test-Path -LiteralPath $dll -PathType Leaf) -and (Get-Sha256 $dll) -eq $Release.pluginHash)
}

function Remove-VrCopy([string]$Dest) {
    Assert-GameClosed
    $rec = Get-InstallRecord $Dest
    if (!$rec) { throw 'No owned Mechanicus VR installation here.' }
    # Validate every entry before deleting anything. Never walk the data junction.
    $paths = @($rec.files.PSObject.Properties | ForEach-Object { Get-OwnedPath $Dest $_.Name })
    $dirs = @($rec.dirs | ForEach-Object { Get-OwnedPath $Dest $_ })
    $link = Get-Item -LiteralPath "$Dest\Mechanicus_Data" -Force -ErrorAction SilentlyContinue
    if ($link) {
        if ($link.LinkType -ne 'Junction') { throw 'Unexpected data directory. Leaving it untouched.' }
        [IO.Directory]::Delete($link.FullName,$false)
    }
    foreach ($f in $paths) { if ([IO.File]::Exists($f)) { [IO.File]::Delete($f) } }
    [IO.File]::Delete("$Dest\owned.json")
    foreach ($dir in @($dirs | Sort-Object Length -Descending) + @($Dest)) {
        if ([IO.Directory]::Exists($dir) -and [IO.Directory]::GetFileSystemEntries($dir).Length -eq 0) {
            [IO.Directory]::Delete($dir,$false)
        }
    }
}

function Install-VrCopy([string]$Root,[string]$State,[string]$App,[string]$Zip,$Release) {
    Assert-GameClosed
    $Root = [IO.Path]::GetFullPath($Root).TrimEnd('\')
    $State = [IO.Path]::GetFullPath($State).TrimEnd('\')
    if (($State+'\').StartsWith($Root+'\',[StringComparison]::OrdinalIgnoreCase)) { throw 'Install outside the Steam folder.' }
    if (!(Get-GameBuild $Root $Release)) { throw 'Game version changed. Wait for a compatible release.' }
    if ((Get-Sha256 $Zip) -ne $Release.bepinex.sha256) { throw 'BepInEx archive mismatch.' }
    Assert-Plain $State
    $dest = Join-Path $State 'game'
    if ((Test-Path -LiteralPath $dest) -and !(Get-InstallRecord $dest)) { throw 'The destination contains an unknown installation.' }
    $stage = Join-Path $State ('install-' + [guid]::NewGuid().ToString('N'))
    [void][IO.Directory]::CreateDirectory($stage)
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    [IO.Compression.ZipFile]::ExtractToDirectory($Zip,$stage)
    foreach ($f in $GameFiles) { [IO.File]::Copy("$Root\$f","$stage\$f") }
    [IO.File]::WriteAllText("$stage\steam_appid.txt",$AppId,[Text.Encoding]::ASCII)
    [void][IO.Directory]::CreateDirectory((Split-Path -Parent "$stage\$PluginFile"))
    [void][IO.Directory]::CreateDirectory("$stage\BepInEx\config")
    [IO.File]::Copy("$App\MechanicusVr.dll","$stage\$PluginFile")
    if ((Get-Sha256 "$stage\$PluginFile") -ne $Release.pluginHash) { throw 'Mod DLL changed. Extract the ZIP again.' }
    $files = [ordered]@{}
    $dirs = @()
    foreach ($entry in Get-ChildItem -LiteralPath $stage -Recurse -Force) {
        $name = $entry.FullName.Substring($stage.Length+1)
        if ($entry.PSIsContainer) { $dirs += $name }
        else { $files[$name] = Get-Sha256 $entry.FullName }
    }
    $rec = [ordered]@{product='MechanicusVR'; version=$Release.version; root=$Root; files=$files; dirs=$dirs}
    [IO.File]::WriteAllText("$stage\owned.json",($rec | ConvertTo-Json -Depth 5))
    $old = Join-Path $State ('previous-' + [guid]::NewGuid().ToString('N'))
    try {
        New-Item -ItemType Junction -Path "$stage\Mechanicus_Data" -Target "$Root\Mechanicus_Data" | Out-Null
        if (!(Test-CurrentCopy $stage $Root $Release)) { throw 'The new VR copy failed verification.' }
        Assert-GameClosed
        if (Test-Path -LiteralPath $dest) {
            Save-ModSettings $State
            [IO.Directory]::Move($dest,$old)
        }
        try { [IO.Directory]::Move($stage,$dest) }
        catch { if (Test-Path -LiteralPath $old) { [IO.Directory]::Move($old,$dest) }; throw }
    } finally {
        if (Test-Path -LiteralPath "$stage\owned.json") { Remove-VrCopy $stage }
    }
    if (Test-Path -LiteralPath $old) { Remove-VrCopy $old }
}

function Save-ModSettings([string]$State) {
    $source = Get-OwnedPath "$State\game" $ModConfig
    if (Test-Path -LiteralPath $source -PathType Leaf) {
        $out = Get-OwnedPath $State 'config\local.mechanicus-vr.cfg'
        [void][IO.Directory]::CreateDirectory((Split-Path -Parent $out))
        [IO.File]::Copy($source,$out,$true)
    }
}

function Uninstall-Player([string]$State) {
    Assert-GameClosed
    $base = [IO.Path]::GetFullPath($State).TrimEnd('\')
    $dest = Get-OwnedPath $base 'game'
    if (!(Get-InstallRecord $dest)) { throw 'No private installation found.' }
    Save-ModSettings $base
    # Retire the whole private folder before removing its owned files.
    # Preserve settings and any unrecognised files outside the next install.
    $old = Join-Path $base ('removed-' + [guid]::NewGuid().ToString('N'))
    [IO.Directory]::Move($dest,$old)
    try { Remove-VrCopy $old }
    catch {
        if ([IO.Directory]::Exists($old) -and ![IO.Directory]::Exists($dest)) { [IO.Directory]::Move($old,$dest) }
        throw
    }
}

function Backup-Saves([string]$Saves,[string]$State) {
    if (!(Test-Path -LiteralPath $Saves -PathType Container)) { return }
    $backup = Join-Path $State ("backups\saves-{0:yyyyMMdd-HHmmss-fff}" -f (Get-Date))
    [void][IO.Directory]::CreateDirectory((Split-Path -Parent $backup))
    Copy-Item -LiteralPath $Saves -Destination $backup -Recurse -Force
    return $backup
}

# Once for each build of the mod, even when two builds share a version number.
function Backup-SavesOnce([string]$Saves,[string]$State,$Release) {
    $mark = Join-Path $State "backup-$($Release.version)-$($Release.pluginHash.Substring(0,8)).txt"
    if (Test-Path -LiteralPath $mark) { return }
    $target = Backup-Saves $Saves $State
    if ($target) { [IO.File]::WriteAllText($mark,$target) }
}

# What the game log says about the headset. Returns the last change in these lines, or nothing.
function Get-VrPhase([string[]]$Lines,[bool]$Seen) {
    $text = $null
    foreach ($line in $Lines) {
        if ($line -match 'session state: Focused') { $text='VR focused. Hold B or Y for one second to recenter.'; $Seen=$true }
        elseif ($line -match 'OpenXR session: eye') { $text='OpenXR session created. Put on the headset.' }
        elseif ($line -match 'VR off: .*; restarting') { $text='VR stopped for a moment. Starting it again...' }
        elseif ($Seen -and $line -match 'VR off: ') { $text='VR has stopped. Quit the game, then click Play in VR again.' }
        elseif (!$Seen -and $line -match 'hooks allowed') { $text='Mod loaded. Waiting for SteamVR...' }
        elseif (!$Seen -and $line -match '\[Error|OpenXR session closed') { $text='Check SteamVR and the game log if VR has not started.' }
    }
    [pscustomobject]@{Text=$text; Seen=$Seen}
}

function Set-BepInExSettings([string]$Path, [string[]]$Settings) {
    $lines = New-Object System.Collections.Generic.List[string]
    if (Test-Path -LiteralPath $Path) { foreach ($l in [IO.File]::ReadAllLines($Path)) { $lines.Add($l) } }
    foreach ($s in $Settings) {
        if ($s -notmatch '^\s*([^.=]+)\.([^=]+?)\s*=(.*)$') { throw "Setting '$s' is not Section.Key=Value" }
        $section = $Matches[1].Trim(); $key = $Matches[2].Trim(); $value = $Matches[3].Trim()
        $start = -1
        for ($i = 0; $i -lt $lines.Count; $i++) { if ($lines[$i].Trim() -eq "[$section]") { $start = $i; break } }
        if ($start -lt 0) {
            $lines.Add(''); $lines.Add("[$section]"); $lines.Add("$key = $value"); continue
        }
        $end = $lines.Count
        for ($i = $start + 1; $i -lt $lines.Count; $i++) { if ($lines[$i].Trim().StartsWith('[')) { $end = $i; break } }
        $done = $false
        for ($i = $start + 1; $i -lt $end; $i++) {
            if ($lines[$i] -match "^\s*$([regex]::Escape($key))\s*=") { $lines[$i] = "$key = $value"; $done = $true; break }
        }
        if (-not $done) { $lines.Insert($start + 1, "$key = $value") }
    }
    $dir = Split-Path -Parent $Path
    if ($dir -and -not (Test-Path -LiteralPath $dir)) { New-Item -ItemType Directory -Force $dir | Out-Null }
    [IO.File]::WriteAllLines($Path, $lines.ToArray(), (New-Object Text.UTF8Encoding $false))
}


function Write-PlayerConfig([string]$State,$Release) {
    $path = Get-OwnedPath "$State\game" $ModConfig
    $saved = Get-OwnedPath $State 'config\local.mechanicus-vr.cfg'
    $base = Get-OwnedPath $State 'config\defaults.json'
    if (!(Test-Path -LiteralPath $path) -and (Test-Path -LiteralPath $saved)) { [IO.File]::Copy($saved,$path) }
    $current = @{}
    $builtIn = @{}
    $section = ''
    $default = $null
    if (Test-Path -LiteralPath $path) {
        foreach ($line in [IO.File]::ReadAllLines($path)) {
            if ($line -match '^\s*\[([^\]]+)\]') { $section = $Matches[1]; $default = $null }
            elseif ($line -match '^\s*# Default value:\s*(.*)$') { $default = $Matches[1].Trim() }
            elseif ($line -match '^\s*([^#;=]+?)\s*=\s*(.*)$') {
                $key = "$section.$($Matches[1])"
                $current[$key] = $Matches[2].Trim()
                if ($null -ne $default) { $builtIn[$key] = $default }
                $default = $null
            }
        }
    }
    $old = if (Test-Path -LiteralPath $base) { Get-Content -LiteralPath $base -Raw | ConvertFrom-Json }
    $values = @{}
    # Remember the applied preset as the merge base so the player's own values
    # survive updates. The seat, turning and HUD belong to the headset's settings card.
    $defaults = $Release.settings
    # Launchers up to 0.0.2 stored the HUD distance of their Raised view as the
    # default. Keep it as the player's choice.
    if ($old -and $old.'Panel.HudDistance' -eq '1.2') { $old.'Panel.HudDistance' = '' }
    foreach ($item in $defaults.PSObject.Properties) {
        $key = $item.Name
        $forced = $key -like 'Test.*' -or $key -in 'OpenXR.Enabled','Stereo.Enabled','Stereo.SourceCamera'
        # The mod writes its own default for every setting. For a setting new to this
        # preset, only a different value is the player's choice.
        $untouched = $old -and !$old.PSObject.Properties[$key] -and $builtIn.ContainsKey($key) -and $builtIn[$key] -eq $current[$key]
        if ($forced -or $untouched -or !$current.ContainsKey($key) -or ($old -and $old.$key -eq $current[$key])) {
            $values[$key] = $item.Value
        }
    }
    Set-BepInExSettings $path @($values.Keys | Sort-Object | ForEach-Object { "$_=$($values[$_])" })
    Save-ModSettings $State
    [IO.File]::WriteAllText($base,($defaults | ConvertTo-Json))
}

# Save only the seven display values affected by the VR window. Restore a
# missing value to missing and leave game progress and other preferences alone.
$DisplayKey = 'Software\BulwarkStudios\Mechanicus'
    $WindowValues = [ordered]@{
        'Settings_Fullscreen_h2532838880' = 0
        'Settings_Resolution_Width_h1800158120' = 1280
        'Settings_Resolution_Height_h2763017425' = 720
        'Settings_Resolution_Refresh_Rate_h3907534094' = 60
        'Screenmanager Is Fullscreen mode_h3981298716' = 0
        'Screenmanager Resolution Width_h182942802' = 1280
        'Screenmanager Resolution Height_h2627697771' = 720
    }

function Restore-Display([string]$State) {
    $lock = Get-OwnedPath $State 'display.json'
    if (!(Test-Path -LiteralPath $lock)) { return }
    Assert-GameClosed
    $original = Get-Content -LiteralPath $lock -Raw | ConvertFrom-Json
    $key = [Microsoft.Win32.Registry]::CurrentUser.CreateSubKey($DisplayKey)
    try {
        foreach ($name in $WindowValues.Keys) {
            if ($null -eq $original.$name) { $key.DeleteValue($name,$false) }
            else { $key.SetValue($name,[int]$original.$name,[Microsoft.Win32.RegistryValueKind]::DWord) }
        }
    } finally { $key.Close() }
    [IO.File]::Delete($lock)
}

function Set-VrDisplay([string]$State) {
    Restore-Display $State
    $original = [ordered]@{}
    $key = [Microsoft.Win32.Registry]::CurrentUser.CreateSubKey($DisplayKey)
    try {
        foreach ($name in $WindowValues.Keys) {
            $original[$name] = $key.GetValue($name)
            if ($null -ne $original[$name] -and $key.GetValueKind($name) -ne 'DWord') { throw "Unsupported game setting $name" }
        }
        [IO.File]::WriteAllText("$State\display.json",($original | ConvertTo-Json))
        foreach ($name in $WindowValues.Keys) { $key.SetValue($name,$WindowValues[$name],[Microsoft.Win32.RegistryValueKind]::DWord) }
    } finally { $key.Close() }
}

function Get-LaunchSpec([string]$State,$Release) {
    $game = Join-Path $State 'game'
    $info = New-Object Diagnostics.ProcessStartInfo
    $info.UseShellExecute = $false
    $info.FileName = Join-Path $game 'Mechanicus.exe'
    $info.WorkingDirectory = $game
    $info.Arguments = $Release.args -join ' '
    $info.EnvironmentVariables.Remove('MECHVR_RUN_DIR')
    foreach ($entry in $Release.environment.PSObject.Properties) { $info.EnvironmentVariables[$entry.Name] = $entry.Value }
    return $info
}

function Get-PlayIssue {
    if (![Environment]::Is64BitProcess) { return 'Use the 64-bit version of Windows PowerShell.' }
    $user = [Security.Principal.WindowsPrincipal]::new([Security.Principal.WindowsIdentity]::GetCurrent())
    if ($user.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) { return 'Open the launcher without Run as administrator.' }
    foreach ($name in 'steam','vrserver') {
        $client = Get-Process -Name $name -ErrorAction SilentlyContinue | Select-Object -First 1
        if (!$client) { return 'Start Steam and SteamVR, connect your headset and click Refresh.' }
        if (!$client.Path) { return 'Restart Steam and SteamVR without administrator privileges.' }
    }
    $xr = Get-OpenXrLoader
    if (!$xr.Ok) { return $xr.Why }
    if (Get-Process Mechanicus -ErrorAction SilentlyContinue) { return 'Quit Mechanicus first.' }
    return ''
}
