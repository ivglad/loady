using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Threading;
using Loady.Models;
using Loady.Services;
using Loady.Views;

namespace Loady;

public partial class App : Application
{
    private sealed class SensorHistory
    {
        private readonly List<double?> _cpu = new();
        private readonly List<double?> _gpu = new();
        private readonly List<double?> _vram = new();
        private readonly List<double?> _ram = new();
        private int _capacity = 60;

        public void SetCapacity(int intervalSeconds)
        {
            _capacity = Math.Max(12, (int)Math.Round(60.0 / Math.Max(1, intervalSeconds)));
            Trim(_cpu); Trim(_gpu); Trim(_vram); Trim(_ram);
        }

        public void Add(SystemSnapshot snapshot)
        {
            AddOne(_cpu, snapshot.CpuLoad);
            AddOne(_gpu, snapshot.GpuLoad);
            AddOne(_vram, snapshot.VramPercent);
            AddOne(_ram, snapshot.RamPercent);
        }

        public AppState Build(SystemSnapshot snapshot) => new()
        {
            Snapshot = snapshot,
            CpuHistory = _cpu.ToArray(),
            GpuHistory = _gpu.ToArray(),
            VramHistory = _vram.ToArray(),
            RamHistory = _ram.ToArray()
        };

        private void AddOne(List<double?> list, double? value)
        {
            list.Add(value);
            Trim(list);
        }

        private void Trim(List<double?> list)
        {
            while (list.Count > _capacity) list.RemoveAt(0);
        }
    }

    private Mutex? _mutex;
    private readonly SettingsStore _store = new();
    private AppSettings _settings = new();
    private ThemeManager _theme = null!;
    private SensorService _sensor = null!;
    private TrayIconService _tray = null!;
    private StripWindow? _strip;
    private FlyoutWindow? _flyout;
    private SettingsWindow? _settingsWindow;
    private ContextMenuWindow? _menu;
    private readonly SensorHistory _history = new();
    private AppState _state = new();
    private int? _lastLeftWidgetRight, _lastTrayLeft;
    private (IntPtr Handle, int Left, int Top, int Width, int Height) _lastTaskbar;
    private DispatcherTimer? _stripTimer;
    private bool _exiting;
    private bool _showFlyoutAfterStartup;
    private bool _showSettingsAfterStartup;
    private bool _showMenuAfterStartup;
    private DateTime _lastFlyoutHideAt = DateTime.MinValue;
    private Native.WinEventDelegate? _winEventDelegate;
    private IntPtr _winEventHook = IntPtr.Zero;
    private readonly Dictionary<string, (bool Alerting, DateTimeOffset LastAlertAt)> _alerts = new();

    private string AppTitle => string.IsNullOrWhiteSpace(_settings.AppName) ? "Loady" : _settings.AppName.Trim();

    private bool _stripPositionErrorLogged;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        DispatcherUnhandledException += (_, args) => Log.Error("Unhandled UI exception", args.Exception);
        AppDomain.CurrentDomain.UnhandledException += (_, args) => Log.Error("Unhandled exception: " + args.ExceptionObject);

        // Installer helper: Loady.exe --register-autostart (writes the unlimited logon task and exits)
        if (e.Args.Contains("--register-autostart", StringComparer.OrdinalIgnoreCase))
        {
            bool registered = Autostart.SetEnabled(true);
            Log.Info(registered ? "Autostart task registered (unlimited run time)" : "Autostart task registration failed");
            Shutdown(registered ? 0 : 1);
            return;
        }

        // Diagnostic mode: Loady.exe --dump-snapshot <path>
        int dumpIdx = Array.IndexOf(e.Args, "--dump-snapshot");
        if (dumpIdx >= 0 && dumpIdx + 1 < e.Args.Length)
        {
            _ = DumpSnapshotAsync(e.Args[dumpIdx + 1]);
            return;
        }

        // Off-screen documentation screenshots on a clean backdrop: Loady.exe --render-screenshots <dir>
        int renderIdx = Array.IndexOf(e.Args, "--render-screenshots");
        if (renderIdx >= 0 && renderIdx + 1 < e.Args.Length)
        {
            _ = RenderScreenshotsAsync(e.Args[renderIdx + 1]);
            return;
        }

