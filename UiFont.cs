using System.Windows;
using System.Windows.Media;
using Loady.Models;

namespace Loady;

/// <summary>
/// Global UI typography (system font family + 90..110% size scale).
/// Most of the UI uses base sizes at the selected scale; the taskbar widget
/// additionally applies a 1.10 baseline so its default 100% looks like the old 110%.
/// </summary>
public static class UiFont
{
    public const string FamilyResourceKey = "AppFontFamily";
    public const string DefaultUiFamily = "Segoe UI Variable, Segoe UI";
    public const string DefaultStripFamily = "Segoe UI";
    public const int MinPercent = 90;
    public const int MaxPercent = 110;
    public const int StepPercent = 10;
    public const double StripBaselineScale = 1.10;

    private static readonly (string Key, double BaseSize)[] SizeResources =
    [
        ("AppFontSize8", 8),
        ("AppFontSize9", 9),
        ("AppFontSize10", 10),
        ("AppFontSize10_5", 10.5),
        ("AppFontSize11", 11),
        ("AppFontSize11_5", 11.5),
        ("AppFontSize12", 12),
        ("AppFontSize12_5", 12.5),
        ("AppFontSize13", 13),
        ("AppFontSize13_5", 13.5),
        ("AppFontSize14", 14),
        ("AppFontSize15", 15),
        ("AppFontSize16", 16),
        ("AppFontSize18", 18),
        ("AppFontSize20", 20),
        ("AppFontSize21", 21),
        ("AppFontSize24", 24),
        ("AppFontSize25", 25),
        ("AppFontSize26", 26),
        ("AppFontSize28", 28)
    ];

    private static readonly (string Key, double BaseSize)[] LineHeightResources =
    [
        ("AppLineHeight13", 13),
        ("AppLineHeight15", 15),
        ("AppLineHeight18", 18)
    ];

    private static List<string>? _installed;

    public static FontFamily Family { get; private set; } = new(DefaultUiFamily);
    public static FontFamily StripFamily { get; private set; } = new(DefaultStripFamily);
    public static double Scale { get; private set; } = 1.0;
    public static int Percent { get; private set; } = 100;
    public static double StripScale => Scale * StripBaselineScale;
    public static string NormalizedFamily { get; private set; } = "";

    public static IReadOnlyList<string> InstalledFamilies
    {
        get
        {
            if (_installed != null) return _installed;
            try
            {
                _installed = Fonts.SystemFontFamilies
                    .Select(f => f.Source)
                    .Where(n => !string.IsNullOrWhiteSpace(n) && !n.StartsWith('@') && !n.Contains('#'))
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .OrderBy(n => n, StringComparer.CurrentCultureIgnoreCase)
                    .ToList();
            }
            catch
            {
                _installed = new List<string>();
            }
            return _installed;
        }
    }

    public static int NormalizePercent(int percent)
    {
        if (percent <= 0) return 100;
        int clamped = Math.Clamp(percent, MinPercent, MaxPercent);
        int stepped = (int)Math.Round(clamped / (double)StepPercent, MidpointRounding.AwayFromZero) * StepPercent;
        return Math.Clamp(stepped, MinPercent, MaxPercent);
    }

    public static string NormalizeFamilyName(string? name)
    {
        var value = (name ?? "").Trim();
        if (value.Length == 0) return "";
        return InstalledFamilies.FirstOrDefault(f => string.Equals(f, value, StringComparison.OrdinalIgnoreCase)) ?? "";
    }

    public static double Size(double baseSize) => Math.Round(baseSize * Scale, 2);

    public static void Apply(AppSettings settings)
    {
        Percent = NormalizePercent(settings.FontSizePercent);
        Scale = Percent / 100.0;
        NormalizedFamily = NormalizeFamilyName(settings.FontFamily);
        Family = new FontFamily(string.IsNullOrEmpty(NormalizedFamily) ? DefaultUiFamily : NormalizedFamily);
        StripFamily = new FontFamily(string.IsNullOrEmpty(NormalizedFamily) ? DefaultStripFamily : NormalizedFamily);

        if (Application.Current is not { } app) return;
        app.Resources[FamilyResourceKey] = Family;
        foreach (var (key, baseSize) in SizeResources)
            app.Resources[key] = Size(baseSize);
        foreach (var (key, baseSize) in LineHeightResources)
            app.Resources[key] = Size(baseSize);
    }
}
