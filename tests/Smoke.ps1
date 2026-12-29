# Smoke test for Loady on Windows.
# powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\tests\Smoke.ps1
param(
    [string]$Exe = ''
)

$ErrorActionPreference = 'Stop'

if (-not $Exe) {
    $installed = Join-Path $env:LOCALAPPDATA 'Programs\Loady\Loady.exe'
    $built = Join-Path (Split-Path $PSScriptRoot -Parent) 'publish\Loady.exe'
    if (Test-Path -LiteralPath $installed) { $Exe = $installed }
    elseif (Test-Path -LiteralPath $built) { $Exe = $built }
    else { throw 'Loady.exe not found. Build it or pass -Exe <path>.' }
}

if (-not (Test-Path -LiteralPath $Exe)) { throw "Loady.exe not found: $Exe" }

$dump = Join-Path $env:TEMP ('loady-smoke-' + [guid]::NewGuid().ToString('N') + '.json')
try {
    $proc = Start-Process -FilePath $Exe -ArgumentList '--dump-snapshot', $dump -PassThru -Wait
    if (-not (Test-Path -LiteralPath $dump)) { throw "Snapshot was not written (exit code $($proc.ExitCode))." }
    $s = Get-Content -LiteralPath $dump -Raw -Encoding UTF8 | ConvertFrom-Json

    if (-not $s.IsReady) { throw 'Snapshot is not ready.' }
    if ($null -eq $s.CpuLoad) { throw 'CPU load is missing.' }
    if ($null -eq $s.RamPercent -or $null -eq $s.RamTotalGb) { throw 'RAM metrics are missing.' }

    Write-Host ("CPU load: {0:0.0}%  temp: {1}  RAM: {2:0.0}% of {3:0.0} GB" -f $s.CpuLoad, $(if ($null -eq $s.CpuTemp) { 'n/a' } else { "$($s.CpuTemp) C" }), $s.RamPercent, $s.RamTotalGb)

    if ($s.GpuPresent) {
        if ($null -eq $s.GpuLoad) { throw 'GPU load is missing.' }
        if ($null -eq $s.GpuTemp) { throw 'GPU temperature is missing.' }
        if ($null -eq $s.VramPercent -or $null -eq $s.VramTotalGb) { throw 'VRAM metrics are missing.' }
        Write-Host ("GPU load: {0:0.0}%  temp: {1} C  VRAM: {2:0.0}% ({3:0.0}/{4:0.0} GB)" -f $s.GpuLoad, $s.GpuTemp, $s.VramPercent, $s.VramUsedGb, $s.VramTotalGb)
    } else {
        Write-Warning 'No GPU detected; GPU and VRAM checks skipped.'
    }

    if ($null -eq $s.CpuTemp) {
        Write-Warning 'CPU temperature is unavailable (PawnIO is not installed or Loady has no access).'
    }

    $task = Get-ScheduledTask -TaskPath '\Loady\' -TaskName 'Autorun' -ErrorAction SilentlyContinue
    if ($task) {
        $limit = $task.Settings.ExecutionTimeLimit
        if ($limit -and $limit -ne 'PT0S') {
            throw "Autostart task has ExecutionTimeLimit=$limit; expected PT0S (unlimited), otherwise Windows stops Loady after 72 hours."
        }
        Write-Host ("Autostart task: ExecutionTimeLimit={0}, DisallowStartIfOnBatteries={1}" -f $limit, $task.Settings.DisallowStartIfOnBatteries)
    }

    $app = Get-Process Loady -ErrorAction SilentlyContinue | Select-Object -First 1
    if ($app) {
        Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes
        $ae = [System.Windows.Automation.AutomationElement]
        $taskbar = $ae::RootElement.FindFirst([System.Windows.Automation.TreeScope]::Children,
            [System.Windows.Automation.PropertyCondition]::new($ae::ClassNameProperty, 'Shell_TrayWnd'))
        $strip = $taskbar.FindFirst([System.Windows.Automation.TreeScope]::Descendants,
            [System.Windows.Automation.PropertyCondition]::new($ae::ProcessIdProperty, $app.Id))
        if (-not $strip) { throw 'Loady is running, but its widget was not found inside the taskbar.' }
        $b = $strip.Current.BoundingRectangle
        Write-Host ("Taskbar widget: {0:0}x{1:0} at {2:0},{3:0}" -f $b.Width, $b.Height, $b.X, $b.Y)
    } else {
        Write-Host 'Loady is not running; taskbar widget check skipped.'
    }

    Write-Host 'PASS: Loady sensors and widget are healthy.'
}
finally {
    Remove-Item -LiteralPath $dump -Force -ErrorAction SilentlyContinue
}
