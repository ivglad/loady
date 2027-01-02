# Loady

[Русская версия](README.ru.md)

[![Loady overview](docs/screenshots/overview.png)](docs/screenshots/overview.png)

Screenshots use demo data. Individual screenshots are in `docs/screenshots`.

Loady is a compact load and temperature monitor for the Windows taskbar. It sits on the left where the traffic monitor used to be and shows CPU and GPU load and temperature, plus RAM and VRAM usage:

```text
CPU  12% 42°  │  RAM  41%
GPU   2% 37°  │  VRAM 15%
```

In the widget, CPU and GPU are on the left with one label each, load and temperature side by side. RAM and VRAM are on the right after a thin divider. Color marks only threshold severity, and VRAM has no special color in the widget.

Click the widget to open the flyout. CPU and GPU tiles are at the top with temperatures and one-minute sparklines, the VRAM card is below them, and RAM is at the bottom. The flyout also shows the update time and a link to Task Manager. Hovering over the widget shows a compact live card with the same metrics.

The interface switches between Russian and English with `RU | EN` in the Settings title bar. Loady reads local sensors only: no network requests, telemetry or accounts.

## Requirements

- Windows 10 or 11, 64-bit.
- .NET 9 Desktop Runtime.
- NVIDIA display driver (NVML) for NVIDIA sensors.
- PawnIO for CPU temperature. Without it load, memory, GPU and VRAM still work, CPU temperature is unavailable, and Settings explains how to enable it.
- AMD CPUs and non-NVIDIA GPUs use LibreHardwareMonitor. AMD CPU temperature also needs PawnIO.

## Installation

Download the latest `Loady-v*-win-x64.zip` from [Releases](https://github.com/ivglad/loady/releases/latest) and extract it, or build the project (see "Building from source"). The archive contains `install.ps1` and the `publish` folder.

Open PowerShell as administrator in the extracted folder and run:

```powershell
powershell -ExecutionPolicy Bypass -File .\install.ps1
```

The script copies Loady to `%LOCALAPPDATA%\Programs\Loady`, installs PawnIO if missing, registers the `\Loady\Autorun` logon task with highest privileges and no run-time limit and starts Loady. Options: `-NoStart`, `-SkipPawnIO`, `-Source <folder>`.

The logon task is created with unlimited run time (`ExecutionTimeLimit=PT0S`); Windows Task Scheduler's default 72-hour limit would otherwise stop Loady after three days. If Loady disappears exactly three days after sign-in, update the task by running `Loady.exe --register-autostart` from an elevated prompt or by reinstalling with `install.ps1`.

To replace TrafficMonitor, turn off its autostart and exit it, then choose Left in Loady widget position. Loady takes the left edge of the taskbar and other widgets move right.

Without the script, copy `publish` to a permanent location, install PawnIO and run `Loady.exe` (optionally turn on "Start with Windows" in Settings).

## Usage

- Hover the widget for the live card.
- Left-click the widget or tray icon to open or close the flyout.
- Right-click the widget or tray icon for the menu: refresh, Task Manager, Start with Windows, Settings, Exit.
- In the flyout, `Esc` closes it, `F5` refreshes and `Ctrl+,` opens Settings.
- Fullscreen apps and games hide the widget until you leave them.

Settings save changes automatically. They cover language, sensor status, widget visibility and position, visible metrics, thresholds and colors, refresh rate (1, 2, 3 or 5 seconds), critical notifications, theme (Use system, Dark, Light), Start with Windows, tray icon visibility and the interface font.

You can hide the tray icon in Settings → Startup and appearance → Show tray icon. The taskbar widget and the tray icon cannot both be hidden, so the menu and settings always stay reachable through the remaining one.

Font and size are at the bottom of Settings in the Startup and appearance card. Pick any installed system font or Default and a size from 90 to 110 % in 10 % steps. At 100 % the UI keeps its normal size while the taskbar widget uses a larger base typography.

## Building from source

Requires .NET SDK 9. Publish for Windows x64:

```bash
dotnet publish -c Release -r win-x64 -o publish
```

`Loady.exe` and its dependencies appear in `publish`. `EnableWindowsTargeting` allows building on other systems, but Loady runs only on Windows. Each push to `main` runs the [Release](.github/workflows/release.yml) workflow, which builds the app and publishes a new GitHub release with the next patch version.

Sensor diagnostics without UI:

```powershell
.\publish\Loady.exe --dump-snapshot "$env:TEMP\loady.json"
Get-Content "$env:TEMP\loady.json"
```

Smoke test:

```powershell
powershell -NoProfile -File .\tests\Smoke.ps1
```

## Removal

Exit from the tray menu, remove `%LOCALAPPDATA%\Programs\Loady` and `%LOCALAPPDATA%\Loady`, and delete the `\Loady\Autorun` task if present. PawnIO is a separate driver and remains installed unless you remove it yourself.

## License

Apache License 2.0. See `LICENSE`. LibreHardwareMonitorLib 0.9.6 (MPL-2.0) is bundled and provides the fallback sensor path and the `IntelMSR.bin` module. PawnIO (LGPL-2.1) is installed separately.
