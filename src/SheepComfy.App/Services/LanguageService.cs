// ============================================================================
//  Lambee Art · 羊仔本地 AI 创作台
//  Copyright (c) 2026 Cooku Black (https://github.com/CookuBlack). All rights reserved.
//  Licensed under the Lambee Art Source-Available License 1.0 — output commercial use allowed; software resale prohibited.
//  Author fingerprint: LA-7B54-3748-CA0A  ·  CookuBlack  ·  Lambee Art
// ============================================================================
using System.ComponentModel;
using System.Globalization;
using System.Windows;
using System.Windows.Threading;
using SheepComfy.Core.Services;

namespace SheepComfy.App.Services;

/// <summary>
/// 界面语言服务：支持简体中文 / English，即时生效并持久化到 settings.json。
/// 同时实现索引器绑定源，供 XAML 与自动界面翻译读取最新语言文案。
/// </summary>
public sealed class LanguageService : INotifyPropertyChanged
{
    public const string Chinese = "zh-CN";
    public const string English = "en-US";

    public static LanguageService Instance { get; private set; } = new();

    private ISettingsService? _settings;
    private string _language = Chinese;

    public event PropertyChangedEventHandler? PropertyChanged;
    public event EventHandler? LanguageChanged;

    public string Language => _language;
    public bool IsEnglish => string.Equals(_language, English, StringComparison.OrdinalIgnoreCase);
    public bool IsChinese => !IsEnglish;

    /// <summary>供 XAML 索引器绑定使用的文案入口；英文模式下按内置词典翻译，缺失时回退原文。</summary>
    public string this[string key] => Translate(key);

    public LanguageService(ISettingsService? settings = null)
    {
        if (settings is not null) Initialize(settings);
    }

    public void Initialize(ISettingsService settings)
    {
        _settings = settings;
        _language = Normalize(settings.Current.Language);
        ApplyCulture();
    }

    public static string Normalize(string? language)
    {
        if (string.IsNullOrWhiteSpace(language)) return Chinese;
        var value = language.Trim().Replace('_', '-');
        return value.StartsWith("en", StringComparison.OrdinalIgnoreCase) ? English : Chinese;
    }

    private void ApplyCulture()
    {
        var culture = IsEnglish ? "en-US" : "zh-CN";
        try
        {
            var info = CultureInfo.GetCultureInfo(culture);
            CultureInfo.CurrentUICulture = info;
            CultureInfo.DefaultThreadCurrentUICulture = info;
        }
        catch
        {
            // 文化信息不可用时仅影响系统格式，不阻塞界面切换
        }
    }

    public void SetLanguage(string language)
    {
        var normalized = Normalize(language);
        if (string.Equals(normalized, _language, StringComparison.OrdinalIgnoreCase)) return;

        _language = normalized;
        if (_settings is not null)
        {
            _settings.Current.Language = normalized;
            _settings.SaveQuiet();
        }
        ApplyCulture();
        OnUi(() =>
        {
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Language)));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsEnglish)));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsChinese)));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs("Item[]"));
            LocalizationManager.RefreshAll();
            LanguageChanged?.Invoke(this, EventArgs.Empty);
        });
    }

    public string Translate(string? text)
    {
        if (string.IsNullOrEmpty(text) || !IsEnglish) return text ?? string.Empty;
        return LocalizationCatalog.Translate(text);
    }

    /// <summary>翻译中文原文；带参数时执行 string.Format。</summary>
    public string T(string zh, params object?[] args)
    {
        var text = Translate(zh);
        if (args.Length == 0) return text;
        try { return string.Format(CultureInfo.CurrentCulture, text, args); }
        catch { return text; }
    }

    private static void OnUi(Action action)
    {
        var dispatcher = Application.Current?.Dispatcher;
        if (dispatcher is null || dispatcher.HasShutdownStarted || dispatcher.HasShutdownFinished)
        {
            action();
            return;
        }
        if (dispatcher.CheckAccess()) action();
        else dispatcher.BeginInvoke(action, DispatcherPriority.Normal);
    }
}

/// <summary>全局语言便捷入口：简洁调用 <see cref="T"/> / <see cref="F"/>。</summary>
public static class Loc
{
    public static bool IsEnglish => LanguageService.Instance.IsEnglish;
    public static string T(string zh, params object?[] args) => LanguageService.Instance.T(zh, args);
    public static string F(string zh, params object?[] args) => LanguageService.Instance.T(zh, args);
}