using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Loady.Models;
using Loady.Services;
using Loady.Views;

namespace Loady;

/// <summary>
/// Renders documentation screenshots fully off-screen with a clean gradient backdrop.
/// Nothing is shown on the desktop, so screenshots never capture other windows.
/// Invoked by the hidden diagnostic flag: Loady.exe --render-screenshots <dir>
/// </summary>
public static class ScreenshotRenderer
{
    private const double Pad = 18;
    private const double FlyoutBaseWidth = 428;
    private const double SettingsWidth = 880;
    private const double SettingsHeight = 980;

    public static async Task RenderAllAsync(string directory)
    {
        Directory.CreateDirectory(directory);
        var snapshot = await SensorService.ReadOnceAsync();
        var state = BuildState(snapshot);

        var darkRu = MakeSettings(true, "ru");
        var darkEn = MakeSettings(true, "en");
        var lightRu = MakeSettings(false, "ru");
        var lightEn = MakeSettings(false, "en");

        var tasks = new (string File, Action Render)[]
        {
            ("taskbar.png", () => RenderTaskbar(state, darkRu, Path.Combine(directory, "taskbar.png"))),
            ("flyout-dark-ru.png", () => RenderFlyout(state, darkRu, Path.Combine(directory, "flyout-dark-ru.png"))),
            ("flyout-dark-en.png", () => RenderFlyout(state, darkEn, Path.Combine(directory, "flyout-dark-en.png"))),
            ("flyout-light-ru.png", () => RenderFlyout(state, lightRu, Path.Combine(directory, "flyout-light-ru.png"))),
            ("flyout-light-en.png", () => RenderFlyout(state, lightEn, Path.Combine(directory, "flyout-light-en.png"))),
            ("settings-ru.png", () => RenderSettings(state, darkRu, Path.Combine(directory, "settings-ru.png"), scrollToEnd: false)),
            ("settings-en.png", () => RenderSettings(state, darkEn, Path.Combine(directory, "settings-en.png"), scrollToEnd: false)),
            ("settings-font-ru.png", () => RenderSettings(state, darkRu, Path.Combine(directory, "settings-font-ru.png"), scrollToEnd: true)),
            ("settings-font-en.png", () => RenderSettings(state, darkEn, Path.Combine(directory, "settings-font-en.png"), scrollToEnd: true))
        };

        foreach (var (_, render) in tasks) render();
        Log.Info($"Screenshots rendered to {directory}");
    }

    private static AppSettings MakeSettings(bool dark, string language, string font = "", int percent = 100) => new()
    {
        Theme = dark ? "dark" : "light",
        Language = language,
        FontFamily = font,
        FontSizePercent = percent
    };

    private static AppState BuildState(SystemSnapshot s)
    {
        double cpu = s.CpuLoad ?? 12;
        double gpu = s.GpuLoad ?? 2;
        double vram = s.VramPercent ?? 15;
        double ram = s.RamPercent ?? 40;
        return new AppState
        {
            Snapshot = s,
            CpuHistory = History(cpu, 9.0, 2.6, 0.6, 3),
            GpuHistory = History(gpu, Math.Max(1.2, gpu * 0.6), 0.5, 2.1, 5),
            VramHistory = History(vram, 1.6, 0.35, 1.2, 9),
            RamHistory = History(ram, 1.1, 0.25, 2.8, 13)
        };
    }

    private static IReadOnlyList<double?> History(double end, double amplitude, double noise, double phase, int seed)
    {
        const int count = 60;
        var values = new double?[count];
        var rnd = new Random(seed);
        for (int i = 0; i < count; i++)
        {
            double t = i / (double)(count - 1);
            double wave = Math.Sin(t * Math.PI * 2 * 1.25 + phase) * amplitude
                        + Math.Sin(t * Math.PI * 2 * 3.1 + phase * 2) * amplitude * 0.35;
            double envelope = 0.35 + 0.65 * (1 - t);
            double v = end + wave * envelope + (rnd.NextDouble() - 0.5) * noise;
            values[i] = Math.Clamp(v, 0, 100);
        }
        values[^1] = Math.Clamp(end, 0, 100);
        return values;
    }

    private static void SetTheme(bool dark)
    {
        var app = Application.Current;
        var merged = app.Resources.MergedDictionaries;
        var dict = new ResourceDictionary { Source = new Uri(dark ? "Themes/Dark.xaml" : "Themes/Light.xaml", UriKind.Relative) };
        if (merged.Count == 0) merged.Add(dict);
        else merged[0] = dict;
    }

    private static Brush Backdrop(bool dark)
    {
        var brush = dark
            ? new LinearGradientBrush(Color.FromRgb(30, 36, 50), Color.FromRgb(9, 12, 18), 40)
            : new LinearGradientBrush(Color.FromRgb(247, 250, 253), Color.FromRgb(220, 231, 244), 40);
        brush.Freeze();
        return brush;
    }

