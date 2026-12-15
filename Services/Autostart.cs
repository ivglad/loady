using System.Diagnostics;

namespace Loady.Services;

/// <summary>
/// Starts Loady at logon through Task Scheduler with the highest available privileges,
/// mirroring how TrafficMonitor is registered. This keeps the PawnIO temperature
/// sensor accessible without a UAC prompt at every logon.
/// </summary>
public static class Autostart
{
    private const string TaskName = @"\Loady\Autorun";

    public static bool IsEnabled()
    {
        try
        {
            var (code, _, _) = Run(["/Query", "/TN", TaskName]);
            return code == 0;
        }
        catch { return false; }
    }

    public static bool SetEnabled(bool enabled)
    {
        try
        {
            if (enabled)
            {
                var exe = Environment.ProcessPath;
                if (string.IsNullOrWhiteSpace(exe)) return false;
                var (code, stdout, stderr) = Run(
                [
                    "/Create", "/TN", TaskName,
                    "/TR", $"\"{exe}\" --minimized",
                    "/SC", "ONLOGON", "/RL", "HIGHEST", "/F"
                ]);
                if (code != 0)
                {
                    Log.Error($"Autostart create failed (exit {code}): {stderr.Trim()} {stdout.Trim()}");
                    return false;
                }
                return true;
            }
            else
            {
                var (code, _, _) = Run(["/Delete", "/TN", TaskName, "/F"]);
                if (code == 0 || !IsEnabled()) return true;
                Log.Error($"Autostart delete failed (exit {code})");
                return false;
            }
        }
        catch (Exception ex)
        {
            Log.Error("Autostart update failed", ex);
            return false;
        }
    }

    private static (int Code, string StdOut, string StdErr) Run(string[] arguments)
    {
        var psi = new ProcessStartInfo
        {
            FileName = "schtasks.exe",
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        foreach (var a in arguments) psi.ArgumentList.Add(a);
        using var p = Process.Start(psi) ?? throw new InvalidOperationException("schtasks.exe did not start");
        var stdout = p.StandardOutput.ReadToEnd();
        var stderr = p.StandardError.ReadToEnd();
        if (!p.WaitForExit(8000))
        {
            try { p.Kill(true); } catch { }
            return (-1, stdout, "timeout");
        }
        return (p.ExitCode, stdout, stderr);
    }
}
