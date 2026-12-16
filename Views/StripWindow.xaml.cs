using System.Globalization;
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

    private sealed class CellView
    {
        public StripMetric Metric;
        public TextBlock Text = null!;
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

    // Grouped strip: [icon] CPU 9% 47° | RAM 45%  /  GPU 2% 37° | VRAM 15%.
    // Each component is labelled once, values are larger than labels, and a thin divider
    // separates the compute group from memory. Severity colors are the only color accents.
    private const double BaseLabelSize = 9.5;
    private const double BaseValueSize = 12.5;
    private const double BaseRowHeight = 17.0;
    private const double BaseRowGap = 1.0;
    private const double BaseLabelGap = 6.0;
    private const double BaseLoadTempGap = 5.0;
    private const double BaseDividerGap = 7.0;
    private const double BaseIconGap = 7.0;
    private const double BaseVerticalPadding = 3.0;
    private const double PadLeft = 8.0;
    private const double PadRight = 9.0;
    private const double IconSize = 16.0;
    private const double MinStripHeight = 30.0;
    private const double MaxStripHeight = 46.0;

    private static readonly SolidColorBrush IdleBrush = CreateIdleBrush();
    private readonly List<CellView> _cells = new();
    private bool _active;
    private bool _attachFailureLogged;
    private bool _isDark = true;
    private Brush _dotBrush = Brushes.Gray;
    private Brush _iconBrush = Brushes.White;
    private Brush _labelBrush = Brushes.LightGray;
    private Brush _hoverBrush = Brushes.Transparent;
    private Brush _dotBorderBrush = Brushes.Black;
    private Brush _dividerBrush = Brushes.DimGray;
    private AppState? _state;
    private AppSettings? _settings;
    private string _layoutKey = "";
    private FontFamily _stripFont = new("Segoe UI");
    private double _stripScale = 1.0;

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
        _dividerBrush = BrushOf(dark ? c("#21FFFFFF") : c("#26000000"));
        _dotBorderBrush = BrushOf(dark ? c("#FF232528") : c("#FFF3F3F3"));
        var dotGray = BrushOf(dark ? c("#FF9AA0A6") : c("#FF7A7A7A"));

        Resources["StripIconBrush"] = _iconBrush;
        Resources["StripHover"] = _hoverBrush;
        Resources["StripDotBorder"] = _dotBorderBrush;
        Resources["StripDotGray"] = dotGray;
        _tooltipDirty = true;
        _tooltip = null;
        StripPill.ToolTip = null;
        _layoutKey = "";

        if (_state != null && _settings != null) UpdateState(_state, _settings);
        else { _dotBrush = dotGray; ApplyDot(); }
    }

    public void SetActive(bool active)
    {
        if (_active == active) return;
        _active = active;
        UpdatePillBackground();
    }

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

    private static bool IsTemp(StripMetric metric) => metric is StripMetric.CpuTemp or StripMetric.GpuTemp;

    private static string BuildLayoutKey(AppSettings s) =>
        $"{(s.ShowCpu ? 1 : 0)}{(s.ShowGpu ? 1 : 0)}{(s.ShowVram ? 1 : 0)}{(s.ShowRam ? 1 : 0)}{(s.ShowCpuTemp ? 1 : 0)}{(s.ShowGpuTemp ? 1 : 0)}|{s.FontFamily}|{s.FontSizePercent}";

    private static string DataText(StripMetric metric, SystemSnapshot s, bool ready)
    {
        bool isTemp = IsTemp(metric);
        double? value = ValueFor(metric, s);
        return isTemp ? MetricFormat.TemperatureShort(value, ready) : MetricFormat.Percent(value, ready);
    }

    public void UpdateState(AppState state, AppSettings settings)
    {
        _state = state;
        _settings = settings;
        var snapshot = state.Snapshot;
        bool ready = snapshot.IsReady;

        string key = BuildLayoutKey(settings);
        if (key != _layoutKey)
        {
            _layoutKey = key;
            _tooltipDirty = true;
            _tooltip = null;
            StripPill.ToolTip = null;
            BuildLayout(settings);
        }

        foreach (var cell in _cells)
        {
            double? value = ValueFor(cell.Metric, snapshot);
            bool isTemp = IsTemp(cell.Metric);
            cell.Text.Text = isTemp ? MetricFormat.TemperatureShort(value, ready) : MetricFormat.Percent(value, ready);
            string severity = isTemp ? MetricFormat.TempSeverity(value, settings) : MetricFormat.LoadSeverity(value, settings);
            cell.Text.Foreground = MetricColors.Brush(settings, severity, _isDark);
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

    private double MeasureText(string text, double fontSize, FontWeight weight)
    {
        var tb = new TextBlock
        {
            Text = text,
            FontFamily = _stripFont,
            FontSize = fontSize,
            FontWeight = weight,
            FontStretch = FontStretches.Normal,
            FontStyle = FontStyles.Normal
        };
        tb.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        return Math.Ceiling(tb.DesiredSize.Width) + 1;
    }

    private void BuildLayout(AppSettings settings)
    {
        double oldWidth = Width;
        double oldHeight = Height;

        _stripScale = UiFont.StripScale;
        double scale = _stripScale;
        _stripFont = UiFont.StripFamily;

        bool showCpu = settings.ShowCpu, showGpu = settings.ShowGpu;
        bool showRam = settings.ShowRam, showVram = settings.ShowVram;
        bool showCpuTemp = settings.ShowCpuTemp, showGpuTemp = settings.ShowGpuTemp;
        if (!(showCpu || showGpu || showRam || showVram || showCpuTemp || showGpuTemp)) showCpu = true;

        bool topCompute = showCpu || showCpuTemp;
        bool bottomCompute = showGpu || showGpuTemp;
        bool topRow = topCompute || showRam;
        bool bottomRow = bottomCompute || showVram;
        bool hasCompute = topCompute || bottomCompute;
        bool hasMemory = showRam || showVram;
        bool hasLoadCol = showCpu || showGpu;
        bool hasTempCol = showCpuTemp || showGpuTemp;
        bool hasMemoryValueCol = hasMemory;

        double labelSize = BaseLabelSize * scale;
        double valueSize = BaseValueSize * scale;
        double rowHeight = BaseRowHeight * scale;
        double rowGap = Math.Max(1.0, BaseRowGap * scale);
        double labelGap = BaseLabelGap * scale;
        double loadTempGap = BaseLoadTempGap * scale;
        double dividerGap = BaseDividerGap * scale;
        double verticalPad = BaseVerticalPadding * scale;
        double stripHeight = Math.Clamp(Math.Round(2 * rowHeight + rowGap + 2 * verticalPad), MinStripHeight, MaxStripHeight);

        double compLabelWidth = 0;
        if (topCompute) compLabelWidth = Math.Max(compLabelWidth, MeasureText("CPU", labelSize, FontWeights.Medium));
        if (bottomCompute) compLabelWidth = Math.Max(compLabelWidth, MeasureText("GPU", labelSize, FontWeights.Medium));
        double loadWidth = hasLoadCol ? MeasureText("100%", valueSize, FontWeights.SemiBold) : 0;
        double tempWidth = hasTempCol ? MeasureText("100°", valueSize, FontWeights.SemiBold) : 0;
        double memLabelWidth = 0;
        if (showRam) memLabelWidth = Math.Max(memLabelWidth, MeasureText("RAM", labelSize, FontWeights.Medium));
        if (showVram) memLabelWidth = Math.Max(memLabelWidth, MeasureText("VRAM", labelSize, FontWeights.Medium));
        double memValueWidth = hasMemoryValueCol ? loadWidth : 0;

        // Column plan: compute label, load, temp, divider, memory label, memory value.
        CellsGrid.Children.Clear();
        CellsGrid.ColumnDefinitions.Clear();
        CellsGrid.RowDefinitions.Clear();
        _cells.Clear();

        int col = 0;
        int compLabelCol = -1, loadCol = -1, tempCol = -1, dividerCol = -1, memLabelCol = -1, memValueCol = -1;
        void AddCol(double width)
        {
            CellsGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(width) });
        }

        if (hasCompute)
        {
            compLabelCol = col; AddCol(compLabelWidth); col++;
            AddCol(labelGap); col++;
            if (hasLoadCol) { loadCol = col; AddCol(loadWidth); col++; }
            if (hasLoadCol && hasTempCol) { AddCol(loadTempGap); col++; }
            if (hasTempCol) { tempCol = col; AddCol(tempWidth); col++; }
        }
        if (hasCompute && hasMemory)
        {
            AddCol(dividerGap); col++;
            dividerCol = col; AddCol(1); col++;
            AddCol(dividerGap); col++;
        }
        if (hasMemory)
        {
            memLabelCol = col; AddCol(memLabelWidth); col++;
            AddCol(labelGap); col++;
            memValueCol = col; AddCol(memValueWidth); col++;
        }

        int topIndex = 0, bottomIndex = 0;
        if (topRow && bottomRow)
        {
            CellsGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(rowHeight) });
            CellsGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(rowGap) });
            CellsGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(rowHeight) });
            bottomIndex = 2;
        }
        else
        {
            CellsGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(rowHeight) });
        }

        void AddLabel(string text, int column, bool bottom)
        {
            if (column < 0) return;
            var tb = new TextBlock
            {
                Text = text,
                FontFamily = _stripFont,
                FontSize = labelSize,
                FontWeight = FontWeights.Medium,
                Foreground = _labelBrush,
                VerticalAlignment = VerticalAlignment.Center,
                HorizontalAlignment = HorizontalAlignment.Left,
                TextAlignment = TextAlignment.Left
            };
            Grid.SetColumn(tb, column);
            Grid.SetRow(tb, bottom ? bottomIndex : topIndex);
            CellsGrid.Children.Add(tb);
        }

        void AddValue(StripMetric metric, int column, bool bottom)
        {
            if (column < 0) return;
            var tb = new TextBlock
            {
                FontFamily = _stripFont,
                FontSize = valueSize,
                FontWeight = FontWeights.SemiBold,
                VerticalAlignment = VerticalAlignment.Center,
                HorizontalAlignment = HorizontalAlignment.Stretch,
                TextAlignment = TextAlignment.Right
            };
            Grid.SetColumn(tb, column);
            Grid.SetRow(tb, bottom ? bottomIndex : topIndex);
            CellsGrid.Children.Add(tb);
            _cells.Add(new CellView { Metric = metric, Text = tb });
        }

        // Compute group: one label per component, load and temperature side by side.
        if (hasCompute)
        {
            if (topCompute) AddLabel("CPU", compLabelCol, false);
            if (bottomCompute) AddLabel("GPU", compLabelCol, true);
            if (loadCol >= 0)
            {
                if (showCpu) AddValue(StripMetric.CpuLoad, loadCol, false);
                if (showGpu) AddValue(StripMetric.GpuLoad, loadCol, true);
            }
            if (tempCol >= 0)
            {
                if (showCpuTemp) AddValue(StripMetric.CpuTemp, tempCol, false);
                if (showGpuTemp) AddValue(StripMetric.GpuTemp, tempCol, true);
            }
        }

        // Memory group: RAM / VRAM rows aligned with CPU / GPU rows.
        if (hasMemory)
        {
            if (showRam) AddLabel("RAM", memLabelCol, false);
            if (showVram) AddLabel("VRAM", memLabelCol, true);
            if (showRam) AddValue(StripMetric.Ram, memValueCol, false);
            if (showVram) AddValue(StripMetric.Vram, memValueCol, true);
        }

        if (dividerCol >= 0)
        {
            double contentHeight = topRow && bottomRow ? 2 * rowHeight + rowGap : rowHeight;
            var divider = new Border
            {
                Width = 1,
                Height = Math.Round(contentHeight * 0.74),
                Background = _dividerBrush,
                VerticalAlignment = VerticalAlignment.Center,
                HorizontalAlignment = HorizontalAlignment.Center
            };
            Grid.SetColumn(divider, dividerCol);
            Grid.SetRow(divider, 0);
            Grid.SetRowSpan(divider, topRow && bottomRow ? 3 : 1);
            CellsGrid.Children.Add(divider);
        }

        double iconGap = BaseIconGap * scale;
        CellsGrid.Margin = new Thickness(iconGap, 0, 0, 0);
        CellsGrid.VerticalAlignment = VerticalAlignment.Center;

        double cellsWidth = CellsGrid.ColumnDefinitions.Sum(c => c.Width.Value);
        double newWidth = Math.Round(PadLeft + IconSize + iconGap + cellsWidth + PadRight);

        Height = stripHeight;
        RootGrid.Height = stripHeight;
        StripPill.Height = stripHeight;
        Width = newWidth;

        if (Math.Abs(oldWidth - newWidth) > 0.1 || Math.Abs(oldHeight - stripHeight) > 0.1)
            LayoutChanged?.Invoke();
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
        double S(double value) => UiFont.Size(value);

        var root = new StackPanel();

        var header = new Grid();
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var markStyle = Application.Current?.TryFindResource("AppMarkStyle") as Style;
        var mark = new ContentControl { Width = S(20), Height = S(20), VerticalAlignment = VerticalAlignment.Center, Focusable = false };
        if (markStyle != null) mark.Style = markStyle;
        header.Children.Add(mark);
        _ttTitle = new TextBlock
        {
            Text = string.IsNullOrWhiteSpace(_settings?.AppName) ? "Loady" : _settings!.AppName.Trim(),
            FontSize = S(13), FontWeight = FontWeights.SemiBold, Foreground = BrushOf(titleColor),
            VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(S(9), 0, S(8), 0),
            TextTrimming = TextTrimming.CharacterEllipsis
        };
        Grid.SetColumn(_ttTitle, 1);
        header.Children.Add(_ttTitle);
        _ttUpdated = new TextBlock
        {
            Text = Loc.T("Tooltip_NoData"), FontSize = S(11), Foreground = BrushOf(updatedColor), VerticalAlignment = VerticalAlignment.Center
        };
        Grid.SetColumn(_ttUpdated, 2);
        header.Children.Add(_ttUpdated);
        root.Children.Add(header);
        root.Children.Add(new Border { Height = 1, Background = BrushOf(divider), Margin = new Thickness(0, S(9), 0, S(8)) });

        var tiles = new Grid();
        tiles.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        tiles.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(S(8)) });
        tiles.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        tiles.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        tiles.RowDefinitions.Add(new RowDefinition { Height = new GridLength(S(8)) });
        tiles.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        (TipTile Tile, Border Border) CreateTile(string title, string caption)
        {
            var tile = new TipTile();
            var stack = new StackPanel();
            var top = new TextBlock { Text = title, FontSize = S(12), FontWeight = FontWeights.SemiBold, Foreground = BrushOf(titleColor) };
            stack.Children.Add(top);
            tile.Percent = new TextBlock { FontSize = S(21), FontWeight = FontWeights.SemiBold, Foreground = BrushOf(titleColor), Margin = new Thickness(0, S(2), 0, S(5)) };
            stack.Children.Add(tile.Percent);
            tile.Bar = new MeterBar { Height = S(4), Track = BrushOf(trackColor), Fill = BrushOf(titleColor), IsHitTestVisible = false };
            stack.Children.Add(tile.Bar);
            tile.Caption = new TextBlock { Text = caption, FontSize = S(10.5), Foreground = BrushOf(captionColor), Margin = new Thickness(0, S(5), 0, 0), TextTrimming = TextTrimming.CharacterEllipsis };
            stack.Children.Add(tile.Caption);
            var tileBorder = new Border
            {
                CornerRadius = new CornerRadius(5), Background = BrushOf(tileBg), BorderBrush = BrushOf(tileBorderColor),
                BorderThickness = new Thickness(1), Padding = new Thickness(S(10), S(7), S(10), S(8)), Child = stack
            };
            return (tile, tileBorder);
        }

        TipTile MakeMetricTile(string title, int col, int row, out TextBlock headerAux)
        {
            var (tile, b) = CreateTile(title, "");
            var headerGrid = new Grid();
            headerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            headerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var stack = (StackPanel)b.Child!;
            var titleBlock = (TextBlock)stack.Children[0];
            stack.Children.RemoveAt(0);
            headerGrid.Children.Add(titleBlock);
            headerAux = new TextBlock
            {
                FontSize = S(11.5), FontWeight = FontWeights.SemiBold, Foreground = BrushOf(titleColor),
                VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(S(6), 0, 0, 0)
            };
            Grid.SetColumn(headerAux, 1);
            headerGrid.Children.Add(headerAux);
            stack.Children.Insert(0, headerGrid);
            Grid.SetColumn(b, col);
            Grid.SetRow(b, row);
            tiles.Children.Add(b);
            return tile;
        }

        var cpuTile = MakeMetricTile("CPU", 0, 0, out _ttCpuAux);
        _ttCpuPercent = cpuTile.Percent;
        _ttCpuCaption = cpuTile.Caption;
        _ttCpuBar = cpuTile.Bar;

        var gpuTile = MakeMetricTile("GPU", 2, 0, out _ttGpuAux);
        _ttGpuPercent = gpuTile.Percent;
        _ttGpuCaption = gpuTile.Caption;
        _ttGpuBar = gpuTile.Bar;

        var vramTile = MakeMetricTile("VRAM", 0, 2, out var vramAux);
        vramAux.Visibility = Visibility.Collapsed;
        _ttVramPercent = vramTile.Percent;
        _ttVramCaption = vramTile.Caption;
        _ttVramBar = vramTile.Bar;

        var ramTile = MakeMetricTile("RAM", 2, 2, out var ramAux);
        ramAux.Visibility = Visibility.Collapsed;
        _ttRamPercent = ramTile.Percent;
        _ttRamCaption = ramTile.Caption;
        _ttRamBar = ramTile.Bar;

        root.Children.Add(tiles);
        root.Children.Add(new Border
        {
            BorderBrush = BrushOf(divider), BorderThickness = new Thickness(0, 1, 0, 0),
            Margin = new Thickness(0, S(9), 0, 0), Padding = new Thickness(0, S(7), 0, 0),
            Child = new TextBlock { Text = Loc.T("Hover_OpenHint"), FontSize = S(11), Foreground = BrushOf(footerColor) }
        });

        var card = new Border
        {
            Width = S(350), Background = BrushOf(cardBg), BorderBrush = BrushOf(border), BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(S(8)), Padding = new Thickness(S(14), S(12), S(14), S(9)), Margin = new Thickness(S(12)),
            Child = root,
            Effect = new DropShadowEffect { BlurRadius = S(24), ShadowDepth = S(6), Direction = 270, Opacity = 0.45, Color = Colors.Black }
        };
        _tooltip = new ToolTip
        {
            Style = (Style)FindResource("StripTooltipStyle"), Content = card,
            FontFamily = UiFont.Family,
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

        void SetPercent(TextBlock? percent, MeterBar? bar, double? value)
        {
            if (percent == null || bar == null) return;
            string sev = MetricFormat.LoadSeverity(value, settings);
            var brush = BrushOf(MetricColors.Resolve(settings, sev, _isDark));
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

        SetPercent(_ttCpuPercent, _ttCpuBar, s.CpuLoad);
        SetTemp(_ttCpuAux, s.CpuTemp);
        if (_ttCpuCaption != null)
        {
            var bits = new List<string>();
            if (!string.IsNullOrWhiteSpace(s.CpuShortName)) bits.Add(s.CpuShortName);
            if (s.LogicalProcessors > 0) bits.Add(Localization.Instance.Threads(s.LogicalProcessors));
            _ttCpuCaption.Text = ready ? string.Join(" · ", bits) : "";
        }

        SetPercent(_ttGpuPercent, _ttGpuBar, s.GpuLoad);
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

        SetPercent(_ttVramPercent, _ttVramBar, s.VramPercent);
        if (_ttVramCaption != null) _ttVramCaption.Text = ready ? MetricFormat.UsedOfTotal(s.VramUsedGb, s.VramTotalGb) : Loc.T("WaitingData");

        SetPercent(_ttRamPercent, _ttRamBar, s.RamPercent);
        if (_ttRamCaption != null) _ttRamCaption.Text = ready ? MetricFormat.UsedOfTotal(s.RamUsedGb, s.RamTotalGb) : Loc.T("WaitingData");
    }

    private CustomPopupPlacement[] PlaceTooltip(Size popupSize, Size targetSize, Point offset)
    {
        double gap = UiFont.Size(8);
        double shadow = UiFont.Size(12);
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
            HwndSource? host = null;
            try
            {
                host = new HwndSource(parameters);
                host.AddHook(OnTaskbarMessage);
                host.RootVisual = this;
                _host = host;
                _taskbar = taskbar;
                _attachFailureLogged = false;
            }
            catch (Exception ex)
            {
                // Right after sign-in the shell taskbar may be initializing or owned by
                // another desktop/integrity context; CreateWindowEx then returns access
                // denied. Keep the process alive and retry on the next layout tick.
                try { host?.Dispose(); } catch { }
                if (!_attachFailureLogged)
                {
                    _attachFailureLogged = true;
                    Log.Info($"Taskbar strip attach postponed: {ex.GetType().Name}: {ex.Message}");
                }
                return;
            }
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
            var point = new Point((short)lParam.ToInt64(), (short)((long)lParam >> 16));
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
