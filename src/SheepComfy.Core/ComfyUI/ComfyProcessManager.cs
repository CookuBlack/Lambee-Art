// ============================================================================
//  Lambee Art · 羊仔本地 AI 创作台
//  Copyright (c) 2026 Cooku Black (https://github.com/CookuBlack). All rights reserved.
//  Licensed under the Lambee Art Source-Available License 1.0 — output commercial use allowed; software resale prohibited.
//  Author fingerprint: LA-B2FF-9173-1A16  ·  CookuBlack  ·  Lambee Art
// ============================================================================
using System.Diagnostics;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Text.Json;

namespace SheepComfy.Core.ComfyUI;

/// <summary>负责拉起、监控、停止本地 ComfyUI 进程。</summary>
public sealed class ComfyProcessManager : IComfyProcessManager, IDisposable
{
    private Process? _process;
    private readonly HttpClient _healthHttp = new() { Timeout = TimeSpan.FromSeconds(3) };
    private readonly object _lock = new();
    private readonly CancellationTokenSource _shutdownCts = new();
    private CancellationTokenSource? _activeStartCts;
    private IntPtr _jobHandle;
    private int _ownedPid;
    private bool _processExitHooked;

    private const uint JobObjectLimitKillOnJobClose = 0x00002000;
    private const int JobObjectExtendedLimitInfoClass = 9;

    [StructLayout(LayoutKind.Sequential)]
    private struct JobObjectBasicLimitInformation
    {
        public long PerProcessUserTimeLimit;
        public long PerJobUserTimeLimit;
        public uint LimitFlags;
        public UIntPtr MinimumWorkingSetSize;
        public UIntPtr MaximumWorkingSetSize;
        public uint ActiveProcessLimit;
        public UIntPtr Affinity;
        public uint PriorityClass;
        public uint SchedulingClass;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct IoCounters
    {
        public ulong ReadOperationCount;
        public ulong WriteOperationCount;
        public ulong OtherOperationCount;
        public ulong ReadTransferCount;
        public ulong WriteTransferCount;
        public ulong OtherTransferCount;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct JobObjectExtendedLimitInformation
    {
        public JobObjectBasicLimitInformation BasicLimitInformation;
        public IoCounters IoInfo;
        public UIntPtr ProcessMemoryLimit;
        public UIntPtr JobMemoryLimit;
        public UIntPtr PeakProcessMemoryUsed;
        public UIntPtr PeakJobMemoryUsed;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr CreateJobObject(IntPtr lpJobAttributes, string? lpName);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool SetInformationJobObject(IntPtr hJob, int infoClass,
        ref JobObjectExtendedLimitInformation info, uint length);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool AssignProcessToJobObject(IntPtr hJob, IntPtr hProcess);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool CloseHandle(IntPtr handle);

    /// <summary>
    /// 把自动拉起的后端进程挂入 Job Object：应用无论正常退出、异常崩溃还是被任务管理器结束，
    /// Windows 关闭 Job 句柄时都会自动连带结束该后端进程，避免残留占用端口和显存。
    /// </summary>
    private void AttachStartedProcessToJob(Process process)
    {
        try
        {
            if (_jobHandle == IntPtr.Zero)
            {
                var job = CreateJobObject(IntPtr.Zero, null);
                if (job == IntPtr.Zero) return;
                var info = new JobObjectExtendedLimitInformation();
                info.BasicLimitInformation.LimitFlags = JobObjectLimitKillOnJobClose;
                if (!SetInformationJobObject(job, JobObjectExtendedLimitInfoClass, ref info,
                        (uint)Marshal.SizeOf<JobObjectExtendedLimitInformation>()))
                {
                    CloseHandle(job);
                    return;
                }
                _jobHandle = job;
            }
            AssignProcessToJobObject(_jobHandle, process.Handle);
            if (!_processExitHooked)
            {
                _processExitHooked = true;
                AppDomain.CurrentDomain.ProcessExit += OnAppProcessExit;
            }
        }
        catch { /* Job Object 不可用时仍由 OnExit → StopAsync 兜底结束进程 */ }
    }

    private void OnAppProcessExit(object? sender, EventArgs e)
    {
        try
        {
            Process? process;
            lock (_lock) { process = _process; }
            if (process is not null)
            {
                try { if (!process.HasExited) process.Kill(entireProcessTree: true); }
                catch { }
            }
            CloseJobHandle();
        }
        catch { }
    }

    private void CloseJobHandle()
    {
        var job = _jobHandle;
        _jobHandle = IntPtr.Zero;
        if (job != IntPtr.Zero)
        {
            try { CloseHandle(job); } catch { }
        }
    }

    private static string StateDir => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "LambeeArt");
    private static string LegacyStateDir => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "SheepComfy");
    private static string PidFile => Path.Combine(StateDir, "backend.pid");
    private static string LegacyPidFile => Path.Combine(LegacyStateDir, "backend.pid");

