using System.Text.Json.Serialization;

namespace Loady.Models;

public sealed class AppSettings
{
    public static readonly int[] RefreshOptions = [1, 2, 3, 5];

    public string AppName { get; set; } = "Loady";
    public int RefreshIntervalSeconds { get; set; } = 1;
    public bool ShowTaskbarStrip { get; set; } = true;
    public bool ShowTrayIcon { get; set; } = true;
    public string StripPosition { get; set; } = "left"; // auto | left | right

    // Strip content (order is fixed: loads first, then memory, then temperatures).
    public bool ShowCpu { get; set; } = true;
    public bool ShowGpu { get; set; } = true;
    public bool ShowVram { get; set; } = true;
    public bool ShowRam { get; set; } = true;
    public bool ShowCpuTemp { get; set; } = true;
    public bool ShowGpuTemp { get; set; } = true;

    // Severity thresholds.
    public int LoadWarningPercent { get; set; } = 70;
    public int LoadCriticalPercent { get; set; } = 90;
    public int TempWarningCelsius { get; set; } = 75;
    public int TempCriticalCelsius { get; set; } = 88;

    public string ColorWarning { get; set; } = "";
    public string ColorCritical { get; set; } = "";

    // Global UI and taskbar widget typography: system font family ("" = default) and 90..110% scale.
    public string FontFamily { get; set; } = "";
    public int FontSizePercent { get; set; } = 100;

    public bool CriticalNotifications { get; set; } = true;
    public bool StartWithWindows { get; set; } = true;
    public string Theme { get; set; } = "system"; // system | dark | light
    public string Language { get; set; } = ""; // filled from the Windows UI language on first run, then ru | en

    [JsonIgnore]
    public bool HasAnyStripMetric => ShowCpu || ShowGpu || ShowVram || ShowRam || ShowCpuTemp || ShowGpuTemp;
}

/// <summary>One live sample of the machine's load and temperatures.</summary>
public sealed class SystemSnapshot
{
    public bool IsReady { get; set; }
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.Now;
    public string? Error { get; set; }

    public double? CpuLoad { get; set; }
    public double? CpuTemp { get; set; }
    public string CpuName { get; set; } = "";
    public string CpuShortName { get; set; } = "";

    public double? GpuLoad { get; set; }
    public double? GpuTemp { get; set; }
    public bool GpuPresent { get; set; }
    public string GpuName { get; set; } = "";
    public string GpuShortName { get; set; } = "";
    public double? GpuFanPercent { get; set; }

    public double? VramUsedGb { get; set; }
    public double? VramTotalGb { get; set; }
    public double? VramPercent { get; set; }

    public double? RamUsedGb { get; set; }
    public double? RamTotalGb { get; set; }
    public double? RamPercent { get; set; }

    public int LogicalProcessors { get; set; }

    public bool CpuTempAvailable => CpuTemp.HasValue;

    public static SystemSnapshot CreateLoading() => new() { IsReady = false, UpdatedAt = DateTimeOffset.Now };
}

/// <summary>Snapshot plus short sparkline histories for every view.</summary>
public sealed class AppState
{
    public SystemSnapshot Snapshot { get; set; } = SystemSnapshot.CreateLoading();
    public IReadOnlyList<double?> CpuHistory { get; set; } = Array.Empty<double?>();
    public IReadOnlyList<double?> GpuHistory { get; set; } = Array.Empty<double?>();
    public IReadOnlyList<double?> VramHistory { get; set; } = Array.Empty<double?>();
    public IReadOnlyList<double?> RamHistory { get; set; } = Array.Empty<double?>();
}
