// ============================================================================
//  Lambee Art · 羊仔本地 AI 创作台
//  Copyright (c) 2026 Cooku Black (https://github.com/CookuBlack). All rights reserved.
//  Licensed under the Lambee Art Source-Available License 1.0 — output commercial use allowed; software resale prohibited.
//  Author fingerprint: LA-4381-8D1F-B404  ·  CookuBlack  ·  Lambee Art
// ============================================================================
using System.Windows;
using System.Windows.Input;
using System.Windows.Threading;
using SheepComfy.App.Services;
using SheepComfy.Core.ComfyUI;
using SheepComfy.Core.Models;

namespace SheepComfy.App.ViewModels;

/// <summary>
/// 右下角资源监视悬浮窗：实时显示 CPU / 内存 / GPU / 显存占用，
/// 并提供安全的 ComfyUI 模型卸载与显存缓存释放（只调用官方 /free 接口，不结束进程、不清系统内存）。
/// </summary>
public sealed class ResourceMonitorViewModel : ViewModelBase, IDisposable
{
    private readonly AppServices _services;
    private readonly Action<string> _toast;
    private readonly SystemResourceSampler _sampler = new();
    private CancellationTokenSource? _cts;
    private Task? _pollTask;
    private int _started;
    private int _busy;

    private bool _isExpanded;
    private bool _isBusy;
    private double _cpuPercent;
    private double _ramPercent;
    private double _gpuPercent;
    private double _vramPercent;
    private string _ramDetail = "读取中…";
    private string _gpuText = "—";
    private string _gpuModel = "正在检测 GPU…";
    private string _gpuSummary = "—";
    private string _vramDetail = "读取中…";

    private CpuRamSample _lastCpuRam;
    private GpuSample? _lastGpu;
    private ComfyMemoryStats? _lastComfy;

    public ResourceMonitorViewModel(AppServices services, Action<string> toast)
    {
        _services = services;
        _toast = toast;

        ToggleCommand = new RelayCommand(_ => IsExpanded = !IsExpanded);
        UnloadModelsCommand = new RelayCommand(_ => _ = ReleaseAsync(freeMemory: false), _ => CanFree);
        FreeMemoryCommand = new RelayCommand(_ => _ = ReleaseAsync(freeMemory: true), _ => CanFree);

        _services.BackendChanged += OnBackendChanged;
        if (Application.Current is not null)
            Application.Current.Exit += OnAppExit;

        var settings = _services.Settings.Current;
        _ballOffsetX = settings.ResourceBallOffsetX;
        _ballOffsetY = settings.ResourceBallOffsetY;
        _isMonitorVisible = settings.ShowResourceMonitor;
    }

    // ===== 显示开关 =====

    private bool _isMonitorVisible;