    private static Brush TaskbarBackground()
    {
        var brush = new LinearGradientBrush(Color.FromRgb(25, 28, 34), Color.FromRgb(16, 19, 24), 0);
        brush.Freeze();
        return brush;
    }

    private static void RenderTaskbar(AppState state, AppSettings settings, string path)
    {
        SetTheme(true);
        Localization.Instance.SetLanguage(settings.Language);
        UiFont.Apply(settings);
        var strip = new StripWindow();
        strip.ApplyTheme(true);
        strip.UpdateState(state, settings);
        double stripWidth = strip.Width;
        strip.HorizontalAlignment = HorizontalAlignment.Left;
        strip.VerticalAlignment = VerticalAlignment.Center;
        strip.Margin = new Thickness(4, 0, 0, 0);

        double hostWidth = stripWidth + 8;
        var host = new Grid { Width = hostWidth, Height = 52, Background = TaskbarBackground() };
        host.Children.Add(strip);
        Render(host, hostWidth, 52, 2.0, path);
    }

    private static void RenderFlyout(AppState state, AppSettings settings, string path)
    {
        bool dark = settings.Theme != "light";
        SetTheme(dark);
        Localization.Instance.SetLanguage(settings.Language);
        UiFont.Apply(settings);
        var window = new FlyoutWindow();
        window.ViewModel.Update(state, settings);

        var content = (FrameworkElement)window.Content;
        window.Content = null;
        content.DataContext = window.ViewModel;
        // In a live window SizeToContent shrinks the scroll row; off-screen measurement
        // needs the body row as Auto so no empty strip is reserved above the footer.
        var rootGrid = (Grid)((Border)content).Child;
        if (rootGrid.RowDefinitions.Count >= 3)
            rootGrid.RowDefinitions[2].Height = GridLength.Auto;
        if (window.FindName("InfoBar") is FrameworkElement infoBar)
            infoBar.Visibility = window.ViewModel.InfoVisibility;
        double contentWidth = Math.Round(FlyoutBaseWidth * UiFont.Scale);
        content.Width = contentWidth;
        content.Measure(new Size(contentWidth, double.PositiveInfinity));
        double height = Math.Ceiling(content.DesiredSize.Height);
        content.Height = height;
        content.HorizontalAlignment = HorizontalAlignment.Left;
        content.VerticalAlignment = VerticalAlignment.Top;
        content.Margin = new Thickness(Pad);

        var host = new Grid { Width = contentWidth + Pad * 2, Height = height + Pad * 2, Background = Backdrop(dark) };
        host.Children.Add(content);
        Render(host, contentWidth + Pad * 2, height + Pad * 2, 2.0, path);
    }

    private static void RenderSettings(AppState state, AppSettings settings, string path, bool scrollToEnd)
    {
        bool dark = settings.Theme != "light";
        SetTheme(dark);
        Localization.Instance.SetLanguage(settings.Language);
        UiFont.Apply(settings);
        var window = new SettingsWindow(settings, state, dark);
        window.UpdateStatus(state, settings);

        var content = (FrameworkElement)window.Content;
        window.Content = null;
        content.Width = SettingsWidth;
        content.Height = SettingsHeight;
        content.HorizontalAlignment = HorizontalAlignment.Left;
        content.VerticalAlignment = VerticalAlignment.Top;
        content.Margin = new Thickness(Pad);

        var host = new Grid { Width = SettingsWidth + Pad * 2, Height = SettingsHeight + Pad * 2, Background = Backdrop(dark) };
        host.Children.Add(content);
        if (scrollToEnd)
        {
            host.Measure(new Size(SettingsWidth + Pad * 2, SettingsHeight + Pad * 2));
            host.Arrange(new Rect(0, 0, SettingsWidth + Pad * 2, SettingsHeight + Pad * 2));
            host.UpdateLayout();
            window.RootScroll.ScrollToEnd();
            host.UpdateLayout();
        }
        Render(host, SettingsWidth + Pad * 2, SettingsHeight + Pad * 2, 2.0, path);
    }

    private static void Render(FrameworkElement host, double width, double height, double scale, string path)
    {
        host.Measure(new Size(width, height));
        host.Arrange(new Rect(0, 0, width, height));
        host.UpdateLayout();

        int pixelW = (int)Math.Round(width * scale);
        int pixelH = (int)Math.Round(height * scale);
        var bitmap = new RenderTargetBitmap(pixelW, pixelH, 96 * scale, 96 * scale, PixelFormats.Pbgra32);
        bitmap.Render(host);

        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var fs = File.Create(path);
        encoder.Save(fs);
    }
}
