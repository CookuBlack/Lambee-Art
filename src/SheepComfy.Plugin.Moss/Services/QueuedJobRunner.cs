// ============================================================================
//  Lambee Art · 羊仔本地 AI 创作台
//  Copyright (c) 2026 Cooku Black (https://github.com/CookuBlack). All rights reserved.
//  Licensed under the Lambee Art Source-Available License 1.0 — output commercial use allowed; software resale prohibited.
//  Author fingerprint: LA-4BA6-D513-D7A9  ·  CookuBlack  ·  Lambee Art
// ============================================================================
using System.Reflection;
using System.Windows;
using System.Windows.Media;
using SheepComfy.Core.Services;

namespace SheepComfy.Plugin.Moss;

/// <summary>
/// 通过反射按属性名抓取 / 回填参数快照，供生成队列保存"提交那一刻"的参数。
/// 只处理简单标量属性；参考图等大对象由各 ViewModel 单独处理。
/// </summary>
public static class ArgumentSnapshot
{
    public static Dictionary<string, object?> Capture(object source, IEnumerable<string> propertyNames)
    {
        var map = new Dictionary<string, object?>(StringComparer.Ordinal);
        var type = source.GetType();
        foreach (var name in propertyNames)
        {
            var property = type.GetProperty(name, BindingFlags.Public | BindingFlags.Instance);
            if (property is null || !property.CanRead) continue;
            try { map[name] = property.GetValue(source); }
            catch { /* 读取失败跳过该属性 */ }
        }
        return map;
    }

    public static void Restore(object target, IReadOnlyDictionary<string, object?> snapshot)
    {
        var type = target.GetType();
        foreach (var (name, value) in snapshot)
        {
            var property = type.GetProperty(name, BindingFlags.Public | BindingFlags.Instance);
            if (property is null || !property.CanWrite) continue;
            try
            {
                if (value is not null && !property.PropertyType.IsInstanceOfType(value)) continue;
                property.SetValue(target, value);
            }
            catch
            {
                // 单个属性回填失败不影响其余参数
            }
        }
    }
}

/// <summary>
/// 把插件的单次生成接入全局生成队列：
/// 入队时先在 UI 线程抓取参数快照；轮到该任务时恢复快照并调用插件原有的生成入口；
/// 插件在完成回调里把 IsGenerating 置回 false 时通过 <see cref="NotifyFinished"/> 结束该队列任务。
/// </summary>
public sealed class QueuedJobRunner
{
    private readonly IGenerationQueue _queue;
    private readonly string _pluginId;
    private readonly string _iconGlyph;
    private readonly Func<bool> _isGenerating;
    private readonly Func<Task> _cancel;

    private volatile TaskCompletionSource<bool>? _current;
    private volatile bool _currentCancelled;

    public QueuedJobRunner(IGenerationQueue queue, string pluginId, string iconGlyph,
        Func<bool> isGenerating, Func<Task> cancel)
    {
        _queue = queue;
        _pluginId = pluginId;
        _iconGlyph = iconGlyph;
        _isGenerating = isGenerating;
        _cancel = cancel;
    }

    /// <summary>当前是否有由队列驱动的任务正在运行。</summary>
    public bool IsDriving => _current is not null;

    /// <summary>
    /// 提交一个队列任务。<paramref name="restore"/> 与 <paramref name="start"/> 均在 UI 线程执行。
    /// </summary>
    public GenerationJob Enqueue(string title, string subtitle, Action restore, Func<Task> start,
        Func<(ImageSource? Thumbnail, string? FileName)>? resultProvider = null)
    {
        return _queue.Enqueue(new GenerationJobRequest
        {
            Title = title,
            Subtitle = subtitle,
            PluginId = _pluginId,
            IconGlyph = _iconGlyph,
            ResultProvider = resultProvider,
            Execute = ct => RunAsync(restore, start, ct)
        });
    }

    /// <summary>生成结束时（IsGenerating 回落为 false）由插件调用。</summary>
    public void NotifyFinished(bool success, bool cancelledByUser = false)
    {
        if (cancelledByUser) _currentCancelled = true;
        _current?.TrySetResult(success);
    }

    /// <summary>
    /// 插件视图被卸载 / 后端切换时调用：当前任务不会再有完成回调，主动结束等待以免整个生成队列永久卡住。
    /// </summary>
    public void Abort()
    {
        _currentCancelled = true;
        _current?.TrySetCanceled();
    }

    private async Task<bool?> RunAsync(Action restore, Func<Task> start, CancellationToken ct)
    {
        var completion = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        _currentCancelled = false;
        // 先注册取消回调再恢复快照：避免取消恰好发生在 restore / start 窗口内导致丢失
        using var registration = ct.Register(() =>
        {
            _currentCancelled = true;
            // 用户取消「生成中」的任务：调用插件原有的终止逻辑（中断后端采样）
            _ = RunOnUiAsync(_cancel);
            // 兜底：若插件 / 后端在 15 秒内没有回传完成事件（例如连接已断开），也要释放队列，
            // 避免后续所有任务被一个已取消的僵尸任务永久堵死。
            _ = Task.Delay(TimeSpan.FromSeconds(15)).ContinueWith(_ =>
            {
                if (ct.IsCancellationRequested && ReferenceEquals(_current, completion))
                    completion.TrySetCanceled();
            }, CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
        });

        await OnUiAsync(() =>
        {
            restore();
            _current = completion;
        }).ConfigureAwait(false);

        bool success;
        try
        {
            await RunOnUiAsync(start).ConfigureAwait(false);
            if (completion.Task.IsCompleted)
            {
                success = await completion.Task.ConfigureAwait(false);
            }
            else if (!_isGenerating())
            {
                // 参数校验未通过 / 提交失败：没有进入生成流程，也不会有完成回调
                return false;
            }
            else
            {
                success = await completion.Task.ConfigureAwait(false);
            }
        }
        finally
        {
            await OnUiAsync(() =>
            {
                if (ReferenceEquals(_current, completion)) _current = null;
            }).ConfigureAwait(false);
        }

        if (ct.IsCancellationRequested || _currentCancelled) return null;
        return success;
    }

    internal static Task OnUiAsync(Action action)
    {
        var dispatcher = Application.Current?.Dispatcher;
        if (dispatcher is null || dispatcher.CheckAccess())
        {
            action();
            return Task.CompletedTask;
        }
        return dispatcher.InvokeAsync(action).Task;
    }

    internal static Task RunOnUiAsync(Func<Task> action)
    {
        var dispatcher = Application.Current?.Dispatcher;
        if (dispatcher is null || dispatcher.CheckAccess()) return action();

        return dispatcher.InvokeAsync(async () =>
        {
            try { await action().ConfigureAwait(true); }
            catch { /* 取消时后端可能已断开，忽略 */ }
        }).Task.Unwrap();
    }
}
