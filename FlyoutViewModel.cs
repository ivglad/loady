using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows;
using Loady.Models;

namespace Loady;

public abstract class ViewModelBase : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;
    protected bool Set<T>(ref T field, T value, [CallerMemberName] string? name = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value)) return false;
        field = value;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
        return true;
    }
    protected void Raise([CallerMemberName] string? name = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}

public sealed class FlyoutViewModel : ViewModelBase
{
    private string _appTitle = "Loady";
    private string _statusText = Loc.T("Status_Starting");
    private string _statusKind = "idle";
    private bool _isRefreshing;
    private bool _ready;
    private Visibility _infoVisibility = Visibility.Collapsed;
    private string _infoTitle = "";
    private string _infoText = "";
    private string _infoAction = Loc.T("Info_ActionSettings");
    private string _infoKind = "warn";
    private string _currentInfoActionKind = "";

    private string _vramPercentText = "…";
    private double _vramLoadValue;
    private string _vramSeverity = "muted";
    private string _vramDetailText = Loc.T("WaitingData");
    private string _vramFreeText = "";
    private IReadOnlyList<double?> _vramHistory = Array.Empty<double?>();

    private string _cpuSubtitle = "";
    private string _cpuFullName = "";
    private string _cpuPercentText = "…";
    private double _cpuLoadValue;
    private string _cpuSeverity = "muted";
    private string _cpuTempText = "…";
    private string _cpuTempSeverity = "muted";
    private IReadOnlyList<double?> _cpuHistory = Array.Empty<double?>();
    private string _cpuCaption = "";
    private Visibility _cpuCaptionVisibility = Visibility.Collapsed;

    private string _gpuSubtitle = "";
    private string _gpuFullName = "";
    private string _gpuPercentText = "…";
    private double _gpuLoadValue;
    private string _gpuSeverity = "muted";
    private string _gpuTempText = "…";
    private string _gpuTempSeverity = "muted";
    private IReadOnlyList<double?> _gpuHistory = Array.Empty<double?>();
    private string _gpuCaption = "";
    private Visibility _gpuCaptionVisibility = Visibility.Collapsed;

    private string _ramPercentText = "…";
    private double _ramLoadValue;
    private string _ramSeverity = "muted";
    private string _ramDetailText = Loc.T("WaitingData");
    private string _ramFreeText = "";
    private IReadOnlyList<double?> _ramHistory = Array.Empty<double?>();

    private string _updatedText = Loc.T("WaitingData");
    private int _contentVersion;

    public string AppTitle { get => _appTitle; private set => Set(ref _appTitle, value); }
    public string StatusText { get => _statusText; private set => Set(ref _statusText, value); }
    public string StatusKind { get => _statusKind; private set => Set(ref _statusKind, value); }
    public bool IsRefreshing { get => _isRefreshing; set => Set(ref _isRefreshing, value); }

    public Visibility InfoVisibility { get => _infoVisibility; private set => Set(ref _infoVisibility, value); }
    public string InfoTitle { get => _infoTitle; private set => Set(ref _infoTitle, value); }
    public string InfoText { get => _infoText; private set => Set(ref _infoText, value); }
    public string InfoAction { get => _infoAction; private set => Set(ref _infoAction, value); }
    public string InfoKind { get => _infoKind; private set => Set(ref _infoKind, value); }
    public string CurrentInfoActionKind { get => _currentInfoActionKind; private set => Set(ref _currentInfoActionKind, value); }

    public string VramPercentText { get => _vramPercentText; private set => Set(ref _vramPercentText, value); }
    public double VramLoadValue { get => _vramLoadValue; private set => Set(ref _vramLoadValue, value); }
    public string VramSeverity { get => _vramSeverity; private set => Set(ref _vramSeverity, value); }
    public string VramDetailText { get => _vramDetailText; private set => Set(ref _vramDetailText, value); }
    public string VramFreeText { get => _vramFreeText; private set => Set(ref _vramFreeText, value); }
    public IReadOnlyList<double?> VramHistory { get => _vramHistory; private set => Set(ref _vramHistory, value); }

