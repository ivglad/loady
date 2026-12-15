using System.Diagnostics;
using Loady.Models;

namespace Loady.Services;

/// <summary>
/// Polls hardware on a dedicated background thread. The common Intel + NVIDIA path
/// uses native APIs only (GetSystemTimes, GlobalMemoryStatusEx, NVML, one MSR read),
/// so a sample costs a fraction of a millisecond. LibreHardwareMonitor is opened
/// only when a platform needs it (AMD CPUs, non-NVIDIA GPUs).
/// </summary>
public sealed class SensorService : IDisposable
{
    private readonly ManualResetEventSlim _wake = new(false);
    private readonly CancellationTokenSource _cts = new();
    private readonly CpuLoadSampler _cpuLoad = new();
    private Thread? _thread;
    private int _intervalMs;
    private int _cleaned;

    private NvmlGpu? _nvml;
    private PawnIoIntelTemp? _intelTemp;
    private LhmSensors? _lhm;
    private bool _useLhmCpu;
    private bool _useLhmGpu;
    private bool _triedLhmAfterIntel;
    private bool _initialized;

    private string _cpuName = "";
    private string _cpuShort = "";
    private string _cpuVendor = "";
    private string _gpuName = "";
    private string _gpuShort = "";
    private int _logicalProcessors;

    public event Action<SystemSnapshot>? SnapshotReady;

    public SensorService(int intervalSeconds)
    {
        _intervalMs = NormalizeInterval(intervalSeconds) * 1000;
    }

    public static int NormalizeInterval(int seconds) =>
        AppSettings.RefreshOptions.Contains(seconds) ? seconds : 1;

    public void Start()
    {
        if (_thread != null) return;
        _thread = new Thread(Run) { IsBackground = true, Name = "Loady sensors" };
        _thread.Start();
    }

    public void SetInterval(int seconds)
    {
        _intervalMs = NormalizeInterval(seconds) * 1000;
        try { _wake.Set(); } catch (ObjectDisposedException) { }
    }

    public void RequestRefresh()
    {
        try { _wake.Set(); } catch (ObjectDisposedException) { }
    }

    private void Run()
    {
        try
        {
            Initialize();
        }
        catch (Exception ex)
        {
            Log.Error("Sensor initialization failed", ex);
        }

        try { Thread.Sleep(240); } catch { }

        try
        {
            while (!_cts.IsCancellationRequested)
            {
                var sw = Stopwatch.StartNew();
                SystemSnapshot snapshot;
                try
                {
                    snapshot = Sample();
                }
                catch (Exception ex)
                {
                    Log.Error("Sensor sample failed", ex);
                    snapshot = new SystemSnapshot
                    {
                        IsReady = true,
                        UpdatedAt = DateTimeOffset.Now,
                        Error = Loc.T("Info_SensorsErrorFallback"),
                        CpuName = _cpuName,
                        CpuShortName = _cpuShort,
                        LogicalProcessors = _logicalProcessors
                    };
                }

                try { SnapshotReady?.Invoke(snapshot); }
                catch (Exception ex) { Log.Error("Snapshot handler failed", ex); }

                int wait = Math.Max(50, _intervalMs - (int)sw.ElapsedMilliseconds);
                try
                {
                    if (_wake.Wait(wait)) _wake.Reset();
                }
                catch (ObjectDisposedException) { break; }
            }
        }
        catch (Exception ex)
        {
            Log.Error("Sensor loop failed", ex);
        }
        finally
        {
            Cleanup();
        }
    }

    private void Initialize()
    {
        if (_initialized) return;
        _initialized = true;

        var (cpuName, cpuVendor) = HardwareInfo.ReadCpu();
        _cpuName = cpuName;
        _cpuShort = HardwareInfo.ShortCpuName(cpuName);
        _cpuVendor = cpuVendor;
        _logicalProcessors = Environment.ProcessorCount;
        _cpuLoad.Prime();

        bool isIntel = cpuVendor.Contains("GenuineIntel", StringComparison.OrdinalIgnoreCase);
        if (isIntel)
        {
            _intelTemp = PawnIoIntelTemp.TryOpen();
            Log.Info(_intelTemp != null
                ? "Fast CPU temperature path ready (Intel MSR via PawnIO)"
                : PawnIoIntelTemp.IsPawnIoInstalled()
                    ? "Intel MSR reader unavailable: PawnIO is installed but Loady has no access (run as administrator)"
                    : "Intel MSR reader unavailable: PawnIO is not installed");
        }
        else
        {
            _useLhmCpu = true;
        }

        _nvml = NvmlGpu.TryCreate();
        if (_nvml != null)
        {
            _gpuName = _nvml.Name;
            _gpuShort = HardwareInfo.ShortGpuName(_gpuName);
            Log.Info("Fast GPU path ready (NVML): " + _nvml.Name);
        }
        else
        {
            _useLhmGpu = true;
        }

        if (_useLhmCpu || _useLhmGpu)
        {
            _lhm = LhmSensors.TryOpen(_useLhmCpu, _useLhmGpu);
            if (_lhm == null)
            {
                _useLhmCpu = false;
                _useLhmGpu = false;
            }
            else if (_useLhmGpu && !string.IsNullOrWhiteSpace(_lhm.GpuName))
            {
                _gpuName = _lhm.GpuName!;
                _gpuShort = HardwareInfo.ShortGpuName(_gpuName);
            }
        }
    }

