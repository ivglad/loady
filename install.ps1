<#
.SYNOPSIS
  Installs Loady into %LOCALAPPDATA%\Programs\Loady, installs PawnIO if missing,
  registers the highest-privilege logon task and starts the app.

.DESCRIPTION
  Run from an elevated PowerShell after `dotnet publish -c Release -r win-x64 -o publish`.
  The logon task is required so temperature sensors work without a UAC prompt at sign-in.
#>
[CmdletBinding()]
param(
    [string]$Source = (Join-Path $PSScriptRoot 'publish'),
    [string]$InstallDir = (Join-Path $env:LOCALAPPDATA 'Programs\Loady'),
    [switch]$SkipPawnIO,
    [switch]$NoStart
)

$ErrorActionPreference = 'Stop'

$principal = New-Object Security.Principal.WindowsPrincipal([Security.Principal.WindowsIdentity]::GetCurrent())
if (-not $principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) {
    throw 'Run this script from an elevated PowerShell (Run as administrator).'
}

$sourceExe = Join-Path $Source 'Loady.exe'
if (-not (Test-Path -LiteralPath $sourceExe)) {
    throw "Loady.exe was not found in '$Source'. Build it first: dotnet publish -c Release -r win-x64 -o publish"
}

Get-Process Loady -ErrorAction SilentlyContinue | Stop-Process -Force
Start-Sleep -Milliseconds 400

New-Item -ItemType Directory -Path $InstallDir -Force | Out-Null
Copy-Item -Path (Join-Path $Source '*') -Destination $InstallDir -Recurse -Force
Write-Host "[1/3] Files copied to $InstallDir"

if ($SkipPawnIO) {
    Write-Host '[2/3] PawnIO setup skipped (-SkipPawnIO)'
} else {
    $pawnInstalled = (Test-Path 'HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\PawnIO') -or
                     (Test-Path 'HKLM:\SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall\PawnIO')
    if ($pawnInstalled) {
        Write-Host '[2/3] PawnIO is already installed'
    } else {
        [Net.ServicePointManager]::SecurityProtocol = [Net.SecurityProtocolType]::Tls12
        $setup = Join-Path $env:TEMP 'PawnIO_setup.exe'
        Write-Host '[2/3] Downloading and installing PawnIO (CPU temperature sensor driver)...'
        Invoke-WebRequest -Uri 'https://github.com/namazso/PawnIO.Setup/releases/latest/download/PawnIO_setup.exe' -OutFile $setup -UseBasicParsing
        $proc = Start-Process -FilePath $setup -ArgumentList '-install', '-silent' -Wait -PassThru
        Remove-Item -LiteralPath $setup -Force -ErrorAction SilentlyContinue
        if ($proc.ExitCode -ne 0) {
            Write-Warning "PawnIO setup exited with code $($proc.ExitCode). CPU temperature will be unavailable until PawnIO is installed."
        }
    }
}

$exe = Join-Path $InstallDir 'Loady.exe'
# The app registers the task from XML with ExecutionTimeLimit=PT0S;
# plain schtasks /Create would impose the 72-hour default limit.
$reg = Start-Process -FilePath $exe -ArgumentList '--register-autostart' -Wait -PassThru
if ($reg.ExitCode -ne 0) {
    Write-Warning 'Could not register the logon task. Turn on "Start with Windows" inside Loady or run this script as administrator.'
} else {
    Write-Host '[3/3] Autostart task registered: \Loady\Autorun (unlimited run time)'
}

if (-not $NoStart) {
    Start-Process -FilePath $exe
}

Write-Host "Loady is installed: $exe"
