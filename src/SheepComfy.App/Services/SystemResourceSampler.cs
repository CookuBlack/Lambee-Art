// ============================================================================
//  Lambee Art · 羊仔本地 AI 创作台
//  Copyright (c) 2026 Cooku Black (https://github.com/CookuBlack). All rights reserved.
//  Licensed under the Lambee Art Source-Available License 1.0 — output commercial use allowed; software resale prohibited.
//  Author fingerprint: LA-B6E6-1B54-BC11  ·  CookuBlack  ·  Lambee Art
// ============================================================================
using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;

namespace SheepComfy.App.Services;

public readonly record struct CpuRamSample(double CpuPercent, ulong RamUsedBytes, ulong RamTotalBytes, double RamPercent);

public sealed record GpuSample(string Name, double? UtilizationPercent, long UsedBytes, long TotalBytes, double? TemperatureC);

/// <summary>
/// 轻量级系统资源采样器：CPU 与内存通过 Win32 API 读取（无额外依赖、无管理员权限要求）；
/// GPU 通过只读的 nvidia-smi 查询，找不到或查询超时会静默跳过，不影响软件使用。
/// </summary>
public sealed class SystemResourceSampler
{
    private ulong _prevIdle;
    private ulong _prevKernel;
    private ulong _prevUser;
    private const int MaxGpuConsecutiveFailures = 3;
    private bool _hasCpuSample;
    private bool _gpuUnavailable;
    private int _gpuConsecutiveFailures;

    public CpuRamSample SampleCpuRam()
    {
        double cpu = 0;
        if (GetSystemTimes(out var idleTime, out var kernelTime, out var userTime))
        {
            var idle = ToUInt64(idleTime);
            var kernel = ToUInt64(kernelTime);
            var user = ToUInt64(userTime);
            if (_hasCpuSample)
            {
                var total = (kernel - _prevKernel) + (user - _prevUser);
                var idleDelta = idle - _prevIdle;
                if (total > 0)
                    cpu = Math.Clamp((double)(total - idleDelta) / total * 100.0, 0, 100);
            }
            _prevIdle = idle;
            _prevKernel = kernel;
            _prevUser = user;
            _hasCpuSample = true;
        }

        ulong totalRam = 0, usedRam = 0;
        var status = new MemoryStatusEx { dwLength = (uint)Marshal.SizeOf<MemoryStatusEx>() };
        if (GlobalMemoryStatusEx(ref status))
        {
            totalRam = status.ullTotalPhys;
            usedRam = status.ullTotalPhys > status.ullAvailPhys
                ? status.ullTotalPhys - status.ullAvailPhys
                : 0;
        }

        var ramPercent = totalRam > 0 ? Math.Clamp((double)usedRam / totalRam * 100.0, 0, 100) : 0;
        return new CpuRamSample(cpu, usedRam, totalRam, ramPercent);
    }

