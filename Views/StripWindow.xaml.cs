using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Shapes;
using Loady.Models;
using Loady.Services;

namespace Loady.Views;

public partial class StripWindow : UserControl
{
    private enum StripMetric { CpuLoad, GpuLoad, Vram, Ram, CpuTemp, GpuTemp }

    // Fixed taskbar layout: top row — CPU, RAM, CPU temperature;
    // bottom row — GPU, VRAM, GPU temperature. Columns stay aligned when metrics are hidden.
    private static readonly (StripMetric Metric, int Row, int Col)[] Slots =
    [
        (StripMetric.CpuLoad, 0, 0), (StripMetric.Ram, 0, 1), (StripMetric.CpuTemp, 0, 2),
        (StripMetric.GpuLoad, 1, 0), (StripMetric.Vram, 1, 1), (StripMetric.GpuTemp, 1, 2)
    ];

    private sealed class CellView
    {
        public StripMetric Metric;
        public TextBlock Label = null!;
        public TextBlock Value = null!;
    }

    private sealed class TipTile
    {
        public TextBlock Percent = null!;
        public TextBlock Caption = null!;
        public MeterBar Bar = null!;
    }

    private HwndSource? _host;
    private IntPtr _taskbar;
    public IntPtr Handle => _host is { IsDisposed: false } ? _host.Handle : IntPtr.Zero;
    public event Action? LeftClick;
    public event Action? RightClick;
    public event Action? LayoutChanged;

    private const double CellWidth = 63;
    private const double ColumnGap = 6;
    private const int MaxColumns = 3;

    private static readonly SolidColorBrush IdleBrush = CreateIdleBrush();
    private readonly List<CellView> _cells = new();
    private bool _active;
    private bool _isDark = true;
    private Brush _dotBrush = Brushes.Gray;
    private Brush _iconBrush = Brushes.White;
    private Brush _labelBrush = Brushes.LightGray;
    private Brush _hoverBrush = Brushes.Transparent;
    private Brush _dotBorderBrush = Brushes.Black;
    private AppState? _state;
    private AppSettings? _settings;
    private string _layoutKey = "";

    private ToolTip? _tooltip;
    private bool _tooltipDirty = true;
    private TextBlock? _ttTitle, _ttUpdated;
    private TextBlock? _ttVramPercent, _ttVramCaption;
    private TextBlock? _ttCpuPercent, _ttCpuAux, _ttCpuCaption;
    private TextBlock? _ttGpuPercent, _ttGpuAux, _ttGpuCaption;
    private TextBlock? _ttRamPercent, _ttRamCaption;
    private MeterBar? _ttVramBar, _ttCpuBar, _ttGpuBar, _ttRamBar;

    private static SolidColorBrush CreateIdleBrush()
    {
        // Alpha 1 (not 0): layered windows pass clicks through fully transparent pixels.
        var b = new SolidColorBrush(Color.FromArgb(1, 0, 0, 0));
        b.Freeze();
        return b;
    }

    private static Color HexColor(string hex) => (Color)ColorConverter.ConvertFromString(hex);
    private static SolidColorBrush BrushOf(Color c)
    {
        var b = new SolidColorBrush(c);
        b.Freeze();
        return b;
    }

    public StripWindow()
    {
        InitializeComponent();
        ApplyTheme(true);
    }

    public void ApplyTheme(bool dark)
    {
        _isDark = dark;
        Color c(string hex) => HexColor(hex);
        _iconBrush = BrushOf(dark ? Colors.White : c("#FF1A1A1A"));
        _labelBrush = BrushOf(dark ? c("#99FFFFFF") : c("#99000000"));
        _hoverBrush = BrushOf(dark ? c("#17FFFFFF") : c("#0F000000"));
        _dotBorderBrush = BrushOf(dark ? c("#FF232528") : c("#FFF3F3F3"));
        var dotGray = BrushOf(dark ? c("#FF9AA0A6") : c("#FF7A7A7A"));

        Resources["StripIconBrush"] = _iconBrush;
        Resources["StripHover"] = _hoverBrush;
        Resources["StripDotBorder"] = _dotBorderBrush;
        Resources["StripDotGray"] = dotGray;
        _tooltipDirty = true;
        _tooltip = null;
        StripPill.ToolTip = null;

        if (_state != null && _settings != null) UpdateState(_state, _settings);
        else { _dotBrush = dotGray; ApplyDot(); }
    }

