// ============================================================================
//  Lambee Art · 羊仔本地 AI 创作台
//  Copyright (c) 2026 Cooku Black (https://github.com/CookuBlack). All rights reserved.
//  Licensed under the Lambee Art Source-Available License 1.0 — output commercial use allowed; software resale prohibited.
//  Author fingerprint: LA-F91E-C734-A629  ·  CookuBlack  ·  Lambee Art
// ============================================================================
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Windows;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Threading;
using SheepComfy.Core.Models;
using SheepComfy.App.Services;
using SheepComfy.Core.Services;

namespace SheepComfy.App.ViewModels;

/// <summary>
/// 标题栏生成队列面板的视图模型：镜像全局队列的实时状态，
/// 提供取消等待任务 / 终止生成中任务 / 清理已结束任务等操作，
/// 并支持在「下拉面板」与「竖向悬浮条」两种展示模式之间切换。
/// </summary>
public sealed class QueueViewModel : ViewModelBase
{
    private readonly GenerationQueue _queue;
    private readonly AppServices _services;
    private readonly DispatcherTimer _elapsedTimer;
    private bool _isFloatingBarMode;
    private int _refreshQueued;
    private string _filter = "all";
    private bool _sortNewestFirst = true;

    public ObservableCollection<GenerationJob> Jobs { get; } = new();

    /// <summary>带筛选与日期分组的队列视图，供任务列表面板直接绑定。</summary>
    public ICollectionView JobsView { get; }

    public QueueViewModel(AppServices services)
    {
        _services = services;
        _queue = services.Queue;
        // 队列入口固定为右侧常驻悬浮条：即使旧配置里保存过 QueueFloatingBar=false，也不再隐藏队列入口
        _isFloatingBarMode = true;
        JobsView = CollectionViewSource.GetDefaultView(Jobs);
        JobsView.Filter = o => o is GenerationJob job && FilterJob(job);
        JobsView.GroupDescriptions.Add(new PropertyGroupDescription(nameof(GenerationJob.DateGroupText)));
        _elapsedTimer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(500) };
        _elapsedTimer.Tick += (_, _) =>
        {
            OnPropertyChanged(nameof(FloatingPrimaryText));
            OnPropertyChanged(nameof(FloatingSecondaryText));
        };
        CancelJobCommand = new RelayCommand(o =>
        {
            if (o is GenerationJob job) _queue.Cancel(job.Id);
        });
        ClearFinishedCommand = new RelayCommand(_ => _queue.ClearFinished(), _ => HasFinished);
        SetFilterCommand = new RelayCommand(o =>
        {
            SelectedFilter = o as string ?? "all";
        });
        ToggleSortCommand = new RelayCommand(_ => SortNewestFirst = !SortNewestFirst);