        _mutex = new Mutex(true, @"Local\Loady.SingleInstance", out bool createdNew);
        if (!createdNew)
        {
            Log.Info("Another instance is already running; exiting");
            Shutdown(0);
            return;
        }

        _showFlyoutAfterStartup = e.Args.Contains("--show-flyout", StringComparer.OrdinalIgnoreCase);
        _showSettingsAfterStartup = e.Args.Contains("--show-settings", StringComparer.OrdinalIgnoreCase);
        _showMenuAfterStartup = e.Args.Contains("--show-menu", StringComparer.OrdinalIgnoreCase);
        Log.Info("Starting Loady");

        _settings = _store.Load();
        UiFont.Apply(_settings);
        Localization.Instance.SetLanguage(_settings.Language);
        _history.SetCapacity(_settings.RefreshIntervalSeconds);
        _theme = new ThemeManager();
        _theme.Apply(_settings.Theme, raiseEvent: false);
        _theme.ApplyPalette(_settings);
        _theme.ThemeChanged += OnThemeChanged;

        try
        {
            if (_settings.StartWithWindows)
            {
                // Upgrade old tasks created with the 72-hour default limit, and register
                // the task when it is missing. Already valid tasks are left untouched.
                if (!Autostart.IsUnlimited() && !Autostart.SetEnabled(true))
                    Log.Info("Autostart task could not be registered at startup");
            }
            else if (Autostart.IsEnabled())
            {
                Autostart.SetEnabled(false);
            }
        }
        catch (Exception ex) { Log.Error("Autostart sync failed", ex); }

        _state = _history.Build(SystemSnapshot.CreateLoading());
        _sensor = new SensorService(_settings.RefreshIntervalSeconds);
        _sensor.SnapshotReady += OnSnapshot;

        _tray = new TrayIconService(_settings.ShowTrayIcon);
        _tray.LeftClick += OnTrayLeftClick;
        _tray.RightClick += OnTrayRightClick;

        InitializeStrip();

        _flyout = new FlyoutWindow();
        _flyout.ApplyTheme(_theme.IsDark);
        _flyout.RefreshRequested += () => _sensor.RequestRefresh();
        _flyout.RetryRequested += () => _sensor.RequestRefresh();
        _flyout.SettingsRequested += OpenSettings;
        _flyout.TaskManagerRequested += OpenTaskManager;
        _flyout.VisibilityChanged += OnFlyoutVisibilityChanged;
        _flyout.Title = Loc.T("Flyout_WindowTitle");
        _flyout.ViewModel.Update(_state, _settings);
        _flyout.WarmUp();

        UpdateStripPosition();

        _stripTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        _stripTimer.Tick += (_, _) => UpdateStripPosition();
        _stripTimer.Start();

        // React to fullscreen transitions without waiting for the layout timer.
        _winEventDelegate = OnForegroundChanged;
        _winEventHook = Native.SetWinEventHook(
            Native.EVENT_SYSTEM_FOREGROUND, Native.EVENT_SYSTEM_FOREGROUND,
            IntPtr.Zero, _winEventDelegate, 0, 0, Native.WINEVENT_OUTOFCONTEXT);