    public void SetActive(bool active)
    {
        if (_active == active) return;
        _active = active;
        UpdatePillBackground();
    }

    private static List<StripMetric> VisibleMetrics(AppSettings settings)
    {
        var list = new List<StripMetric>(6);
        if (settings.ShowCpu) list.Add(StripMetric.CpuLoad);
        if (settings.ShowRam) list.Add(StripMetric.Ram);
        if (settings.ShowCpuTemp) list.Add(StripMetric.CpuTemp);
        if (settings.ShowGpu) list.Add(StripMetric.GpuLoad);
        if (settings.ShowVram) list.Add(StripMetric.Vram);
        if (settings.ShowGpuTemp) list.Add(StripMetric.GpuTemp);
        if (list.Count == 0) list.Add(StripMetric.CpuLoad);
        return list;
    }

    private static string LabelFor(StripMetric metric) => metric switch
    {
        StripMetric.CpuLoad => "CPU",
        StripMetric.Ram => "RAM",
        StripMetric.CpuTemp => "CPU",
        StripMetric.GpuLoad => "GPU",
        StripMetric.Vram => "VRAM",
        StripMetric.GpuTemp => "GPU",
        _ => ""
    };

    private static double? ValueFor(StripMetric metric, SystemSnapshot s) => metric switch
    {
        StripMetric.CpuLoad => s.CpuLoad,
        StripMetric.GpuLoad => s.GpuLoad,
        StripMetric.Vram => s.VramPercent,
        StripMetric.Ram => s.RamPercent,
        StripMetric.CpuTemp => s.CpuTemp,
        StripMetric.GpuTemp => s.GpuTemp,
        _ => null
    };

    public void UpdateState(AppState state, AppSettings settings)
    {
        _state = state;
        _settings = settings;
        var snapshot = state.Snapshot;
        bool ready = snapshot.IsReady;

        var metrics = VisibleMetrics(settings);
        string key = string.Join(",", metrics);
        if (key != _layoutKey)
        {
            _layoutKey = key;
            BuildCells(metrics);
        }

        foreach (var cell in _cells)
        {
            double? value = ValueFor(cell.Metric, snapshot);
            bool isTemp = cell.Metric is StripMetric.CpuTemp or StripMetric.GpuTemp;
            cell.Value.Text = isTemp ? MetricFormat.TemperatureShort(value, ready) : MetricFormat.Percent(value, ready);
            string severity = isTemp ? MetricFormat.TempSeverity(value, settings) : MetricFormat.LoadSeverity(value, settings);
            cell.Value.Foreground = cell.Metric == StripMetric.Vram && severity == "normal"
                ? MetricColors.Brush(settings, "accent", _isDark)
                : MetricColors.Brush(settings, severity, _isDark);
            cell.Label.Foreground = cell.Metric == StripMetric.Vram
                ? MetricColors.Brush(settings, "accent", _isDark)
                : _labelBrush;
        }

        UpdateDot(snapshot, settings);

        if (_tooltip == null || _tooltipDirty)
        {
            BuildTooltip();
            _tooltipDirty = false;
            StripPill.ToolTip = _tooltip;
        }
        UpdateTooltip(state, settings);
    }

