@echo off
setlocal
set "MECH_INSTALLER=%~dp0app"
start "Mechanicus VR" powershell.exe -STA -NoProfile -ExecutionPolicy RemoteSigned -Command "foreach ($file in 'Setup.ps1','Play.ps1','Window.ps1') { Unblock-File -LiteralPath (Join-Path $env:MECH_INSTALLER $file) }; & (Join-Path $env:MECH_INSTALLER 'Window.ps1')"