    /// <summary>清理本应用上一次异常退出时遗留的后端进程（其输出管道已失效，不能复用）。</summary>
    private static void CleanupOrphanedBackend()
    {
        CleanupOrphanedBackendPidFile(PidFile);
        CleanupOrphanedBackendPidFile(LegacyPidFile);
    }

    private static void CleanupOrphanedBackendPidFile(string pidFile)
    {
        try
        {
            if (!File.Exists(pidFile)) return;
            var text = File.ReadAllText(pidFile).Trim();
            if (int.TryParse(text, out var pid))
            {
                try
                {
                    using var stale = Process.GetProcessById(pid);
                    if (stale.ProcessName.Contains("python", StringComparison.OrdinalIgnoreCase))
                    {
                        stale.Kill(entireProcessTree: true);
                        stale.WaitForExit(3000);
                    }
                }
                catch { /* 进程已不存在或无权访问 */ }
            }
            File.Delete(pidFile);
        }
        catch { /* 清理失败不阻塞启动 */ }
    }

    private static void DeletePidFile(int? pid = null)
    {
        try
        {
            if (!File.Exists(PidFile)) return;
            if (pid is not null && int.TryParse(File.ReadAllText(PidFile).Trim(), out var saved) && saved != pid) return;
            File.Delete(PidFile);
        }
        catch { }
    }

    public ComfyProcessState State { get; private set; } = ComfyProcessState.Stopped;

    public event EventHandler<ComfyProcessState>? StateChanged;
    public event EventHandler<string>? ErrorOccurred;

    private void SetState(ComfyProcessState state)
    {
        if (State == state) return;
        State = state;
        StateChanged?.Invoke(this, state);
    }

