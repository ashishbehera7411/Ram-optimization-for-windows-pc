# Auto RAM Optimizer
# Monitors system RAM usage and triggers a RAM boost when usage exceeds a threshold.
# made by Hades(Ashish7411)

Add-Type @"
using System;
using System.Runtime.InteropServices;

public class MemUtil {
    [DllImport("psapi.dll")]
    public static extern bool EmptyWorkingSet(IntPtr hProcess);
}
"@
# made by Hades(Ashish7411)
# Function: Performs RAM optimization by emptying working sets of processes
function Invoke-RAMBoost {
    Write-Host "$(Get-Date -Format 'HH:mm:ss') - RAM usage high! Running RAM boost..."

    $processes = Get-Process | Where-Object {
        $_.Id -ne 0 -and
        $_.ProcessName -notin @("System", "Idle", "Registry", "csrss", "wininit", "winlogon", "services", "lsass") -and
        $_.Responding -eq $true
    }

    foreach ($p in $processes) {
        try {
            [MemUtil]::EmptyWorkingSet($p.Handle) | Out-Null
        } catch {
            # Ignore access or protected process errors
        }
    }

    Write-Host "$(Get-Date -Format 'HH:mm:ss') - RAM boost completed."
}
# made by Hades(Ashish7411)
# Function: Get current RAM usage percent
function Get-RAMUsagePercent {
    $comp = Get-CimInstance Win32_OperatingSystem
    $total = [double]$comp.TotalVisibleMemorySize
    $free = [double]$comp.FreePhysicalMemory
    $used = $total - $free
    $percentUsed = ($used / $total) * 100
    return [math]::Round($percentUsed, 2)
}
# made by Hades(Ashish7411)
# Parameters
$threshold = 75   # RAM usage percent threshold to trigger optimization
$checkIntervalSeconds = 30 # Interval between checks
# made by Hades(Ashish7411)
Write-Host "Starting Auto RAM Optimizer. Will trigger RAM boost if usage >= $threshold%."
Write-Host "Press Ctrl+C to stop."
# made by Hades(Ashish7411)
try {
    while ($true) {
        $ramUsage = Get-RAMUsagePercent
        Write-Host "$(Get-Date -Format 'HH:mm:ss') - Current RAM Usage: $ramUsage %"

        if ($ramUsage -ge $threshold) {
            Invoke-RAMBoost
        }

        Start-Sleep -Seconds $checkIntervalSeconds
    }
} catch {
    Write-Host "Script interrupted or error occurred: $_"
}