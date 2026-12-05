@echo off
setlocal
set "PREVIEW_PLAYER=%~dp0Windows-x64\FleetSurvival.exe"
if not exist "%PREVIEW_PLAYER%" (
    echo Extract the entire Combat Preview archive, then run this launcher again.
    pause
    exit /b 1
)
start "" /D "%~dp0Windows-x64" "%PREVIEW_PLAYER%" -fleet-hulls -fleet-combat-preview %*
