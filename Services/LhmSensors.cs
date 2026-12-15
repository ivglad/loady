using LibreHardwareMonitor.Hardware;

namespace Loady.Services;

/// <summary>
/// Compatibility fallback built on LibreHardwareMonitor: AMD CPU temperature and
/// non-NVIDIA GPUs, plus any platform where the native fast path is unavailable.
/// Polling this path is heavier, so it is only opened when genuinely needed.
/// </summary>
public sealed class LhmSensors : IDisposable
{
    private Computer? _computer;
    private IHardware? _cpu;
    private IHardware? _gpu;

    public string? GpuName => _gpu?.Name;

    public sealed class GpuData
    {
        public string Name { get; set; } = "";
        public double? Load { get; set; }
        public double? Temperature { get; set; }
        public double? VramUsedGb { get; set; }
        public double? VramTotalGb { get; set; }
        public double? FanPercent { get; set; }
    }

    public static LhmSensors? TryOpen(bool cpu, bool gpu)
    {
        if (!cpu && !gpu) return null;
        var sensors = new LhmSensors();
        try
        {
            var computer = new Computer
            {
                IsCpuEnabled = cpu,
                IsGpuEnabled = gpu,
                IsMemoryEnabled = false,
                IsMotherboardEnabled = false,
                IsControllerEnabled = false,
                IsStorageEnabled = false,
                IsNetworkEnabled = false,
                IsPsuEnabled = false,
                IsBatteryEnabled = false
            };
            computer.Open();
            sensors._computer = computer;
            if (cpu) sensors._cpu = computer.Hardware.FirstOrDefault(h => h.HardwareType == HardwareType.Cpu);
            if (gpu)
            {
                sensors._gpu = computer.Hardware
                    .Where(h => h.HardwareType is HardwareType.GpuNvidia or HardwareType.GpuAmd or HardwareType.GpuIntel)
                    .OrderBy(h => GpuPriority(h.HardwareType))
                    .ThenByDescending(MemoryTotalMb)
                    .FirstOrDefault();
            }
            if (sensors._cpu == null && sensors._gpu == null) { sensors.Dispose(); return null; }
            Log.Info($"LibreHardwareMonitor fallback opened (cpu={sensors._cpu != null}, gpu={sensors._gpu != null})");
            return sensors;
        }
        catch (Exception ex)
        {
            Log.Error("LibreHardwareMonitor fallback failed to open", ex);
            sensors.Dispose();
            return null;
        }
    }

    private static int GpuPriority(HardwareType type) => type switch
    {
        HardwareType.GpuNvidia => 0,
        HardwareType.GpuAmd => 1,
        _ => 2
    };

    private static double MemoryTotalMb(IHardware hardware)
    {
        try
        {
            foreach (var s in hardware.Sensors)
            {
                if (s.SensorType is SensorType.SmallData or SensorType.Data &&
                    s.Name.Contains("GPU Memory Total", StringComparison.OrdinalIgnoreCase) && s.Value.HasValue)
                    return s.Value.Value;
            }
        }
        catch { }
        return 0;
    }

    public double? UpdateCpuTemperature()
    {
        if (_cpu == null) return null;
        try
        {
            _cpu.Update();
        }
        catch (Exception ex)
        {
            Log.Error("LHM CPU update failed", ex);
            return null;
        }

        var temps = _cpu.Sensors.Where(s => s.SensorType == SensorType.Temperature && s.Value.HasValue).ToList();
        string[] preferred =
        [
            "CPU Package", "Core (Tctl/Tdie)", "CPU (Tctl/Tdie)", "Core Max", "Core Average",
            "CPU CCD1 (Tdie)", "CPU Core", "CCD1 (Tdie)"
        ];
        foreach (var name in preferred)
        {
            var hit = temps.FirstOrDefault(s => string.Equals(s.Name, name, StringComparison.OrdinalIgnoreCase));
            if (hit?.Value != null) return SanitizeTemp(hit.Value.Value);
        }
        var any = temps.FirstOrDefault(s => !s.Name.Contains("Distance", StringComparison.OrdinalIgnoreCase));
        return any?.Value != null ? SanitizeTemp(any.Value.Value) : null;
    }

