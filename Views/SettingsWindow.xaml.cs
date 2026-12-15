using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using Loady.Models;
using Loady.Services;
using Forms = System.Windows.Forms;

namespace Loady.Views;

[Flags]
public enum SettingsChange
{
    None = 0,
    Theme = 1,
    Refresh = 2,
    Strip = 4,
    Metrics = 8,
    Thresholds = 16,
    Palette = 32,
    Notifications = 64,
    Startup = 128,
    Title = 256,
    Language = 512,
    Font = 1024
}

public sealed class FontOption
{
    public string Name { get; }
    public FontFamily Family { get; }

    public FontOption(string name, FontFamily family)
    {
        Name = name;
        Family = family;
    }

    public override string ToString() => Name;
}

public partial class SettingsWindow : Window
{
    private readonly AppSettings _settings;
    private readonly List<FontOption> _fonts = new();
    private bool _loading;
    private bool _updatingChips;
    private bool _isDark = true;
    private AppState? _lastState;

    public event Action<SettingsChange>? Changed;

    public SettingsWindow(AppSettings settings, AppState state, bool isDark)
    {
        InitializeComponent();
        var work = SystemParameters.WorkArea;
        Height = Math.Min(Height, Math.Max(MinHeight, work.Height - 32));
        Width = Math.Min(Width, Math.Max(MinWidth, work.Width - 32));
        _settings = settings;
        _isDark = isDark;
        SourceInitialized += (_, _) => WindowEffects.ApplyBackdrop(this, isDark, BackdropKind.Acrylic);
        LoadFonts();
        LoadFromSettings();
        UpdateStatus(state, settings);
    }