    public async Task StartAsync(string python, string comfyPath, string args, int port,
        CancellationToken cancellationToken = default)
    {
        if (State is ComfyProcessState.Running or ComfyProcessState.Starting) return;
        if (_shutdownCts.IsCancellationRequested)
            throw new OperationCanceledException("应用正在退出，已取消启动后端");
        using var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, _shutdownCts.Token);
        var ct = linkedCts.Token;
        lock (_lock) { _activeStartCts = linkedCts; }
        try
        {

        if (string.IsNullOrWhiteSpace(comfyPath) || !Directory.Exists(comfyPath))
            throw new DirectoryNotFoundException($"ComfyUI 目录不存在：{comfyPath}");

        var mainPy = Path.Combine(comfyPath, "main.py");
        if (!File.Exists(mainPy))
            throw new FileNotFoundException($"未找到 ComfyUI 入口：{mainPy}");

        // 上次应用被强制关闭（崩溃/结束进程）时，残留的后端进程其 stdout/stderr 管道已随父进程关闭，
        // 继续复用会在采样写进度时抛 OSError [Errno 22]，所以启动前先清理自己上次留下的孤儿后端。
        CleanupOrphanedBackend();

        // 端口上已经有可用的 ComfyUI（例如用户用启动器先开了），直接复用，不再重复拉起，也不在退出时关闭它
        if (await HealthCheckAsync(port, ct))
        {
            SetState(ComfyProcessState.Running);
            return;
        }
        if (ct.IsCancellationRequested) throw new OperationCanceledException();

        SetState(ComfyProcessState.Starting);
        Process? started = null;
        var processId = 0;
        try
        {
            // 实时预览依赖采样预览通道：未显式指定预览方式时补上 auto
            var launchArgs = args ?? string.Empty;
            if (!launchArgs.Contains("--preview-method", StringComparison.OrdinalIgnoreCase))
                launchArgs = (launchArgs.Trim() + " --preview-method auto").Trim();

            var psi = new ProcessStartInfo
            {
                FileName = ResolvePython(python, comfyPath),
                Arguments = $"\"{mainPy}\" {launchArgs} --port {port}",
                WorkingDirectory = comfyPath,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true
            };

            var process = new Process { StartInfo = psi, EnableRaisingEvents = true };
            // 必须持续读走管道，否则缓冲区写满会阻塞后端；同时保留最后几行输出，进程异常退出时便于诊断。
            var outputTail = new Queue<string>(30);
            var tailLock = new object();
            void Capture(string? line)
            {
                if (string.IsNullOrWhiteSpace(line)) return;
                lock (tailLock)
                {
                    outputTail.Enqueue(line.Trim());
                    while (outputTail.Count > 30) outputTail.Dequeue();
                }
            }
            process.OutputDataReceived += (_, e) => Capture(e.Data);
            process.ErrorDataReceived += (_, e) => Capture(e.Data);
            process.Exited += (_, _) =>
            {
                lock (_lock)
                {
                    if (ReferenceEquals(_process, process)) _process = null;
                    if (_ownedPid == processId) _ownedPid = 0;
                }
                DeletePidFile(processId);
                SetState(ComfyProcessState.Stopped);
            };

            if (!process.Start()) throw new InvalidOperationException("无法启动 ComfyUI 进程");
            started = process;
            processId = process.Id;
            lock (_lock) { _process = process; _ownedPid = processId; }
            AttachStartedProcessToJob(process);
            try
            {
                Directory.CreateDirectory(StateDir);
                File.WriteAllText(PidFile, process.Id.ToString());
            }
            catch { /* 记录 PID 仅用于清理孤儿进程，失败不影响启动 */ }
            process.BeginOutputReadLine();
            process.BeginErrorReadLine();

            // 健康探测：最多等待 60 秒；应用退出时通过取消令牌立即中止等待并清理进程
            for (int i = 0; i < 60; i++)
            {
                await Task.Delay(1000, ct);
                if (ct.IsCancellationRequested) throw new OperationCanceledException(ct);
                if (await HealthCheckAsync(port, ct))
                {
                    SetState(ComfyProcessState.Running);
                    return;
                }
                if (process.HasExited)
                {
                    string detail;
                    lock (tailLock) detail = string.Join(" | ", outputTail);
                    throw new InvalidOperationException(
                        $"ComfyUI 进程提前退出，退出码 {process.ExitCode}" + (detail.Length > 0 ? $"：{detail}" : string.Empty));
                }
            }
            SetState(ComfyProcessState.Unhealthy);
            throw new TimeoutException("ComfyUI 启动超时（60 秒内未通过健康探测）");
        }
        catch
        {
            // 启动失败（超时、提前退出或应用正在退出）时清理本次拉起的进程，避免残留后端占用端口和显存
            if (started is not null)
            {
                var pid = 0;
                try
                {
                    pid = started.Id;
                    if (!started.HasExited)
                    {
                        started.Kill(entireProcessTree: true);
                        started.WaitForExit(3000);
                    }
                }
                catch { /* 进程已退出 */ }
                lock (_lock)
                {
                    if (ReferenceEquals(_process, started)) _process = null;
                    if (_ownedPid == pid) _ownedPid = 0;
                }
                started.Dispose();
                if (pid > 0) DeletePidFile(pid);
            }
            SetState(ct.IsCancellationRequested ? ComfyProcessState.Stopped : ComfyProcessState.Error);
            throw;
        }
        }
        finally
        {
            lock (_lock) { if (ReferenceEquals(_activeStartCts, linkedCts)) _activeStartCts = null; }
        }
    }

