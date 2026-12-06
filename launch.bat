@echo off
setlocal
set "EXE=%~dp0bin\Release\Pebble.exe"
if not exist "%EXE%" (
    echo Building Pebble first...
    powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0build.ps1" -Configuration Release
    if errorlevel 1 exit /b 1
)
start "" "%EXE%"
