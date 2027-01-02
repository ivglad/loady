using System.ComponentModel;
using System.Globalization;
using System.Windows.Data;
using System.Windows.Markup;

namespace Loady;

/// <summary>
/// Two-language UI table (Russian / English). Keep both columns in sync when adding
/// keys. XAML uses {loc:Loc Key}; bindings refresh live when the language changes.
/// </summary>
public sealed class Localization : INotifyPropertyChanged
{
    public static Localization Instance { get; } = new();

    public event PropertyChangedEventHandler? PropertyChanged;
    public event Action? LanguageChanged;

    private string _language = "ru";

    private static readonly Dictionary<string, (string Ru, string En)> Strings = new()
    {
        // Common
        ["Common_TaskManager"] = ("Диспетчер задач", "Task Manager"),
        ["Common_Minimize"] = ("Свернуть", "Minimize"),
        ["Common_Close"] = ("Закрыть", "Close"),
        ["Common_Settings"] = ("Настройки", "Settings"),
        ["Common_Refresh"] = ("Обновить", "Refresh"),
        ["Common_Exit"] = ("Выход", "Exit"),
        ["Common_StartWithWindows"] = ("Запуск с Windows", "Start with Windows"),
        ["Tip_Refresh"] = ("Обновить (F5)", "Refresh (F5)"),
        ["Tip_Settings"] = ("Настройки (Ctrl+,)", "Settings (Ctrl+,)"),
        ["Tip_CpuTemp"] = ("Температура процессора", "CPU temperature"),
        ["Tip_GpuTemp"] = ("Температура видеокарты", "GPU temperature"),

        // Flyout
        ["Flyout_WindowTitle"] = ("Нагрузка и температуры", "Load and temperatures"),
        ["Flyout_VideoMemory"] = ("Видеопамять", "Video memory"),
        ["Flyout_SystemMemory"] = ("Оперативная память", "System memory"),
        ["Metric_NotFound"] = ("не обнаружена", "not found"),
        ["Strip_AutomationName"] = ("Блок нагрузки Loady", "Loady load widget"),
        ["Fallback_Cpu"] = ("Процессор", "Processor"),
        ["Fallback_Gpu"] = ("Видеокарта", "Graphics card"),
        ["Status_Starting"] = ("Запуск датчиков…", "Starting sensors…"),
        ["Status_NoSensors"] = ("Датчики недоступны", "Sensors unavailable"),
        ["Status_CpuTempUnavailable"] = ("Температура CPU недоступна", "CPU temperature unavailable"),
        ["Updated_At"] = ("Обновлено в {0}", "Updated at {0}"),
        ["WaitingData"] = ("Ожидание данных…", "Waiting for data…"),
        ["Info_SensorsErrorTitle"] = ("Не удалось запустить датчики", "Could not start sensors"),
        ["Info_CpuTempTitle"] = ("Температура CPU недоступна", "CPU temperature unavailable"),
        ["Info_CpuTempText"] = ("Установите драйвер PawnIO и запустите Loady с правами администратора — остальные датчики уже работают.",
            "Install the PawnIO driver and run Loady as administrator — the other sensors already work."),
        ["Info_ActionSettings"] = ("Настройки", "Settings"),
        ["Info_ActionRetry"] = ("Повторить", "Retry"),
        ["Info_SensorsErrorFallback"] = ("Не удалось опросить датчики", "Sensor polling failed"),
        ["Hover_OpenHint"] = ("Нажмите, чтобы открыть панель", "Click to open the panel"),
        ["Tooltip_Updated"] = ("обновлено {0}", "updated {0}"),
        ["Tooltip_NoData"] = ("нет данных", "no data"),

        // Alerts
        ["Alert_CpuTemp"] = ("Температура CPU достигла {0} °C (порог {1} °C).", "CPU temperature reached {0} °C (threshold {1} °C)."),
        ["Alert_GpuTemp"] = ("Температура GPU достигла {0} °C (порог {1} °C).", "GPU temperature reached {0} °C (threshold {1} °C)."),
        ["Alert_Vram"] = ("Видеопамять заполнена на {0} % (порог {1} %).", "VRAM usage reached {0} % (threshold {1} %)."),

        // Tray / errors
        ["Tray_Starting"] = ("запуск датчиков…", "starting sensors…"),
        ["Tray_NoData"] = ("нет данных", "no data"),
        ["Error_AutostartEnable"] = ("Не удалось включить автозапуск. Запустите Loady от имени администратора.", "Could not enable autostart. Run Loady as administrator."),
        ["Error_AutostartDisable"] = ("Не удалось отключить автозапуск.", "Could not disable autostart."),

        // Settings: header
        ["Settings_TitleBar"] = ("Настройки", "Settings"),
        ["Settings_Subtitle"] = ("Нагрузка и температуры в панели задач, версия 1.0.0", "Load and temperatures in the taskbar, version 1.0.0"),
        ["Settings_LanguageTip"] = ("Язык интерфейса", "Interface language"),
        ["Settings_Autosave"] = ("Изменения сохраняются автоматически", "Changes are saved automatically"),

        // Settings: sensors
        ["Sec_Sensors"] = ("Датчики", "Sensors"),
        ["Warn_CpuTempTitle"] = ("Температура CPU недоступна", "CPU temperature unavailable"),
        ["Warn_CpuTempText"] = ("Установите драйвер PawnIO и включите «Запускать с Windows» — тогда Loady запустится с доступом к датчикам температуры. Нагрузка, память и видеокарта уже работают.",
            "Install the PawnIO driver and turn on “Start with Windows” so Loady runs with access to temperature sensors. Load, memory and graphics sensors already work."),
        ["Sensor_Cpu"] = ("Процессор", "Processor"),
        ["Sensor_Gpu"] = ("Видеокарта", "Graphics card"),
        ["Sensor_Ram"] = ("Оперативная память", "System memory"),
        ["Sensor_Detecting"] = ("Определяем модель…", "Detecting model…"),
        ["Sensor_DetectingSize"] = ("Определяем объём…", "Detecting capacity…"),
        ["Sensor_Polling"] = ("Опрос…", "Polling…"),
        ["Sensor_GpuNotFoundDesc"] = ("Видеокарта не обнаружена", "No graphics card detected"),
        ["Sensor_RamDesc"] = ("{0} · используется {1}", "{0} · {1} in use"),
        ["Pill_CpuFull"] = ("Нагрузка и температура", "Load and temperature"),
        ["Pill_CpuLoadOnly"] = ("Только нагрузка", "Load only"),
        ["Pill_NoData"] = ("Нет данных", "No data"),
        ["Pill_GpuFull"] = ("Нагрузка, температура и VRAM", "Load, temperature and VRAM"),
        ["Pill_GpuPartial"] = ("Частично доступна", "Partially available"),
        ["Pill_GpuNotFound"] = ("Не обнаружена", "Not found"),
        ["Pill_RamOk"] = ("Доступна", "Available"),
        ["Status_SensorsActive"] = ("Датчики активны", "Sensors active"),
        ["Status_SensorsLimited"] = ("Ограниченные датчики", "Limited sensors"),
        ["Status_SensorsUnavailable"] = ("Датчики недоступны", "Sensors unavailable"),
        ["Status_SensorsStarting"] = ("Запуск датчиков…", "Starting sensors…"),

        // Settings: taskbar
        ["Sec_Taskbar"] = ("Панель задач", "Taskbar"),
        ["Row_ShowStripTitle"] = ("Показывать блок в панели задач", "Show widget in the taskbar"),
        ["Row_ShowStripDesc"] = ("Компактный блок с показателями слева в панели задач", "Compact metrics widget on the left side of the taskbar"),
        ["Row_TrayIconTitle"] = ("Показывать иконку в трее", "Show tray icon"),
        ["Row_TrayIconDesc"] = ("Значок Loady в области уведомлений. Меню также доступно по правому клику на блок в панели задач.", "Loady icon in the notification area. The menu is also available by right-clicking the taskbar widget."),
        ["Tip_EntryPointRequired"] = ("Нельзя скрыть одновременно блок в панели задач и иконку в трее", "The taskbar widget and the tray icon cannot both be hidden"),
        ["Row_MetricsTitle"] = ("Показатели в блоке", "Widget metrics"),
        ["Row_MetricsDesc"] = ("Слева CPU и GPU: нагрузка и температура. Справа RAM и VRAM. Каждый показатель подписан один раз.",
            "Left: CPU and GPU with load and temperature. Right: RAM and VRAM. Each metric is labelled once."),
        ["Tip_ChipCpu"] = ("Загрузка процессора", "CPU load"),
        ["Tip_ChipGpu"] = ("Загрузка видеокарты", "GPU load"),
        ["Tip_ChipVram"] = ("Заполнение видеопамяти", "VRAM usage"),
        ["Tip_ChipRam"] = ("Заполнение оперативной памяти", "RAM usage"),
        ["Tip_ChipCpuTemp"] = ("Температура процессора", "CPU temperature"),
        ["Tip_ChipGpuTemp"] = ("Температура видеокарты", "GPU temperature"),
        ["Row_PositionTitle"] = ("Положение блока", "Widget position"),
        ["Row_PositionDesc"] = ("«Слева» закрепляет Loady у левого края — на месте монитора трафика. «Авто» учитывает раскладку панели задач.",
            "“Left” pins Loady to the left edge, where the traffic monitor used to be. “Auto” follows the taskbar layout."),
        ["Pos_Auto"] = ("Авто", "Auto"),
        ["Pos_Left"] = ("Слева", "Left"),
        ["Pos_Right"] = ("Справа", "Right"),

        // Settings: typography (same wording and placement as in Limity)
        ["Font_Title"] = ("Шрифт и размер", "Font and size"),
        ["Font_Desc"] = ("Системный шрифт и размер текста", "System font and text size"),
        ["Font_ComboTooltip"] = ("Выберите шрифт из установленных в Windows", "Choose one of the fonts installed in Windows"),
        ["Font_Default"] = ("По умолчанию", "Default"),
        ["Tip_FontSmaller"] = ("Уменьшить шрифт", "Decrease font size"),
        ["Tip_FontLarger"] = ("Увеличить шрифт", "Increase font size"),

        // Settings: thresholds & colors
        ["Sec_Thresholds"] = ("Пороги и цвета", "Thresholds & colors"),
        ["Row_LoadWarnTitle"] = ("Повышенная нагрузка", "Elevated load"),
        ["Row_LoadWarnDesc"] = ("Подсветка значения при достижении порога", "Highlights the value when it reaches this level"),
        ["Row_LoadCritTitle"] = ("Критическая нагрузка", "Critical load"),
        ["Row_LoadCritDesc"] = ("Критическая подсветка и уведомление для VRAM", "Critical highlight and a notification for VRAM"),
        ["Row_TempWarnTitle"] = ("Повышенная температура", "Elevated temperature"),
        ["Row_TempWarnDesc"] = ("Для CPU и GPU — одинаковая шкала", "Same scale for CPU and GPU"),
        ["Row_TempCritTitle"] = ("Критическая температура", "Critical temperature"),
        ["Row_TempCritDesc"] = ("Перегрев: критическая подсветка и уведомление", "Overheating: critical highlight and notification"),
        ["Threshold_ColorHint"] = ("Цвет предупреждения и критического уровня меняется по клику на квадрат.", "Click a swatch to change the warning or critical color."),
        ["Btn_ResetColors"] = ("Сбросить цвета", "Reset colors"),
        ["Tip_WarningColor"] = ("Изменить цвет предупреждения", "Change warning color"),
        ["Tip_CriticalColor"] = ("Изменить критический цвет", "Change critical color"),
        ["Tip_WarningColorValue"] = ("Цвет предупреждения: {0}", "Warning color: {0}"),
        ["Tip_CriticalColorValue"] = ("Критический цвет: {0}", "Critical color: {0}"),

        // Settings: update & notifications
        ["Sec_Update"] = ("Обновление", "Update"),
        ["Row_RefreshTitle"] = ("Частота обновления", "Refresh rate"),
        ["Row_RefreshDesc"] = ("Датчики опрашиваются в фоне. Графики показывают последнюю минуту.", "Sensors are polled in the background. Charts show the last minute."),
        ["Time_1s"] = ("1 с", "1 s"),
        ["Time_2s"] = ("2 с", "2 s"),
        ["Time_3s"] = ("3 с", "3 s"),
        ["Time_5s"] = ("5 с", "5 s"),
        ["Sec_Notifications"] = ("Уведомления", "Notifications"),
        ["Row_NotifyTitle"] = ("Критические события", "Critical events"),
        ["Row_NotifyDesc"] = ("Перегрев CPU или GPU либо заполнение VRAM выше критического порога. Не чаще раза в 10 минут.",
            "CPU or GPU overheating, or VRAM usage above the critical threshold. At most once every 10 minutes."),

        // Settings: startup & appearance
        ["Sec_Appearance"] = ("Запуск и оформление", "Startup & appearance"),
        ["Row_AppNameTitle"] = ("Название приложения", "Application name"),
        ["Row_AppNameDesc"] = ("Показывается в панели, меню и уведомлениях", "Shown in the widget, menu and notifications"),
        ["Row_StartupTitle"] = ("Запускать с Windows", "Start with Windows"),
        ["Row_StartupDesc"] = ("Автозапуск через планировщик задач с доступом к датчикам температуры", "Starts through Task Scheduler with access to temperature sensors"),
        ["Row_ThemeTitle"] = ("Тема приложения", "Application theme"),
        ["Row_ThemeDesc"] = ("Повторять тему Windows или выбрать свою", "Follow Windows or choose a fixed theme"),
        ["Theme_System"] = ("Как в системе", "Use system"),
        ["Theme_Dark"] = ("Тёмная", "Dark"),
        ["Theme_Light"] = ("Светлая", "Light"),
    };