    /// <summary>
    /// 解析用于启动 ComfyUI 的 Python：设置里填了具体路径就直接用；
    /// 仍是默认的 "python" 时，优先找秋叶整合包布局里的内嵌解释器（..\python\python.exe、python_embeded 等）。
    /// </summary>
    private static string ResolvePython(string python, string comfyPath)
    {
        var configured = (python ?? string.Empty).Trim().Trim('"');
        if (configured.Length > 0 && !configured.Equals("python", StringComparison.OrdinalIgnoreCase)
            && !configured.Equals("python.exe", StringComparison.OrdinalIgnoreCase))
            return configured;

        var parent = Directory.GetParent(comfyPath)?.FullName;
        var candidates = new List<string>();
        if (parent is not null)
        {
            candidates.Add(Path.Combine(parent, "python", "python.exe"));
            candidates.Add(Path.Combine(parent, "python_embeded", "python.exe"));
            candidates.Add(Path.Combine(parent, "python_embedded", "python.exe"));
        }
        candidates.Add(Path.Combine(comfyPath, "python_embeded", "python.exe"));
        candidates.Add(Path.Combine(comfyPath, "python", "python.exe"));

        foreach (var candidate in candidates)
        {
            if (File.Exists(candidate)) return candidate;
        }
        return configured.Length > 0 ? configured : "python";
    }

    /// <summary>应用退出专用：取消启动等待并结束由本软件自动拉起的后端（用户自行启动的后端不受影响）。</summary>
    public async Task ShutdownAsync()
    {
        try { _shutdownCts.Cancel(); } catch { }
        await StopAsync().ConfigureAwait(false);
    }

    public Task StopAsync(CancellationToken cancellationToken = default)
    {
        Process? process;
        int ownedPid;
        lock (_lock)
        {
            // 取消仍在进行的启动等待，避免切换设置或关闭软件时后台启动流程继续拉起新进程
            try { _activeStartCts?.Cancel(); } catch { }
            process = _process;
            _process = null;
            ownedPid = _ownedPid;
            _ownedPid = 0;
        }
        try
        {
            var pid = ownedPid;
            var exited = true;
            try
            {
                if (process is not null)
                {
                    pid = process.Id;
                    exited = process.HasExited;
                }
            }
            catch { /* 进程已销毁 */ }

            if (!exited)
            {
                try
                {
                    process!.Kill(entireProcessTree: true);
                    process.WaitForExit(5000);
                }
                catch (Exception ex) { ErrorOccurred?.Invoke(this, ex.Message); }
            }
            else if (pid > 0)
            {
                // 兜底：进程对象丢失但本次确实自动拉起过后端时，按 PID 结束该后端及其子进程
                try
                {
                    using var owned = Process.GetProcessById(pid);
                    if (owned.ProcessName.Contains("python", StringComparison.OrdinalIgnoreCase))
                    {
                        owned.Kill(entireProcessTree: true);
                        owned.WaitForExit(3000);
                    }
                }
                catch { /* 进程已不存在或无权访问 */ }
            }
            if (pid > 0) DeletePidFile(pid);
            CloseJobHandle();
            SetState(ComfyProcessState.Stopped);
        }
        finally
        {
            process?.Dispose();
        }
        return Task.CompletedTask;
    }

    public async Task<bool> HealthCheckAsync(int port, CancellationToken cancellationToken = default)
    {
        try
        {
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            cts.CancelAfter(TimeSpan.FromSeconds(3));
            using var resp = await _healthHttp.GetAsync($"http://127.0.0.1:{port}/system_stats", cts.Token);
            return resp.IsSuccessStatusCode;
        }
        catch { return false; }
    }

    public void Dispose()
    {
        try { if (_processExitHooked) AppDomain.CurrentDomain.ProcessExit -= OnAppProcessExit; }
        catch { }
        _processExitHooked = false;
        try { _shutdownCts.Cancel(); } catch { }
        lock (_lock) { try { _activeStartCts?.Cancel(); } catch { } }
        CloseJobHandle();
        _healthHttp.Dispose();
        _shutdownCts.Dispose();
        Process? process;
        lock (_lock) { process = _process; _process = null; }
        process?.Dispose();
    }
}
