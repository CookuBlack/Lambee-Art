// ============================================================================
//  Lambee Art · 羊仔本地 AI 创作台
//  Copyright (c) 2026 Cooku Black (https://github.com/CookuBlack). All rights reserved.
//  Licensed under the Lambee Art Source-Available License 1.0 — output commercial use allowed; software resale prohibited.
//  Author fingerprint: LA-8402-3887-F6C8  ·  CookuBlack  ·  Lambee Art
// ============================================================================
using System.Windows.Media.Imaging;
using SheepComfy.Core.ComfyUI;
using SheepComfy.Core.Models;

namespace SheepComfy.Plugin.Moss.Services;

/// <summary>
/// 实时预览帧节流解码器：ComfyUI 采样期间会连续推送多帧 JPEG/PNG，
/// 这里保证同一时刻只解码一帧、只保留最新待处理帧，并把预览解码宽度限制在展示所需范围，
/// 避免高速采样时堆积大量全尺寸解码任务拖慢界面与 GPU 出图。
/// </summary>
internal sealed class LivePreviewPump
{
    private readonly Action<PreviewFrame, BitmapImage> _apply;
    private readonly int _decodeWidth;
    private PreviewFrame? _pending;
    private int _busy;
    private int _epoch;

    public LivePreviewPump(Action<PreviewFrame, BitmapImage> apply, int decodeWidth = 384)
    {
        _apply = apply;
        _decodeWidth = decodeWidth;
    }

    /// <summary>丢弃尚未处理的旧帧，并使正在解码的帧结果失效（任务结束或插件卸载时调用）。</summary>
    public void Reset()
    {
        Interlocked.Increment(ref _epoch);
        Volatile.Write(ref _pending, null);
    }

    public void Push(PreviewFrame frame)
    {
        Volatile.Write(ref _pending, frame);
        if (Interlocked.CompareExchange(ref _busy, 1, 0) != 0) return;
        var epoch = Volatile.Read(ref _epoch);
        _ = Task.Run(() => Loop(epoch));
    }

    private void Loop(int epoch)
    {
        try
        {
            while (epoch == Volatile.Read(ref _epoch))
            {
                var frame = Interlocked.Exchange(ref _pending, null);
                if (frame is null) return;

                BitmapImage? image;
                try { image = ImageLoader.FromBytes(frame.Bytes, _decodeWidth); }
                catch { image = null; }
                if (image is null) continue;
                if (epoch != Volatile.Read(ref _epoch)) return;
                _apply(frame, image);
            }
        }
        finally
        {
            Volatile.Write(ref _busy, 0);
            if (Volatile.Read(ref _pending) is not null &&
                Interlocked.CompareExchange(ref _busy, 1, 0) == 0)
            {
                var nextEpoch = Volatile.Read(ref _epoch);
                _ = Task.Run(() => Loop(nextEpoch));
            }
        }
    }
}