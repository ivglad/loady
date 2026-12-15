using System.IO;
using System.Text.Json;
using Loady.Models;

namespace Loady.Services;

public sealed class SettingsStore
{
    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true
    };

    public string Dir => Log.Dir;
    public string SettingsPath => Path.Combine(Dir, "settings.json");

    public AppSettings Load()
    {
        try
        {
            Directory.CreateDirectory(Dir);
            if (File.Exists(SettingsPath))
            {
                var s = JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(SettingsPath), JsonOpts);
                if (s != null) return Normalize(s);
            }
        }
        catch (Exception ex)
        {
            Log.Error("Failed to load settings", ex);
        }
        return Normalize(new AppSettings());
    }

    public void Save(AppSettings settings)
    {
        try
        {
            Directory.CreateDirectory(Dir);
            var tmp = SettingsPath + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(settings, JsonOpts));
            File.Move(tmp, SettingsPath, true);
        }
        catch (Exception ex)
        {
            Log.Error("Failed to save settings", ex);
        }
    }

    public static AppSettings Normalize(AppSettings s)
    {
        if (string.IsNullOrWhiteSpace(s.AppName)) s.AppName = "Loady";
        s.AppName = s.AppName.Replace("\r", " ").Replace("\n", " ").Trim();
        if (s.AppName.Length > 40) s.AppName = s.AppName[..40].Trim();
        if (!AppSettings.RefreshOptions.Contains(s.RefreshIntervalSeconds)) s.RefreshIntervalSeconds = 1;
        if (s.StripPosition is not ("auto" or "left" or "right")) s.StripPosition = "left";
        if (s.Theme is not ("system" or "dark" or "light")) s.Theme = "system";
        s.Language = Localization.NormalizeLanguage(s.Language);

        s.LoadWarningPercent = Math.Clamp(s.LoadWarningPercent, 1, 99);
        s.LoadCriticalPercent = Math.Clamp(s.LoadCriticalPercent, s.LoadWarningPercent + 1, 100);
        s.TempWarningCelsius = Math.Clamp(s.TempWarningCelsius, 30, 119);
        s.TempCriticalCelsius = Math.Clamp(s.TempCriticalCelsius, s.TempWarningCelsius + 1, 125);

        s.ColorWarning = NormalizeHex(s.ColorWarning);
        s.ColorCritical = NormalizeHex(s.ColorCritical);
        if (string.IsNullOrWhiteSpace(s.StripFontFamily)) s.StripFontFamily = "Segoe UI";
        s.StripFontFamily = s.StripFontFamily.Replace("\r", " ").Replace("\n", " ").Trim();
        if (s.StripFontFamily.Length > 100) s.StripFontFamily = s.StripFontFamily[..100].Trim();
        if (s.StripFontScalePercent == 0) s.StripFontScalePercent = 100;
        s.StripFontScalePercent = Math.Clamp((int)Math.Round(s.StripFontScalePercent / 10.0) * 10, 80, 130);
        if (!s.HasAnyStripMetric) s.ShowCpu = true;
        return s;
    }

    private static string NormalizeHex(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return "";
        return MetricColors.TryParseHex(value.Trim(), out var c) ? MetricColors.ToHex(c) : "";
    }
}