    private void BuildCells(List<StripMetric> visible)
    {
        CellsGrid.Children.Clear();
        CellsGrid.ColumnDefinitions.Clear();
        CellsGrid.RowDefinitions.Clear();
        _cells.Clear();

        var slots = Slots.Where(slot => visible.Contains(slot.Metric)).ToList();
        if (slots.Count == 0) slots.Add(Slots[0]);

        bool[] colUsed = new bool[3];
        bool topUsed = false, bottomUsed = false;
        foreach (var slot in slots)
        {
            colUsed[slot.Col] = true;
            if (slot.Row == 0) topUsed = true; else bottomUsed = true;
        }

        int[] colIndex = [-1, -1, -1];
        int activeCols = 0;
        for (int c = 0; c < 3; c++)
            if (colUsed[c]) colIndex[c] = activeCols++;
        int rows = (topUsed ? 1 : 0) + (bottomUsed ? 1 : 0);

        for (int c = 0; c < activeCols; c++)
            CellsGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(CellWidth + (c < activeCols - 1 ? ColumnGap : 0)) });
        for (int r = 0; r < rows; r++)
            CellsGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        foreach (var slot in slots)
        {
            int col = colIndex[slot.Col];
            int row = rows == 1 ? 0 : slot.Row;
            var cell = new Grid
            {
                Width = CellWidth,
                Height = 14,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = rows == 1 ? new Thickness(0) : (slot.Row == 0 ? new Thickness(0, 0, 0, 1) : new Thickness(0, 1, 0, 0))
            };
            cell.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            cell.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            var label = new TextBlock
            {
                Text = LabelFor(slot.Metric),
                FontSize = 9.5,
                FontWeight = FontWeights.Medium,
                VerticalAlignment = VerticalAlignment.Center
            };
            var value = new TextBlock
            {
                FontSize = 11.5,
                FontWeight = FontWeights.SemiBold,
                TextAlignment = TextAlignment.Right,
                HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Center
            };
            Grid.SetColumn(value, 1);
            cell.Children.Add(label);
            cell.Children.Add(value);
            Grid.SetColumn(cell, col);
            Grid.SetRow(cell, row);
            CellsGrid.Children.Add(cell);
            _cells.Add(new CellView { Metric = slot.Metric, Label = label, Value = value });
        }

        double cellsWidth = activeCols * CellWidth + (activeCols - 1) * ColumnGap;
        double newWidth = 40 + cellsWidth;
        if (Math.Abs(Width - newWidth) > 0.1)
        {
            Width = newWidth;
            LayoutChanged?.Invoke();
        }
    }

    /// <summary>Rebuilds localized hover-card text after the interface language changes.</summary>
    public void RefreshLanguage()
    {
        _tooltipDirty = true;
        _tooltip = null;
        StripPill.ToolTip = null;
        if (_state != null && _settings != null) UpdateState(_state, _settings);
    }

    private void UpdateDot(SystemSnapshot s, AppSettings settings)
    {
        if (!s.IsReady || (!string.IsNullOrEmpty(s.Error) && s.CpuLoad == null))
        {
            _dotBrush = BrushOf(MetricColors.Resolve(settings, "gray", _isDark));
            ApplyDot();
            return;
        }

        string[] severities =
        [
            MetricFormat.LoadSeverity(s.CpuLoad, settings),
            MetricFormat.LoadSeverity(s.GpuLoad, settings),
            MetricFormat.LoadSeverity(s.VramPercent, settings),
            MetricFormat.LoadSeverity(s.RamPercent, settings),
            MetricFormat.TempSeverity(s.CpuTemp, settings),
            MetricFormat.TempSeverity(s.GpuTemp, settings)
        ];
        string status = severities.Contains("critical") ? "critical"
            : severities.Contains("warning") ? "warning"
            : severities.Contains("normal") ? "ok"
            : "gray";
        _dotBrush = BrushOf(MetricColors.Resolve(settings, status, _isDark));
        ApplyDot();
    }

    // ---------- Rich hover card ----------

    private void BuildTooltip()
    {
        bool dark = _isDark;
        Color cardBg = dark ? HexColor("#FF2B2B2B") : HexColor("#FFF2F2F2");
        Color border = dark ? HexColor("#17FFFFFF") : HexColor("#18000000");
        Color divider = dark ? HexColor("#13FFFFFF") : HexColor("#12000000");
        Color titleColor = dark ? Colors.White : HexColor("#FF1A1A1A");
        Color updatedColor = dark ? HexColor("#FF8D8D8D") : HexColor("#FF6E6E6E");
        Color tileBg = dark ? HexColor("#0DFFFFFF") : HexColor("#0A000000");
        Color tileBorderColor = dark ? HexColor("#12FFFFFF") : HexColor("#0F000000");
        Color footerColor = dark ? HexColor("#FF8F8F8F") : HexColor("#FF6E6E6E");
        Color captionColor = dark ? HexColor("#FF9B9B9B") : HexColor("#FF6E6E6E");
        Color trackColor = dark ? HexColor("#1AFFFFFF") : HexColor("#16000000");
        var accentColor = MetricColors.Resolve(new AppSettings(), "accent", dark);

        var root = new StackPanel();

        var header = new Grid();
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var markStyle = Application.Current?.TryFindResource("AppMarkStyle") as Style;
        var mark = new ContentControl { Width = 20, Height = 20, VerticalAlignment = VerticalAlignment.Center, Focusable = false };
        if (markStyle != null) mark.Style = markStyle;
        header.Children.Add(mark);
        _ttTitle = new TextBlock
        {
            Text = string.IsNullOrWhiteSpace(_settings?.AppName) ? "Loady" : _settings!.AppName.Trim(),
            FontSize = 13, FontWeight = FontWeights.SemiBold, Foreground = BrushOf(titleColor),
            VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(9, 0, 8, 0),
            TextTrimming = TextTrimming.CharacterEllipsis
        };
        Grid.SetColumn(_ttTitle, 1);
        header.Children.Add(_ttTitle);
        _ttUpdated = new TextBlock
        {
            Text = Loc.T("Tooltip_NoData"), FontSize = 11, Foreground = BrushOf(updatedColor), VerticalAlignment = VerticalAlignment.Center
        };
        Grid.SetColumn(_ttUpdated, 2);
        header.Children.Add(_ttUpdated);
        root.Children.Add(header);
        root.Children.Add(new Border { Height = 1, Background = BrushOf(divider), Margin = new Thickness(0, 9, 0, 8) });

        var tiles = new Grid();
        tiles.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        tiles.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(8) });
        tiles.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        tiles.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        tiles.RowDefinitions.Add(new RowDefinition { Height = new GridLength(8) });
        tiles.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        (TipTile Tile, Border Border) CreateTile(string title, string caption, bool accentTitle)
        {
            var tile = new TipTile();
            var stack = new StackPanel();
            var top = new TextBlock { Text = title, FontSize = 12, FontWeight = FontWeights.SemiBold, Foreground = BrushOf(accentTitle ? accentColor : titleColor) };
            stack.Children.Add(top);
            tile.Percent = new TextBlock { FontSize = 21, FontWeight = FontWeights.SemiBold, Foreground = BrushOf(accentTitle ? accentColor : titleColor), Margin = new Thickness(0, 2, 0, 5) };
            stack.Children.Add(tile.Percent);
            tile.Bar = new MeterBar { Height = 4, Track = BrushOf(trackColor), Fill = BrushOf(accentTitle ? accentColor : titleColor), IsHitTestVisible = false };
            stack.Children.Add(tile.Bar);
            tile.Caption = new TextBlock { Text = caption, FontSize = 10.5, Foreground = BrushOf(captionColor), Margin = new Thickness(0, 5, 0, 0), TextTrimming = TextTrimming.CharacterEllipsis };
            stack.Children.Add(tile.Caption);
            var tileBorder = new Border
            {
                CornerRadius = new CornerRadius(5), Background = BrushOf(tileBg), BorderBrush = BrushOf(tileBorderColor),
                BorderThickness = new Thickness(1), Padding = new Thickness(10, 7, 10, 8), Child = stack
            };
            return (tile, tileBorder);
        }

        TipTile MakeMetricTile(string title, string caption, bool accentTitle, int col, int row, out TextBlock headerAux, out Border tileBorder)
        {
            var (tile, b) = CreateTile(title, caption, accentTitle);
            var headerGrid = new Grid();
            headerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            headerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var titleBlock = ((StackPanel)b.Child!).Children[0] as TextBlock;
            ((StackPanel)b.Child!).Children.RemoveAt(0);
            headerGrid.Children.Add(titleBlock);
            headerAux = new TextBlock
            {
                FontSize = 11.5, FontWeight = FontWeights.SemiBold, Foreground = BrushOf(titleColor),
                VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(6, 0, 0, 0)
            };
            Grid.SetColumn(headerAux, 1);
            headerGrid.Children.Add(headerAux);
            ((StackPanel)b.Child!).Children.Insert(0, headerGrid);
            Grid.SetColumn(b, col);
            Grid.SetRow(b, row);
            tiles.Children.Add(b);
            tileBorder = b;
            return tile;
        }

        var cpuTile = MakeMetricTile("CPU", "", false, 0, 0, out _ttCpuAux, out _);
        _ttCpuPercent = cpuTile.Percent;
        _ttCpuCaption = cpuTile.Caption;
        _ttCpuBar = cpuTile.Bar;

        var gpuTile = MakeMetricTile("GPU", "", false, 2, 0, out _ttGpuAux, out _);
        _ttGpuPercent = gpuTile.Percent;
        _ttGpuCaption = gpuTile.Caption;
        _ttGpuBar = gpuTile.Bar;

        var vramTile = MakeMetricTile("VRAM", "", true, 0, 2, out var vramAux, out _);
        vramAux.Visibility = Visibility.Collapsed;
        _ttVramPercent = vramTile.Percent;
        _ttVramCaption = vramTile.Caption;
        _ttVramBar = vramTile.Bar;

        var ramTile = MakeMetricTile("RAM", "", false, 2, 2, out var ramAux, out _);
        ramAux.Visibility = Visibility.Collapsed;
        _ttRamPercent = ramTile.Percent;
        _ttRamCaption = ramTile.Caption;
        _ttRamBar = ramTile.Bar;

        root.Children.Add(tiles);
        root.Children.Add(new Border
        {
            BorderBrush = BrushOf(divider), BorderThickness = new Thickness(0, 1, 0, 0),
            Margin = new Thickness(0, 9, 0, 0), Padding = new Thickness(0, 7, 0, 0),
            Child = new TextBlock { Text = Loc.T("Hover_OpenHint"), FontSize = 11, Foreground = BrushOf(footerColor) }
        });

        var card = new Border
        {
            Width = 350, Background = BrushOf(cardBg), BorderBrush = BrushOf(border), BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(8), Padding = new Thickness(14, 12, 14, 9), Margin = new Thickness(12),
            Child = root,
            Effect = new DropShadowEffect { BlurRadius = 24, ShadowDepth = 6, Direction = 270, Opacity = 0.45, Color = Colors.Black }
        };
        _tooltip = new ToolTip
        {
            Style = (Style)FindResource("StripTooltipStyle"), Content = card,
            FontFamily = new FontFamily("Segoe UI Variable, Segoe UI"),
            PlacementTarget = StripPill, Placement = PlacementMode.Custom, CustomPopupPlacementCallback = PlaceTooltip
        };
    }

    private void UpdateTooltip(AppState state, AppSettings settings)
    {
        if (_tooltip == null || _ttTitle == null) return;
        var s = state.Snapshot;
        bool ready = s.IsReady;
        _ttTitle.Text = string.IsNullOrWhiteSpace(settings.AppName) ? "Loady" : settings.AppName.Trim();
        _ttUpdated!.Text = ready ? Loc.Format("Tooltip_Updated", s.UpdatedAt.ToString("HH:mm:ss")) : Loc.T("Tooltip_NoData");

        void SetPercent(TextBlock? percent, MeterBar? bar, double? value, bool accentNormal)
        {
            if (percent == null || bar == null) return;
            string sev = MetricFormat.LoadSeverity(value, settings);
            var color = MetricColors.Resolve(settings, accentNormal && sev == "normal" ? "accent" : sev, _isDark);
            var brush = BrushOf(color);
            percent.Text = MetricFormat.Percent(value, ready);
            percent.Foreground = brush;
            bar.Fill = brush;
            bar.Value = ready && value.HasValue ? Math.Clamp(value.Value, 0, 100) : 0;
        }

        void SetTemp(TextBlock? aux, double? value)
        {
            if (aux == null) return;
            string sev = MetricFormat.TempSeverity(value, settings);
            aux.Text = MetricFormat.Temperature(value, ready);
            aux.Foreground = BrushOf(MetricColors.Resolve(settings, sev, _isDark));
        }

        SetPercent(_ttCpuPercent, _ttCpuBar, s.CpuLoad, false);
        SetTemp(_ttCpuAux, s.CpuTemp);
        if (_ttCpuCaption != null)
        {
            var bits = new List<string>();
            if (!string.IsNullOrWhiteSpace(s.CpuShortName)) bits.Add(s.CpuShortName);
            if (s.LogicalProcessors > 0) bits.Add(Localization.Instance.Threads(s.LogicalProcessors));
            _ttCpuCaption.Text = ready ? string.Join(" · ", bits) : "";
        }

        SetPercent(_ttGpuPercent, _ttGpuBar, s.GpuLoad, false);
        SetTemp(_ttGpuAux, s.GpuTemp);
        if (_ttGpuCaption != null)
        {
            var bits = new List<string>();
            if (s.GpuPresent)
            {
                bits.Add(string.IsNullOrWhiteSpace(s.GpuShortName) ? "GPU" : s.GpuShortName);
                if (s.GpuFanPercent.HasValue)
                {
                    var fan = Localization.Instance.Fan(s.GpuFanPercent.Value);
                    bits.Add(fan.Length > 0 ? char.ToLowerInvariant(fan[0]) + fan[1..] : fan);
                }
            }
            else if (ready) bits.Add(Loc.T("Metric_NotFound"));
            _ttGpuCaption.Text = string.Join(" · ", bits);
        }

        SetPercent(_ttVramPercent, _ttVramBar, s.VramPercent, true);
        if (_ttVramCaption != null) _ttVramCaption.Text = ready ? MetricFormat.UsedOfTotal(s.VramUsedGb, s.VramTotalGb) : Loc.T("WaitingData");

        SetPercent(_ttRamPercent, _ttRamBar, s.RamPercent, false);
        if (_ttRamCaption != null) _ttRamCaption.Text = ready ? MetricFormat.UsedOfTotal(s.RamUsedGb, s.RamTotalGb) : Loc.T("WaitingData");
    }

    private CustomPopupPlacement[] PlaceTooltip(Size popupSize, Size targetSize, Point offset)
    {
        const double gap = 8;
        const double shadow = 12;
        var dpi = VisualTreeHelper.GetDpi(StripPill);
        double sx = dpi.DpiScaleX <= 0 ? 1 : dpi.DpiScaleX;
        double sy = dpi.DpiScaleY <= 0 ? 1 : dpi.DpiScaleY;
        var target = StripPill.PointToScreen(new Point(0, 0));
        double targetLeft = target.X / sx;
        double targetTop = target.Y / sy;
        var work = SystemParameters.WorkArea;
        double cardW = Math.Max(0, popupSize.Width - shadow * 2);
        double cardH = Math.Max(0, popupSize.Height - shadow * 2);
        double x;
        if (targetLeft + cardW <= work.Right - gap)
            x = -shadow;
        else if (targetLeft + targetSize.Width - cardW >= work.Left + gap)
            x = targetSize.Width - cardW - shadow;
        else
        {
            double desiredLeft = Math.Clamp(targetLeft + targetSize.Width / 2 - cardW / 2, work.Left + gap, work.Right - cardW - gap);
            x = desiredLeft - targetLeft - shadow;
        }
        double y = -popupSize.Height + shadow - gap;
        if (targetTop + y < work.Top + gap)
            y = targetSize.Height + gap - shadow;
        return [new CustomPopupPlacement(new Point(x, y), PopupPrimaryAxis.Horizontal)];
    }

    private void ApplyDot()
    {
        if (!IsInitialized) return;
        StatusDot.Fill = _dotBrush;
    }

    private void UpdatePillBackground()
    {
        if (_active || IsMouseOver)
            StripPill.Background = _hoverBrush;
        else
            StripPill.Background = IdleBrush;
    }

    public void PositionAt(IntPtr taskbar, int x, int y, int width, int height)
    {
        // Start moves Explorer above the desktop's topmost windows. A child HWND
        // follows the taskbar into that layer, including during the transition.
        var point = new Native.POINT { X = x, Y = y };
        if (!Native.ScreenToClient(taskbar, ref point)) return;
        if (_taskbar != taskbar || Handle == IntPtr.Zero)
        {
            Hide();
            var parameters = new HwndSourceParameters(Loc.T("Strip_AutomationName"), width, height)
            {
                ParentWindow = taskbar,
                WindowStyle = Native.WS_CHILD,
                ExtendedWindowStyle = Native.WS_EX_NOACTIVATE,
                UsesPerPixelTransparency = true,
                PositionX = point.X,
                PositionY = point.Y
            };
            try
            {
                _host = new HwndSource(parameters);
            }
            catch (System.ComponentModel.Win32Exception) when (!Native.IsWindow(taskbar))
            {
                // Explorer restarted during layout. Retry with its new HWND next tick.
                return;
            }
            _host.AddHook(OnTaskbarMessage);
            _host.RootVisual = this;
            _taskbar = taskbar;
        }
        else if (Native.GetWindowRect(Handle, out var r) && r.Left == x && r.Top == y &&
                 r.Width == width && r.Height == height && Native.IsWindowVisible(Handle))
        {
            return;
        }
        Native.SetWindowPos(Handle, IntPtr.Zero, point.X, point.Y, width, height,
            Native.SWP_NOACTIVATE | Native.SWP_SHOWWINDOW);
    }

    public void Hide()
    {
        var host = _host;
        _host = null;
        _taskbar = IntPtr.Zero;
        host?.Dispose();
    }

    public Rect GetAnchorRectPx()
    {
        try
        {
            var p1 = StripPill.PointToScreen(new Point(0, 0));
            var p2 = StripPill.PointToScreen(new Point(StripPill.ActualWidth, StripPill.ActualHeight));
            return new Rect(Math.Min(p1.X, p2.X), Math.Min(p1.Y, p2.Y), Math.Abs(p2.X - p1.X), Math.Abs(p2.Y - p1.Y));
        }
        catch
        {
            return Rect.Empty;
        }
    }

    private void Strip_MouseEnter(object sender, MouseEventArgs e) => UpdatePillBackground();
    private void Strip_MouseLeave(object sender, MouseEventArgs e) => UpdatePillBackground();

    private IntPtr OnTaskbarMessage(IntPtr hwnd, int message, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        const int WM_MOUSEACTIVATE = 0x21, MA_NOACTIVATE = 3;
        const int WM_LBUTTONUP = 0x202, WM_RBUTTONUP = 0x205;
        // Keep Explorer from taking focus before the flyout handles the click.
        if (message == WM_MOUSEACTIVATE)
        {
            handled = true;
            return (IntPtr)MA_NOACTIVATE;
        }

        if (message is WM_LBUTTONUP or WM_RBUTTONUP && _host?.CompositionTarget is { } target)
        {
            var point = new Point((short)lParam.ToInt64(), (short)(lParam.ToInt64() >> 16));
            var local = target.TransformFromDevice.Transform(point);
            if (StripPill.InputHitTest(TranslatePoint(local, StripPill)) != null)
            {
                handled = true;
                if (message == WM_LBUTTONUP) LeftClick?.Invoke();
                else RightClick?.Invoke();
            }
        }
        return IntPtr.Zero;
    }
}