    public string CpuSubtitle { get => _cpuSubtitle; private set => Set(ref _cpuSubtitle, value); }
    public string CpuFullName { get => _cpuFullName; private set => Set(ref _cpuFullName, value); }
    public string CpuPercentText { get => _cpuPercentText; private set => Set(ref _cpuPercentText, value); }
    public double CpuLoadValue { get => _cpuLoadValue; private set => Set(ref _cpuLoadValue, value); }
    public string CpuSeverity { get => _cpuSeverity; private set => Set(ref _cpuSeverity, value); }
    public string CpuTempText { get => _cpuTempText; private set => Set(ref _cpuTempText, value); }
    public string CpuTempSeverity { get => _cpuTempSeverity; private set => Set(ref _cpuTempSeverity, value); }
    public IReadOnlyList<double?> CpuHistory { get => _cpuHistory; private set => Set(ref _cpuHistory, value); }
    public string CpuCaption { get => _cpuCaption; private set => Set(ref _cpuCaption, value); }
    public Visibility CpuCaptionVisibility { get => _cpuCaptionVisibility; private set => Set(ref _cpuCaptionVisibility, value); }

    public string GpuSubtitle { get => _gpuSubtitle; private set => Set(ref _gpuSubtitle, value); }
    public string GpuFullName { get => _gpuFullName; private set => Set(ref _gpuFullName, value); }
    public string GpuPercentText { get => _gpuPercentText; private set => Set(ref _gpuPercentText, value); }
    public double GpuLoadValue { get => _gpuLoadValue; private set => Set(ref _gpuLoadValue, value); }
    public string GpuSeverity { get => _gpuSeverity; private set => Set(ref _gpuSeverity, value); }
    public string GpuTempText { get => _gpuTempText; private set => Set(ref _gpuTempText, value); }
    public string GpuTempSeverity { get => _gpuTempSeverity; private set => Set(ref _gpuTempSeverity, value); }
    public IReadOnlyList<double?> GpuHistory { get => _gpuHistory; private set => Set(ref _gpuHistory, value); }
    public string GpuCaption { get => _gpuCaption; private set => Set(ref _gpuCaption, value); }
    public Visibility GpuCaptionVisibility { get => _gpuCaptionVisibility; private set => Set(ref _gpuCaptionVisibility, value); }

    public string RamPercentText { get => _ramPercentText; private set => Set(ref _ramPercentText, value); }
    public double RamLoadValue { get => _ramLoadValue; private set => Set(ref _ramLoadValue, value); }
    public string RamSeverity { get => _ramSeverity; private set => Set(ref _ramSeverity, value); }
    public string RamDetailText { get => _ramDetailText; private set => Set(ref _ramDetailText, value); }
    public string RamFreeText { get => _ramFreeText; private set => Set(ref _ramFreeText, value); }
    public IReadOnlyList<double?> RamHistory { get => _ramHistory; private set => Set(ref _ramHistory, value); }

    public string UpdatedText { get => _updatedText; private set => Set(ref _updatedText, value); }
    public int ContentVersion { get => _contentVersion; private set => Set(ref _contentVersion, value); }

