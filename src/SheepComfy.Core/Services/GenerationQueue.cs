// ============================================================================
//  Lambee Art · 羊仔本地 AI 创作台
//  Copyright (c) 2026 Cooku Black (https://github.com/CookuBlack). All rights reserved.
//  Licensed under the Lambee Art Source-Available License 1.0 — output commercial use allowed; software resale prohibited.
//  Author fingerprint: LA-A4F8-FD57-6C8C  ·  CookuBlack  ·  Lambee Art
// ============================================================================
using System.Collections.ObjectModel;
using System.Windows.Media;
using SheepComfy.Core.Models;

namespace SheepComfy.Core.Services;

/// <summary>队列中单个生成任务的生命周期状态。</summary>
public enum GenerationJobState
{
    Pending,
    Running,
    Completed,
    Failed,
    Cancelled
}

/// <summary>提交到全局生成队列的任务描述。</summary>
public sealed class GenerationJobRequest
{
    /// <summary>任务标题（如「文生图 · 1024 × 1024」）。</summary>
    public required string Title { get; init; }

    /// <summary>副标题（提示词摘要等）。</summary>
    public string Subtitle { get; init; } = string.Empty;

    /// <summary>提交任务的插件 Id。</summary>
    public required string PluginId { get; init; }

    /// <summary>列表中展示的图标字形（Segoe MDL2 Assets）。</summary>
    public string IconGlyph { get; init; } = "\uE7C3";

    /// <summary>
    /// 执行本次生成：返回 true 表示成功，false 表示失败，null 表示被取消或未真正执行。
    /// 调用方负责把界面更新切回 UI 线程。
    /// </summary>
    public required Func<CancellationToken, Task<bool?>> Execute { get; init; }

    /// <summary>任务成功结束后提供结果缩略图与文件名，供队列列表展示。</summary>
    public Func<(ImageSource? Thumbnail, string? FileName)>? ResultProvider { get; init; }
}

/// <summary>
/// 队列中的一条生成任务。属性变化会通知界面（WPF 绑定会自动回到 UI 线程）。
/// </summary>
public sealed class GenerationJob : ViewModelBase
{
    // 任务结束后释放请求，避免已结束任务继续持有参数快照和参考图字节造成内存占用。
    private GenerationJobRequest? _request;
    private Func<(ImageSource? Thumbnail, string? FileName)>? _resultProvider;
    private CancellationTokenSource? _cts;
    private GenerationJobState _state = GenerationJobState.Pending;
    private string _errorMessage = string.Empty;
    private DateTime? _startedAt;
    private DateTime? _finishedAt;
    private ImageSource? _thumbnail;
    private string? _resultFileName;

    internal GenerationJob(GenerationJobRequest request)
    {
        _request = request;
        _resultProvider = request.ResultProvider;
        Title = request.Title;
        Subtitle = request.Subtitle;
        PluginId = request.PluginId;
        IconGlyph = request.IconGlyph;
        Id = Guid.NewGuid().ToString("N");
        CreatedAt = DateTime.Now;
    }

    public string Id { get; }
    public string Title { get; }
    public string Subtitle { get; }
    public string PluginId { get; }
    public string IconGlyph { get; }
    public DateTime CreatedAt { get; }

    public GenerationJobState State
    {
        get => _state;
        internal set
        {
            if (!SetProperty(ref _state, value)) return;
            OnPropertyChanged(nameof(IsPending));
            OnPropertyChanged(nameof(IsRunning));
            OnPropertyChanged(nameof(IsFinished));
            OnPropertyChanged(nameof(CanCancel));
            OnPropertyChanged(nameof(StateText));
            OnPropertyChanged(nameof(StateGlyph));
            OnPropertyChanged(nameof(CancelLabel));
            OnPropertyChanged(nameof(IsFailed));
            OnPropertyChanged(nameof(IsCompleted));
            OnPropertyChanged(nameof(IsCancelled));
            OnPropertyChanged(nameof(QueueSubText));
        }
    }

    public DateTime? StartedAt
    {
        get => _startedAt;
        internal set
        {
            if (SetProperty(ref _startedAt, value))
            {
                OnPropertyChanged(nameof(DurationText));
                OnPropertyChanged(nameof(QueueSubText));
            }
        }
    }

    public DateTime? FinishedAt
    {
        get => _finishedAt;
        internal set
        {
            if (SetProperty(ref _finishedAt, value))
            {
                OnPropertyChanged(nameof(DurationText));
                OnPropertyChanged(nameof(QueueSubText));
            }
        }
    }

    /// <summary>失败原因（仅失败态有值）。</summary>
    public string ErrorMessage
    {
        get => _errorMessage;
        internal set
        {
            if (SetProperty(ref _errorMessage, value ?? string.Empty))
                OnPropertyChanged(nameof(DetailText));
        }
    }

