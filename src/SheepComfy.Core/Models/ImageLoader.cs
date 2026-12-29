// ============================================================================
//  Lambee Art · 羊仔本地 AI 创作台
//  Copyright (c) 2026 Cooku Black (https://github.com/CookuBlack). All rights reserved.
//  Licensed under the Lambee Art Source-Available License 1.0 — output commercial use allowed; software resale prohibited.
//  Author fingerprint: LA-06A9-F607-96F3  ·  CookuBlack  ·  Lambee Art
// ============================================================================
using System.Windows.Media.Imaging;

namespace SheepComfy.Core.Models;

/// <summary>把后端返回的字节流转成可绑定的位图，统一在 Core 供外壳与插件共用。</summary>
public static class ImageLoader
{
    public static BitmapImage? FromBytes(byte[]? bytes, int decodeWidth = 0)
    {
        if (bytes is null || bytes.Length == 0) return null;
        try
        {
            var image = new BitmapImage();
            using var stream = new MemoryStream(bytes);
            image.BeginInit();
            image.CacheOption = BitmapCacheOption.OnLoad;
            image.StreamSource = stream;
            if (decodeWidth > 0) image.DecodePixelWidth = decodeWidth;
            image.EndInit();
            image.Freeze();
            return image;
        }
        catch
        {
            return null;
        }
    }

    /// <summary>从本地文件解码（可按需缩放），用于图库缩略图；返回已冻结的位图，可跨线程使用。</summary>
    public static BitmapImage? FromFile(string path, int decodeWidth = 0, int decodeHeight = 0)
    {
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path)) return null;
        try
        {
            var image = new BitmapImage();
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            image.BeginInit();
            // OnLoad 模式下从流解码，文件不会被锁定
            image.CacheOption = BitmapCacheOption.OnLoad;
            image.StreamSource = stream;
            if (decodeWidth > 0) image.DecodePixelWidth = decodeWidth;
            else if (decodeHeight > 0) image.DecodePixelHeight = decodeHeight;
            image.EndInit();
            image.Freeze();
            return image;
        }
        catch
        {
            return null;
        }
    }

    /// <summary>只读取图片头信息获取原始像素尺寸（不完整解码，适合历史列表批量读取）。</summary>
    public static (int Width, int Height) GetPixelSize(byte[]? bytes)
    {
        if (bytes is null || bytes.Length == 0) return (0, 0);
        try
        {
            using var stream = new MemoryStream(bytes);
            var decoder = BitmapDecoder.Create(stream, BitmapCreateOptions.DelayCreation, BitmapCacheOption.None);
            if (decoder.Frames.Count == 0) return (0, 0);
            var frame = decoder.Frames[0];
            return (frame.PixelWidth, frame.PixelHeight);
        }
        catch
        {
            return (0, 0);
        }
    }
}
