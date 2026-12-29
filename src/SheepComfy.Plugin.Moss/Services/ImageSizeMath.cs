// ============================================================================
//  Lambee Art · 羊仔本地 AI 创作台
//  Copyright (c) 2026 Cooku Black (https://github.com/CookuBlack). All rights reserved.
//  Licensed under the Lambee Art Source-Available License 1.0 — output commercial use allowed; software resale prohibited.
//  Author fingerprint: LA-A696-EED5-4AE1  ·  CookuBlack  ·  Lambee Art
// ============================================================================
using System.Globalization;

namespace SheepComfy.Plugin.Moss.Services;

/// <summary>图像输入 / 输出尺寸的统一换算：对齐 16、输入缩放、按比例与百万像素换算宽高。</summary>
public static class ImageSizeMath
{
    public const int MinDimension = 64;
    public const int MaxDimension = 4096;

    /// <summary>
    /// 输出比例下拉中可选的标准比例：1:1 居中，其后按宽高比由竖到横递增排列
    /// （1:2 → 9:16 → 2:3 → 3:4 → 4:5 → 1:1 → 5:4 → 4:3 → 3:2 → 16:9 → 2:1 → 21:9），顺序直观稳定。
    /// </summary>
    public static readonly string[] StandardAspectRatios =
    {
        "1:2", "9:16", "2:3", "3:4", "4:5", "1:1", "5:4", "4:3", "3:2", "16:9", "2:1", "21:9"
    };

    public static int Align16(int value, int min = MinDimension, int max = MaxDimension)
    {
        var aligned = (int)Math.Round(value / 16.0) * 16;
        return Math.Clamp(aligned, min, max);
    }

    public static int Align16(double value, int min = MinDimension, int max = MaxDimension) => Align16((int)Math.Round(value), min, max);

    /// <summary>按比例缩放尺寸并对齐 16；scale=1 时直接返回原尺寸（仅对齐 16）。</summary>
    public static (int Width, int Height) ComputeScaledSize(int width, int height, double scale)
    {
        var s = Math.Clamp(scale, 0.01, 1.0);
        if (Math.Abs(s - 1.0) < 0.001) return (Align16(width), Align16(height));
        var w = Math.Max(16, (int)Math.Round(width * s / 16.0) * 16);
        var h = Math.Max(16, (int)Math.Round(height * s / 16.0) * 16);
        return (Math.Clamp(w, 16, MaxDimension), Math.Clamp(h, 16, MaxDimension));
    }

    /// <summary>
    /// 解析 "16:9" 或 "16:9 (Widescreen)" 形式的比例文本；失败返回 false。
    /// </summary>
    public static bool TryParseAspectRatio(string? text, out double ratioW, out double ratioH)
    {
        ratioW = 1;
        ratioH = 1;
        if (string.IsNullOrWhiteSpace(text)) return false;

        var head = text.Trim().Split(' ', '(')[0];
        var parts = head.Split(':');
        if (parts.Length != 2) return false;
        if (!double.TryParse(parts[0], NumberStyles.Float, CultureInfo.InvariantCulture, out var rw)) return false;
        if (!double.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out var rh)) return false;
        if (rw <= 0 || rh <= 0) return false;

        ratioW = rw;
        ratioH = rh;
        return true;
    }

    /// <summary>
    /// 按「比例 + 分辨率（百万像素）」计算输出宽高：1 MP = 1024×1024，按 16 对齐。
    /// 比例文本为空或无法解析时，回退到原图比例（无原图时 1:1）。
    /// </summary>
    public static (int Width, int Height) PresetSize(string? aspectRatio, double megapixels, int sourceWidth = 0, int sourceHeight = 0)
    {
        double ratioW = 1, ratioH = 1;
        if (!TryParseAspectRatio(aspectRatio, out ratioW, out ratioH))
        {
            if (sourceWidth > 0 && sourceHeight > 0)
            {
                ratioW = sourceWidth;
                ratioH = sourceHeight;
            }
        }

        var total = Math.Max(megapixels, 0.05) * 1024 * 1024;
        var scale = Math.Sqrt(total / (ratioW * ratioH));
        var w = Align16(ratioW * scale);
        var h = Align16(ratioH * scale);
        return (w, h);
    }
}