    public bool IsPending => State == GenerationJobState.Pending;
    public bool IsRunning => State == GenerationJobState.Running;
    public bool IsCompleted => State == GenerationJobState.Completed;
    public bool IsFailed => State == GenerationJobState.Failed;
    public bool IsCancelled => State == GenerationJobState.Cancelled;
    public bool IsFinished => State is GenerationJobState.Completed or GenerationJobState.Failed or GenerationJobState.Cancelled;
    public bool CanCancel => !IsFinished;

    public string StateText => State switch
    {
        GenerationJobState.Pending => "等待中",
        GenerationJobState.Running => "生成中",
        GenerationJobState.Completed => "已完成",
        GenerationJobState.Failed => "失败",
        _ => "已取消"
    };

    public string StateGlyph => State switch
    {
        GenerationJobState.Pending => "\uE823",   // 时钟
        GenerationJobState.Running => "\uE895",   // 同步中（旋转）
        GenerationJobState.Completed => "\uE73E", // 对勾
        GenerationJobState.Failed => "\uE783",    // 错误
        _ => "\uE711"                             // 关闭
    };

    /// <summary>取消按钮文案：等待中显示「取消」，生成中显示「终止」。</summary>
    public string CancelLabel => IsRunning ? "终止" : "取消";

    public string QueuePositionText => IsPending ? $"队列第 {_position} 位" : string.Empty;

    private int _position;
    /// <summary>在等待队列中的序号（从 1 开始，由队列服务更新）。</summary>
    public int Position
    {
        get => _position;
        internal set
        {
            if (SetProperty(ref _position, value))
            {
                OnPropertyChanged(nameof(QueuePositionText));
                OnPropertyChanged(nameof(QueueSubText));
            }
        }
    }

    /// <summary>列表第二行的摘要：提示词 / 队列位置 / 失败原因。</summary>
    public string DetailText
    {
        get
        {
            if (IsFailed && !string.IsNullOrWhiteSpace(_errorMessage)) return _errorMessage;
            if (IsPending && _position > 0) return $"等待中 · 队列第 {_position} 位";
            return string.IsNullOrWhiteSpace(Subtitle) ? " " : Subtitle;
        }
    }

    public string DurationText
    {
        get
        {
            if (_startedAt is null || _finishedAt is null) return string.Empty;
            var seconds = Math.Max(0, (_finishedAt.Value - _startedAt.Value).TotalSeconds);
            return seconds < 60 ? $"{seconds:F1}s" : $"{(int)seconds / 60}m{(int)seconds % 60}s";
        }
    }

    public string TimeText => CreatedAt.ToString("HH:mm");

    public string DateGroupText
    {
        get
        {
            var today = DateTime.Today;
            if (CreatedAt.Date == today) return "今天";
            if (CreatedAt.Date == today.AddDays(-1)) return "昨天";
            return CreatedAt.ToString("M月d日");
        }
    }

    /// <summary>结果缩略图（成功完成后由插件提供）。</summary>
    public ImageSource? Thumbnail
    {
        get => _thumbnail;
        private set
        {
            if (ReferenceEquals(_thumbnail, value)) return;
            _thumbnail = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(HasThumbnail));
        }
    }

    public bool HasThumbnail => _thumbnail is not null;

    /// <summary>实际输出文件名；任务尚未完成时回退为任务标题。</summary>
    public string DisplayTitle => string.IsNullOrWhiteSpace(_resultFileName) ? Title : _resultFileName!;

    public string ResultFileName => _resultFileName ?? string.Empty;

    /// <summary>队列行副标题：已结束显示耗时与时间，进行中显示状态。</summary>
    public string QueueSubText
    {
        get
        {
            if (IsRunning) return "生成中";
            if (IsPending) return _position > 0 ? $"等待中 · 队列第 {_position} 位" : "等待中";
            if (IsCompleted && !string.IsNullOrWhiteSpace(DurationText)) return $"{DurationText} · {TimeText}";
            if (IsFailed || IsCancelled) return $"{StateText} · {TimeText}";
            return TimeText;
        }
    }

    public string ElapsedText
    {
        get
        {
            if (_startedAt is null) return "0s";
            var end = _finishedAt ?? DateTime.Now;
            var seconds = Math.Max(0, (end - _startedAt.Value).TotalSeconds);
            return seconds < 60 ? $"{seconds:F1}s" : $"{(int)seconds / 60}m{(int)seconds % 60}s";
        }
    }

    internal void CaptureResult()
    {
        var provider = _resultProvider;
        if (provider is null) return;
        try
        {
            var (thumbnail, fileName) = provider();
            if (thumbnail is not null) Thumbnail = thumbnail;
            if (!string.IsNullOrWhiteSpace(fileName))
            {
                _resultFileName = fileName;
                OnPropertyChanged(nameof(ResultFileName));
                OnPropertyChanged(nameof(DisplayTitle));
            }
        }
        catch
        {
            // 缩略图获取失败不影响队列状态
        }
    }

    internal Func<CancellationToken, Task<bool?>> Execute =>
        (_request ?? throw new InvalidOperationException("任务执行上下文已释放")).Execute;

    internal void SetCancellation(CancellationTokenSource cts) => _cts = cts;

    internal void DetachCancellation()
    {
        var cts = _cts;
        _cts = null;
        cts?.Dispose();
    }

    /// <summary>清空请求引用，释放入队闭包中的参数快照、图片字节等对象。</summary>
    internal void ReleaseExecution()
    {
        _request = null;
        _resultProvider = null;
        DetachCancellation();
    }

    internal void RequestCancel()
    {
        try { _cts?.Cancel(); }
        catch (ObjectDisposedException) { /* 任务刚好结束 */ }
    }
}

