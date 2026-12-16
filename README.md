# Loady

[Русский](README.ru.md) · **English**

[![Loady overview](docs/screenshots/overview.png)](docs/screenshots/overview.png)

Loady is a small load and temperature monitor for the Windows taskbar. It sits on the left side where the traffic monitor used to be:

```text
CPU  12% 42°  │  RAM  41%
GPU   2% 37°  │  VRAM 15%
```

The widget puts CPU and GPU on the left, with load and temperature next to each label. RAM and VRAM sit on the right, separated by a thin vertical line. Values are larger and brighter than labels, and color only shows threshold severity: normal, warning or critical. VRAM has no separate accent color in the widget.

Click the widget to open the flyout. CPU and GPU tiles are at the top with temperatures and one-minute sparklines. The VRAM card sits below them with used and total memory, and RAM is at the bottom. The flyout also shows the update time and a link to Task Manager. Hovering over the widget shows a compact live card with the same metrics.

Settings cover thresholds and highlight colors, visible metrics, widget position, refresh rate, critical notifications, theme and autostart. The interface language switches between Russian and English with `RU | EN` in the Settings title bar and applies immediately. Loady has no network requests, telemetry or accounts and reads local sensors only.

Screenshots use demo data. Individual images are in [`docs/screenshots`](docs/screenshots).

## Requirements

- Windows 10 or 11, 64-bit.
- .NET 9 Desktop Runtime.
- NVIDIA display driver (NVML) for NVIDIA sensors.
- PawnIO for CPU temperature. Without it, load, memory, GPU and VRAM still work, CPU temperature is unavailable, and Settings explains how to enable it.
- AMD CPUs and non-NVIDIA GPUs use LibreHardwareMonitor. AMD CPU temperature also needs PawnIO.

## Installation

1. Download the latest `Loady-v*-win-x64.zip` from [Releases](https://github.com/ivglad/loady/releases/latest) and extract it, or build the project as described below. The archive contains `install.ps1` and the `publish` folder.
2. Open PowerShell as administrator and run from the extracted folder:

   ```powershell
   powershell -ExecutionPolicy Bypass -File .\install.ps1
   ```

   The script copies Loady to `%LOCALAPPDATA%\Programs\Loady`, installs PawnIO if missing, registers the `\Loady\Autorun` logon task with highest privileges and starts Loady. The task lets temperature sensors work without a UAC prompt at sign-in.

   Options: `-NoStart` skips the start after installation, `-SkipPawnIO` skips PawnIO, and `-Source <folder>` installs from another folder instead of `publish`.

3. To replace TrafficMonitor, turn off its autostart and exit it, then make sure Loady uses the Left widget position. Loady takes the left edge of the taskbar and other widgets move to the right.

You can also copy the `publish` folder to a permanent location, install PawnIO and run `Loady.exe` directly. Turn on "Start with Windows" in Settings if needed.

Every push to `main` runs the [Release](.github/workflows/release.yml) workflow. It builds the app, packages `Loady-v<version>-win-x64.zip` and publishes a new GitHub release with the next patch version.

## Usage

- Hover the widget to see the live card.
- Left-click the widget or tray icon to open or close the flyout.
- Right-click the widget or tray icon to open the menu: refresh, Task Manager, Start with Windows, Settings, Exit.
- In the flyout, `Esc` closes it, `F5` refreshes and `Ctrl+,` opens Settings.
- In a fullscreen app or game, the widget hides and comes back when you leave it.

## Settings

Changes are saved automatically.

- Interface language: `RU | EN` switch in the Settings title bar.
- Sensors: detected hardware and availability. Settings warns when CPU temperature is unavailable.
- Taskbar: show or hide the widget, choose metrics (CPU, GPU, VRAM, RAM, CPU temperature, GPU temperature) and position (Auto, Left, Right). Left is the default.
- Font and size: at the bottom of Settings, in the Startup and appearance card after the theme row. Choose any installed system font or Default, and a size from 90 to 110 % in 10 % steps with the `-` and `+` buttons. At 100 % the UI keeps its normal size while the taskbar widget uses a larger base typography. The selected font and scale apply to both the UI and the widget. Flyout and menu widths and widget dimensions are recalculated so text is not clipped.
- Thresholds and colors: elevated and critical load (70 % and 90 % by default), elevated and critical temperature (75 °C and 88 °C), warning and critical colors.
- Update: 1, 2, 3 or 5 seconds. Charts cover the last minute.
- Notifications: critical events such as CPU or GPU overheating or VRAM above the critical threshold, at most once every 10 minutes.
- Startup and appearance: application name, Start with Windows and theme (Use system, Dark, Light).

Thresholds control value colors in the widget, flyout, tray icon and notifications. Custom colors apply to both levels and both themes.

## Data and privacy

- Settings live in `%LOCALAPPDATA%\Loady\settings.json`.
- The log lives in `%LOCALAPPDATA%\Loady\log.txt` and rotates at 512 KB.
- Loady makes no network requests, collects no telemetry and stores no personal data.
- Loady does not install drivers by itself. Install PawnIO manually or through `install.ps1`.

## Building from source

Requires .NET SDK 9. Publish for Windows x64:

```bash
dotnet publish -c Release -r win-x64 -o publish
```

`Loady.exe` and its dependencies appear in `publish`. `EnableWindowsTargeting` allows building on other systems, but Loady only runs on Windows.

Dump sensor data without opening the UI:

```powershell
.\publish\Loady.exe --dump-snapshot "$env:TEMP\loady.json"
Get-Content "$env:TEMP\loady.json"
```

Run the smoke test:

```powershell
powershell -NoProfile -File .\tests\Smoke.ps1
```

## Technical notes

- The taskbar widget is a transparent child window of `Shell_TrayWnd`. It stays above the taskbar and survives Explorer restarts.
- Widget size and spacing use the selected font metrics and scale. Flyout and context menu widths scale with the UI font, so wider system fonts are not clipped.
- For Intel CPUs and NVIDIA GPUs, Loady uses a fast polling path: CPU load from `GetSystemTimes`, memory from `GlobalMemoryStatusEx`, CPU temperature from one MSR read through PawnIO, and GPU, VRAM and temperature from NVML. Polling takes a few milliseconds per second.
- LibreHardwareMonitor is only a fallback for AMD, older Intel CPUs and non-NVIDIA GPUs.
- The UI uses WPF on .NET 9, with dark and light themes, acrylic popups and small custom controls for bars and sparklines.
- If the taskbar is not ready right after Windows sign-in, Loady retries attaching the widget once per second and appears when the taskbar becomes available.

## License and third-party components

- Loady source code uses the Apache License 2.0. See [`LICENSE`](LICENSE).
- [LibreHardwareMonitorLib](https://github.com/LibreHardwareMonitor/LibreHardwareMonitor) (NuGet 0.9.6, MPL-2.0) provides the fallback sensor path and the `IntelMSR.bin` module for PawnIO.
- [PawnIO](https://pawnio.eu/) (LGPL-2.1) is installed separately and is not bundled with Loady.