    public GpuData? UpdateGpu()
    {
        if (_gpu == null) return null;
        try
        {
            _gpu.Update();
        }
        catch (Exception ex)
        {
            Log.Error("LHM GPU update failed", ex);
            return null;
        }

        var data = new GpuData { Name = _gpu.Name };
        var sensors = _gpu.Sensors.Where(s => s.Value.HasValue).ToList();

        // Load: NVML's "GPU Core" is preferred; otherwise the busiest D3D engine.
        var core = sensors.FirstOrDefault(s => s.SensorType == SensorType.Load &&
            string.Equals(s.Name, "GPU Core", StringComparison.OrdinalIgnoreCase));
        if (core?.Value != null)
        {
            data.Load = Math.Clamp(core.Value.Value, 0, 100);
        }
        else
        {
            var engines = sensors.Where(s => s.SensorType == SensorType.Load &&
                s.Name.StartsWith("D3D ", StringComparison.OrdinalIgnoreCase) &&
                !s.Name.Contains("Memory", StringComparison.OrdinalIgnoreCase) &&
                !s.Name.Contains("Copy", StringComparison.OrdinalIgnoreCase)).ToList();
            if (engines.Count > 0) data.Load = Math.Clamp(engines.Max(s => s.Value!.Value), 0, 100);
        }

        // Temperature: core first, never memory junction / hot spot as a substitute.
        var temps = sensors.Where(s => s.SensorType == SensorType.Temperature &&
            !s.Name.Contains("Memory", StringComparison.OrdinalIgnoreCase) &&
            !s.Name.Contains("Hot Spot", StringComparison.OrdinalIgnoreCase) &&
            !s.Name.Contains("Distance", StringComparison.OrdinalIgnoreCase)).ToList();
        var temp = temps.FirstOrDefault(s => string.Equals(s.Name, "GPU Core", StringComparison.OrdinalIgnoreCase))
                   ?? temps.FirstOrDefault();
        if (temp?.Value != null) data.Temperature = SanitizeTemp(temp.Value.Value);

        // VRAM: LHM reports GPU memory in MiB via SmallData sensors.
        double? totalMb = null, usedMb = null, freeMb = null;
        foreach (var s in _gpu.Sensors)
        {
            if (!s.Value.HasValue || s.SensorType is not (SensorType.SmallData or SensorType.Data)) continue;
            if (s.Name.Contains("GPU Memory Total", StringComparison.OrdinalIgnoreCase)) totalMb = s.Value.Value;
            else if (s.Name.Contains("GPU Memory Used", StringComparison.OrdinalIgnoreCase)) usedMb = s.Value.Value;
            else if (s.Name.Contains("GPU Memory Free", StringComparison.OrdinalIgnoreCase)) freeMb = s.Value.Value;
        }
        if (totalMb is > 0 && !usedMb.HasValue && freeMb.HasValue) usedMb = Math.Max(0, totalMb.Value - freeMb.Value);
        if (totalMb is > 0 && usedMb.HasValue)
        {
            data.VramTotalGb = totalMb.Value / 1024.0;
            data.VramUsedGb = Math.Clamp(usedMb.Value, 0, totalMb.Value) / 1024.0;
        }

        var fan = sensors.FirstOrDefault(s => s.SensorType == SensorType.Control &&
            s.Name.Contains("Fan", StringComparison.OrdinalIgnoreCase));
        if (fan?.Value != null) data.FanPercent = Math.Clamp(fan.Value.Value, 0, 100);

        return data;
    }

    private static double? SanitizeTemp(double value) => value is >= 1 and <= 130 ? value : null;

    public void Dispose()
    {
        try { _computer?.Close(); } catch { }
        _computer = null;
        _cpu = null;
        _gpu = null;
    }
}