    /// <summary>查询 NVIDIA GPU 利用率 / 显存 / 温度；只读查询，超时自动结束本方法启动的 nvidia-smi 子进程。</summary>
    public async Task<GpuSample?> SampleNvidiaGpuAsync(CancellationToken cancellationToken)
    {
        if (_gpuUnavailable) return null;

        var systemDir = Environment.SystemDirectory;
        var candidates = new List<string>(2);
        if (!string.IsNullOrWhiteSpace(systemDir))
        {
            var systemExe = Path.Combine(systemDir, "nvidia-smi.exe");
            if (File.Exists(systemExe)) candidates.Add(systemExe);
        }
        candidates.Add("nvidia-smi");

        foreach (var exe in candidates)
        {
            Process? process = null;
            try
            {
                var psi = new ProcessStartInfo
                {
                    FileName = exe,
                    Arguments = "--query-gpu=name,utilization.gpu,memory.used,memory.total,temperature.gpu --format=csv,noheader,nounits",
                    RedirectStandardOutput = true,
                    // 不重定向 stderr：错误流无人读取时，子进程写入过多可能阻塞管道造成超时。
                    RedirectStandardError = false,
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    StandardOutputEncoding = Encoding.UTF8
                };
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                timeout.CancelAfter(TimeSpan.FromMilliseconds(1500));
                process = Process.Start(psi);
                if (process is null) continue;

                var outputTask = process.StandardOutput.ReadToEndAsync(timeout.Token);
                try
                {
                    await process.WaitForExitAsync(timeout.Token).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    TryKill(process);
                    try { await outputTask.WaitAsync(TimeSpan.FromMilliseconds(200)).ConfigureAwait(false); } catch { }
                    return null;
                }

                if (process.ExitCode != 0)
                {
                    try { await outputTask.ConfigureAwait(false); } catch { }
                    continue;
                }
                var output = await outputTask.ConfigureAwait(false);
                var sample = Parse(output);
                if (sample is not null)
                {
                    _gpuConsecutiveFailures = 0;
                    return sample;
                }
            }
            catch (OperationCanceledException)
            {
                TryKill(process);
                return null;
            }
            catch
            {
                // 当前候选路径不可用，尝试下一个
            }
            finally
            {
                process?.Dispose();
            }
        }

        // 单次超时或驱动繁忙不应永久关闭 GPU 采样；连续多次失败才判定机器无 NVIDIA GPU
        if (++_gpuConsecutiveFailures >= MaxGpuConsecutiveFailures)
            _gpuUnavailable = true;
        return null;
    }

    private static void TryKill(Process? process)
    {
        try
        {
            if (process is { HasExited: false }) process.Kill(entireProcessTree: false);
        }
        catch
        {
            // 子进程可能刚好自行退出
        }
    }

    private static GpuSample? Parse(string output)
    {
        var line = output
            .Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries)
            .Select(l => l.Trim())
            .FirstOrDefault(l => l.Length > 0);
        if (line is null) return null;

        var parts = line.Split(',').Select(p => p.Trim()).ToArray();
        if (parts.Length < 5) return null;

        // 显卡型号理论上可能包含逗号，因此从右侧固定取最后四个数值字段
        var name = string.Join(", ", parts[..^4]);
        var utilization = ParseNumber(parts[^4]);
        var usedMiB = ParseNumber(parts[^3]);
        var totalMiB = ParseNumber(parts[^2]);
        var temperature = ParseNumber(parts[^1]);

        const double MiB = 1024d * 1024d;
        return new GpuSample(
            string.IsNullOrWhiteSpace(name) ? "NVIDIA GPU" : name,
            utilization,
            usedMiB.HasValue ? (long)(usedMiB.Value * MiB) : 0,
            totalMiB.HasValue ? (long)(totalMiB.Value * MiB) : 0,
            temperature);
    }

    private static double? ParseNumber(string text)
    {
        if (string.IsNullOrWhiteSpace(text) || text.Equals("N/A", StringComparison.OrdinalIgnoreCase)) return null;
        return double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var value) ? value : null;
    }

    private static ulong ToUInt64(FileTime time) => ((ulong)time.dwHighDateTime << 32) | time.dwLowDateTime;

    [StructLayout(LayoutKind.Sequential)]
    private struct FileTime
    {
        public uint dwLowDateTime;
        public uint dwHighDateTime;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MemoryStatusEx
    {
        public uint dwLength;
        public uint dwMemoryLoad;
        public ulong ullTotalPhys;
        public ulong ullAvailPhys;
        public ulong ullTotalPageFile;
        public ulong ullAvailPageFile;
        public ulong ullTotalVirtual;
        public ulong ullAvailVirtual;
        public ulong ullAvailExtendedVirtual;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetSystemTimes(out FileTime idleTime, out FileTime kernelTime, out FileTime userTime);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GlobalMemoryStatusEx(ref MemoryStatusEx buffer);
}