    private SystemSnapshot Sample()
    {
        var snapshot = new SystemSnapshot
        {
            IsReady = true,
            UpdatedAt = DateTimeOffset.Now,
            CpuName = _cpuName,
            CpuShortName = _cpuShort,
            LogicalProcessors = _logicalProcessors
        };

        snapshot.CpuLoad = _cpuLoad.Sample();

        double? cpuTemp = _intelTemp?.ReadPackageTemperature();
        if (!cpuTemp.HasValue && _intelTemp != null && !_triedLhmAfterIntel)
        {
            // The package MSR is missing on some older Intel chips: try the fuller fallback once.
            _triedLhmAfterIntel = true;
            _lhm ??= LhmSensors.TryOpen(cpu: true, gpu: _useLhmGpu);
            if (_lhm != null)
            {
                _useLhmCpu = true;
                Log.Info("Intel package MSR unavailable; using LibreHardwareMonitor for CPU temperature");
            }
        }
        if (!cpuTemp.HasValue && _useLhmCpu && _lhm != null)
            cpuTemp = _lhm.UpdateCpuTemperature();
        snapshot.CpuTemp = cpuTemp;

        if (_nvml != null)
        {
            var reading = _nvml.Sample();
            snapshot.GpuPresent = true;
            snapshot.GpuName = _gpuName;
            snapshot.GpuShortName = _gpuShort;
            snapshot.GpuLoad = reading.Load;
            snapshot.GpuTemp = reading.Temperature;
            snapshot.GpuFanPercent = reading.FanPercent;
            snapshot.VramUsedGb = reading.VramUsedGb;
            snapshot.VramTotalGb = reading.VramTotalGb;
        }
        else if (_useLhmGpu && _lhm != null)
        {
            var reading = _lhm.UpdateGpu();
            if (reading != null)
            {
                snapshot.GpuPresent = true;
                snapshot.GpuName = string.IsNullOrWhiteSpace(reading.Name) ? _gpuName : reading.Name;
                snapshot.GpuShortName = HardwareInfo.ShortGpuName(snapshot.GpuName);
                snapshot.GpuLoad = reading.Load;
                snapshot.GpuTemp = reading.Temperature;
                snapshot.GpuFanPercent = reading.FanPercent;
                snapshot.VramUsedGb = reading.VramUsedGb;
                snapshot.VramTotalGb = reading.VramTotalGb;
            }
        }

        if (snapshot.VramUsedGb.HasValue && snapshot.VramTotalGb is > 0)
            snapshot.VramPercent = Math.Clamp(snapshot.VramUsedGb.Value / snapshot.VramTotalGb.Value * 100.0, 0, 100);

        var ram = MemoryStatus.Read();
        if (ram.HasValue)
        {
            snapshot.RamUsedGb = ram.Value.UsedGb;
            snapshot.RamTotalGb = ram.Value.TotalGb;
            snapshot.RamPercent = ram.Value.Percent;
        }

        return snapshot;
    }

    /// <summary>One-shot read used by smoke tests and the --dump-snapshot diagnostic mode.</summary>
    public static Task<SystemSnapshot> ReadOnceAsync() => Task.Run(() =>
    {
        var service = new SensorService(1);
        try
        {
            service.Initialize();
            Thread.Sleep(320);
            return service.Sample();
        }
        finally
        {
            service.Cleanup();
        }
    });

    private void Cleanup()
    {
        if (Interlocked.Exchange(ref _cleaned, 1) != 0) return;
        try { _intelTemp?.Dispose(); } catch { }
        try { _nvml?.Dispose(); } catch { }
        try { _lhm?.Dispose(); } catch { }
        _intelTemp = null;
        _nvml = null;
        _lhm = null;
        try { _wake.Dispose(); } catch { }
        try { _cts.Dispose(); } catch { }
    }

    public void Dispose()
    {
        try { _cts.Cancel(); } catch { }
        try { _wake.Set(); } catch (ObjectDisposedException) { }
        var thread = _thread;
        if (thread != null && thread.IsAlive)
        {
            try { thread.Join(1500); } catch { }
        }
        Cleanup();
    }
}
