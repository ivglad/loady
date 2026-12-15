using System.ComponentModel;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using Loady.Services;

namespace Loady.Views;

public partial class FlyoutWindow : Window
{
    public FlyoutViewModel ViewModel { get; } = new();

    public event Action? RefreshRequested;
    public event Action? SettingsRequested;
    public event Action? RetryRequested;
    public event Action? TaskManagerRequested;
    public event Action? VisibilityChanged;

    private const double BaseWidth = 428;
    private Rect _anchorPx;
    private bool _rightAligned;
    private bool _hasAnchor;
    public bool IsDark { get; private set; } = true;

    public FlyoutWindow()
    {
        InitializeComponent();
        DataContext = ViewModel;
        ApplyFontSettings();

        SourceInitialized += (_, _) =>
        {
            WindowEffects.MakeToolWindow(this, noActivate: false);
            WindowEffects.ApplyBackdrop(this, IsDark, BackdropKind.Acrylic);
        };
        Deactivated += (_, _) => { if (IsVisible) Hide(); };
        IsVisibleChanged += (_, _) => VisibilityChanged?.Invoke();
        ViewModel.PropertyChanged += OnViewModelPropertyChanged;
        SizeChanged += (_, _) => { if (IsVisible) Reposition(); };
    }

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(FlyoutViewModel.IsRefreshing))
            UpdateRefreshAnimation();
    }

    private void UpdateRefreshAnimation()
    {
        if (ViewModel.IsRefreshing)
        {
            var anim = new DoubleAnimation(0, 360, TimeSpan.FromSeconds(0.6)) { RepeatBehavior = RepeatBehavior.Forever };
            RefreshRotate.BeginAnimation(RotateTransform.AngleProperty, anim);
            RefreshGlyph.Opacity = 0.95;
        }
        else
        {
            RefreshRotate.BeginAnimation(RotateTransform.AngleProperty, null);
            RefreshRotate.Angle = 0;
            RefreshGlyph.Opacity = 1;
        }
    }

    public void ApplyTheme(bool dark)
    {
        IsDark = dark;
        WindowEffects.ApplyBackdrop(this, dark, BackdropKind.Acrylic);
    }

    /// <summary>Scales the flyout width together with the UI font so labels keep their room.</summary>
    public void ApplyFontSettings()
    {
        double width = Math.Round(BaseWidth * UiFont.Scale);
        if (Math.Abs(Width - width) > 0.5) Width = width;
        double workHeight = SystemParameters.WorkArea.Height;
        MaxHeight = Math.Max(420, workHeight - 20);
        if (BodyScroll != null)
            BodyScroll.MaxHeight = Math.Max(240, Math.Min(UiFont.Size(560), workHeight - UiFont.Size(190)));
        if (IsVisible) Reposition();
    }

    public void WarmUp()
    {
        try
        {
            var hwnd = new WindowInteropHelper(this).EnsureHandle();
            if (hwnd != IntPtr.Zero)
            {
                WindowEffects.MakeToolWindow(this, noActivate: false);
                WindowEffects.ApplyBackdrop(this, IsDark, BackdropKind.Acrylic);
            }
            MeasureContentHeight();
        }
        catch { }
    }

    private double MeasureContentHeight()
    {
        if (Content is FrameworkElement root)
        {
            root.Measure(new Size(Width, double.PositiveInfinity));
            if (root.DesiredSize.Height > 0) return Math.Min(root.DesiredSize.Height, MaxHeight);
        }
        return ActualHeight > 0 ? ActualHeight : 400;
    }

    private double GetDpiScale()
    {
        var hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd != IntPtr.Zero)
        {
            double dpi = Native.GetDpiForWindow(hwnd);
            if (dpi > 0) return dpi / 96.0;
        }
        var dpiInfo = VisualTreeHelper.GetDpi(this);
        return dpiInfo.DpiScaleX > 0 ? dpiInfo.DpiScaleX : 1;
    }

    private (double Left, double Top) ComputePosition(double w, double h)
    {
        double scale = GetDpiScale();
        double aLeft = _anchorPx.Left / scale;
        double aTop = _anchorPx.Top / scale;
        double aRight = _anchorPx.Right / scale;
        var work = SystemParameters.WorkArea;
        double left = _rightAligned ? aRight - w : aLeft;
        left = Math.Max(work.Left + 8, Math.Min(left, work.Right - w - 8));
        double top = aTop - 8 - h;
        if (top < work.Top + 8) top = Math.Max(work.Top + 8, Math.Min(aTop + 8, work.Bottom - h - 8));
        return (left, top);
    }

    public void ShowAt(Rect anchorPx, bool rightAligned)
    {
        _anchorPx = anchorPx;
        _rightAligned = rightAligned;
        _hasAnchor = true;
        if (!IsVisible)
        {
            double h = MeasureContentHeight();
            var pos = ComputePosition(Width, h);
            Left = pos.Left;
            Top = pos.Top;
            Show();
            UpdateLayout();
        }
        Reposition();
        Topmost = true;
        Activate();
    }

    public void HideFlyout()
    {
        if (IsVisible) Hide();
    }

    private void Reposition()
    {
        if (!_hasAnchor) return;
        UpdateLayout();
        double w = ActualWidth > 0 ? ActualWidth : Width;
        double h = ActualHeight > 0 ? ActualHeight : MeasureContentHeight();
        var pos = ComputePosition(w, h);
        if (Math.Abs(Left - pos.Left) > 0.5) Left = pos.Left;
        if (Math.Abs(Top - pos.Top) > 0.5) Top = pos.Top;
    }

    private void TriggerRefresh()
    {
        if (ViewModel.IsRefreshing) return;
        ViewModel.IsRefreshing = true;
        RefreshRequested?.Invoke();
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(600) };
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            ViewModel.IsRefreshing = false;
        };
        timer.Start();
    }

    private void Refresh_Click(object sender, RoutedEventArgs e) => TriggerRefresh();

    private void Settings_Click(object sender, RoutedEventArgs e) => SettingsRequested?.Invoke();

    private void InfoAction_Click(object sender, RoutedEventArgs e)
    {
        if (ViewModel.CurrentInfoActionKind == "settings") SettingsRequested?.Invoke();
        else RetryRequested?.Invoke();
    }

    private void OpenTaskManager_Click(object sender, RoutedEventArgs e) => TaskManagerRequested?.Invoke();

    private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            Hide();
            e.Handled = true;
        }
        else if (e.Key == Key.F5)
        {
            TriggerRefresh();
            e.Handled = true;
        }
        else if (e.Key == Key.OemComma && Keyboard.Modifiers.HasFlag(ModifierKeys.Control))
        {
            SettingsRequested?.Invoke();
            e.Handled = true;
        }
    }
}