    public string Language => _language;
    public bool IsRu => _language == "ru";
    public string this[string key] => Get(key);

    public static string DetectSystemLanguage() =>
        CultureInfo.CurrentUICulture.TwoLetterISOLanguageName.Equals("ru", StringComparison.OrdinalIgnoreCase) ? "ru" : "en";

    public static string NormalizeLanguage(string? value) =>
        value is "ru" or "en" ? value : DetectSystemLanguage();

    public void SetLanguage(string? language)
    {
        var next = NormalizeLanguage(language);
        if (next == _language) return;
        _language = next;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs("Item[]"));
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Language)));
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsRu)));
        LanguageChanged?.Invoke();
    }

    public static string T(string key) => Instance.Get(key);

    public string Get(string key) =>
        Strings.TryGetValue(key, out var pair) ? (IsRu ? pair.Ru : pair.En) : key;

    public string Format(string key, params object[] args) =>
        string.Format(CultureInfo.InvariantCulture, Get(key), args);

    public NumberFormatInfo NumberFormat
    {
        get
        {
            var nf = (NumberFormatInfo)CultureInfo.InvariantCulture.NumberFormat.Clone();
            nf.NumberDecimalSeparator = IsRu ? "," : ".";
            return nf;
        }
    }

    public string Gb(double value)
    {
        string unit = IsRu ? "ГБ" : "GB";
        if (Math.Abs(value - Math.Round(value)) < 0.05) return $"{Math.Round(value).ToString("0", CultureInfo.InvariantCulture)} {unit}";
        return $"{value.ToString("0.0", NumberFormat)} {unit}";
    }

    public string UsedOfTotal(double? used, double? total)
    {
        if (!used.HasValue || !total.HasValue) return Get("Tooltip_NoData");
        return IsRu ? $"{Gb(used.Value)} из {Gb(total.Value)}" : $"{Gb(used.Value)} of {Gb(total.Value)}";
    }

    public string FreeOfTotal(double? used, double? total)
    {
        if (!used.HasValue || !total.HasValue) return "";
        string amount = Gb(Math.Max(0, total.Value - used.Value));
        return IsRu ? $"свободно {amount}" : $"{amount} free";
    }

    public string Threads(int n)
    {
        if (!IsRu) return n == 1 ? "1 thread" : $"{n} threads";
        return $"{n} {MetricFormat.Plural(n, "поток", "потока", "потоков")}";
    }

    public string Fan(double percent)
    {
        string value = $"{Math.Round(percent, MidpointRounding.AwayFromZero).ToString("0", CultureInfo.InvariantCulture)}%";
        return IsRu ? $"Вентилятор {value}" : $"Fan {value}";
    }

    public string Interval(int seconds)
    {
        if (seconds <= 1) return IsRu ? "Каждую секунду" : "Every second";
        return IsRu ? $"Каждые {seconds} с" : $"Every {seconds} s";
    }

    public string IntervalLower(int seconds)
    {
        if (seconds <= 1) return IsRu ? "каждую секунду" : "every second";
        return IsRu ? $"каждые {seconds} с" : $"every {seconds} s";
    }

    public string StatusActive(int seconds) =>
        IsRu ? $"Датчики активны · обновление {IntervalLower(seconds)}" : $"Sensors active · updating {IntervalLower(seconds)}";
}

/// <summary>Short static facade for code-behind and view models.</summary>
public static class Loc
{
    public static string T(string key) => Localization.T(key);
    public static string Format(string key, params object[] args) => Localization.Instance.Format(key, args);
}

[MarkupExtensionReturnType(typeof(string))]
public sealed class LocExtension : MarkupExtension
{
    public LocExtension() { }
    public LocExtension(string key) => Key = key;

    public string Key { get; set; } = "";

    public override object ProvideValue(IServiceProvider serviceProvider)
    {
        var binding = new Binding($"[{Key}]")
        {
            Source = Localization.Instance,
            Mode = BindingMode.OneWay
        };
        return binding.ProvideValue(serviceProvider);
    }
}