    public void Update(AppState state, AppSettings settings)
    {
        var s = state.Snapshot;
        bool ready = s.IsReady;
        _ready = ready;
        AppTitle = string.IsNullOrWhiteSpace(settings.AppName) ? "Loady" : settings.AppName.Trim();

        // Header status
        if (!ready)
        {
            StatusKind = "idle";
            StatusText = Loc.T("Status_Starting");
        }
        else if (!string.IsNullOrEmpty(s.Error) && s.CpuLoad == null)
        {
            StatusKind = "error";
            StatusText = Loc.T("Status_NoSensors");
        }
        else if (!s.CpuTemp.HasValue)
        {
            StatusKind = "warn";
            StatusText = Loc.T("Status_CpuTempUnavailable");
        }
        else
        {
            StatusKind = "ok";
            StatusText = Localization.Instance.StatusActive(settings.RefreshIntervalSeconds);
        }

        // Info bar
        if (ready && !string.IsNullOrEmpty(s.Error) && s.CpuLoad == null)
        {
            InfoKind = "error";
            InfoTitle = Loc.T("Info_SensorsErrorTitle");
            InfoText = s.Error;
            InfoAction = Loc.T("Info_ActionRetry");
            CurrentInfoActionKind = "retry";
            InfoVisibility = Visibility.Visible;
        }
        else if (ready && !s.CpuTemp.HasValue)
        {
            InfoKind = "warn";
            InfoTitle = Loc.T("Info_CpuTempTitle");
            InfoText = Loc.T("Info_CpuTempText");
            InfoAction = Loc.T("Info_ActionSettings");
            CurrentInfoActionKind = "settings";
            InfoVisibility = Visibility.Visible;
        }
        else
        {
            InfoVisibility = Visibility.Collapsed;
            CurrentInfoActionKind = "";
        }

        // VRAM hero
        VramPercentText = MetricFormat.Percent(s.VramPercent, ready);
        VramLoadValue = s.VramPercent ?? 0;
        VramSeverity = MetricFormat.LoadSeverity(s.VramPercent, settings);
        VramDetailText = !ready ? Loc.T("WaitingData") : MetricFormat.UsedOfTotal(s.VramUsedGb, s.VramTotalGb);
        VramFreeText = ready ? MetricFormat.FreeOfTotal(s.VramUsedGb, s.VramTotalGb) : "";
        VramHistory = state.VramHistory;

        // CPU tile
        CpuSubtitle = string.IsNullOrWhiteSpace(s.CpuShortName) ? "" : s.CpuShortName;
        CpuFullName = string.IsNullOrWhiteSpace(s.CpuName) ? Loc.T("Fallback_Cpu") : s.CpuName;
        CpuPercentText = MetricFormat.Percent(s.CpuLoad, ready);
        CpuLoadValue = s.CpuLoad ?? 0;
        CpuSeverity = MetricFormat.LoadSeverity(s.CpuLoad, settings);
        CpuTempText = MetricFormat.Temperature(s.CpuTemp, ready);
        CpuTempSeverity = MetricFormat.TempSeverity(s.CpuTemp, settings);
        CpuHistory = state.CpuHistory;
        CpuCaption = s.LogicalProcessors > 0 ? Localization.Instance.Threads(s.LogicalProcessors) : "";
        CpuCaptionVisibility = string.IsNullOrEmpty(CpuCaption) ? Visibility.Collapsed : Visibility.Visible;

        // GPU tile
        GpuSubtitle = s.GpuPresent
            ? (string.IsNullOrWhiteSpace(s.GpuShortName) ? "GPU" : s.GpuShortName)
            : Loc.T("Metric_NotFound");
        GpuFullName = string.IsNullOrWhiteSpace(s.GpuName) ? Loc.T("Fallback_Gpu") : s.GpuName;
        GpuPercentText = MetricFormat.Percent(s.GpuLoad, ready);
        GpuLoadValue = s.GpuLoad ?? 0;
        GpuSeverity = MetricFormat.LoadSeverity(s.GpuLoad, settings);
        GpuTempText = MetricFormat.Temperature(s.GpuTemp, ready);
        GpuTempSeverity = MetricFormat.TempSeverity(s.GpuTemp, settings);
        GpuHistory = state.GpuHistory;
        GpuCaption = s.GpuPresent && s.GpuFanPercent.HasValue
            ? Localization.Instance.Fan(s.GpuFanPercent.Value)
            : "";
        GpuCaptionVisibility = string.IsNullOrEmpty(GpuCaption) ? Visibility.Collapsed : Visibility.Visible;

        // RAM card
        RamPercentText = MetricFormat.Percent(s.RamPercent, ready);
        RamLoadValue = s.RamPercent ?? 0;
        RamSeverity = MetricFormat.LoadSeverity(s.RamPercent, settings);
        RamDetailText = !ready ? Loc.T("WaitingData") : MetricFormat.UsedOfTotal(s.RamUsedGb, s.RamTotalGb);
        RamFreeText = ready ? MetricFormat.FreeOfTotal(s.RamUsedGb, s.RamTotalGb) : "";
        RamHistory = state.RamHistory;

        UpdatedText = ready ? Loc.Format("Updated_At", s.UpdatedAt.ToString("HH:mm:ss")) : Loc.T("WaitingData");
        ContentVersion++;
    }
}
