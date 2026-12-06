$ErrorActionPreference = "Stop"

Add-Type -AssemblyName System.Windows.Forms

$installDirectory = Split-Path -Parent $MyInvocation.MyCommand.Path
$executablePath = Join-Path $installDirectory "AutoRamOptimizer.exe"
$processName = [System.IO.Path]::GetFileNameWithoutExtension($executablePath)
$startupKeyPath = "HKCU:\Software\Microsoft\Windows\CurrentVersion\Run"
$settingsKeyPath = "HKCU:\Software\AutoRamOptimizer"
$uninstallKeyPath = "HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\AutoRamOptimizer"
$shortcutPath = Join-Path ([Environment]::GetFolderPath("Programs")) "Auto RAM Optimizer.lnk"

try {
    $result = [System.Windows.Forms.MessageBox]::Show(
        "This will remove Auto RAM Optimizer, its startup setting, shortcut, and saved preferences for this Windows user. Continue?",
        "Uninstall Auto RAM Optimizer",
        [System.Windows.Forms.MessageBoxButtons]::YesNo,
        [System.Windows.Forms.MessageBoxIcon]::Question)
    if ($result -ne [System.Windows.Forms.DialogResult]::Yes) {
        exit 0
    }

    while ($true) {
        $running = @(Get-Process -Name $processName -ErrorAction SilentlyContinue | Where-Object {
            try {
                [string]::Equals(
                    [System.IO.Path]::GetFullPath($_.Path),
                    [System.IO.Path]::GetFullPath($executablePath),
                    [System.StringComparison]::OrdinalIgnoreCase)
            }
            catch {
                $false
            }
        })

        if ($running.Count -eq 0) {
            break
        }

        $result = [System.Windows.Forms.MessageBox]::Show(
            "Auto RAM Optimizer is still running. Exit it from the notification area, then click Retry. Click Cancel to stop uninstalling.",
            "Close Auto RAM Optimizer first",
            [System.Windows.Forms.MessageBoxButtons]::RetryCancel,
            [System.Windows.Forms.MessageBoxIcon]::Information)
        if ($result -ne [System.Windows.Forms.DialogResult]::Retry) {
            exit 0
        }
    }

    if (Test-Path $startupKeyPath) {
        Remove-ItemProperty -Path $startupKeyPath -Name "AutoRamOptimizer" -ErrorAction SilentlyContinue
    }
    if (Test-Path $uninstallKeyPath) {
        Remove-Item -LiteralPath $uninstallKeyPath -Recurse -Force
    }
    if (Test-Path $settingsKeyPath) {
        Remove-Item -LiteralPath $settingsKeyPath -Recurse -Force
    }
    if (Test-Path $shortcutPath) {
        Remove-Item -LiteralPath $shortcutPath -Force
    }
    if (Test-Path $executablePath) {
        Remove-Item -LiteralPath $executablePath -Force
    }

    $scriptPath = [System.IO.Path]::GetFullPath($MyInvocation.MyCommand.Path)
    $otherFiles = @(Get-ChildItem -LiteralPath $installDirectory -Force | Where-Object {
        -not [string]::Equals(
            [System.IO.Path]::GetFullPath($_.FullName),
            $scriptPath,
            [System.StringComparison]::OrdinalIgnoreCase)
    })
    if ($otherFiles.Count -eq 0) {
        Remove-Item -LiteralPath $scriptPath -Force
        [System.IO.Directory]::Delete($installDirectory)
        [System.Windows.Forms.MessageBox]::Show(
            "Auto RAM Optimizer was uninstalled.",
            "Uninstall complete",
            [System.Windows.Forms.MessageBoxButtons]::OK,
            [System.Windows.Forms.MessageBoxIcon]::Information) | Out-Null
    }
    else {
        [System.Windows.Forms.MessageBox]::Show(
            "Auto RAM Optimizer was removed. The install folder was kept because it contains other files: " + $installDirectory,
            "Uninstall complete",
            [System.Windows.Forms.MessageBoxButtons]::OK,
            [System.Windows.Forms.MessageBoxIcon]::Information) | Out-Null
    }
}
catch {
    [System.Windows.Forms.MessageBox]::Show(
        "Uninstall failed: " + $_.Exception.Message,
        "Uninstall failed",
        [System.Windows.Forms.MessageBoxButtons]::OK,
        [System.Windows.Forms.MessageBoxIcon]::Error) | Out-Null
    exit 1
}