    /// <summary>是否显示资源监视悬浮球（设置页开关）；关闭时隐藏悬浮球并停止后台采样。</summary>
    public bool IsMonitorVisible
    {
        get => _isMonitorVisible;
        set
        {
            if (!SetProperty(ref _isMonitorVisible, value)) return;
            var settings = _services.Settings.Current;
            if (settings.ShowResourceMonitor != value)
            {
                settings.ShowResourceMonitor = value;
                // 只落盘，不触发全局 SettingsChanged，避免插件跟着重载
                _services.Settings.SaveQuiet();
            }
            if (value)
            {
                StartPolling();
            }
            else
            {
                IsExpanded = false;
                StopPolling();
            }
            VisibilityChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    /// <summary>显示开关变化：主窗口据此创建 / 关闭全局悬浮球窗口。</summary>
    public event EventHandler? VisibilityChanged;

    // ===== 悬浮球位置 =====

    private double _ballOffsetX;
    private double _ballOffsetY;

    public double BallOffsetX => _ballOffsetX;
    public double BallOffsetY => _ballOffsetY;

    /// <summary>记住悬浮球相对默认右下角位置的拖动偏移，重启后仍停留在用户放好的位置。</summary>
    public void SaveBallOffset(double x, double y)
    {
        _ballOffsetX = x;
        _ballOffsetY = y;
        var settings = _services.Settings.Current;
        if (Math.Abs(settings.ResourceBallOffsetX - x) < 0.5 && Math.Abs(settings.ResourceBallOffsetY - y) < 0.5)
            return;
        settings.ResourceBallOffsetX = x;
        settings.ResourceBallOffsetY = y;
        _services.Settings.SaveQuiet();
    }

    // ===== 悬浮窗状态 =====

    public bool IsExpanded
    {
        get => _isExpanded;
        set
        {
            if (!SetProperty(ref _isExpanded, value)) return;
            OnPropertyChanged(nameof(IsCollapsed));
            OnPropertyChanged(nameof(ToggleGlyph));
            OnPropertyChanged(nameof(ToggleTooltip));
        }
    }

    public bool IsCollapsed => !_isExpanded;
    public string ToggleGlyph => _isExpanded ? "\uE70D" : "\uE70E";
    public string ToggleTooltip => _isExpanded ? "收起资源监视" : "展开资源监视";

    public bool IsMock => _services.ComfyClient.IsMock;

    public string SafetyHint => IsMock
        ? "演示模式下不会占用真实显存，连接真实 ComfyUI 后可释放模型与显存。"
        : "仅调用 ComfyUI 官方 /free 释放它自己的模型与缓存，不结束进程、不清系统内存。";

    public bool IsBusy
    {
        get => _isBusy;
        private set
        {
            if (!SetProperty(ref _isBusy, value)) return;
            RaiseFreeStateChanged();
        }
    }

    public bool CanFree => !_isBusy && !IsMock;

    // ===== 实时指标 =====

    public double CpuPercent
    {
        get => _cpuPercent;
        private set
        {
            if (Math.Abs(_cpuPercent - value) < 0.05) return;
            _cpuPercent = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(CpuText));
            OnPropertyChanged(nameof(ChipTooltip));
        }
    }

    public string ChipTooltip => $"CPU {CpuText} · 内存 {RamText} · GPU {GpuText}\n点击展开资源监视 · 按住可拖动位置";

    public string CpuText => $"{_cpuPercent:0}%";

    public double RamPercent
    {
        get => _ramPercent;
        private set
        {
            if (Math.Abs(_ramPercent - value) < 0.05) return;
            _ramPercent = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(RamText));
            OnPropertyChanged(nameof(ChipTooltip));
        }
    }

    public string RamText => $"{_ramPercent:0}%";

    public string RamDetail
    {
        get => _ramDetail;
        private set => SetProperty(ref _ramDetail, value);
    }

    public double GpuPercent
    {
        get => _gpuPercent;
        private set
        {
            if (Math.Abs(_gpuPercent - value) < 0.05) return;
            _gpuPercent = value;
            OnPropertyChanged();
        }
    }

    public string GpuText
    {
        get => _gpuText;
        private set
        {
            if (!SetProperty(ref _gpuText, value)) return;
            OnPropertyChanged(nameof(ChipTooltip));
        }
    }

    /// <summary>GPU 完整型号（面板底部单行显示，悬停可看全称）。</summary>
    public string GpuModel
    {
        get => _gpuModel;
        private set => SetProperty(ref _gpuModel, value);
    }

    /// <summary>GPU 卡片副信息：温度或实时利用率，避免长型号挤占 2×2 指标卡。</summary>
    public string GpuSummary
    {
        get => _gpuSummary;
        private set => SetProperty(ref _gpuSummary, value);
    }

