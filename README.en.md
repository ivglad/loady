# Loady

[Русский](README.md) · **English**

Loady is a compact load and temperature monitor for the Windows taskbar. It takes the bottom-left spot of the traffic monitor and shows what matters without opening Task Manager:

```text
CPU  12% 42°  │  RAM  41%
GPU   2% 37°  │  VRAM 15%
```

- **Left — CPU and GPU:** `CPU` and `GPU` are labelled once, with load and temperature side by side.
- **Right — memory:** `RAM` and `VRAM` align with the CPU and GPU rows and are separated by a thin vertical divider.
- **Clear hierarchy:** values are larger and brighter than labels; color only reflects severity thresholds (normal / warning / critical). VRAM is not highlighted with a separate color in the widget.
- **VRAM first:** in the flyout it gets a dedicated large card with used/total memory and a sparkline.
- **Click flyout:** VRAM, CPU and GPU tiles with temperatures and one-minute sparklines, RAM, update time and a Task Manager link.
- **Hover card:** a compact live card with the same metrics.
- **Settings:** thresholds and highlight colors, visible metrics, widget position, refresh rate, critical notifications, theme, autostart and interface language.
- **Languages:** Russian and English (`RU | EN` in the Settings title bar) with instant switching, no restart needed.
- **Privacy:** no network, telemetry or accounts — only local sensors.

## Screenshots

| Taskbar widget | Flyout (RU) |
| --- | --- |
| ![Taskbar widget](docs/screenshots/taskbar.png) | ![Loady flyout, Russian UI](docs/screenshots/flyout-dark-ru.png) |

| Flyout (EN) | Light theme |
| --- | --- |
| ![Loady flyout, English UI](docs/screenshots/flyout-dark-en.png) | ![Loady flyout, light theme](docs/screenshots/flyout-light-ru.png) |

| Settings (RU) | Settings (EN) |
| --- | --- |
| ![Loady settings, Russian UI](docs/screenshots/settings-ru.png) | ![Loady settings, English UI](docs/screenshots/settings-en.png) |

| Settings: font and size at the bottom (RU) | Settings: font and size at the bottom (EN) |
| --- | --- |
| ![Loady settings, font and size](docs/screenshots/settings-font-ru.png) | ![Loady settings, font and size](docs/screenshots/settings-font-en.png) |

More images are available in [`docs/screenshots`](docs/screenshots).

## Requirements

