// ============================================================================
//  Lambee Art · 羊仔本地 AI 创作台
//  Copyright (c) 2026 Cooku Black (https://github.com/CookuBlack). All rights reserved.
//  Licensed under the Lambee Art Source-Available License 1.0 — output commercial use allowed; software resale prohibited.
//  Author fingerprint: LA-63A1-4E90-7ACD  ·  CookuBlack  ·  Lambee Art
// ============================================================================
using System.Text.Json;

namespace SheepComfy.Core.ComfyUI;

/// <summary>内置 Mock 后端：无 ComfyUI 也能完整体验界面、进度与出图流程。</summary>
public sealed class MockComfyClient : IComfyClient, IDisposable
{
    private readonly object _gate = new();
    private readonly List<CancellationTokenSource> _running = new();
    private bool _disposed;

    public bool IsMock => true;
    public bool IsProgressChannelConnected => true;

    public event EventHandler<ProgressUpdate>? ProgressChanged;
    public event EventHandler<GenerationOutcome>? GenerationCompleted;
    public event EventHandler<string>? ErrorOccurred;

    /// <summary>采样过程的实时预览帧。</summary>
    public event EventHandler<PreviewFrame>? PreviewFrameReceived;

    private static readonly string[] Models =
    {
        "Flux.1 Dev", "SDXL 1.0", "SD 1.5 DreamShaper", "Realistic Vision V6"
    };
    private static readonly string[] Samplers =
    {
        "er_sde", "Euler a", "Euler", "DPM++ 2M Karras", "DPM++ SDE Karras", "DDIM", "UniPC"
    };
    private static readonly string[] Schedulers = { "simple", "normal", "karras", "exponential", "sgm_uniform" };

    private static readonly string[] MossUnets =
    {
        "MossImage-sft\\moss_image_sft_int8_convrot.safetensors"
    };
    private static readonly string[] MossClips = { "qwen3.5_9b_int8_convrot.safetensors" };
    private static readonly string[] MossVaes = { "flux2-vae.safetensors" };
    private static readonly string[] WeightDtypes = { "default", "fp8_e4m3fn", "fp8_e4m3fn_fast", "fp8_e5m2" };
    private static readonly string[] AspectRatios =
    {
        "1:1 (Square)", "4:3 (Standard)", "3:2 (Photo)", "16:9 (Widescreen)",
        "21:9 (Ultrawide)", "9:16 (Portrait)", "2:3 (Portrait Photo)", "3:4 (Portrait)"
    };

    public Task<ComfyStatus> GetStatusAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult(new ComfyStatus
        {
            IsAvailable = true,
            Version = "Mock Backend 1.0",
            Message = "内置演示后端"
        });

    public Task<ObjectInfoResponse> GetObjectInfoAsync(CancellationToken cancellationToken = default)
    {
        var info = new ObjectInfoResponse();
        AddNode(info, "CheckpointLoaderSimple", "ckpt_name", Models);
        AddNode(info, "KSampler", "sampler_name", Samplers);
        AddNode(info, "KSampler", "scheduler", Schedulers);
        AddNode(info, "UNETLoader", "unet_name", MossUnets);
        AddNode(info, "UNETLoader", "weight_dtype", WeightDtypes);
        AddNode(info, "CLIPLoader", "clip_name", MossClips);
        AddNode(info, "VAELoader", "vae_name", MossVaes);
        AddNode(info, "ResolutionSelector", "aspect_ratio", AspectRatios);
        return Task.FromResult(info);
    }

    private static void AddNode(ObjectInfoResponse info, string node, string input, IEnumerable<string> options)
    {
        if (!info.Nodes.ContainsKey(node))
        {
            var wrapper = new Dictionary<string, object>
            {
                ["input"] = new Dictionary<string, object> { ["required"] = new Dictionary<string, object>() },
                ["output"] = Array.Empty<string>()
            };
            info.Nodes[node] = JsonSerializer.SerializeToElement(wrapper);
        }
        var nodeEl = info.Nodes[node];
        using var doc = JsonDocument.Parse(nodeEl.GetRawText());
        var root = doc.RootElement;
        var required = root.GetProperty("input").GetProperty("required");
        // 重建整个节点元素
        var requiredDict = new Dictionary<string, object>();
        foreach (var p in required.EnumerateObject())
            requiredDict[p.Name] = JsonSerializer.Deserialize<object>(p.Value.GetRawText())!;
        requiredDict[input] = new object[] { options.ToArray(), new { tooltip = "" } };
        var rebuilt = new Dictionary<string, object>
        {
            ["input"] = new Dictionary<string, object> { ["required"] = requiredDict },
            ["output"] = Array.Empty<string>()
        };
        info.Nodes[node] = JsonSerializer.SerializeToElement(rebuilt);
    }