/// <summary>全局串行生成队列：所有插件的生成任务排队执行，支持取消排队中或正在运行的任务。</summary>
public interface IGenerationQueue
{
    /// <summary>当前队列快照（按提交先后排序）。</summary>
    IReadOnlyList<GenerationJob> Jobs { get; }

    /// <summary>等待中的任务数。</summary>
    int PendingCount { get; }

    /// <summary>尚未结束的任务数（等待 + 进行中）。</summary>
    int ActiveCount { get; }

    /// <summary>队列内容或状态变化时触发（可能来自后台线程，界面侧需自行切回 UI 线程）。</summary>
    event EventHandler? Changed;

    GenerationJob Enqueue(GenerationJobRequest request);

    /// <summary>取消指定任务：等待中的直接移出队列，进行中的请求中断。</summary>
    bool Cancel(string jobId);

    /// <summary>清除所有已结束的任务。</summary>
    void ClearFinished();
}

public sealed class GenerationQueue : IGenerationQueue, IDisposable
{
    /// <summary>已结束任务最多保留条数，避免长时间运行内存无限增长。</summary>
    private const int MaxFinishedKept = 40;

    private readonly object _gate = new();
    private readonly List<GenerationJob> _jobs = new();
    private readonly Queue<GenerationJob> _pending = new();
    private readonly SemaphoreSlim _signal = new(0);
    private readonly CancellationTokenSource _shutdown = new();
    private Task? _worker;
    private bool _disposed;

    public event EventHandler? Changed;

    public IReadOnlyList<GenerationJob> Jobs
    {
        get { lock (_gate) return _jobs.ToArray(); }
    }

    public int PendingCount
    {
        get { lock (_gate) return _pending.Count(j => j.State == GenerationJobState.Pending); }
    }

    public int ActiveCount
    {
        get
        {
            lock (_gate)
            {
                var running = 0;
                foreach (var job in _jobs)
                {
                    if (job.State == GenerationJobState.Running) running++;
                    else if (job.State == GenerationJobState.Pending) running++;
                }
                return running;
            }
        }
    }

    public GenerationJob Enqueue(GenerationJobRequest request)
    {
        var job = new GenerationJob(request);
        lock (_gate)
        {
            if (_disposed) throw new ObjectDisposedException(nameof(GenerationQueue));
            _jobs.Add(job);
            _pending.Enqueue(job);
            if (_worker is null || _worker.IsCompleted)
                _worker = Task.Run(WorkerLoop);
        }
        UpdatePositions();
        _signal.Release();
        RaiseChanged();
        return job;
    }

    public bool Cancel(string jobId)
    {
        GenerationJob? job;
        bool cancelledPending = false;
        bool cancelRunning = false;
        lock (_gate)
        {
            job = _jobs.FirstOrDefault(j => j.Id == jobId);
            if (job is null || job.IsFinished) return false;

            if (job.State == GenerationJobState.Pending)
            {
                // 与 WorkerLoop 的出队状态切换共用同一把锁，避免“刚出队还没开始就被取消”的竞态。
                job.FinishedAt = DateTime.Now;
                job.Position = 0;
                job.State = GenerationJobState.Cancelled;
                job.ReleaseExecution();
                UpdatePositionsLocked();
                TrimFinishedLocked();
                cancelledPending = true;
            }
            else if (job.State == GenerationJobState.Running)
            {
                cancelRunning = true;
            }
        }

        if (cancelRunning)
        {
            // 进行中：通知插件中断（队列桥接通过取消令牌调用插件的终止逻辑）
            job!.RequestCancel();
        }
        if (cancelledPending || cancelRunning) RaiseChanged();
        return cancelledPending || cancelRunning;
    }

