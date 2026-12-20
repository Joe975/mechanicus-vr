param([string]$State, [switch]$Smoke, [string]$Preview)
. "$PSScriptRoot\Setup.ps1"
Add-Type -AssemblyName System.Windows.Forms,System.Drawing
[Windows.Forms.Application]::EnableVisualStyles()
if (!$State) { $State=Join-Path $env:LOCALAPPDATA 'MechanicusVR\player' }
$dest=Join-Path $State 'game'
$prefs=Join-Path $State 'options.json'
$script:source=Find-Game
try {
    $release=Read-Package $PSScriptRoot
    if (!$Smoke -and !(Get-Process Mechanicus -ErrorAction SilentlyContinue)) { Restore-Display $State }
    if (Test-Path -LiteralPath $prefs) {
        $saved=Get-Content -LiteralPath $prefs -Raw | ConvertFrom-Json
        if ($saved.root) { $script:source=$saved.root }
    }
} catch {
    if ($Smoke) { throw }
    [void][Windows.Forms.MessageBox]::Show($_.Exception.Message,'Mechanicus VR')
    exit 1
}
$window=New-Object Windows.Forms.Form
$window.Text="Mechanicus VR   /   $($release.version)   /   Experimental"
$window.ClientSize=[Drawing.Size]::new(706,632)
$window.Font=[Drawing.Font]::new('Segoe UI',10)
$window.StartPosition='CenterScreen'
$window.FormBorderStyle='FixedDialog'
$window.MaximizeBox=$false
$window.AutoScaleMode='Dpi'
$window.BackColor=[Drawing.Color]::FromArgb(246,246,242)
$bold=[Drawing.Font]::new('Segoe UI',10,[Drawing.FontStyle]::Bold)
function Add-Row($type,$caption,$x,$y,$w,$h=30) {
    $c=New-Object "Windows.Forms.$type"
    $c.Location=[Drawing.Point]::new($x,$y)
    $c.Size=[Drawing.Size]::new($w,$h)
    $c.Text=$caption
    $window.Controls.Add($c)
    return $c
}
$heading=Add-Row Label 'Mechanicus VR' 24 16 430 42
$heading.Font=[Drawing.Font]::new('Segoe UI',20,[Drawing.FontStyle]::Bold)
$heading.ForeColor=[Drawing.Color]::FromArgb(22,77,69)
$badge=Add-Row Label "EXPERIMENTAL    /    $($release.version)" 490 31 205
$badge.Font=$bold
$null=Add-Row Label 'Unofficial free fan mod. Installs a separate VR copy and shares your regular saves. Windows Firewall may ask about the copy on first launch.' 28 66 642 46
foreach ($r in @(@('1    Steam game',130),@('2    Headset',186),@('3    Game version',242),@('4    VR copy',298),@('5    Play in VR',362))) {
    $label=Add-Row Label $r[0] 28 $r[1] 170
    $label.Font=$bold
}
$gameText=Add-Row Label '' 206 130 348 50
$gameText.AutoEllipsis=$true
$change=Add-Row Button 'Change...' 569 123 106 32
$runtimeText=Add-Row Label '' 206 186 348 52
$refresh=Add-Row Button 'Refresh' 569 179 106 32
$buildText=Add-Row Label '' 206 242 456 46
$installText=Add-Row Label '' 206 298 348 52
$install=Add-Row Button 'Install' 569 291 106 32
$null=Add-Row Label 'Seated view' 206 360 150
$null=Add-Row Label 'Turning' 468 360 150
$view=Add-Row ComboBox '' 206 387 242
$turn=Add-Row ComboBox '' 468 387 205
$view.DropDownStyle=$turn.DropDownStyle='DropDownList'
$view.Items.AddRange(@('Standard','Raised','Custom'))
$turn.Items.AddRange(@('Snap','Smooth'))
$view.SelectedIndex=[Math]::Max(0,$view.Items.IndexOf([string]$saved.view))
$turn.SelectedIndex=[Math]::Max(0,$turn.Items.IndexOf([string]$saved.turn))
$null=Add-Row Label 'Hold B or Y to recenter. Click the left stick on the main menu for controls. Keep the game window in front. Use Raised if the deployment bar covers your units.' 28 435 644 49
$play=Add-Row Button 'Play in VR' 30 498 218 45
$play.BackColor=[Drawing.Color]::FromArgb(24,92,81)
$play.ForeColor=[Drawing.Color]::White
$play.Font=$bold
$report=Add-Row Button 'Save report' 261 498 131 45
$updates=Add-Row Button 'Releases' 404 498 129 45
$uninstall=Add-Row Button 'Uninstall' 545 498 130 45
$status=Add-Row Label 'Start Steam and SteamVR before playing.' 28 565 645 64
function Save-Options {
    [void][IO.Directory]::CreateDirectory($State)
    $options=[ordered]@{root=$script:source; view=$view.SelectedItem; turn=$turn.SelectedItem}
    [IO.File]::WriteAllText($prefs,($options | ConvertTo-Json))
}
function Update-Steps {
    $install.Enabled=$play.Enabled=$uninstall.Enabled=$false
    try {
        $found=Test-GameRoot $script:source
        $gameText.Text=if ($found) { $script:source } else { 'Choose the folder containing Mechanicus.exe.' }
        $issue=Get-PlayIssue
        $runtimeText.Text=if ($issue) { $issue } else { 'Steam and SteamVR ready for OpenXR.' }
        $build=Get-GameBuild $script:source $release
        $buildText.Text=if (!$found) { 'Waiting for the Steam folder.' } elseif ($build) { "Steam build $build supported." }
            else { 'Unsupported game version. Verify files or wait for a mod update.' }
        $installed=Get-InstallRecord $dest
        $current=$build -and $installed -and (Test-CurrentCopy $dest $script:source $release)
        $installText.Text=if ($current) { 'Up to date. Steam files stay unchanged.' }
            elseif ($installed) { 'The game or mod changed. Update the VR copy.' }
            else { 'Downloads BepInEx and installs under Local AppData.' }
        $install.Text=if ($installed) { 'Update' } else { 'Install' }
        $closed=!(Get-Process Mechanicus -ErrorAction SilentlyContinue)
        $install.Enabled=$build -and !$current -and $closed
        $play.Enabled=$current -and !$issue
        $uninstall.Enabled=$installed -and $closed
    } catch { $status.Text=$_.Exception.Message; if ($Smoke) { throw } }
}
$refresh.Add_Click({Update-Steps})
$change.Add_Click({
    $picker=New-Object Windows.Forms.FolderBrowserDialog
    $picker.Description='Choose the Steam folder containing Mechanicus.exe'
    if ($script:source) { $picker.SelectedPath=$script:source }
    if ($picker.ShowDialog() -eq 'OK') { $script:source=$picker.SelectedPath; Update-Steps }
    $picker.Dispose()
})
$install.Add_Click({
    try {
        Assert-GameClosed
        $status.Text='Checking BepInEx and creating the private VR copy...'
        $window.Refresh()
        $zip=Get-BepInEx "$State\downloads" $release
        Install-VrCopy $script:source $State $PSScriptRoot $zip $release
        Save-Options
        $status.Text='Installed. Existing saves will be backed up before the first launch.'
    } catch { $status.Text=$_.Exception.Message }
    Update-Steps
})
$uninstall.Add_Click({
    if ([Windows.Forms.MessageBox]::Show('Remove the private VR copy? Your Steam game, saves and backups will stay.','Mechanicus VR','YesNo') -ne 'Yes') { return }
    try {
        Assert-GameClosed
        Restore-Display $State
        Uninstall-Player $State
        $status.Text='Removed VR files. Settings, backups, cache and logs remain in Local AppData.'
    } catch { $status.Text=$_.Exception.Message }
    Update-Steps
})
$updates.Add_Click({ [void][Diagnostics.Process]::Start('https://github.com/Joe975/mechanicus-vr/releases') })
$report.Add_Click({
    try {
        if (!(Test-Path -LiteralPath "$State\logs\session.json")) { throw 'No play session to report yet.' }
        $picker=New-Object Windows.Forms.SaveFileDialog
        $picker.Filter='ZIP archive|*.zip'
        $picker.FileName='MechanicusVR-report.zip'
        if ($picker.ShowDialog() -eq 'OK') {
            $list=@('session.json','last.log' | ForEach-Object { "$State\logs\$_" } | Where-Object { Test-Path -LiteralPath $_ })
            Compress-Archive -LiteralPath $list -DestinationPath $picker.FileName -Force
            $status.Text='Report saved locally. Check the logs for personal information before sharing.'
        }
        $picker.Dispose()
    } catch { $status.Text=$_.Exception.Message }
})
$timer=New-Object Windows.Forms.Timer
$timer.Interval=1000
$play.Add_Click({
    try {
        Save-Options
        [IO.File]::WriteAllText("$State\phase.txt",'Checking files...')
        $params=@('-STA','-NoProfile','-ExecutionPolicy','RemoteSigned','-File',('"'+$PSScriptRoot+'\Play.ps1"'),'-State',('"'+$State+'"'))
        $script:worker=Start-Process -FilePath "$PSHOME\powershell.exe" -WindowStyle Hidden -ArgumentList $params -RedirectStandardError "$State\error.txt" -PassThru
        foreach ($b in @($play,$install,$uninstall,$change,$refresh,$view,$turn)) { $b.Enabled=$false }
        $timer.Start()
    } catch { $status.Text=$_.Exception.Message }
})
$timer.Add_Tick({
    $status.Text=Get-Content -LiteralPath "$State\phase.txt" -Raw -ErrorAction SilentlyContinue
    if ($script:worker.HasExited) {
        $timer.Stop()
        foreach ($b in @($change,$refresh,$view,$turn)) { $b.Enabled=$true }
        if ((Get-Item -LiteralPath "$State\error.txt").Length) { $status.Text="Launcher error. See $State\error.txt" }
        Update-Steps
    }
})
Update-Steps
if ($play.Enabled) { $status.Text='Ready. Play in VR starts your private copy directly.' }
if ($Smoke) {
    if ($Preview) {
        $window.StartPosition='Manual'
        $window.Location=[Drawing.Point]::new(-30000,-30000)
        $window.ShowInTaskbar=$false
        $window.Opacity=0
        $window.Show()
        $window.Refresh()
        $bitmap=New-Object Drawing.Bitmap($window.Width,$window.Height)
        $window.DrawToBitmap($bitmap,[Drawing.Rectangle]::new(0,0,$window.Width,$window.Height))
        $bitmap.Save($Preview,[Drawing.Imaging.ImageFormat]::Png)
        $bitmap.Dispose()
        $window.Hide()
    }
    "build=$($buildText.Text) $($runtimeText.Text) install=$($install.Enabled) play=$($play.Enabled) $($view.SelectedItem) $($turn.SelectedItem)"
} else { [void]$window.ShowDialog() }
$timer.Dispose()
$window.Dispose()
