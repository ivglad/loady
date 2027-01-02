using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;
using Loady.Models;

namespace Loady.Services;

public sealed class TrayIconService : IDisposable
{
    private readonly NotifyIcon _icon;
    private Icon? _currentIcon;
    private string _iconKey = "";

    public event Action? LeftClick;
    public event Action? RightClick;

    public TrayIconService(bool visible = true)
    {
        _icon = new NotifyIcon
        {
            Visible = visible,
            Text = "Loady",
        };
        UpdateIcon(true, "ok", new AppSettings());
        _icon.MouseUp += (_, e) =>
        {
            if (e.Button == MouseButtons.Left) LeftClick?.Invoke();
            else if (e.Button == MouseButtons.Right) RightClick?.Invoke();
        };
    }

    private static string OverallStatus(AppState state, AppSettings settings)
    {
        if (!state.Snapshot.IsReady) return "gray";
        if (!string.IsNullOrEmpty(state.Snapshot.Error) && state.Snapshot.CpuLoad == null) return "gray";
        var s = state.Snapshot;
        string[] severities =
        [
            MetricFormat.LoadSeverity(s.CpuLoad, settings),
            MetricFormat.LoadSeverity(s.GpuLoad, settings),
            MetricFormat.LoadSeverity(s.VramPercent, settings),
            MetricFormat.LoadSeverity(s.RamPercent, settings),
            MetricFormat.TempSeverity(s.CpuTemp, settings),
            MetricFormat.TempSeverity(s.GpuTemp, settings)
        ];
        if (severities.Contains("critical")) return "critical";
        if (severities.Contains("warning")) return "warning";
        return "ok";
    }

    public bool Visible => _icon.Visible;

    public void SetVisible(bool visible)
    {
        try
        {
            if (_icon.Visible == visible) return;
            _icon.Visible = visible;
            Log.Info(visible ? "Tray icon shown" : "Tray icon hidden");
        }
        catch (Exception ex)
        {
            Log.Error("Tray icon visibility change failed", ex);
        }
    }

    public void Update(AppState state, AppSettings settings, bool dark)
    {
        var status = OverallStatus(state, settings);
        UpdateIcon(dark, status, settings);
        _icon.Text = BuildTooltip(state, settings);
    }

    private static string BuildTooltip(AppState state, AppSettings settings)
    {
        var appName = string.IsNullOrWhiteSpace(settings.AppName) ? "Loady" : settings.AppName.Trim();
        var s = state.Snapshot;
        if (!s.IsReady) return Truncate($"{appName}: {Loc.T("Tray_Starting")}");
        var parts = new List<string>();
        if (s.CpuLoad.HasValue) parts.Add($"CPU {MetricFormat.PercentValue(s.CpuLoad)}");
        if (s.GpuLoad.HasValue) parts.Add($"GPU {MetricFormat.PercentValue(s.GpuLoad)}");
        if (s.VramPercent.HasValue) parts.Add($"VRAM {MetricFormat.PercentValue(s.VramPercent)}");
        if (s.RamPercent.HasValue) parts.Add($"RAM {MetricFormat.PercentValue(s.RamPercent)}");
        if (parts.Count == 0) return Truncate($"{appName}: {Loc.T("Tray_NoData")}");
        return Truncate($"{appName}: {string.Join(", ", parts)}");
    }

    private static string Truncate(string s) => s.Length <= 63 ? s : s[..60] + "…";

    private void UpdateIcon(bool dark, string status, AppSettings settings)
    {
        var wpfColor = MetricColors.Resolve(settings, status == "ok" ? "normal" : status, dark);
        var dotColor = Color.FromArgb(255, wpfColor.R, wpfColor.G, wpfColor.B);
        if (status == "ok") dotColor = Color.FromArgb(255, 108, 203, 95);
        var key = $"{dark}|{status}|{MetricColors.ToHex(wpfColor)}";
        if (key == _iconKey && _currentIcon != null) return;
        _iconKey = key;
        try
        {
            var newIcon = CreateIcon(dark, dotColor);
            var old = _currentIcon;
            _currentIcon = newIcon;
            _icon.Icon = newIcon;
            if (old != null)
            {
                try { Native.DestroyIcon(old.Handle); } catch { }
                old.Dispose();
            }
        }
        catch (Exception ex)
        {
            Log.Error("Tray icon create failed", ex);
        }
    }

    private static Icon CreateIcon(bool dark, Color dot)
    {
        using var bmp = new Bitmap(32, 32);
        using var g = Graphics.FromImage(bmp);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.Clear(Color.Transparent);
        var fg = dark ? Color.White : Color.FromArgb(26, 26, 26);
        // Speedometer gauge, matching the app mark: arc, needle and hub.
        const float cx = 15.4f, cy = 16.2f, r = 8.9f;
        using (var arcPen = new Pen(fg, 2.7f) { StartCap = LineCap.Round, EndCap = LineCap.Round })
            g.DrawArc(arcPen, cx - r, cy - r, r * 2, r * 2, 160f, 222f);
        using (var needlePen = new Pen(fg, 2.5f) { StartCap = LineCap.Round, EndCap = LineCap.Round })
        {
            double angle = -52 * Math.PI / 180;
            g.DrawLine(needlePen, cx, cy - 0.15f, cx + 6.0f * (float)Math.Cos(angle), cy - 0.15f + 6.0f * (float)Math.Sin(angle));
        }
        using (var hubBrush = new SolidBrush(fg))
            g.FillEllipse(hubBrush, cx - 2.15f, cy - 0.15f - 2.15f, 4.3f, 4.3f);
        var border = dark ? Color.FromArgb(35, 37, 40) : Color.FromArgb(243, 243, 243);
        using var borderBrush = new SolidBrush(border);
        using var dotBrush = new SolidBrush(dot);
        g.FillEllipse(borderBrush, 18, 18, 13, 13);
        g.FillEllipse(dotBrush, 21, 21, 7, 7);

        IntPtr hIcon = bmp.GetHicon();
        var tmp = Icon.FromHandle(hIcon);
        var clone = (Icon)tmp.Clone();
        Native.DestroyIcon(hIcon);
        return clone;
    }

    public void ShowBalloon(string title, string text, ToolTipIcon icon = ToolTipIcon.Info)
    {
        if (!_icon.Visible) return;
        try
        {
            _icon.ShowBalloonTip(5000, title, text, icon);
        }
        catch (Exception ex)
        {
            Log.Error("Balloon failed", ex);
        }
    }

    public void Dispose()
    {
        try
        {
            _icon.Visible = false;
            _icon.Dispose();
            if (_currentIcon != null)
            {
                try { Native.DestroyIcon(_currentIcon.Handle); } catch { }
                _currentIcon.Dispose();
            }
        }
        catch { }
    }
}
