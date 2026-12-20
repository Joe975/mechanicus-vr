param([string]$Repo=(Split-Path -Parent $PSScriptRoot))
$ErrorActionPreference='Stop'
$files=@()
foreach ($dir in 'core','xr','plugin','tests\MechanicusVr.Tests','tests','scripts','player','player\app') {
    $files+=@(Get-ChildItem -LiteralPath "$Repo\$dir" -File | Where-Object { $_.Extension -in '.ps1','.cs','.csproj','.cmd','.json' })
}
function Test-ByteRun([string]$text) {
    return $text -match '(?i)(?<![\w.])(?:0x[\da-f]{1,2}|[0-9]{1,3})(?:\s*,\s*(?:0x[\da-f]{1,2}|[0-9]{1,3})){15}(?![\w.])|(?:\\x[0-9a-f]{2}){16}|(?:"|^)(?:[0-9a-f]{2} ){15}[0-9a-f]{2}(?:"|$)'
}
if (!(Test-ByteRun (('0x01,' * 15)+'0x02')) -or (Test-ByteRun ('0x01,' * 15))) { throw 'Byte scan self-test failed.' }
$known=@{
    'KeyboardDraw.cs'=@('4320265029C054B5E7A3E0C96ABDB448F9C05C2F593152A6131B5CCACB576DBC')
    'PanelReadback.cs'=@('5915DD0E8E8FAD084DB0339D1D786C39774D0E58E3ED2F08932CE488266381DD','8F10D86CAFBD01A614C4E6297488A114C9D39E85FB2251FCA7E9714B006B2FEA')
}
$sha=[Security.Cryptography.SHA256]::Create()
foreach ($file in $files) {
    $src=[IO.File]::ReadAllText($file.FullName)
    if ($known[$file.Name] -and $src.Contains('mod-authored')) {
        $src=[regex]::Replace($src,'\{(?: // mod-authored keyboard pixels)?([\d,\s]{32,})\}',{
            param($m)
            $pixels=[byte[]]($m.Groups[1].Value.Trim() -split ',')
            $digest=[BitConverter]::ToString($sha.ComputeHash($pixels)).Replace('-','')
            if ($digest -in $known[$file.Name]) { return '{}' }
            return $m.Value
        })
    }
    if (Test-ByteRun $src) { throw "Review byte literals in $($file.FullName)" }
}
Write-Output "PASS byte literal scan across $($files.Count) files"