    public double VramPercent
    {
        get => _vramPercent;
        private set
        {
            if (Math.Abs(_vramPercent - value) < 0.05) return;
            _vramPercent = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(VramText));
        }
    }

    public string VramText => _vramPercent > 0 || _vramAvailable ? $"{_vramPercent:0}%" : "—";

    private bool _vramAvailable;
    public string VramDetail
    {
        get => _vramDetail;
        private set => SetProperty(ref _vramDetail, value);
    }

    // ===== 命令 =====

    public ICommand ToggleCommand { get; }
    public ICommand UnloadModelsCommand { get; }
    public ICommand FreeMemoryCommand { get; }

    // ===== 采样循环 =====

    /// <summary>在主窗口显示后调用；只启动一次，轮询完全在后台线程执行。</summary>
    public void Start()
    {
        if (Interlocked.Exchange(ref _started, 1) == 1) return;
        // 用户关闭了资源监视时不启动后台采样，之后在设置中重新开启时再启动
        if (!_isMonitorVisible) return;
        StartPolling();
    }

    private void StartPolling()
    {
        if (Volatile.Read(ref _started) == 0) return;
        if (_pollTask is { IsCompleted: false }) return;
        var cts = new CancellationTokenSource();
        _cts = cts;
        _pollTask = Task.Run(() => PollLoopAsync(cts.Token));
    }

    private void StopPolling()
    {
        // 只取消不立即 Dispose：采样循环仍持有其 Token，提前释放会产生 ObjectDisposedException 日志
        try { _cts?.Cancel(); } catch { }
        _cts = null;
        _pollTask = null;
    }

    private async Task PollLoopAsync(CancellationToken ct)
    {
        try
        {
            // 先建立一次 CPU 时间基准，随后每次循环采样都是真实区间占用
            _sampler.SampleCpuRam();
            await Task.Delay(500, ct).ConfigureAwait(false);

            var tick = 0;
            while (!ct.IsCancellationRequested)
            {
                var cpuRam = _sampler.SampleCpuRam();

                if (tick % 5 == 0)
                {
                    try { _lastGpu = await _sampler.SampleNvidiaGpuAsync(ct).ConfigureAwait(false); }
                    catch (OperationCanceledException) { throw; }
                    catch { _lastGpu = null; }

                    if (!_services.ComfyClient.IsMock)
                    {
                        try { _lastComfy = await _services.ComfyClient.GetMemoryStatsAsync(ct).ConfigureAwait(false); }
                        catch (OperationCanceledException) { throw; }
                        catch { _lastComfy = null; }
                    }
                    else
                    {
                        _lastComfy = null;
                    }
                }

                _lastCpuRam = cpuRam;
                PostToUi(() => ApplySnapshot(_lastCpuRam, _lastGpu, _lastComfy));

                tick++;
                await Task.Delay(1000, ct).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException)
        {
            // 正常停止
        }
        catch (Exception ex)
        {
            AppLog.Write("资源监视采样循环异常", ex);
        }
    }

    private static void PostToUi(Action action)
    {
        var dispatcher = Application.Current?.Dispatcher;
        if (dispatcher is null || dispatcher.HasShutdownStarted || dispatcher.HasShutdownFinished) return;
        if (dispatcher.CheckAccess()) action();
        else dispatcher.BeginInvoke(DispatcherPriority.Background, action);
    }

    private void ApplySnapshot(CpuRamSample cpuRam, GpuSample? gpu, ComfyMemoryStats? comfy)
    {
        CpuPercent = cpuRam.CpuPercent;
        RamPercent = cpuRam.RamPercent;
        if (cpuRam.RamTotalBytes > 0)
            RamDetail = $"{FormatGb(cpuRam.RamUsedBytes)} / {FormatGb(cpuRam.RamTotalBytes)} GB";

        var util = gpu?.UtilizationPercent;
        GpuPercent = util ?? 0;
        GpuText = util.HasValue ? $"{util.Value:0}%" : "—";

        var vramTotal = gpu?.TotalBytes ?? 0;
        var vramUsed = gpu?.UsedBytes ?? 0;
        if (vramTotal <= 0 && comfy is { VramTotalBytes: > 0 })
        {
            vramTotal = comfy.VramTotalBytes;
            vramUsed = Math.Max(0, comfy.VramTotalBytes - comfy.VramFreeBytes);
        }
        _vramAvailable = vramTotal > 0;
        VramPercent = vramTotal > 0 ? Math.Clamp((double)vramUsed / vramTotal * 100.0, 0, 100) : 0;
        VramDetail = vramTotal > 0
            ? $"{FormatGb(vramUsed)} / {FormatGb(vramTotal)} GB"
            : "未检测到显存数据";
        OnPropertyChanged(nameof(VramText));

        var name = !string.IsNullOrWhiteSpace(gpu?.Name) ? gpu!.Name : comfy?.DeviceName;
        if (!string.IsNullOrWhiteSpace(name))
        {
            GpuModel = name!;
            GpuSummary = gpu?.TemperatureC is double t
                ? $"{t:0}°C · 实时温度"
                : util.HasValue ? "实时利用率" : "运行正常";
        }
        else
        {
            GpuModel = "未检测到 GPU 设备";
            GpuSummary = "—";
        }
    }

    // ===== 安全释放 =====

    private async Task ReleaseAsync(bool freeMemory)
    {
        if (IsMock)
        {
            _toast("当前为演示模式，没有真实模型占用显存");
            return;
        }
        if (Interlocked.Exchange(ref _busy, 1) == 1) return;

        IsBusy = true;
        try
        {
            // 保护：队列中或 ComfyUI 正在生成时不释放，避免卸载正在采样的模型导致中断 / 显存异常
            if (_services.Queue.ActiveCount > 0)
            {
                _toast("生成队列还有任务未完成，已跳过释放以避免中断生成");
                return;
            }
            var status = await _services.ComfyClient.GetStatusAsync();
            if (!status.IsAvailable)
            {
                _toast("未连接到 ComfyUI 后端，无法执行模型释放");
                return;
            }
            if (status.QueueRunning > 0)
            {
                _toast("ComfyUI 正在执行任务，请等待完成后再释放模型");
                return;
            }

            var ok = await _services.ComfyClient.FreeMemoryAsync(unloadModels: true, freeMemory: freeMemory);
            if (!ok)
            {
                _toast("释放失败：ComfyUI 未响应 /free 接口，请确认后端版本与连接状态");
                return;
            }

            _toast(freeMemory
                ? "已请求 ComfyUI 卸载模型并释放显存与内存缓存"
                : "已请求 ComfyUI 卸载模型并释放显存缓存");

            // 给队列工作线程一点时间应用释放标记，然后刷新一次数据让数值及时回落
            await Task.Delay(800);
            try
            {
                _lastComfy = await _services.ComfyClient.GetMemoryStatsAsync();
            }
            catch
            {
                _lastComfy = null;
            }
            PostToUi(() => ApplySnapshot(_lastCpuRam, _lastGpu, _lastComfy));
        }
        catch (Exception ex)
        {
            AppLog.Write("释放模型 / 显存失败", ex);
            _toast($"释放失败：{ex.Message}");
        }
        finally
        {
            Interlocked.Exchange(ref _busy, 0);
            IsBusy = false;
        }
    }

    private static string FormatGb(long bytes) => (bytes / 1024d / 1024d / 1024d).ToString("0.0");
    private static string FormatGb(ulong bytes) => FormatGb((long)Math.Min(bytes, (ulong)long.MaxValue));

    // ===== 生命周期 =====

    private void OnBackendChanged(object? sender, EventArgs e)
    {
        PostToUi(() =>
        {
            OnPropertyChanged(nameof(IsMock));
            OnPropertyChanged(nameof(SafetyHint));
            RaiseFreeStateChanged();
        });
    }

    private void RaiseFreeStateChanged()
    {
        OnPropertyChanged(nameof(CanFree));
        (UnloadModelsCommand as RelayCommand)?.RaiseCanExecuteChanged();
        (FreeMemoryCommand as RelayCommand)?.RaiseCanExecuteChanged();
    }

    private void OnAppExit(object? sender, ExitEventArgs e) => Dispose();

    public void Dispose()
    {
        if (Application.Current is not null)
            Application.Current.Exit -= OnAppExit;
        _services.BackendChanged -= OnBackendChanged;
        // 只取消不立即 Dispose：采样循环仍持有其 Token，提前释放会产生 ObjectDisposedException 日志
        try { _cts?.Cancel(); } catch { }
        _cts = null;
    }
}