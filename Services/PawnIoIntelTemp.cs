using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32;
using Microsoft.Win32.SafeHandles;

namespace Loady.Services;

/// <summary>
/// Minimal Intel CPU package temperature reader over PawnIO. Reading one MSR takes
/// well under a millisecond, unlike a full sensor-tree update. Requires the PawnIO
/// driver (installed by PawnIO_setup.exe); returns null when it is unavailable.
/// </summary>
public sealed class PawnIoIntelTemp : IDisposable
{
    private const uint GenericRead = 0x80000000;
    private const uint GenericWrite = 0x40000000;
    private const uint OpenExisting = 3;
    private const uint FileShareReadWrite = 3;
    private const uint FileAttributeNormal = 0x80;
    private const uint IoctlLoadBinary = 0xA1B22084; // CTL_CODE(41394<<16, 0x821, METHOD_BUFFERED, FILE_ANY_ACCESS)
    private const uint IoctlExecute = 0xA1B22104;    // CTL_CODE(41394<<16, 0x841, ...)
    private const string DevicePath = @"\\?\GLOBALROOT\Device\PawnIO";
    private const string IntelMsrResource = "LibreHardwareMonitor.Resources.PawnIo.IntelMSR.bin";

    private const uint MsrTemperatureTarget = 0x01A2;
    private const uint MsrPackageThermStatus = 0x01B1;

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern SafeFileHandle CreateFileW(string name, uint access, uint share, IntPtr security,
        uint disposition, uint flags, IntPtr template);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DeviceIoControl(SafeFileHandle handle, uint code, byte[] inBuffer, uint inSize,
        byte[]? outBuffer, uint outSize, out uint bytesReturned, IntPtr overlapped);

    private SafeFileHandle? _handle;
    private int _tjMax = 100;

    private PawnIoIntelTemp(SafeFileHandle handle) => _handle = handle;

    public static bool IsPawnIoInstalled()
    {
        try
        {
            using var key = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\PawnIO");
            if (key?.GetValue("DisplayVersion") is string) return true;
            using var key64 = RegistryKey.OpenBaseKey(Microsoft.Win32.RegistryHive.LocalMachine, Microsoft.Win32.RegistryView.Registry64)
                .OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\PawnIO");
            return key64?.GetValue("DisplayVersion") is string;
        }
        catch { return false; }
    }

    public static PawnIoIntelTemp? TryOpen()
    {
        SafeFileHandle? handle = null;
        try
        {
            byte[]? module = null;
            var assembly = typeof(LibreHardwareMonitor.Hardware.Computer).Assembly;
            using (var stream = assembly.GetManifestResourceStream(IntelMsrResource))
            {
                if (stream == null) return null;
                using var ms = new MemoryStream();
                stream.CopyTo(ms);
                module = ms.ToArray();
            }
            if (module.Length == 0) return null;

            handle = CreateFileW(DevicePath, GenericRead | GenericWrite, FileShareReadWrite, IntPtr.Zero,
                OpenExisting, FileAttributeNormal, IntPtr.Zero);
            if (handle.IsInvalid) { handle.Dispose(); return null; }
            if (!DeviceIoControl(handle, IoctlLoadBinary, module, (uint)module.Length, null, 0, out _, IntPtr.Zero))
            {
                handle.Dispose();
                return null;
            }

            var reader = new PawnIoIntelTemp(handle);
            if (reader.ReadMsr(MsrTemperatureTarget, out ulong target))
            {
                int tj = (int)(((uint)target) >> 16) & 0xFF;
                if (tj is >= 60 and <= 130) reader._tjMax = tj;
            }
            return reader;
        }
        catch (Exception ex)
        {
            try { handle?.Dispose(); } catch { }
            Log.Info("Intel MSR temperature reader unavailable: " + ex.GetType().Name);
            return null;
        }
    }

    /// <summary>Reads (and latches) the package temperature in degrees Celsius.</summary>
    public double? ReadPackageTemperature()
    {
        if (_handle is not { IsInvalid: false, IsClosed: false }) return null;
        if (!ReadMsr(MsrPackageThermStatus, out ulong raw)) return null;
        uint eax = (uint)raw;
        if ((eax & 0x80000000u) == 0) return null; // reading valid bit
        int delta = (int)((eax & 0x007F0000u) >> 16);
        int temp = _tjMax - delta;
        return temp is >= 1 and <= 125 ? temp : null;
    }

    private bool ReadMsr(uint index, out ulong value)
    {
        value = 0;
        if (_handle is not { IsInvalid: false, IsClosed: false }) return false;
        try
        {
            var input = new byte[32 + 8];
            Encoding.ASCII.GetBytes("ioctl_read_msr").CopyTo(input, 0);
            BitConverter.GetBytes((long)index).CopyTo(input, 32);
            var output = new byte[8];
            if (!DeviceIoControl(_handle, IoctlExecute, input, (uint)input.Length, output, (uint)output.Length, out _, IntPtr.Zero))
                return false;
            value = BitConverter.ToUInt64(output, 0);
            return true;
        }
        catch { return false; }
    }

    public void Dispose()
    {
        var handle = _handle;
        _handle = null;
        try { handle?.Dispose(); } catch { }
    }
}