- Windows 10 or 11, 64-bit.
- .NET 9 Desktop Runtime.
- For NVIDIA sensors: an installed NVIDIA display driver (NVML).
- For CPU temperature: the [PawnIO](https://pawnio.eu/) driver. Without it Loady keeps working: load, memory, GPU and VRAM stay available, while CPU temperature shows `—` and Settings explains how to enable it.
- Non-NVIDIA GPUs and AMD CPUs use the LibreHardwareMonitor fallback (AMD CPU temperature also needs PawnIO).

## Installation

1. Build the project (see “Building from source”) or use the ready `publish` folder.
2. Start PowerShell **as administrator** and run from the project folder:

   ```powershell
   powershell -ExecutionPolicy Bypass -File .\install.ps1
   ```

   The script copies the app to `%LOCALAPPDATA%\Programs\Loady`, installs PawnIO if it is missing, registers the `\Loady\Autorun` logon task with highest privileges (so temperature sensors work without a UAC prompt at logon) and starts Loady.

   Options: `-NoStart` — do not start after installation, `-SkipPawnIO` — do not install PawnIO, `-Source <folder>` — install from another folder instead of `publish`.

3. To **replace TrafficMonitor**: remove it from autostart (disable autostart in TrafficMonitor and exit it) and make sure Loady uses the “Left” widget position. Loady takes the left edge of the taskbar; Limity and other widgets move to the right automatically.

Without the install script, copy the `publish` folder to a permanent location, install PawnIO and run `Loady.exe` (optionally turn on “Start with Windows” in Settings).

## Usage

- **Hover the widget** — a live card with all metrics.
- **Left-click the widget or the tray icon** — open or close the flyout.
- **Right-click the widget or the tray icon** — menu: refresh, Task Manager, Start with Windows, Settings, Exit.
- **Flyout shortcuts:** `Esc` closes, `F5` refreshes, `Ctrl+,` opens Settings.
- When a fullscreen app or game is active, the taskbar widget hides and comes back afterwards.

## Settings

Everything is saved automatically.

- **Interface language:** compact `RU | EN` switch in the Settings title bar, always visible.
- **Sensors:** detected hardware and sensor availability, with a warning when CPU temperature is unavailable.
- **Taskbar:** show the widget, choose metrics (CPU, GPU, VRAM, RAM, CPU temperature, GPU temperature), position — “Auto”, “Left” (default), “Right”.
- **Font and size:** at the very bottom of Settings, inside the “Startup & appearance” card after the theme row (same style as Limity): choose any installed system font or “Default” and a size of **90–110 %** in 10 % steps using the `−` / `+` buttons.
  - At **100 %** the rest of the UI (flyout, settings, menu, hover card) keeps its current dimensions, while the taskbar widget uses a larger base typography — visually equal to 110 % of the previous baseline.
  - The selected font and scale apply to both the UI and the widget; flyout/menu widths and widget width/height are recalculated so text is never clipped or overlapping.
- **Thresholds & colors:** elevated and critical load (70 % and 90 % by default), elevated and critical temperature (75 °C and 88 °C), warning and critical colors.
- **Update:** 1, 2, 3 or 5 seconds; charts cover the last minute.
- **Notifications:** critical events — CPU or GPU overheating or VRAM usage above the critical threshold (at most once every 10 minutes).
- **Startup & appearance:** application name, “Start with Windows”, theme — “Use system”, “Dark”, “Light”.

Thresholds drive value colors in the widget, flyout, hover card, tray icon and notification text. Custom colors apply to both severity levels and both themes.

## Data and privacy

- Settings: `%LOCALAPPDATA%\Loady\settings.json`.
- Log: `%LOCALAPPDATA%\Loady\log.txt` (rotated above 512 KB).
- No network requests, telemetry or personal data collection.
- The app never installs drivers on its own: PawnIO is installed manually or by `install.ps1`.

## Building from source

Requires .NET SDK 9. Publish for Windows x64:

```bash
dotnet publish -c Release -r win-x64 -o publish
```

`Loady.exe` and its dependencies land in `publish`. `EnableWindowsTargeting` allows building outside Windows; running and visual checks require Windows.

Sensor diagnostics without UI:

```powershell
.\publish\Loady.exe --dump-snapshot "$env:TEMP\loady.json"
Get-Content "$env:TEMP\loady.json"
```

Smoke test:

```powershell
powershell -NoProfile -File .\tests\Smoke.ps1
```

## Technical notes

- The taskbar widget is a transparent child window of `Shell_TrayWnd`, so it stays above the taskbar and survives Explorer restarts.
- Widget dimensions and spacing are computed from the selected font metrics and scale, and the flyout and context menu widths scale with the UI font, so system fonts with different character widths are never clipped.
- The Intel + NVIDIA fast path avoids heavy sensor polling: CPU load comes from `GetSystemTimes`, memory from `GlobalMemoryStatusEx`, CPU temperature from a single MSR read via PawnIO, and GPU/VRAM/temperature from NVML. Polling costs a few milliseconds per second.
- LibreHardwareMonitor is opened only as a fallback for AMD, non-NVIDIA GPUs and older Intel CPUs.
- UI: WPF (.NET 9), dark and light themes, acrylic popups, custom lightweight bar and sparkline controls.
- If the taskbar is not ready yet right after Windows sign-in, Loady does not crash: it retries attaching the widget once per second and appears as soon as the taskbar becomes available.

## License and third-party components

- Loady source code is licensed under the Apache License 2.0 (see [`LICENSE`](LICENSE)).
- [LibreHardwareMonitorLib](https://github.com/LibreHardwareMonitor/LibreHardwareMonitor) (NuGet, 0.9.6) — MPL-2.0; used as the fallback sensor provider and ships the `IntelMSR.bin` module for PawnIO.
- [PawnIO](https://pawnio.eu/) — universal driver and PawnIO Modules (LGPL-2.1); installed separately and not bundled with Loady.
