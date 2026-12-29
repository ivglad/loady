using System.Diagnostics;
using System.IO;
using System.Security;
using System.Security.Principal;
using System.Text;

namespace Loady.Services;

/// <summary>
/// Starts Loady at logon through Task Scheduler with the highest available privileges,
/// mirroring how TrafficMonitor is registered. This keeps the PawnIO temperature
/// sensor accessible without a UAC prompt at every logon.
/// The task is registered from XML with an unlimited run time (ExecutionTimeLimit=PT0S):
/// schtasks /Create defaults to PT72H, which silently terminates the monitor after 3 days.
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

    /// <summary>True when the task exists, uses the desired XML and has no 72-hour limit.</summary>
    public static bool IsUnlimited()
    {
        try
        {
            if (!IsEnabled()) return false;
            var (code, xml, _) = Run(["/Query", "/TN", TaskName, "/XML"]);
            return code == 0 &&
                   xml.Contains("<ExecutionTimeLimit>PT0S</ExecutionTimeLimit>", StringComparison.OrdinalIgnoreCase) &&
                   xml.Contains("<StopIfGoingOnBatteries>false</StopIfGoingOnBatteries>", StringComparison.OrdinalIgnoreCase);
        }
        catch { return false; }
    }

    public static bool SetEnabled(bool enabled)
    {
        try
        {
            if (enabled) return RegisterUnlimitedTask();
            var (code, _, _) = Run(["/Delete", "/TN", TaskName, "/F"]);
            if (code == 0 || !IsEnabled()) return true;
            Log.Error($"Autostart delete failed (exit {code})");
            return false;
        }
        catch (Exception ex)
        {
            Log.Error("Autostart update failed", ex);
            return false;
        }
    }

    private static bool RegisterUnlimitedTask()
    {
        var exe = Environment.ProcessPath;
        if (string.IsNullOrWhiteSpace(exe)) return false;

        string userSid = "";
        string userName = Environment.UserName;
        try
        {
            using var identity = WindowsIdentity.GetCurrent();
            userSid = identity.User?.Value ?? "";
            if (!string.IsNullOrWhiteSpace(identity.Name)) userName = identity.Name;
        }
        catch { }

        var xml = BuildTaskXml(exe!, userSid, userName);
        var xmlPath = Path.Combine(Path.GetTempPath(), $"loady-autostart-{Guid.NewGuid():N}.xml");
        try
        {
            File.WriteAllText(xmlPath, xml, Encoding.Unicode);
            var (code, stdout, stderr) = Run(["/Create", "/TN", TaskName, "/XML", xmlPath, "/F"]);
            if (code != 0)
            {
                Log.Error($"Autostart create failed (exit {code}): {stderr.Trim()} {stdout.Trim()}");
                return false;
            }
            return true;
        }
        finally
        {
            try { File.Delete(xmlPath); } catch { }
        }
    }

    private static string BuildTaskXml(string exe, string userSid, string userName)
    {
        string user = SecurityElement.Escape(string.IsNullOrWhiteSpace(userSid) ? userName : userSid);
        string author = SecurityElement.Escape(userName);
        string command = SecurityElement.Escape(exe);
        return $"""
<?xml version="1.0" encoding="UTF-16"?>
<Task version="1.2" xmlns="http://schemas.microsoft.com/windows/2004/02/mit/task">
  <RegistrationInfo>
    <Author>{author}</Author>
    <Description>Loady taskbar load and temperature monitor. Unlimited run time.</Description>
  </RegistrationInfo>
  <Triggers>
    <LogonTrigger>
      <Enabled>true</Enabled>
      <UserId>{user}</UserId>
    </LogonTrigger>
  </Triggers>
  <Principals>
    <Principal id="Author">
      <UserId>{user}</UserId>
      <LogonType>InteractiveToken</LogonType>
      <RunLevel>HighestAvailable</RunLevel>
    </Principal>
  </Principals>
  <Settings>
    <MultipleInstancesPolicy>IgnoreNew</MultipleInstancesPolicy>
    <DisallowStartIfOnBatteries>false</DisallowStartIfOnBatteries>
    <StopIfGoingOnBatteries>false</StopIfGoingOnBatteries>
    <AllowHardTerminate>true</AllowHardTerminate>
    <StartWhenAvailable>true</StartWhenAvailable>
    <RunOnlyIfNetworkAvailable>false</RunOnlyIfNetworkAvailable>
    <IdleSettings>
      <StopOnIdleEnd>false</StopOnIdleEnd>
      <RestartOnIdle>false</RestartOnIdle>
    </IdleSettings>
    <AllowStartOnDemand>true</AllowStartOnDemand>
    <Enabled>true</Enabled>
    <Hidden>false</Hidden>
    <RunOnlyIfIdle>false</RunOnlyIfIdle>
    <WakeToRun>false</WakeToRun>
    <ExecutionTimeLimit>PT0S</ExecutionTimeLimit>
    <Priority>7</Priority>
    <RestartOnFailure>
      <Interval>PT1M</Interval>
      <Count>3</Count>
    </RestartOnFailure>
  </Settings>
  <Actions Context="Author">
    <Exec>
      <Command>{command}</Command>
      <Arguments>--minimized</Arguments>
    </Exec>
  </Actions>
</Task>
""";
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