    public Task<PromptResponse> SubmitAsync(PromptRequest request, CancellationToken cancellationToken = default)
    {
        var promptId = "mock-" + Guid.NewGuid().ToString("N")[..8];
        var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        lock (_gate)
        {
            if (_disposed)
            {
                cts.Dispose();
                throw new ObjectDisposedException(nameof(MockComfyClient));
            }
            _running.Add(cts);
        }
        _ = Task.Run(async () =>
        {
            try
            {
                var steps = ExtractSteps(request);
                for (int i = 1; i <= steps; i++)
                {
                    await Task.Delay(110, cts.Token).ConfigureAwait(false);
                    cts.Token.ThrowIfCancellationRequested();
                    ProgressChanged?.Invoke(this, new ProgressUpdate
                    {
                        PromptId = promptId, Value = i, Max = steps, NodeId = "KSampler", Message = "正在采样"
                    });
                    // 每一步推送一张预览帧（画面随进度逐渐清晰）
                    PreviewFrameReceived?.Invoke(this, new PreviewFrame
                    {
                        PromptId = promptId,
                        NodeId = "KSampler",
                        Step = i,
                        Bytes = PlaceholderImage.CreateLake(480, 300, (double)i / steps)
                    });
                }
                await Task.Delay(180, cts.Token).ConfigureAwait(false);
                var files = new List<ImageFileInfo>();
                // 请求里挂了首遍图导出节点（如二次采样开启「导出首遍图」）时，演示模式也返回首遍 + 终稿两张图
                var hasFirstPassSave = request.Prompt.Values.Any(n =>
                    n.ClassType == "SaveImage"
                    && n.Inputs.TryGetValue("filename_prefix", out var prefix)
                    && prefix is string text
                    && text.Contains("_firstpass", StringComparison.OrdinalIgnoreCase));
                if (hasFirstPassSave)
                    files.Add(new ImageFileInfo { Filename = $"{promptId}_firstpass.bmp" });
                files.Add(new ImageFileInfo { Filename = $"{promptId}.bmp" });
                cts.Token.ThrowIfCancellationRequested();
                GenerationCompleted?.Invoke(this, new GenerationOutcome
                {
                    PromptId = promptId,
                    ImageFiles = files,
                    Duration = TimeSpan.FromMilliseconds(steps * 110 + 180),
                    Success = true
                });
            }
            catch (OperationCanceledException) { }
            catch (Exception ex)
            {
                try { ErrorOccurred?.Invoke(this, ex.Message); } catch { }
            }
            finally
            {
                lock (_gate)
                {
                    _running.Remove(cts);
                }
                cts.Dispose();
            }
        }, CancellationToken.None);

        return Task.FromResult(new PromptResponse { PromptId = promptId, Number = 1 });
    }

    private static int ExtractSteps(PromptRequest request)
    {
        foreach (var node in request.Prompt.Values)
            if (node.Inputs.TryGetValue("steps", out var v) && v is int i && i > 0)
                return Math.Min(i, 60);
        return 20;
    }

    /// <summary>演示后端的中断：真正取消当前模拟任务，避免已终止的任务继续推进甚至在稍后弹出结果。</summary>
    public Task InterruptAsync(CancellationToken cancellationToken = default)
    {
        lock (_gate)
        {
            if (_running.Count > 0)
            {
                try { _running[^1].Cancel(); } catch { }
            }
        }
        return Task.CompletedTask;
    }

    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed) return;
            _disposed = true;
            foreach (var cts in _running)
            {
                try { cts.Cancel(); } catch { }
            }
        }
    }

    /// <summary>演示模式没有真实 GPU 显存占用，返回 null。</summary>
    public Task<ComfyMemoryStats?> GetMemoryStatsAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult<ComfyMemoryStats?>(null);

    /// <summary>演示模式不执行真实释放。</summary>
    public Task<bool> FreeMemoryAsync(bool unloadModels = true, bool freeMemory = true, CancellationToken cancellationToken = default) =>
        Task.FromResult(false);

    public Task<HistoryRecord?> GetHistoryAsync(string promptId, CancellationToken cancellationToken = default) =>
        Task.FromResult<HistoryRecord?>(null);

    public Task<byte[]?> GetImageAsync(ImageFileInfo image, CancellationToken cancellationToken = default) =>
        Task.FromResult<byte[]?>(PlaceholderImage.CreateLake());

    /// <summary>Mock 后端不落盘，直接返回可引用的文件名。</summary>
    public Task<string> UploadImageAsync(byte[] imageBytes, string fileName, string subfolder = "",
        CancellationToken cancellationToken = default) =>
        Task.FromResult(string.IsNullOrWhiteSpace(subfolder) ? fileName : $"{subfolder}/{fileName}");

    public Task ConnectProgressChannelAsync(string clientId, CancellationToken cancellationToken = default) =>
        Task.CompletedTask;
}
