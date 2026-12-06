@echo off
set "APP=%~dp0AutoRamOptimizer.exe"

if /I "%~1"=="clean" (
    if not exist "%APP%" powershell.exe -NoProfile -ExecutionPolicy Bypass -File "%~dp0Build.ps1"
    if errorlevel 1 exit /b 1
    start "" /wait "%APP%" --clean
    exit /b
)

if not exist "%APP%" powershell.exe -NoProfile -ExecutionPolicy Bypass -File "%~dp0Build.ps1"
if errorlevel 1 exit /b 1
start "" "%APP%" %*