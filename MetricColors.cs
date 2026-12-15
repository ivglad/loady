using System.Globalization;
using System.Windows.Media;
using Loady.Models;

namespace Loady;

public static class MetricColors
{
    public static Color Resolve(AppSettings settings, string severity, bool dark)
    {
        string? custom = severity switch
        {
            "warning" => settings.ColorWarning,
            "critical" => settings.ColorCritical,
            _ => null
        };
        if (!string.IsNullOrWhiteSpace(custom) && TryParseHex(custom, out var customColor))
            return customColor;

        return severity switch
        {
            "normal" => dark ? Hex("#F2FFFFFF") : Hex("#FF1A1A1A"),
            "warning" => dark ? Hex("#F2C94C") : Hex("#9D5D00"),
            "critical" => dark ? Hex("#FF7B72") : Hex("#C42B1C"),
            "muted" => dark ? Color.FromArgb(0x8C, 255, 255, 255) : Hex("#8A8A8A"),
            "ok" => dark ? Hex("#6CCB5F") : Hex("#107C10"),
            "accent" => dark ? Hex("#60CDFF") : Hex("#005FB8"),
            "gray" => dark ? Hex("#9AA0A6") : Hex("#7A7A7A"),
            _ => dark ? Colors.White : Hex("#1A1A1A")
        };
    }

    public static SolidColorBrush Brush(AppSettings settings, string severity, bool dark)
    {
        var b = new SolidColorBrush(Resolve(settings, severity, dark));
        b.Freeze();
        return b;
    }

    public static SolidColorBrush Brush(string hex)
    {
        var b = new SolidColorBrush(Hex(hex));
        b.Freeze();
        return b;
    }

    public static string EffectiveHex(AppSettings settings, string severity, bool dark) =>
        ToHex(Resolve(settings, severity, dark));

    public static string ToHex(Color c) => $"#{c.R:X2}{c.G:X2}{c.B:X2}";

    public static Color Hex(string hex) => (Color)ColorConverter.ConvertFromString(hex);

    public static bool TryParseHex(string? text, out Color color)
    {
        color = Colors.Transparent;
        if (string.IsNullOrWhiteSpace(text)) return false;
        var s = text.Trim();
        if (!s.StartsWith('#')) s = "#" + s;
        if (s.Length == 7 && uint.TryParse(s[1..], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var rgb))
        {
            color = Color.FromRgb((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb);
            return true;
        }
        if (s.Length == 9 && uint.TryParse(s[1..], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var argb))
        {
            color = Color.FromArgb((byte)(argb >> 24), (byte)(argb >> 16), (byte)(argb >> 8), (byte)argb);
            return true;
        }
        try
        {
            var c = ColorConverter.ConvertFromString(s);
            if (c is Color cc) { color = cc; return true; }
        }
        catch { }
        return false;
    }
}

public static class MetricFormat
{
    public static string Plural(int n, string one, string few, string many)
    {
        int n100 = Math.Abs(n) % 100;
        int n10 = n100 % 10;
        if (n100 >= 11 && n100 <= 14) return many;
        if (n10 == 1) return one;
        if (n10 >= 2 && n10 <= 4) return few;
        return many;
    }

    public static string Threads(int n) => Localization.Instance.Threads(n);

    public static string LoadSeverity(double? value, AppSettings s)
    {
        if (!value.HasValue) return "muted";
        if (value.Value >= s.LoadCriticalPercent) return "critical";
        if (value.Value >= s.LoadWarningPercent) return "warning";
        return "normal";
    }

    public static string TempSeverity(double? value, AppSettings s)
    {
        if (!value.HasValue) return "muted";
        if (value.Value >= s.TempCriticalCelsius) return "critical";
        if (value.Value >= s.TempWarningCelsius) return "warning";
        return "normal";
    }

    public static string Percent(double? value, bool ready = true)
    {
        if (!ready) return "…";
        if (!value.HasValue) return "—";
        return $"{Math.Round(Math.Clamp(value.Value, 0, 100), MidpointRounding.AwayFromZero):0}%";
    }

    public static string Temperature(double? value, bool ready = true)
    {
        if (!ready) return "…";
        if (!value.HasValue) return "—";
        return $"{Math.Round(value.Value, MidpointRounding.AwayFromZero):0} °C";
    }

    public static string TemperatureShort(double? value, bool ready = true)
    {
        if (!ready) return "…";
        if (!value.HasValue) return "—";
        return $"{Math.Round(value.Value, MidpointRounding.AwayFromZero):0}°";
    }

    public static string Gb(double value) => Localization.Instance.Gb(value);

    public static string UsedOfTotal(double? used, double? total) => Localization.Instance.UsedOfTotal(used, total);

    public static string FreeOfTotal(double? used, double? total) => Localization.Instance.FreeOfTotal(used, total);

    public static string PercentValue(double? value)
    {
        if (!value.HasValue) return "—";
        return $"{Math.Round(Math.Clamp(value.Value, 0, 100)):0}%";
    }

    public static string Interval(int seconds) => Localization.Instance.Interval(seconds);
}
