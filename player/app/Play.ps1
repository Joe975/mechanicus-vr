param([Parameter(Mandatory)][string]$State)
. "$PSScriptRoot\Setup.ps1"
function Set-Phase([string]$Text) {
    try { [IO.File]::WriteAllText("$State\phase.txt",$Text) } catch { Write-Warning $_.Exception.Message }
}
$guard = $null
$started = $false
try {
    $guard = [IO.File]::Open("$State\play.lock",'OpenOrCreate','ReadWrite','None')
    $issue = Get-PlayIssue
    if ($issue) { throw $issue }
    Restore-Display $State
    $release = Read-Package $PSScriptRoot
    $options = Get-Content -LiteralPath "$State\options.json" -Raw | ConvertFrom-Json
    $game = Join-Path $State 'game'
    if (!(Test-CurrentCopy $game $options.root $release)) { throw 'Game or mod files changed. Click Update.' }
    Set-Phase 'Backing up saves and checking the VR settings...'
    $logs = Join-Path $State 'logs'
    [void][IO.Directory]::CreateDirectory($logs)
    $saves = Join-Path $env:USERPROFILE 'AppData\LocalLow\BulwarkStudios\Mechanicus\Saves'
    if (!(Test-Path -LiteralPath "$State\backup-$($release.version).txt")) {
        $target = Backup-Saves $saves $State
        if ($target) { [IO.File]::WriteAllText("$State\backup-$($release.version).txt",$target) }
    }
    Write-PlayerConfig $State $release $options
    $spec = Get-LaunchSpec $State $release
    $facts = [ordered]@{mod=$release.version; plugin=$release.pluginHash; build=$release.build; os=[Environment]::OSVersion.VersionString
        args=$spec.Arguments; view=$options.view; turn=$options.turn; utc=[DateTime]::UtcNow.ToString('o')}
    [IO.File]::WriteAllText("$logs\session.json",($facts | ConvertTo-Json))
    $log = Join-Path $game 'BepInEx\LogOutput.log'
    if (Test-Path -LiteralPath $log) { [IO.File]::Copy($log,"$logs\previous.log",$true); [IO.File]::Delete($log) }
    Assert-GameClosed
    try {
        Set-VrDisplay $State
        Set-Phase 'Starting the VR copy. Keep the game window in front.'
        $process = [Diagnostics.Process]::Start($spec)
        $started = $true
        $position = 0L
        $phase = 0
        while (!$process.WaitForExit(750)) {
            if ($phase -ge 3 -or !(Test-Path -LiteralPath $log)) { continue }
            try {
                $file = [IO.File]::Open($log,'Open','Read','ReadWrite')
                try {
                    $file.Position = $position
                    $lines = [IO.StreamReader]::new($file).ReadToEnd()
                    $position = $file.Position
                } finally { $file.Dispose() }
                if ($lines -match 'session state: Focused') { Set-Phase 'VR focused. Hold B or Y for one second to recenter.'; $phase=3 }
                elseif ($lines -match 'OpenXR session: eye') { Set-Phase 'OpenXR session created. Put on the headset.'; $phase=2 }
                elseif ($phase -lt 1 -and $lines -match 'hooks allowed') { Set-Phase 'Mod loaded. Waiting for SteamVR...'; $phase=1 }
                elseif ($lines -match '\[Error|OpenXR session closed') { Set-Phase 'Check SteamVR and the game log if VR has not started.' }
            } catch [IO.IOException] { continue }
        }
    } finally {
        if ($started -and !$process.HasExited) { $process.WaitForExit() }
        Restore-Display $State
        Save-ModSettings $State
        if (Test-Path -LiteralPath $log) { [IO.File]::Copy($log,"$logs\last.log",$true) }
    }
    Set-Phase "Game closed (exit $($process.ExitCode)). Display settings restored."
} catch { Set-Phase $_.Exception.Message; exit 1 }
finally { if ($guard) { $guard.Dispose() } }