        _queue.Changed += (_, _) => ScheduleRefresh();
        _services.Language.LanguageChanged += (_, _) =>
        {
            OnPropertyChanged(nameof(FloatingPrimaryText));
            OnPropertyChanged(nameof(FloatingSecondaryText));
        };
        Refresh();
    }

    public bool HasJobs => Jobs.Count > 0;
    public bool IsEmpty => Jobs.Count == 0;
    public bool HasVisibleJobs => JobsView.Cast<object>().Any();
    public bool IsFilterEmpty => Jobs.Count > 0 && !HasVisibleJobs;
    public int AllCount => Jobs.Count;
    public int CompletedCount => Jobs.Count(j => j.IsCompleted);
    public int FailedCount => Jobs.Count(j => j.IsFailed);

    public string SelectedFilter
    {
        get => _filter;
        set
        {
            var normalized = value is "completed" or "failed" ? value : "all";
            if (!SetProperty(ref _filter, normalized)) return;
            OnPropertyChanged(nameof(IsAllFilter));
            OnPropertyChanged(nameof(IsCompletedFilter));
            OnPropertyChanged(nameof(IsFailedFilter));
            ApplyView();
        }
    }

    public bool IsAllFilter => _filter == "all";
    public bool IsCompletedFilter => _filter == "completed";
    public bool IsFailedFilter => _filter == "failed";

    public bool SortNewestFirst
    {
        get => _sortNewestFirst;
        set
        {
            if (!SetProperty(ref _sortNewestFirst, value)) return;
            Refresh();
        }
    }

    public string SortToolTip => _sortNewestFirst ? "当前：最新完成在前 · 点击切换" : "当前：最早完成在前 · 点击切换";
    public bool HasFinished => Jobs.Any(j => j.IsFinished);
    public bool HasActive => Jobs.Any(j => !j.IsFinished);
    public bool HasRunning => Jobs.Any(j => j.IsRunning);

    public int ActiveCount => Jobs.Count(j => !j.IsFinished);
    public int RunningCount => Jobs.Count(j => j.IsRunning);
    public int PendingCount => Jobs.Count(j => j.IsPending);

    // ===== 展示模式：下拉面板 / 竖向悬浮条 =====

    /// <summary>是否使用竖向悬浮条展示（开启后常驻显示：空闲时也保留入口，点击可展开完整队列）。</summary>
    public bool IsFloatingBarMode
    {
        get => _isFloatingBarMode;
        set
        {
            if (!SetProperty(ref _isFloatingBarMode, value)) return;
            OnPropertyChanged(nameof(FloatingBarVisible));
            var settings = _services.Settings;
            if (settings.Current.QueueFloatingBar == value) return;
            settings.Current.QueueFloatingBar = value;
            settings.SaveQuiet();
        }
    }

    /// <summary>竖向悬浮条始终常驻显示（空闲时也保留队列入口），不再受旧配置隐藏。</summary>
    public bool FloatingBarVisible => true;

    /// <summary>悬浮条主文字：生成中显示已用时间，否则显示等待状态。</summary>
    public string FloatingPrimaryText
    {
        get
        {
            var running = Jobs.FirstOrDefault(j => j.IsRunning);
            if (running is not null)
            {
                var started = running.StartedAt ?? DateTime.Now;
                var elapsed = DateTime.Now - started;
                if (elapsed < TimeSpan.Zero) elapsed = TimeSpan.Zero;
                return elapsed.TotalHours >= 1
                    ? $"{(int)elapsed.TotalHours}:{elapsed.Minutes:00}:{elapsed.Seconds:00}"
                    : $"{elapsed.Minutes:00}:{elapsed.Seconds:00}";
            }
            return PendingCount > 0 ? Loc.T("等待") : Loc.T("空闲");
        }
    }

    public string FloatingSecondaryText
    {
        get
        {
            if (RunningCount > 0) return PendingCount > 0 ? Loc.F("再等 {0}", PendingCount) : Loc.T("生成中");
            return PendingCount > 0 ? Loc.F("{0} 个等待", PendingCount) : Loc.T("生成队列");
        }
    }

    /// <summary>标题栏按钮角标：未完成任务数（超过 99 显示 99+）。</summary>
    public string ActiveBadgeText => ActiveCount > 99 ? "99+" : ActiveCount.ToString();

    public string SummaryText
    {
        get
        {
            if (Jobs.Count == 0) return "队列为空";
            var running = RunningCount;
            var pending = PendingCount;
            var finished = Jobs.Count - running - pending;
            var parts = new List<string>();
            if (running > 0) parts.Add($"进行中 {running}");
            if (pending > 0) parts.Add($"等待 {pending}");
            if (finished > 0) parts.Add($"已结束 {finished}");
            return string.Join(" · ", parts);
        }
    }

    public ICommand CancelJobCommand { get; }
    public ICommand ClearFinishedCommand { get; }
    public ICommand SetFilterCommand { get; }
    public ICommand ToggleSortCommand { get; }

    private bool FilterJob(GenerationJob job) => _filter switch
    {
        "completed" => job.IsCompleted,
        "failed" => job.IsFailed,
        _ => true
    };

    private void ApplyView()
    {
        JobsView.Refresh();
        OnPropertyChanged(nameof(HasVisibleJobs));
        OnPropertyChanged(nameof(IsFilterEmpty));
    }

    /// <summary>队列变化可能来自后台线程：合并短时间内的多次通知，统一在 UI 线程刷新。</summary>
    private void ScheduleRefresh()
    {
        if (Interlocked.Exchange(ref _refreshQueued, 1) == 1) return;
        var dispatcher = Application.Current?.Dispatcher;
        if (dispatcher is null)
        {
            Interlocked.Exchange(ref _refreshQueued, 0);
            return;
        }
        dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Background, new Action(() =>
        {
            Interlocked.Exchange(ref _refreshQueued, 0);
            Refresh();
        }));
    }

    private void Refresh()
    {
        var dispatcher = Application.Current?.Dispatcher;
        if (dispatcher is not null && !dispatcher.CheckAccess())
        {
            dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Background, new Action(Refresh));
            return;
        }

        // 排序：生成中 → 等待中（按队列位置）→ 已结束（最近结束的在前）
        var ordered = _queue.Jobs
            .OrderBy(j => j.State switch
            {
                GenerationJobState.Running => 0,
                GenerationJobState.Pending => 1,
                _ => 2
            })
            .ThenBy(j => j.IsFinished
                ? (SortNewestFirst ? -(j.FinishedAt ?? j.CreatedAt).Ticks : (j.FinishedAt ?? j.CreatedAt).Ticks)
                : j.CreatedAt.Ticks)
            .ToList();

        // 仅在顺序或成员变化时重建集合，避免每次属性刷新都让列表闪烁
        if (!Jobs.SequenceEqual(ordered))
        {
            Jobs.Clear();
            foreach (var job in ordered) Jobs.Add(job);
        }
        ApplyView();

        // 队列服务内部任务本身会发属性变更通知；这里只需保证列表结构与汇总文案同步
        OnPropertyChanged(nameof(HasJobs));
        OnPropertyChanged(nameof(IsEmpty));
        OnPropertyChanged(nameof(AllCount));
        OnPropertyChanged(nameof(CompletedCount));
        OnPropertyChanged(nameof(FailedCount));
        OnPropertyChanged(nameof(SortToolTip));
        OnPropertyChanged(nameof(HasFinished));
        OnPropertyChanged(nameof(HasActive));
        OnPropertyChanged(nameof(HasRunning));
        OnPropertyChanged(nameof(ActiveCount));
        OnPropertyChanged(nameof(RunningCount));
        OnPropertyChanged(nameof(PendingCount));
        OnPropertyChanged(nameof(ActiveBadgeText));
        OnPropertyChanged(nameof(SummaryText));
        OnPropertyChanged(nameof(FloatingBarVisible));
        OnPropertyChanged(nameof(FloatingPrimaryText));
        OnPropertyChanged(nameof(FloatingSecondaryText));
        SyncElapsedTimer();
        (ClearFinishedCommand as RelayCommand)?.RaiseCanExecuteChanged();
    }

    private void SyncElapsedTimer()
    {
        var shouldRun = RunningCount > 0;
        if (shouldRun && !_elapsedTimer.IsEnabled) _elapsedTimer.Start();
        else if (!shouldRun && _elapsedTimer.IsEnabled) _elapsedTimer.Stop();
    }
}