    public void ClearFinished()
    {
        bool changed;
        lock (_gate)
        {
            changed = _jobs.RemoveAll(j => j.IsFinished) > 0;
            // 一并清理等待队列里已经取消的引用；残留的信号由工作循环自然跳过。
            if (_pending.Any(j => j.IsFinished))
            {
                var alive = _pending.Where(j => !j.IsFinished).ToArray();
                _pending.Clear();
                foreach (var item in alive) _pending.Enqueue(item);
            }
        }
        if (changed) RaiseChanged();
    }

    private async Task WorkerLoop()
    {
        while (!_shutdown.IsCancellationRequested)
        {
            try
            {
                await _signal.WaitAsync(_shutdown.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch (ObjectDisposedException)
            {
                break;
            }

            GenerationJob? job = null;
            CancellationTokenSource? cts = null;

            // 出队、创建取消源、置为 Running 必须在同一把锁内完成：
            // 否则用户刚取消等待任务，工作线程仍可能按旧状态把它执行掉；或 Running 后 cancel 找不到取消源。
            lock (_gate)
            {
                while (_pending.Count > 0)
                {
                    var candidate = _pending.Dequeue();
                    if (candidate.State != GenerationJobState.Pending) continue;
                    if (_shutdown.IsCancellationRequested)
                    {
                        candidate.FinishedAt = DateTime.Now;
                        candidate.Position = 0;
                        candidate.State = GenerationJobState.Cancelled;
                        candidate.ReleaseExecution();
                        continue;
                    }
                    cts = CancellationTokenSource.CreateLinkedTokenSource(_shutdown.Token);
                    candidate.SetCancellation(cts);
                    candidate.StartedAt = DateTime.Now;
                    candidate.State = GenerationJobState.Running;
                    job = candidate;
                    break;
                }
                UpdatePositionsLocked();
            }

            RaiseChanged();
            if (job is null || cts is null) continue;

            bool? result;
            string? error = null;
            try
            {
                result = await job.Execute(cts.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                result = null;
            }
            catch (Exception ex)
            {
                result = false;
                error = ex.Message;
            }

            var cancelled = cts.IsCancellationRequested;
            job.FinishedAt = DateTime.Now;
            if (result == true && !cancelled) job.CaptureResult();
            job.ReleaseExecution();

            if (cancelled && result != true)
                job.State = GenerationJobState.Cancelled;
            else if (result == true)
                job.State = GenerationJobState.Completed;
            else if (result is null)
                job.State = GenerationJobState.Cancelled;
            else
            {
                job.ErrorMessage = string.IsNullOrWhiteSpace(error) ? "生成失败" : error;
                job.State = GenerationJobState.Failed;
            }

            TrimFinished();
            UpdatePositions();
            RaiseChanged();

            // 队列被取消的任务仍保留一个信号，循环继续时会自然跳过
        }
    }

    /// <summary>刷新等待中任务在队列里的位置序号（调用方需持有 _gate）。</summary>
    private void UpdatePositionsLocked()
    {
        var index = 0;
        foreach (var job in _jobs)
        {
            if (job.State == GenerationJobState.Pending) job.Position = ++index;
            else job.Position = 0;
        }
    }

    /// <summary>刷新等待中任务在队列里的位置序号。</summary>
    private void UpdatePositions()
    {
        lock (_gate) UpdatePositionsLocked();
    }

    /// <summary>只保留最近若干条已结束任务（调用方需持有 _gate 或接受稍后淘汰）。</summary>
    private void TrimFinished()
    {
        lock (_gate) TrimFinishedLocked();
    }

    private void TrimFinishedLocked()
    {
        var finished = 0;
        for (var i = _jobs.Count - 1; i >= 0; i--)
        {
            if (!_jobs[i].IsFinished) continue;
            finished++;
            if (finished > MaxFinishedKept) _jobs.RemoveAt(i);
        }
    }

    private void RaiseChanged() => Changed?.Invoke(this, EventArgs.Empty);

    public void Dispose()
    {
        Task? worker;
        lock (_gate)
        {
            if (_disposed) return;
            _disposed = true;
            worker = _worker;
        }

        try { _shutdown.Cancel(); } catch { }
        foreach (var job in Jobs)
        {
            if (job.State == GenerationJobState.Running) job.RequestCancel();
        }

        // 工作循环仍在运行时不能立刻释放信号量与取消源，否则后台线程访问会抛 ObjectDisposedException；
        // 等它真正退出后再收尾，正常退出路径下这一步会立即完成。
        if (worker is null || worker.IsCompleted)
        {
            _signal.Dispose();
            _shutdown.Dispose();
        }
        else
        {
            _ = worker.ContinueWith(_ =>
            {
                try { _signal.Dispose(); } catch { }
                try { _shutdown.Dispose(); } catch { }
            }, CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
        }
    }
}