        _sensor.Start();
        _ = StartupPanelsAsync();
    }

    private void InitializeStrip()
    {
        var strip = new StripWindow();
        strip.LeftClick += OnStripLeftClick;
        strip.RightClick += OnStripRightClick;
        strip.LayoutChanged += UpdateStripPosition;
        strip.ApplyTheme(_theme.SystemDark);
        strip.UpdateState(_state, _settings);
        _strip = strip;
    }

    private async Task StartupPanelsAsync()
    {
        if (!(_showFlyoutAfterStartup || _showSettingsAfterStartup || _showMenuAfterStartup)) return;
        await Task.Delay(850);
        if (_exiting) return;
        if (_showFlyoutAfterStartup) ShowFlyoutFromStrip();
        if (_showSettingsAfterStartup) OpenSettings();
        if (_showMenuAfterStartup) ShowContextMenu();
    }

    private async Task RenderScreenshotsAsync(string directory)
    {
        try
        {
            await ScreenshotRenderer.RenderAllAsync(directory);
            Shutdown(0);
        }
        catch (Exception ex)
        {
            Log.Error("Screenshot rendering failed", ex);
            Shutdown(1);
        }
    }

    private async Task DumpSnapshotAsync(string path)
    {
        try
        {
            var snapshot = await SensorService.ReadOnceAsync();
            File.WriteAllText(path, JsonSerializer.Serialize(snapshot, new JsonSerializerOptions { WriteIndented = true }));
            Shutdown(0);
        }
        catch (Exception ex)
        {
            Log.Error("Snapshot dump failed", ex);
            try { File.WriteAllText(path, "{\"error\":\"" + ex.Message.Replace("\"", "'") + "\"}"); } catch { }
            Shutdown(1);
        }
    }

    private void OnForegroundChanged(IntPtr hWinEventHook, uint eventType, IntPtr hwnd, int idObject, int idChild, uint dwEventThread, uint dwmsEventTime)
    {
        if (!_exiting) Dispatcher.BeginInvoke(new Action(UpdateStripPosition));
    }

    private void OnSnapshot(SystemSnapshot snapshot)
    {
        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.BeginInvoke(new Action(() => OnSnapshot(snapshot)));
            return;
        }
        if (_exiting) return;
        _history.Add(snapshot);
        _state = _history.Build(snapshot);
        RefreshViews();
        if (snapshot.IsReady && _settings.CriticalNotifications) CheckAlerts(snapshot);
    }

    private void RefreshViews()
    {
        _tray.Update(_state, _settings, _theme.SystemDark);
        _strip?.UpdateState(_state, _settings);
        _flyout?.ViewModel.Update(_state, _settings);
        _settingsWindow?.UpdateStatus(_state, _settings);
    }

    private void CheckAlerts(SystemSnapshot s)
    {
        var now = DateTimeOffset.UtcNow;
        var checks = new (string Key, double? Value, double Threshold, double Hysteresis, Func<string> Message)[]
        {
            ("cpu-temp", s.CpuTemp, _settings.TempCriticalCelsius, 3,
                () => Loc.Format("Alert_CpuTemp", Math.Round(s.CpuTemp!.Value).ToString("0"), _settings.TempCriticalCelsius)),
            ("gpu-temp", s.GpuTemp, _settings.TempCriticalCelsius, 3,
                () => Loc.Format("Alert_GpuTemp", Math.Round(s.GpuTemp!.Value).ToString("0"), _settings.TempCriticalCelsius)),
            ("vram", s.VramPercent, _settings.LoadCriticalPercent, 3,
                () => Loc.Format("Alert_Vram", Math.Round(s.VramPercent!.Value).ToString("0"), _settings.LoadCriticalPercent))
        };

        var messages = new List<string>();
        foreach (var check in checks)
        {
            if (!check.Value.HasValue) continue;
            double value = check.Value.Value;
            if (!_alerts.TryGetValue(check.Key, out var state))
            {
                // Baseline: never alert about a condition that was already active when monitoring started.
                _alerts[check.Key] = (value >= check.Threshold, DateTimeOffset.MinValue);
                continue;
            }
            bool alerting = state.Alerting;
            var lastAt = state.LastAlertAt;
            if (value >= check.Threshold && !alerting && now - lastAt >= TimeSpan.FromMinutes(10))
            {
                messages.Add(check.Message());
                alerting = true;
                lastAt = now;
            }
            else if (value <= check.Threshold - check.Hysteresis)
            {
                alerting = false;
            }
            _alerts[check.Key] = (alerting, lastAt);
        }

        foreach (var message in messages.Take(2))
            _tray.ShowBalloon(AppTitle, message, System.Windows.Forms.ToolTipIcon.Warning);
    }

    private void OnThemeChanged(bool dark)
    {
        if (!Dispatcher.CheckAccess()) { Dispatcher.BeginInvoke(() => OnThemeChanged(dark)); return; }
        _theme.ApplyPalette(_settings);
        _flyout?.ApplyTheme(dark);
        _settingsWindow?.ApplyTheme(dark);
        _strip?.ApplyTheme(_theme.SystemDark);
        _tray.Update(_state, _settings, _theme.SystemDark);
    }

    // ---------- Strip positioning ----------
    private void UpdateStripPosition()
    {
        if (_exiting || _strip == null) return;
        try
        {
            UpdateStripPositionCore();
            _stripPositionErrorLogged = false;
        }
        catch (Exception ex)
        {
            // A transient taskbar/shell state after sign-in or an Explorer restart must
            // never terminate the tray process; the 1-second layout timer retries.
            if (!_stripPositionErrorLogged)
            {
                _stripPositionErrorLogged = true;
                Log.Error("Strip positioning failed, will retry", ex);
            }
        }
    }

    private void UpdateStripPositionCore()
    {
        var strip = _strip;
        if (strip == null) return;
        if (!_settings.ShowTaskbarStrip)
        {
            strip.Hide();
            return;
        }
        if (TaskbarLocator.IsFullscreenAppActive())
        {
            strip.Hide();
            if (_flyout?.IsVisible == true) _flyout.Hide();
            return;
        }
        var layout = TaskbarLocator.GetLayout(strip.Handle);
        if (layout == null)
        {
            strip.Hide();
            return;
        }
        double dpi = Native.GetDpiForWindow(layout.Handle);
        double scale = dpi <= 0 ? 1.0 : dpi / 96.0;
        int widthPx = (int)Math.Round(strip.Width * scale);
        int heightPx = (int)Math.Round(strip.Height * scale);
        var taskbar = (layout.Handle, layout.Left, layout.Top, layout.Width, layout.Height);
        if (taskbar != _lastTaskbar)
        {
            _lastTaskbar = taskbar;
            _lastLeftWidgetRight = null;
            _lastTrayLeft = null;
        }
        if (layout.LeftWidgetRight.HasValue) _lastLeftWidgetRight = layout.LeftWidgetRight;
        if (layout.TrayLeft.HasValue) _lastTrayLeft = layout.TrayLeft;
        int? widgetRight = layout.LeftWidgetRight ?? _lastLeftWidgetRight;
        int? trayLeft = layout.TrayLeft ?? _lastTrayLeft;
        int x;
        string mode = _settings.StripPosition;
        bool rightSide = mode == "right" || (mode == "auto" && !widgetRight.HasValue && !layout.Centered);
        if (rightSide)
        {
            int tray = trayLeft ?? layout.Right;
            x = tray - widthPx - (int)Math.Round(2 * scale);
        }
        else if (widgetRight.HasValue)
        {
            x = widgetRight.Value + (int)Math.Round(6 * scale);
        }
        else
        {
            x = layout.Left + (int)Math.Round(4 * scale);
        }
        int y = layout.Top + (layout.Height - heightPx) / 2;
        strip.PositionAt(layout.Handle, x, y, widthPx, heightPx);
    }

    private Rect GetStripAnchorPx()
    {
        if (_strip != null && _strip.IsVisible)
        {
            var r = _strip.GetAnchorRectPx();
            var lay = TaskbarLocator.GetLayout();
            if (!r.IsEmpty && r.Width > 0)
            {
                if (lay != null) return new Rect(r.Left, lay.Top, r.Width, lay.Height);
                return r;
            }
        }
        var layout = TaskbarLocator.GetLayout();
        if (layout != null)
            return new Rect(layout.Left + 4, layout.Top, 241, layout.Height);
        return new Rect(40, 980, 241, 36);
    }

    private Rect GetTrayAnchorPx()
    {
        var layout = TaskbarLocator.GetLayout();
        double dpi = layout == null ? 96 : Native.GetDpiForWindow(layout.Handle);
        double scale = dpi <= 0 ? 1 : dpi / 96.0;
        if (layout != null)
        {
            int right = layout.Right - (int)Math.Round(12 * scale);
            return new Rect(right - 48, layout.Top, 48, layout.Height);
        }
        var wa = SystemParameters.WorkArea;
        return new Rect(wa.Right - 60, wa.Bottom - 48, 48, 48);
    }

    // ---------- Flyout ----------
    private void ShowFlyoutFromStrip()
    {
        if (_flyout == null) return;
        _sensor.RequestRefresh();
        _flyout.ShowAt(GetStripAnchorPx(), rightAligned: false);
    }

    private void OnStripLeftClick()
    {
        if (_flyout == null) return;
        if (_flyout.IsVisible)
        {
            _flyout.Hide();
            return;
        }
        // The click that dismisses the flyout may also land on the strip; don't reopen immediately.
        if ((DateTime.UtcNow - _lastFlyoutHideAt).TotalMilliseconds < 280) return;
        _sensor.RequestRefresh();
        _flyout.ShowAt(GetStripAnchorPx(), rightAligned: false);
    }

    private void OnTrayLeftClick()
    {
        if (_flyout == null) return;
        if (_flyout.IsVisible)
        {
            _flyout.Hide();
            return;
        }
        if ((DateTime.UtcNow - _lastFlyoutHideAt).TotalMilliseconds < 280) return;
        _sensor.RequestRefresh();
        _flyout.ShowAt(GetTrayAnchorPx(), rightAligned: true);
    }

    private void OnFlyoutVisibilityChanged()
    {
        bool visible = _flyout?.IsVisible == true;
        if (!visible)
        {
            _lastFlyoutHideAt = DateTime.UtcNow;
            _strip?.SetActive(false);
        }
        else
        {
            _strip?.SetActive(true);
        }
    }

    private void ShowContextMenu()
    {
        try
        {
            _menu?.Close();
            var s = _state.Snapshot;
            string sub;
            if (!s.IsReady) sub = Loc.T("Status_Starting");
            else if (!s.CpuTemp.HasValue) sub = Loc.T("Status_CpuTempUnavailable");
            else sub = $"CPU {MetricFormat.Percent(s.CpuLoad)} · GPU {MetricFormat.Percent(s.GpuLoad)} · VRAM {MetricFormat.Percent(s.VramPercent)}";
            var menu = new ContextMenuWindow(AppTitle, sub, Autostart.IsEnabled() || _settings.StartWithWindows, _theme.IsDark);
            menu.RefreshRequested += () => _sensor.RequestRefresh();
            menu.TaskManagerRequested += OpenTaskManager;
            menu.SettingsRequested += OpenSettings;
            menu.StartupToggleRequested += ToggleStartup;
            menu.QuitRequested += ExitApp;
            menu.Closed += (_, _) => { if (ReferenceEquals(_menu, menu)) _menu = null; };
            _menu = menu;
            menu.Show();
            menu.Activate();
        }
        catch (Exception ex)
        {
            Log.Error("Context menu failed", ex);
        }
    }

    private void ToggleStartup()
    {
        bool target = !_settings.StartWithWindows;
        bool ok = Autostart.SetEnabled(target);
        if (ok)
        {
            _settings.StartWithWindows = target;
            _store.Save(_settings);
        }
        else
        {
            _tray.ShowBalloon(AppTitle,
                Loc.T(target ? "Error_AutostartEnable" : "Error_AutostartDisable"),
                System.Windows.Forms.ToolTipIcon.Warning);
        }
        _settingsWindow?.SyncStartupState();
    }

    private void OnStripRightClick() => ShowContextMenu();
    private void OnTrayRightClick() => ShowContextMenu();

    private void OpenTaskManager()
    {
        try
        {
            Process.Start(new ProcessStartInfo("taskmgr.exe") { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            Log.Error("Open Task Manager failed", ex);
        }
    }

    // ---------- Settings ----------
    private void OpenSettings()
    {
        _flyout?.Hide();
        if (_settingsWindow != null)
        {
            _settingsWindow.Activate();
            return;
        }
        var win = new SettingsWindow(_settings, _state, _theme.IsDark);
        win.Changed += OnSettingsChanged;
        win.Closed += (_, _) => { if (ReferenceEquals(_settingsWindow, win)) _settingsWindow = null; };
        _settingsWindow = win;
        win.Show();
        win.Activate();
    }

    private void OnSettingsChanged(SettingsChange change)
    {
        _store.Save(_settings);

        if (change.HasFlag(SettingsChange.Theme))
            _theme.Apply(_settings.Theme);

        if (change.HasFlag(SettingsChange.Refresh))
        {
            _sensor.SetInterval(_settings.RefreshIntervalSeconds);
            _history.SetCapacity(_settings.RefreshIntervalSeconds);
            _state = _history.Build(_state.Snapshot);
        }
        if (change.HasFlag(SettingsChange.Startup))
        {
            if (!Autostart.SetEnabled(_settings.StartWithWindows))
            {
                _settings.StartWithWindows = !_settings.StartWithWindows;
                _store.Save(_settings);
                _settingsWindow?.SyncStartupState();
                _tray.ShowBalloon(AppTitle, Loc.T("Error_AutostartEnable"),
                    System.Windows.Forms.ToolTipIcon.Warning);
            }
        }
        if (change.HasFlag(SettingsChange.TrayIcon))
            _tray.SetVisible(_settings.ShowTrayIcon);
        if (change.HasFlag(SettingsChange.Palette))
            _theme.ApplyPalette(_settings);
        if (change.HasFlag(SettingsChange.Title))
            _flyout!.Title = Loc.T("Flyout_WindowTitle");
        if (change.HasFlag(SettingsChange.Language))
        {
            Localization.Instance.SetLanguage(_settings.Language);
            _settingsWindow?.RefreshLanguage();
            _strip?.RefreshLanguage();
            RefreshViews();
        }
        if (change.HasFlag(SettingsChange.Font))
        {
            UiFont.Apply(_settings);
            RefreshAppearance();
        }

        if (change.HasFlag(SettingsChange.Refresh) || change.HasFlag(SettingsChange.Palette) ||
            change.HasFlag(SettingsChange.Title) || change.HasFlag(SettingsChange.Metrics) ||
            change.HasFlag(SettingsChange.Strip) || change.HasFlag(SettingsChange.Thresholds) ||
            change.HasFlag(SettingsChange.Notifications))
        {
            RefreshViews();
        }

        if (change.HasFlag(SettingsChange.Strip) || change.HasFlag(SettingsChange.Font))
        {
            if (_settings.ShowTaskbarStrip)
            {
                UpdateStripPosition();
            }
            else if (change.HasFlag(SettingsChange.Strip))
            {
                _strip?.Hide();
                _flyout?.Hide();
            }
        }
    }

    private void RefreshAppearance()
    {
        _settingsWindow?.ApplyFontSettings();
        _flyout?.ApplyFontSettings();
        _strip?.UpdateState(_state, _settings);
        _tray.Update(_state, _settings, _theme.SystemDark);
        if (_settings.ShowTaskbarStrip) UpdateStripPosition();
    }

    private void ExitApp()
    {
        if (_exiting) return;
        _exiting = true;
        try { _stripTimer?.Stop(); } catch { }
        try
        {
            if (_winEventHook != IntPtr.Zero) { Native.UnhookWinEvent(_winEventHook); _winEventHook = IntPtr.Zero; }
        }
        catch { }
        try { _flyout?.Hide(); } catch { }
        try { _strip?.Hide(); } catch { }
        try { _menu?.Close(); } catch { }
        try { _settingsWindow?.Close(); } catch { }
        try { _flyout?.Close(); } catch { }
        try { _sensor.Dispose(); } catch { }
        try { _tray.Dispose(); } catch { }
        try { _theme.Dispose(); } catch { }
        try { _mutex?.ReleaseMutex(); } catch { }
        Shutdown(0);
    }

    protected override void OnExit(ExitEventArgs e)
    {
        try { _sensor?.Dispose(); } catch { }
        try { _tray?.Dispose(); } catch { }
        try { _theme?.Dispose(); } catch { }
        base.OnExit(e);
    }
}
