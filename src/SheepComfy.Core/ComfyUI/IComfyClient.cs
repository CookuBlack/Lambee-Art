// ============================================================================
//  Lambee Art · 羊仔本地 AI 创作台
//  Copyright (c) 2026 Cooku Black (https://github.com/CookuBlack). All rights reserved.
//  Licensed under the Lambee Art Source-Available License 1.0 — output commercial use allowed; software resale prohibited.
//  Author fingerprint: LA-16CF-C20F-F7BA  ·  CookuBlack  ·  Lambee Art
// ============================================================================
namespace SheepComfy.Core.ComfyUI;

/// <summary>与 ComfyUI 后端通信的抽象。真实实现与 Mock 实现共用同一契约。</summary>
public interface IComfyClient
{
    bool IsMock { get; }

    Task<ComfyStatus> GetStatusAsync(CancellationToken cancellationToken = default);
    Task<ObjectInfoResponse> GetObjectInfoAsync(CancellationToken cancellationToken = default);
    Task<PromptResponse> SubmitAsync(PromptRequest request, CancellationToken cancellationToken = default);

    /// <summary>中断当前正在执行的生成任务（ComfyUI POST /interrupt）。</summary>
    Task InterruptAsync(CancellationToken cancellationToken = default);

    /// <summary>读取 ComfyUI /system_stats 中的设备与内存信息，用于资源监视；失败返回 null。</summary>
    Task<ComfyMemoryStats?> GetMemoryStatsAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// 通知 ComfyUI 卸载模型并释放显存 / 内存缓存（POST /free）。
    /// 仅影响 ComfyUI 自己加载的模型缓存，不会结束后端进程或修改系统内存。
    /// </summary>
    Task<bool> FreeMemoryAsync(bool unloadModels = true, bool freeMemory = true, CancellationToken cancellationToken = default);

    Task<HistoryRecord?> GetHistoryAsync(string promptId, CancellationToken cancellationToken = default);
    Task<byte[]?> GetImageAsync(ImageFileInfo image, CancellationToken cancellationToken = default);

    /// <summary>上传图片到后端 input 目录（POST /upload/image），返回可在 LoadImage 中引用的文件名（含子目录）。</summary>
    Task<string> UploadImageAsync(byte[] imageBytes, string fileName, string subfolder = "",
        CancellationToken cancellationToken = default);

    /// <summary>连接 WebSocket 实时进度通道。连接失败不应抛异常，由 IsConnected 判断。</summary>
    Task ConnectProgressChannelAsync(string clientId, CancellationToken cancellationToken = default);

    bool IsProgressChannelConnected { get; }

    event EventHandler<ProgressUpdate>? ProgressChanged;
    event EventHandler<GenerationOutcome>? GenerationCompleted;
    event EventHandler<string>? ErrorOccurred;

    /// <summary>采样过程中的实时预览帧（每一步一张低分辨率图像）。</summary>
    event EventHandler<PreviewFrame>? PreviewFrameReceived;
}
