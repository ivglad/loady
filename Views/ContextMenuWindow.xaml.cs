using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using Loady.Services;

namespace Loady.Views;

public partial class ContextMenuWindow : Window
{
    public event Action? RefreshRequested;
    public event Action? TaskManagerRequested;
    public event Action? SettingsRequested;
    public event Action? StartupToggleRequested;
    public event Action? QuitRequested;

    private const double BaseWidth = 248;

    public ContextMenuWindow(string appName, string headerSub, bool startupEnabled, bool isDark)
    {
        InitializeComponent();
        Width = Math.Round(BaseWidth * UiFont.Scale);
        TitleText.Text = appName;
        Title = appName;
        HeaderSub.Text = headerSub;
        StartupCheck.Visibility = startupEnabled ? Visibility.Visible : Visibility.Hidden;
        SourceInitialized += (_, _) =>
        {
            WindowEffects.MakeToolWindow(this, noActivate: false);
            WindowEffects.ApplyBackdrop(this, isDark, BackdropKind.Acrylic);
        };
        Deactivated += (_, _) => Close();
        Loaded += (_, _) => PositionAtCursor();
    }

    private void PositionAtCursor()
    {
        if (!Native.GetCursorPos(out var pt)) return;
        UpdateLayout();
        var dpi = VisualTreeHelper.GetDpi(this);
        double sx = dpi.DpiScaleX <= 0 ? 1 : dpi.DpiScaleX;
        double sy = dpi.DpiScaleY <= 0 ? 1 : dpi.DpiScaleY;
        var work = SystemParameters.WorkArea;
        double w = ActualWidth > 0 ? ActualWidth : Width;
        double h = ActualHeight > 0 ? ActualHeight : 280;
        double left = pt.X / sx;
        double top = pt.Y / sy;
        if (left + w > work.Right - 8) left = work.Right - w - 8;
        if (top + h > work.Bottom - 8) top = work.Bottom - h - 8;
        if (top < work.Top + 8) top = work.Top + 8;
        if (left < work.Left + 8) left = work.Left + 8;
        Left = left;
        Top = top;
    }

    private void Refresh_Click(object sender, RoutedEventArgs e) { Close(); RefreshRequested?.Invoke(); }
    private void TaskManager_Click(object sender, RoutedEventArgs e) { Close(); TaskManagerRequested?.Invoke(); }
    private void Settings_Click(object sender, RoutedEventArgs e) { Close(); SettingsRequested?.Invoke(); }
    private void Startup_Click(object sender, RoutedEventArgs e) { Close(); StartupToggleRequested?.Invoke(); }
    private void Quit_Click(object sender, RoutedEventArgs e) { Close(); QuitRequested?.Invoke(); }

    private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape) Close();
    }
}
