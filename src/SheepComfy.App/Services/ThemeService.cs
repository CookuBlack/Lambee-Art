// ============================================================================
//  Lambee Art · 羊仔本地 AI 创作台
//  Copyright (c) 2026 Cooku Black (https://github.com/CookuBlack). All rights reserved.
//  Licensed under the Lambee Art Source-Available License 1.0 — output commercial use allowed; software resale prohibited.
//  Author fingerprint: LA-02C6-95D1-FD1B  ·  CookuBlack  ·  Lambee Art
// ============================================================================
using System.Windows;
using System.Windows.Threading;
using Microsoft.Win32;
using SheepComfy.Core.Services;

namespace SheepComfy.App.Services;

/// <summary>
/// 主题服务：支持 跟随系统 / 深色 / 浅色 三种模式。
/// 跟随系统时读取 Windows 应用主题设置（AppsUseLightTheme），并监听系统主题变化实时切换。
/// CurrentTheme 始终表示当前实际生效的主题（Dark / Light）；ThemeMode 表示用户选择（System / Dark / Light）。
/// </summary>
public sealed class ThemeService : IDisposable
{
    public const string ModeSystem = "System";
    public const string ModeDark = "Dark";
    public const string ModeLight = "Light";

    private readonly ISettingsService _settings;
    private ResourceDictionary? _current;
    private DispatcherTimer? _systemDebounce;
    private bool _systemEventsHooked;
    private bool _disposed;

    /// <summary>实际生效的主题：Dark / Light。</summary>
    public string CurrentTheme { get; private set; } = "Dark";

    /// <summary>用户选择的主题模式：System / Dark / Light。</summary>
    public string ThemeMode { get; private set; } = ModeSystem;

    /// <summary>实际生效主题发生变化时触发，参数为 Dark / Light。</summary>
    public event EventHandler<string>? ThemeChanged;

    /// <summary>用户选择的模式发生变化时触发，参数为 System / Dark / Light。</summary>
    public event EventHandler<string>? ThemeModeChanged;

    public ThemeService(ISettingsService settings) => _settings = settings;

    private static string NormalizeMode(string? mode) => mode switch
    {
        ModeDark => ModeDark,
        ModeLight => ModeLight,
        _ => ModeSystem
    };

    /// <summary>读取 Windows 当前是否处于浅色应用模式（AppsUseLightTheme=1）。读取失败时回退为深色。</summary>
    public static bool IsSystemLightTheme()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(
                @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", writable: false);
            if (key?.GetValue("AppsUseLightTheme") is int value)
                return value != 0;
        }
        catch
        {
            // 注册表不可访问时按深色处理
        }
        return false;
    }

    /// <summary>启动时调用：按设置应用主题，若选择了跟随系统则开始监听系统主题变化。</summary>
    public void Apply(string theme)
    {
        var settings = _settings.Current;
        // 兼容旧版本配置：旧配置只保存过 Dark / Light 且没有“用户已手动选择”的标记，
        // 升级后默认改为跟随系统主题，避免旧值把默认值锁死。
        var mode = !settings.ThemeChosen || string.IsNullOrWhiteSpace(theme)
            ? ModeSystem
            : NormalizeMode(theme);

        if (mode == ModeSystem) HookSystemEvents();
        ThemeMode = mode;
        ApplyEffective(ResolveEffective(mode), force: true);
        ThemeModeChanged?.Invoke(this, ThemeMode);
    }

    /// <summary>用户选择主题模式（System / Dark / Light）并持久化。</summary>
    public void Set(string theme)
    {
        var mode = NormalizeMode(theme);
        var settings = _settings.Current;
        settings.Theme = mode;
        settings.ThemeChosen = true;
        _settings.Save();
        ThemeMode = mode;
        if (mode == ModeSystem) HookSystemEvents();
        ApplyEffective(ResolveEffective(mode), force: true);
        ThemeModeChanged?.Invoke(this, ThemeMode);
    }

    /// <summary>标题栏按钮：在当前生效主题的反面之间切换，并记为手动选择。</summary>
    public void Toggle() => Set(CurrentTheme == ModeDark ? ModeLight : ModeDark);

    private static string ResolveEffective(string mode) => mode switch
    {
        ModeDark => ModeDark,
        ModeLight => ModeLight,
        _ => IsSystemLightTheme() ? ModeLight : ModeDark
    };

    private void ApplyEffective(string effective, bool force = false)
    {
        if (!force && string.Equals(effective, CurrentTheme, StringComparison.Ordinal) && _current is not null)
            return;

        var app = Application.Current;
        if (app is null) return;

        var name = effective == ModeLight ? ModeLight : ModeDark;
        var dict = new ResourceDictionary
        {
            Source = new Uri($"pack://application:,,,/Themes/{name}.xaml", UriKind.Absolute)
        };

        if (_current is not null) app.Resources.MergedDictionaries.Remove(_current);
        app.Resources.MergedDictionaries.Insert(0, dict);
        _current = dict;
        CurrentTheme = name;
        ThemeChanged?.Invoke(this, name);
    }

    private void HookSystemEvents()
    {
        if (_systemEventsHooked) return;
        try
        {
            SystemEvents.UserPreferenceChanged += OnUserPreferenceChanged;
            _systemEventsHooked = true;
        }
        catch
        {
            // 非交互会话中 SystemEvents 可能不可用，忽略即可
        }
    }

    private void OnUserPreferenceChanged(object sender, UserPreferenceChangedEventArgs e)
    {
        // 主题切换通常归类为 General / VisualStyle / Color；统一防抖后重新读取系统实际值，避免无意义刷新
        if (e.Category is not (UserPreferenceCategory.General or UserPreferenceCategory.VisualStyle or UserPreferenceCategory.Color))
            return;

        var dispatcher = Application.Current?.Dispatcher;
        if (dispatcher is null || dispatcher.HasShutdownStarted || dispatcher.HasShutdownFinished) return;
        dispatcher.BeginInvoke(new Action(ScheduleSystemThemeCheck));
    }

    private void ScheduleSystemThemeCheck()
    {
        if (_disposed || ThemeMode != ModeSystem) return;
        if (_systemDebounce is null)
        {
            _systemDebounce = new DispatcherTimer(DispatcherPriority.Background)
            {
                Interval = TimeSpan.FromMilliseconds(140)
            };
            _systemDebounce.Tick += (_, _) =>
            {
                _systemDebounce?.Stop();
                if (_disposed || ThemeMode != ModeSystem) return;
                var effective = ResolveEffective(ModeSystem);
                if (string.Equals(effective, CurrentTheme, StringComparison.Ordinal)) return;
                ApplyEffective(effective);
            };
        }
        _systemDebounce.Stop();
        _systemDebounce.Start();
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        if (_systemEventsHooked)
        {
            try { SystemEvents.UserPreferenceChanged -= OnUserPreferenceChanged; } catch { }
            _systemEventsHooked = false;
        }
        try
        {
            // 退出清理可能发生在非 UI 线程（OnExit 同步等待异步清理链），
            // DispatcherTimer 只能在所属线程安全停止；应用已退出时无需强制停止。
            if (_systemDebounce is not null && _systemDebounce.Dispatcher.CheckAccess())
                _systemDebounce.Stop();
        }
        catch { }
        _systemDebounce = null;
    }
}