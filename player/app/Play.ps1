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
    Backup-SavesOnce $saves $State $release
    Write-PlayerConfig $State $release
    $spec = Get-LaunchSpec $State $release
    $facts = [ordered]@{mod=$release.version; plugin=$release.pluginHash; build=$release.build; os=[Environment]::OSVersion.VersionString
        args=$spec.Arguments; utc=[DateTime]::UtcNow.ToString('o')}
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
        $seen = $false
        $rest = ''
        while (!$process.WaitForExit(750)) {
            if (!(Test-Path -LiteralPath $log)) { continue }
            try {
                $file = [IO.File]::Open($log,'Open','Read','ReadWrite')
                try {
                    $file.Position = $position
                    $new = $rest + [IO.StreamReader]::new($file).ReadToEnd()
                    $position = $file.Position
                } finally { $file.Dispose() }
                # Keep a half-written last line for the next look.
                $lines = $new -split "`r?`n"
                $rest = $lines[-1]
                $found = Get-VrPhase $lines[0..($lines.Count-2)] $seen
                if ($lines.Count -gt 1) { $seen = $found.Seen; if ($found.Text) { Set-Phase $found.Text } }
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
