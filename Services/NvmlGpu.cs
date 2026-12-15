using System.Runtime.InteropServices;
using System.Text;

namespace Loady.Services;

/// <summary>Fast NVIDIA telemetry through NVML (ships with the display driver).</summary>
public sealed class NvmlGpu : IDisposable
{
    [StructLayout(LayoutKind.Sequential)]
    private struct NvmlMemory
    {
        public ulong Total;
        public ulong Free;
        public ulong Used;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NvmlUtilization
    {
        public uint Gpu;
        public uint Memory;
    }

    [DllImport("nvml.dll", CallingConvention = CallingConvention.Cdecl)]
    private static extern int nvmlInit_v2();

    [DllImport("nvml.dll", CallingConvention = CallingConvention.Cdecl)]
    private static extern int nvmlShutdown();

    [DllImport("nvml.dll", CallingConvention = CallingConvention.Cdecl)]
    private static extern int nvmlDeviceGetCount_v2(out uint count);

    [DllImport("nvml.dll", CallingConvention = CallingConvention.Cdecl)]
    private static extern int nvmlDeviceGetHandleByIndex_v2(uint index, out IntPtr device);

    [DllImport("nvml.dll", CallingConvention = CallingConvention.Cdecl)]
    private static extern int nvmlDeviceGetName(IntPtr device, StringBuilder name, uint length);

    [DllImport("nvml.dll", CallingConvention = CallingConvention.Cdecl)]
    private static extern int nvmlDeviceGetUtilizationRates(IntPtr device, out NvmlUtilization utilization);

    [DllImport("nvml.dll", CallingConvention = CallingConvention.Cdecl)]
    private static extern int nvmlDeviceGetTemperature(IntPtr device, uint sensor, out uint temperature);

    [DllImport("nvml.dll", CallingConvention = CallingConvention.Cdecl)]
    private static extern int nvmlDeviceGetMemoryInfo(IntPtr device, out NvmlMemory memory);

    [DllImport("nvml.dll", CallingConvention = CallingConvention.Cdecl)]
    private static extern int nvmlDeviceGetFanSpeed(IntPtr device, out uint speed);

    private IntPtr _device;
    private bool _initialized;
    public string Name { get; private set; } = "";

    public sealed class GpuReading
    {
        public double? Load { get; set; }
        public double? Temperature { get; set; }
        public double? VramUsedGb { get; set; }
        public double? VramTotalGb { get; set; }
        public double? FanPercent { get; set; }
    }

    public static NvmlGpu? TryCreate()
    {
        var gpu = new NvmlGpu();
        try
        {
            if (nvmlInit_v2() != 0) return null;
            gpu._initialized = true;
            if (nvmlDeviceGetCount_v2(out uint count) != 0 || count == 0) { gpu.Dispose(); return null; }

            IntPtr best = IntPtr.Zero;
            ulong bestTotal = 0;
            string bestName = "";
            for (uint i = 0; i < count; i++)
            {
                if (nvmlDeviceGetHandleByIndex_v2(i, out var handle) != 0) continue;
                var sb = new StringBuilder(128);
                string name = nvmlDeviceGetName(handle, sb, (uint)sb.Capacity) == 0 ? sb.ToString() : $"NVIDIA GPU {i}";
                ulong total = 0;
                if (nvmlDeviceGetMemoryInfo(handle, out var mem) == 0) total = mem.Total;
                if (best == IntPtr.Zero || total > bestTotal)
                {
                    best = handle;
                    bestTotal = total;
                    bestName = name;
                }
            }
            if (best == IntPtr.Zero) { gpu.Dispose(); return null; }
            gpu._device = best;
            gpu.Name = bestName;
            return gpu;
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException or BadImageFormatException)
        {
            Log.Info("NVML is not available: " + ex.GetType().Name);
            gpu.Dispose();
            return null;
        }
    }

    public GpuReading Sample()
    {
        var reading = new GpuReading();
        if (_device == IntPtr.Zero) return reading;
        try
        {
            if (nvmlDeviceGetUtilizationRates(_device, out var util) == 0)
                reading.Load = Math.Clamp(util.Gpu, 0, 100);
            if (nvmlDeviceGetTemperature(_device, 0, out uint temp) == 0)
                reading.Temperature = temp;
            if (nvmlDeviceGetMemoryInfo(_device, out var mem) == 0 && mem.Total > 0)
            {
                double total = mem.Total / 1073741824.0;
                double used = Math.Min(mem.Used, mem.Total) / 1073741824.0;
                reading.VramTotalGb = total;
                reading.VramUsedGb = used;
            }
            if (nvmlDeviceGetFanSpeed(_device, out uint fan) == 0)
                reading.FanPercent = Math.Clamp(fan, 0, 100);
        }
        catch (Exception ex)
        {
            Log.Error("NVML sample failed", ex);
        }
        return reading;
    }

    public void Dispose()
    {
        if (_initialized)
        {
            _initialized = false;
            try { nvmlShutdown(); } catch { }
        }
        _device = IntPtr.Zero;
    }
}
