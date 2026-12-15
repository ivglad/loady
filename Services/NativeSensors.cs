using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace Loady.Services;

/// <summary>Total CPU load from GetSystemTimes deltas. Zero-allocation and privilege-free.</summary>
public sealed class CpuLoadSampler
{
    [StructLayout(LayoutKind.Sequential)]
    private struct FILETIME
    {
        public uint LowDateTime;
        public uint HighDateTime;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetSystemTimes(out FILETIME idleTime, out FILETIME kernelTime, out FILETIME userTime);

    private ulong _prevIdle;
    private ulong _prevTotal;
    private bool _hasPrevious;

    public void Prime()
    {
        if (!GetSystemTimes(out var idle, out var kernel, out var user)) return;
        _prevIdle = ToU64(idle);
        _prevTotal = ToU64(kernel) + ToU64(user);
        _hasPrevious = true;
    }

    public double? Sample()
    {
        if (!GetSystemTimes(out var idle, out var kernel, out var user)) return null;
        ulong idleNow = ToU64(idle);
        ulong totalNow = ToU64(kernel) + ToU64(user);
        if (!_hasPrevious)
        {
            _prevIdle = idleNow;
            _prevTotal = totalNow;
            _hasPrevious = true;
            return null;
        }

        ulong idleDelta = idleNow >= _prevIdle ? idleNow - _prevIdle : 0;
        ulong totalDelta = totalNow >= _prevTotal ? totalNow - _prevTotal : 0;
        _prevIdle = idleNow;
        _prevTotal = totalNow;
        if (totalDelta == 0) return null;
        double busy = (double)(totalDelta - Math.Min(idleDelta, totalDelta));
        return Math.Clamp(busy * 100.0 / totalDelta, 0, 100);
    }

    private static ulong ToU64(FILETIME ft) => ((ulong)ft.HighDateTime << 32) | ft.LowDateTime;
}

public static class MemoryStatus
{
    [StructLayout(LayoutKind.Sequential)]
    private struct MEMORYSTATUSEX
    {
        public uint dwLength;
        public uint dwMemoryLoad;
        public ulong ullTotalPhys;
        public ulong ullAvailPhys;
        public ulong ullTotalPageFile;
        public ulong ullAvailPageFile;
        public ulong ullTotalVirtual;
        public ulong ullAvailVirtual;
        public ulong ullAvailExtendedVirtual;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GlobalMemoryStatusEx(ref MEMORYSTATUSEX lpBuffer);

    private const double Gib = 1024.0 * 1024.0 * 1024.0;

    public static (double UsedGb, double TotalGb, double Percent)? Read()
    {
        var status = new MEMORYSTATUSEX { dwLength = (uint)Marshal.SizeOf<MEMORYSTATUSEX>() };
        if (!GlobalMemoryStatusEx(ref status) || status.ullTotalPhys == 0) return null;
        double total = status.ullTotalPhys / Gib;
        double used = (status.ullTotalPhys - Math.Min(status.ullAvailPhys, status.ullTotalPhys)) / Gib;
        double percent = Math.Clamp(used / total * 100.0, 0, 100);
        return (used, total, percent);
    }
}

public static partial class HardwareInfo
{
    public static string CleanName(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return "";
        var cleaned = value.Replace("(R)", "", StringComparison.OrdinalIgnoreCase)
            .Replace("(TM)", "", StringComparison.OrdinalIgnoreCase)
            .Replace("CPU", " ", StringComparison.OrdinalIgnoreCase);
        cleaned = WhitespaceRegex().Replace(cleaned, " ").Trim();
        return cleaned;
    }

    public static (string Name, string Vendor) ReadCpu()
    {
        try
        {
            using var key = Registry.LocalMachine.OpenSubKey(@"HARDWARE\DESCRIPTION\System\CentralProcessor\0");
            var name = CleanName(key?.GetValue("ProcessorNameString") as string);
            var vendor = (key?.GetValue("VendorIdentifier") as string ?? "").Trim();
            if (name.Length > 0) return (name, vendor);
        }
        catch { }
        var fallback = Environment.GetEnvironmentVariable("PROCESSOR_IDENTIFIER") ?? Loc.T("Fallback_Cpu");
        return (CleanName(fallback), "");
    }

    public static string ShortCpuName(string full)
    {
        if (string.IsNullOrWhiteSpace(full)) return "";
        var s = CleanName(full);
        var intel = Regex.Match(s, @"\bi[3579]-\d+[A-Z]*\b", RegexOptions.IgnoreCase);
        if (intel.Success) return intel.Value;
        var ryzen = Regex.Match(s, @"\bRyzen\s+(?:AI\s+)?\d+\s+\w+(?:\s+\w+)?", RegexOptions.IgnoreCase);
        if (ryzen.Success) return ryzen.Value;
        var ultra = Regex.Match(s, @"\b(?:Core\s+)?Ultra\s+\d+\s+\w+", RegexOptions.IgnoreCase);
        if (ultra.Success) return ultra.Value;
        return s.Length > 26 ? s[..26].Trim() + "…" : s;
    }

    public static string ShortGpuName(string full)
    {
        if (string.IsNullOrWhiteSpace(full)) return "";
        var s = full.Replace("(R)", "", StringComparison.OrdinalIgnoreCase)
            .Replace("(TM)", "", StringComparison.OrdinalIgnoreCase);
        s = WhitespaceRegex().Replace(s, " ").Trim();
        var nv = Regex.Match(s, @"\b(?:RTX|GTX)\s?\d+\s?(?:Ti|SUPER|Super)?\b");
        if (nv.Success) return nv.Value;
        var amd = Regex.Match(s, @"\bRX\s?\d+\s?(?:XTX|XT|GRE)?\b", RegexOptions.IgnoreCase);
        if (amd.Success) return amd.Value.ToUpperInvariant().Replace("XTX", "XTX");
        var arc = Regex.Match(s, @"\bArc\s+[A-Z]?\d+\w*", RegexOptions.IgnoreCase);
        if (arc.Success) return arc.Value;
        s = s.Replace("NVIDIA", "", StringComparison.OrdinalIgnoreCase)
            .Replace("GeForce", "", StringComparison.OrdinalIgnoreCase)
            .Replace("AMD", "", StringComparison.OrdinalIgnoreCase)
            .Replace("Radeon", "", StringComparison.OrdinalIgnoreCase)
            .Replace("Intel", "", StringComparison.OrdinalIgnoreCase)
            .Replace("Graphics", "", StringComparison.OrdinalIgnoreCase)
            .Trim();
        return s.Length > 24 ? s[..24].Trim() + "…" : s;
    }

    [GeneratedRegex(@"\s+")]
    private static partial Regex WhitespaceRegex();
}
