// ============================================================================
//  Lambee Art · 羊仔本地 AI 创作台
//  Copyright (c) 2026 Cooku Black (https://github.com/CookuBlack). All rights reserved.
//  Licensed under the Lambee Art Source-Available License 1.0 — output commercial use allowed; software resale prohibited.
//  Author fingerprint: LA-4A92-478D-FBDC  ·  CookuBlack  ·  Lambee Art
// ============================================================================
using System.Windows.Threading;
using SheepComfy.Core.Services;

namespace SheepComfy.App.Services;

/// <summary>
/// 累计使用时长统计：以设置的 TotalUsageSeconds 为基准，叠加本次会话的运行时间；
/// 每 30 秒后台落盘一次，退出时再保存一次，重启后继续累加。
/// </summary>
public sealed class UsageTracker : IDisposable
{
    private readonly ISettingsService _settings;
    private readonly DispatcherTimer _timer;
    private readonly DateTime _sessionStart = DateTime.Now;
    private readonly double _baseSeconds;
    private bool _stopped;

    /// <summary>时长文本刷新（定时触发）。</summary>
    public event EventHandler? Changed;

    public UsageTracker(ISettingsService settings)
    {
        _settings = settings;
        _baseSeconds = Math.Max(0, settings.Current.TotalUsageSeconds);
        _timer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(30) };
        _timer.Tick += (_, _) =>
        {
            Persist();
            Changed?.Invoke(this, EventArgs.Empty);
        };
        _timer.Start();
    }

    /// <summary>累计使用时长（含本次会话）。</summary>
    public TimeSpan Total => TimeSpan.FromSeconds(_baseSeconds + Math.Max(0, (DateTime.Now - _sessionStart).TotalSeconds));

    private void Persist()
    {
        if (_stopped) return;
        try
        {
            _settings.Current.TotalUsageSeconds = Total.TotalSeconds;
            _settings.SaveQuiet();
        }
        catch
        {
            // 写入设置失败不影响使用
        }
    }

    public void Dispose()
    {
        if (_stopped) return;
        Persist();
        _stopped = true;
        _timer.Stop();
    }
}