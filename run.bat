@echo off
:: Check if the script is running as Administrator
NET SESSION >nul 2>&1
if %errorlevel% NEQ 0 (
    echo Please run this batch file as Administrator.
    pause
    exit
)

:: Run the PowerShell script (change path if needed)
powershell -ExecutionPolicy Bypass -File "C:\path\to\RAMOptimizer.ps1"