    private void LoadFonts()
    {
        _fonts.Clear();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            foreach (var family in Fonts.SystemFontFamilies)
            {
                var name = family.Source;
                if (string.IsNullOrWhiteSpace(name) || name.StartsWith('@') || name.Contains('#')) continue;
                if (!seen.Add(name)) continue;
                _fonts.Add(new FontOption(name, family));
            }
        }
        catch (Exception ex)
        {
            Log.Error("Failed to enumerate system fonts", ex);
        }
        _fonts.Sort((a, b) => string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase));
        if (_fonts.Count == 0)
            _fonts.Add(new FontOption("Segoe UI", new FontFamily("Segoe UI")));
    }

    public void ApplyTheme(bool dark)
    {
        _isDark = dark;
        WindowEffects.ApplyBackdrop(this, dark, BackdropKind.Acrylic);
        UpdateRangeAndSwatches();
    }

    public void SyncStartupState()
    {
        _loading = true;
        StartupToggle.IsChecked = _settings.StartWithWindows;
        _loading = false;
    }

    private void LoadFromSettings()
    {
        _loading = true;
        AppNameBox.Text = _settings.AppName;
        HeroTitle.Text = _settings.AppName;
        Title = Loc.T("Settings_TitleBar") + " " + _settings.AppName;
        StripToggle.IsChecked = _settings.ShowTaskbarStrip;
        CpuChip.IsChecked = _settings.ShowCpu;
        GpuChip.IsChecked = _settings.ShowGpu;
        VramChip.IsChecked = _settings.ShowVram;
        RamChip.IsChecked = _settings.ShowRam;
        CpuTempChip.IsChecked = _settings.ShowCpuTemp;
        GpuTempChip.IsChecked = _settings.ShowGpuTemp;
        CriticalNotifyToggle.IsChecked = _settings.CriticalNotifications;
        StartupToggle.IsChecked = _settings.StartWithWindows;
        SetRadio("stripPos", _settings.StripPosition);
        SetRadio("theme", _settings.Theme);
        SetRadio("lang", _settings.Language);

        if (!_fonts.Any(f => string.Equals(f.Name, _settings.StripFontFamily, StringComparison.OrdinalIgnoreCase)))
        {
            _fonts.Insert(0, new FontOption(_settings.StripFontFamily, new FontFamily(_settings.StripFontFamily)));
        }
        FontBox.ItemsSource = null;
        FontBox.ItemsSource = _fonts;
        FontBox.SelectedItem = _fonts.FirstOrDefault(f => string.Equals(f.Name, _settings.StripFontFamily, StringComparison.OrdinalIgnoreCase));
        UpdateFontSizeUi();

        int idx = Array.IndexOf(AppSettings.RefreshOptions, _settings.RefreshIntervalSeconds);
        if (idx < 0) idx = 0;
        RefreshSlider.Value = idx;
        RefreshValueText.Text = Localization.Instance.Interval(_settings.RefreshIntervalSeconds);
        UpdateRangeAndSwatches();
        _loading = false;
    }

    private void UpdateFontSizeUi()
    {
        int percent = Math.Clamp(_settings.StripFontScalePercent, 80, 130);
        FontSizeValueText.Text = $"{percent}%";
        FontSmallerButton.IsEnabled = percent > 80;
        FontLargerButton.IsEnabled = percent < 130;
    }

    private void FontBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loading) return;
        if (FontBox.SelectedItem is not FontOption option) return;
        if (string.Equals(option.Name, _settings.StripFontFamily, StringComparison.Ordinal)) return;
        _settings.StripFontFamily = option.Name;
        Changed?.Invoke(SettingsChange.Font);
    }

    private void FontSmaller_Click(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        int next = Math.Max(80, _settings.StripFontScalePercent - 10);
        if (next == _settings.StripFontScalePercent) return;
        _settings.StripFontScalePercent = next;
        UpdateFontSizeUi();
        Changed?.Invoke(SettingsChange.Font);
    }

    private void FontLarger_Click(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        int next = Math.Min(130, _settings.StripFontScalePercent + 10);
        if (next == _settings.StripFontScalePercent) return;
        _settings.StripFontScalePercent = next;
        UpdateFontSizeUi();
        Changed?.Invoke(SettingsChange.Font);
    }

    private void UpdateRangeAndSwatches()
    {
        if (LoadWarnBox == null) return;
        LoadWarnBox.Text = _settings.LoadWarningPercent.ToString();
        LoadCritBox.Text = _settings.LoadCriticalPercent.ToString();
        TempWarnBox.Text = _settings.TempWarningCelsius.ToString();
        TempCritBox.Text = _settings.TempCriticalCelsius.ToString();
        WarningColorButton.Background = new SolidColorBrush(MetricColors.Resolve(_settings, "warning", _isDark));
        CriticalColorButton.Background = new SolidColorBrush(MetricColors.Resolve(_settings, "critical", _isDark));
        WarningColorButton.ToolTip = Loc.Format("Tip_WarningColorValue", MetricColors.EffectiveHex(_settings, "warning", _isDark));
        CriticalColorButton.ToolTip = Loc.Format("Tip_CriticalColorValue", MetricColors.EffectiveHex(_settings, "critical", _isDark));
    }

    private void SetRadio(string group, string tag)
    {
        foreach (var rb in FindLogicalChildren<RadioButton>(this))
        {
            if (rb.GroupName == group && string.Equals(rb.Tag?.ToString(), tag, StringComparison.OrdinalIgnoreCase))
            {
                rb.IsChecked = true;
                return;
            }
        }
    }

    private void SetPill(Border border, TextBlock text, string label, string kind)
    {
        text.Text = label;
        if (kind == "ok")
        {
            border.SetResourceReference(Border.BackgroundProperty, "ConnectedPillBg");
            border.SetResourceReference(Border.BorderBrushProperty, "ConnectedPillBorder");
            text.SetResourceReference(TextBlock.ForegroundProperty, "SuccessText");
        }
        else if (kind == "warn")
        {
            border.SetResourceReference(Border.BackgroundProperty, "InfoWarnBg");
            border.SetResourceReference(Border.BorderBrushProperty, "InfoWarnBorder");
            text.SetResourceReference(TextBlock.ForegroundProperty, "InfoWarnFg");
        }
        else
        {
            border.SetResourceReference(Border.BackgroundProperty, "CardBg");
            border.SetResourceReference(Border.BorderBrushProperty, "CardBorder");
            text.SetResourceReference(TextBlock.ForegroundProperty, "TextSecondary");
        }
    }

    public void UpdateStatus(AppState state, AppSettings settings)
    {
        _lastState = state;
        var s = state.Snapshot;
        bool ready = s.IsReady;
        bool failed = ready && !string.IsNullOrEmpty(s.Error) && s.CpuLoad == null;

        // Hero status pill
        if (!ready)
        {
            StatusPillText.Text = Loc.T("Status_SensorsStarting");
            StatusPillDot.SetResourceReference(System.Windows.Shapes.Shape.FillProperty, "TextTertiary");
            StatusPillText.SetResourceReference(TextBlock.ForegroundProperty, "TextSecondary");
            StatusPillText.FontWeight = FontWeights.Normal;
            StatusPillBorder.SetResourceReference(Border.BackgroundProperty, "CardBg");
            StatusPillBorder.SetResourceReference(Border.BorderBrushProperty, "CardBorder");
        }
        else if (failed)
        {
            StatusPillText.Text = Loc.T("Status_SensorsUnavailable");
            StatusPillDot.SetResourceReference(System.Windows.Shapes.Shape.FillProperty, "Red");
            StatusPillText.SetResourceReference(TextBlock.ForegroundProperty, "Red");
            StatusPillText.FontWeight = FontWeights.SemiBold;
            StatusPillBorder.SetResourceReference(Border.BackgroundProperty, "InfoErrorBg");
            StatusPillBorder.SetResourceReference(Border.BorderBrushProperty, "InfoErrorBorder");
        }
        else if (!s.CpuTemp.HasValue)
        {
            StatusPillText.Text = Loc.T("Status_SensorsLimited");
            StatusPillDot.SetResourceReference(System.Windows.Shapes.Shape.FillProperty, "Amber");
            StatusPillText.SetResourceReference(TextBlock.ForegroundProperty, "InfoWarnFg");
            StatusPillText.FontWeight = FontWeights.SemiBold;
            StatusPillBorder.SetResourceReference(Border.BackgroundProperty, "InfoWarnBg");
            StatusPillBorder.SetResourceReference(Border.BorderBrushProperty, "InfoWarnBorder");
        }
        else
        {
            StatusPillText.Text = Loc.T("Status_SensorsActive");
            StatusPillDot.SetResourceReference(System.Windows.Shapes.Shape.FillProperty, "SuccessText");
            StatusPillText.SetResourceReference(TextBlock.ForegroundProperty, "SuccessText");
            StatusPillText.FontWeight = FontWeights.SemiBold;
            StatusPillBorder.SetResourceReference(Border.BackgroundProperty, "ConnectedPillBg");
            StatusPillBorder.SetResourceReference(Border.BorderBrushProperty, "ConnectedPillBorder");
        }

        // CPU row
        CpuSensorDesc.Text = ready && !string.IsNullOrWhiteSpace(s.CpuName) ? s.CpuName : Loc.T("Sensor_Detecting");
        if (!ready) SetPill(CpuSensorPill, CpuSensorPillText, Loc.T("Sensor_Polling"), "neutral");
        else if (s.CpuTemp.HasValue) SetPill(CpuSensorPill, CpuSensorPillText, Loc.T("Pill_CpuFull"), "ok");
        else if (s.CpuLoad.HasValue) SetPill(CpuSensorPill, CpuSensorPillText, Loc.T("Pill_CpuLoadOnly"), "warn");
        else SetPill(CpuSensorPill, CpuSensorPillText, Loc.T("Pill_NoData"), "neutral");

        // GPU row
        if (!ready)
        {
            GpuSensorDesc.Text = Loc.T("Sensor_Detecting");
            SetPill(GpuSensorPill, GpuSensorPillText, Loc.T("Sensor_Polling"), "neutral");
        }
        else if (s.GpuPresent)
        {
            GpuSensorDesc.Text = string.IsNullOrWhiteSpace(s.GpuName) ? Loc.T("Fallback_Gpu") : s.GpuName;
            if (s.VramTotalGb.HasValue) GpuSensorDesc.Text += $" · {MetricFormat.Gb(s.VramTotalGb.Value)} VRAM";
            if (s.GpuLoad.HasValue && s.GpuTemp.HasValue && s.VramPercent.HasValue)
                SetPill(GpuSensorPill, GpuSensorPillText, Loc.T("Pill_GpuFull"), "ok");
            else if (s.GpuLoad.HasValue || s.GpuTemp.HasValue || s.VramPercent.HasValue)
                SetPill(GpuSensorPill, GpuSensorPillText, Loc.T("Pill_GpuPartial"), "warn");
            else
                SetPill(GpuSensorPill, GpuSensorPillText, Loc.T("Pill_NoData"), "neutral");
        }
        else
        {
            GpuSensorDesc.Text = Loc.T("Sensor_GpuNotFoundDesc");
            SetPill(GpuSensorPill, GpuSensorPillText, Loc.T("Pill_GpuNotFound"), "neutral");
        }

        // RAM row
        if (!ready)
        {
            RamSensorDesc.Text = Loc.T("Sensor_DetectingSize");
            SetPill(RamSensorPill, RamSensorPillText, Loc.T("Sensor_Polling"), "neutral");
        }
        else if (s.RamTotalGb.HasValue)
        {
            RamSensorDesc.Text = Loc.Format("Sensor_RamDesc", MetricFormat.Gb(s.RamTotalGb.Value), MetricFormat.Percent(s.RamPercent));
            SetPill(RamSensorPill, RamSensorPillText, Loc.T("Pill_RamOk"), "ok");
        }
        else
        {
            RamSensorDesc.Text = Loc.T("Sensor_Ram");
            SetPill(RamSensorPill, RamSensorPillText, Loc.T("Pill_NoData"), "neutral");
        }

        TempWarning.Visibility = ready && !s.CpuTemp.HasValue ? Visibility.Visible : Visibility.Collapsed;
    }

    public void RefreshLanguage()
    {
        Title = Loc.T("Settings_TitleBar") + " " + _settings.AppName;
        _loading = true;
        RefreshValueText.Text = Localization.Instance.Interval(_settings.RefreshIntervalSeconds);
        _loading = false;
        UpdateRangeAndSwatches();
        UpdateFontSizeUi();
        if (_lastState != null) UpdateStatus(_lastState, _settings);
    }

    private void LanguageRadio_Checked(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        if (sender is RadioButton rb)
        {
            var tag = rb.Tag?.ToString() ?? "ru";
            if (_settings.Language != tag)
            {
                _settings.Language = tag;
                Changed?.Invoke(SettingsChange.Language);
            }
        }
    }

    private void CommitAppName()
    {
        var text = (AppNameBox.Text ?? "").Trim();
        if (string.IsNullOrWhiteSpace(text)) text = "Loady";
        if (text.Length > 40) text = text[..40].Trim();
        AppNameBox.Text = text;
        if (text == _settings.AppName) return;
        _settings.AppName = text;
        HeroTitle.Text = text;
        Title = Loc.T("Settings_TitleBar") + " " + text;
        Changed?.Invoke(SettingsChange.Title);
    }

    private void AppNameBox_LostFocus(object sender, RoutedEventArgs e) => CommitAppName();
    private void AppNameBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter) { CommitAppName(); e.Handled = true; }
    }

    private void ThresholdBox_LostFocus(object sender, RoutedEventArgs e) => CommitThresholds(sender);
    private void ThresholdBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter) { CommitThresholds(sender); e.Handled = true; }
    }

    private static int ParseThreshold(string? text, int fallback)
    {
        if (string.IsNullOrWhiteSpace(text)) return fallback;
        var cleaned = text.Trim().Replace("%", "").Replace("°C", "", StringComparison.OrdinalIgnoreCase).Replace("°", "").Trim();
        return int.TryParse(cleaned, out var value) ? value : fallback;
    }

    private void CommitThresholds(object sender)
    {
        if (_loading) return;
        int lw = Math.Clamp(ParseThreshold(LoadWarnBox.Text, _settings.LoadWarningPercent), 1, 99);
        int lc = Math.Clamp(ParseThreshold(LoadCritBox.Text, _settings.LoadCriticalPercent), 2, 100);
        int tw = Math.Clamp(ParseThreshold(TempWarnBox.Text, _settings.TempWarningCelsius), 30, 119);
        int tc = Math.Clamp(ParseThreshold(TempCritBox.Text, _settings.TempCriticalCelsius), 31, 125);

        if (ReferenceEquals(sender, LoadWarnBox)) lc = Math.Clamp(lc, lw + 1, 100);
        else if (ReferenceEquals(sender, LoadCritBox)) lw = Math.Clamp(lw, 1, lc - 1);

        if (ReferenceEquals(sender, TempWarnBox)) tc = Math.Clamp(tc, tw + 1, 125);
        else if (ReferenceEquals(sender, TempCritBox)) tw = Math.Clamp(tw, 30, tc - 1);

        bool changed = lw != _settings.LoadWarningPercent || lc != _settings.LoadCriticalPercent ||
                       tw != _settings.TempWarningCelsius || tc != _settings.TempCriticalCelsius;
        _settings.LoadWarningPercent = lw;
        _settings.LoadCriticalPercent = lc;
        _settings.TempWarningCelsius = tw;
        _settings.TempCriticalCelsius = tc;
        UpdateRangeAndSwatches();
        if (changed) Changed?.Invoke(SettingsChange.Thresholds);
    }

    private void RefreshSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (RefreshValueText == null) return;
        int idx = Math.Clamp((int)Math.Round(e.NewValue), 0, AppSettings.RefreshOptions.Length - 1);
        int sec = AppSettings.RefreshOptions[idx];
        RefreshValueText.Text = Localization.Instance.Interval(sec);
        if (_loading) return;
        if (_settings.RefreshIntervalSeconds != sec)
        {
            _settings.RefreshIntervalSeconds = sec;
            Changed?.Invoke(SettingsChange.Refresh);
        }
    }

    private void StripRadio_Checked(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        if (sender is RadioButton rb)
        {
            var tag = rb.Tag?.ToString() ?? "left";
            if (_settings.StripPosition != tag)
            {
                _settings.StripPosition = tag;
                Changed?.Invoke(SettingsChange.Strip);
            }
        }
    }

    private void ThemeRadio_Checked(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        if (sender is RadioButton rb)
        {
            var tag = rb.Tag?.ToString() ?? "system";
            if (_settings.Theme != tag)
            {
                _settings.Theme = tag;
                Changed?.Invoke(SettingsChange.Theme);
            }
        }
    }

    private void Toggle_Changed(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        if (ReferenceEquals(sender, StripToggle))
        {
            _settings.ShowTaskbarStrip = StripToggle.IsChecked == true;
            Changed?.Invoke(SettingsChange.Strip);
        }
        else if (ReferenceEquals(sender, CriticalNotifyToggle))
        {
            _settings.CriticalNotifications = CriticalNotifyToggle.IsChecked == true;
            Changed?.Invoke(SettingsChange.Notifications);
        }
        else if (ReferenceEquals(sender, StartupToggle))
        {
            _settings.StartWithWindows = StartupToggle.IsChecked == true;
            Changed?.Invoke(SettingsChange.Startup);
        }
    }

    private void Chip_Changed(object sender, RoutedEventArgs e)
    {
        if (_loading || _updatingChips) return;
        var chips = new (ToggleButton Chip, Func<AppSettings, bool> Get, Action<AppSettings, bool> Set)[]
        {
            (CpuChip, s => s.ShowCpu, (s, v) => s.ShowCpu = v),
            (GpuChip, s => s.ShowGpu, (s, v) => s.ShowGpu = v),
            (VramChip, s => s.ShowVram, (s, v) => s.ShowVram = v),
            (RamChip, s => s.ShowRam, (s, v) => s.ShowRam = v),
            (CpuTempChip, s => s.ShowCpuTemp, (s, v) => s.ShowCpuTemp = v),
            (GpuTempChip, s => s.ShowGpuTemp, (s, v) => s.ShowGpuTemp = v)
        };
        if (chips.All(c => c.Chip.IsChecked != true))
        {
            _updatingChips = true;
            if (sender is ToggleButton last) last.IsChecked = true;
            _updatingChips = false;
            return;
        }
        bool changed = false;
        foreach (var c in chips)
        {
            bool value = c.Chip.IsChecked == true;
            if (c.Get(_settings) == value) continue;
            c.Set(_settings, value);
            changed = true;
        }
        if (changed) Changed?.Invoke(SettingsChange.Metrics | SettingsChange.Strip);
    }

    private void PickColor(string severity, Action<string> apply)
    {
        var current = MetricColors.Resolve(_settings, severity, _isDark);
        using var dlg = new Forms.ColorDialog
        {
            FullOpen = true,
            AnyColor = true,
            Color = System.Drawing.Color.FromArgb(current.R, current.G, current.B)
        };
        if (dlg.ShowDialog() == Forms.DialogResult.OK)
        {
            var hex = MetricColors.ToHex(Color.FromRgb(dlg.Color.R, dlg.Color.G, dlg.Color.B));
            apply(hex);
            UpdateRangeAndSwatches();
            Changed?.Invoke(SettingsChange.Palette);
        }
    }

    private void WarningColor_Click(object sender, RoutedEventArgs e) => PickColor("warning", hex => _settings.ColorWarning = hex);
    private void CriticalColor_Click(object sender, RoutedEventArgs e) => PickColor("critical", hex => _settings.ColorCritical = hex);

    private void ResetColors_Click(object sender, RoutedEventArgs e)
    {
        _settings.ColorWarning = "";
        _settings.ColorCritical = "";
        UpdateRangeAndSwatches();
        Changed?.Invoke(SettingsChange.Palette);
    }

    private void TitleBar_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ClickCount == 1)
        {
            try { DragMove(); } catch { }
        }
    }

    private void Minimize_Click(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;
    private void Close_Click(object sender, RoutedEventArgs e) => Close();

    private static IEnumerable<T> FindLogicalChildren<T>(DependencyObject root) where T : DependencyObject
    {
        foreach (var raw in LogicalTreeHelper.GetChildren(root))
        {
            if (raw is not DependencyObject child) continue;
            if (child is T t) yield return t;
            foreach (var sub in FindLogicalChildren<T>(child)) yield return sub;
        }
    }
}
