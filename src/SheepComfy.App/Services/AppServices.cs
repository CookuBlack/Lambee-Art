// ============================================================================
//  Lambee Art · 羊仔本地 AI 创作台
//  Copyright (c) 2026 Cooku Black (https://github.com/CookuBlack). All rights reserved.
//  Licensed under the Lambee Art Source-Available License 1.0 — output commercial use allowed; software resale prohibited.
//  Author fingerprint: LA-7D5B-F906-A4B3  ·  CookuBlack  ·  Lambee Art
// ============================================================================
using SheepComfy.Core.ComfyUI;
using SheepComfy.Core.Services;

namespace SheepComfy.App.Services;

/// <summary>组合根：集中创建共享服务，插件只通过 IPluginContext 访问。</summary>
public sealed class AppServices
{
    public ISettingsService Settings { get; }
    public IHistoryService History { get; }
    /// <summary>本地图库：持久保存生成的图片，重启后仍在。</summary>
    public IGalleryService Gallery { get; }
    /// <summary>应用回收站：图库删除的图片先移到这里，最长保留 30 天，可在设置中恢复或彻底删除。</summary>
    public RecycleBinService Recycle { get; }
    /// <summary>全局生成队列：所有插件的生成任务依次执行。</summary>
    public GenerationQueue Queue { get; }
    public IComfyClient ComfyClient { get; private set; }
    public IComfyProcessManager ProcessManager { get; }
    public PluginManager Plugins { get; }
    public NavigationService Navigation { get; }
    public ThemeService Theme { get; }
    /// <summary>界面语言服务：简体中文 / English，切换即时生效并持久化。</summary>
    public LanguageService Language { get; }
    /// <summary>累计使用时长统计（首页展示）。</summary>
    public UsageTracker Usage { get; }

    /// <summary>工作流参数重置服务：设置页通过它恢复各工作流默认参数。</summary>
    public WorkflowParameterRegistry WorkflowParameters { get; }

    /// <summary>后端客户端被重建（切换 Mock / 真实后端或修改端口）后触发。</summary>
    public event EventHandler? BackendChanged;

    public AppServices()
    {
        Settings = new SettingsService();
        Language = LanguageService.Instance;
        Language.Initialize(Settings);
        Recycle = new RecycleBinService(Settings.DataRoot);
        Gallery = new GalleryService(Settings.DataRoot,
            () => Settings.Current.ImageNamePrefix,
            () => Settings.Current.ImageSaveFolder,
            Recycle);
        History = new HistoryService(Gallery);
        Queue = new GenerationQueue();
        ComfyClient = CreateClient();
        ProcessManager = new ComfyProcessManager();
        Plugins = new PluginManager(Settings);
        Navigation = new NavigationService(Plugins);
        Theme = new ThemeService(Settings);
        Usage = new UsageTracker(Settings);
        WorkflowParameters = new WorkflowParameterRegistry(Settings.DataRoot);
        Plugins.Discover();
    }

    private IComfyClient CreateClient() => Settings.Current.UseMockBackend
        ? new MockComfyClient()
        : new ComfyApiClient("127.0.0.1", Settings.Current.ComfyUIPort);

    /// <summary>按当前设置重建客户端，并释放旧连接（旧的 WebSocket 监听会随之停止）。</summary>
    public void RebuildClient()
    {
        var old = ComfyClient;
        ComfyClient = CreateClient();
        if (old is IDisposable disposable) disposable.Dispose();
        BackendChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>
    /// 设置保存后调用：卸载插件（它们订阅了旧客户端的事件）→ 重建客户端 → 必要时拉起后端。
    /// 这样切换后端 / 修改端口无需重启应用即可生效。
    /// </summary>
    public async Task ApplyBackendAsync()
    {
        await Plugins.UnloadAllAsync();
        var s = Settings.Current;
        if (s.UseMockBackend || !s.AutoStartBackend ||
            string.Equals(s.BackendStartMode, "Manual", StringComparison.OrdinalIgnoreCase))
        {
            // 切换到演示后端或手动启动模式时，关闭此前由软件自动拉起的后端（用户自己启动的后端不受影响）。
            // 先停止再重建客户端，保证重建触发的状态探测拿到的是停止后的真实状态。
            await ProcessManager.StopAsync().ConfigureAwait(false);
            RebuildClient();
            return;
        }
        RebuildClient();
        await StartBackendIfNeededAsync();
    }

    /// <summary>
    /// 按设置决定是否自动拉起本地 ComfyUI。非 Mock 模式且开启开关时才启动，
    /// 不阻塞 UI 线程（健康探测可能耗时数十秒）。
    /// </summary>
    public async Task StartupAsync() => await StartBackendIfNeededAsync();

    private async Task StartBackendIfNeededAsync()
    {
        var s = Settings.Current;
        // 手动启动模式：不拉起后端，只由客户端探测并连接用户自己开的 ComfyUI
        if (s.UseMockBackend || !s.AutoStartBackend || string.Equals(s.BackendStartMode, "Manual", StringComparison.OrdinalIgnoreCase))
            return;
        try
        {
            await ProcessManager.StartAsync(s.ComfyUIPython, s.ComfyUIPath, s.ComfyUIArgs, s.ComfyUIPort);
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"后端自动启动失败：{ex.Message}");
            try
            {
                var msg = ex.Message.Length > 600 ? ex.Message[..600] + "…" : ex.Message;
                System.IO.File.AppendAllText(
                    System.IO.Path.Combine(Settings.DataRoot, "backend.log"),
                    $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] 后端自动启动失败：{msg}\r\n");
            }
            catch { /* 诊断日志失败不影响主流程 */ }
        }
    }

    private int _shutdownStarted;

    public async Task ShutdownAsync()
    {
        if (Interlocked.Exchange(ref _shutdownStarted, 1) == 1) return;

        // 每一步独立兜底：优先关闭由本软件自动拉起并持有的本地后端（用户自己启动的后端进程管理器不会持有，不受影响），
        // 再卸载插件与释放其余资源，避免插件卸载耗时或异常导致后端进程残留。
        try { Usage.Dispose(); } catch (Exception ex) { AppLog.Write("退出保存使用时长失败", ex); }
        try
        {
            if (ProcessManager is ComfyProcessManager concreteManager)
                await concreteManager.ShutdownAsync().ConfigureAwait(false);
            else
                await ProcessManager.StopAsync().ConfigureAwait(false);
        }
        catch (Exception ex) { AppLog.Write("退出停止后端失败", ex); }
        try { await Plugins.UnloadAllAsync().ConfigureAwait(false); } catch (Exception ex) { AppLog.Write("退出卸载插件失败", ex); }
        try { Queue.Dispose(); } catch (Exception ex) { AppLog.Write("退出释放队列失败", ex); }
        try { Theme.Dispose(); } catch (Exception ex) { AppLog.Write("退出释放主题监听失败", ex); }
        // 会话历史随本次运行结束而清空；图库里的本地文件（Gallery 目录）保持不动
        try { History.Clear(); } catch { }
        try { if (ComfyClient is IDisposable client) client.Dispose(); } catch (Exception ex) { AppLog.Write("退出释放后端客户端失败", ex); }
        try { if (ProcessManager is IDisposable process) process.Dispose(); } catch (Exception ex) { AppLog.Write("退出释放后端进程管理器失败", ex); }
    }
}
