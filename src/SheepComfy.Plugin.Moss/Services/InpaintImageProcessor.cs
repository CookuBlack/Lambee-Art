// ============================================================================
//  Lambee Art · 羊仔本地 AI 创作台
//  Copyright (c) 2026 Cooku Black (https://github.com/CookuBlack). All rights reserved.
//  Licensed under the Lambee Art Source-Available License 1.0 — output commercial use allowed; software resale prohibited.
//  Author fingerprint: LA-2DBF-600B-6E7F  ·  CookuBlack  ·  Lambee Art
// ============================================================================
using System.Windows.Media;
using System.Windows.Media.Imaging;
using SheepComfy.Core.Models;

namespace SheepComfy.Plugin.Moss.Services;

/// <summary>一次局部修复的裁剪与目标尺寸信息。</summary>
public sealed class InpaintCropJob
{
    /// <summary>修复前的原图（用于结果舞台的「原图 / 修复」对比）。</summary>
    public BitmapImage? OriginalImage { get; init; }
    public byte[] OriginalBgra { get; init; } = Array.Empty<byte>();
    public int OriginalWidth { get; init; }
    public int OriginalHeight { get; init; }
    public byte[] FullMask { get; init; } = Array.Empty<byte>();
    public int CropX { get; init; }
    public int CropY { get; init; }
    public int CropWidth { get; init; }
    public int CropHeight { get; init; }
    public int TargetWidth { get; init; }
    public int TargetHeight { get; init; }
    public byte[] ImagePng { get; init; } = Array.Empty<byte>();
    public byte[] MaskPng { get; init; } = Array.Empty<byte>();
}

/// <summary>
/// 局部修复的图像预处理与还原：围绕遮罩裁剪局部区域并缩放到目标分辨率，
/// 修复完成后再把结果按羽化遮罩贴回原图（全部在客户端完成，工作流只用官方节点）。
/// </summary>
public static class InpaintImageProcessor
{
    /// <summary>目标分辨率（长边）。</summary>
    public const int TargetLongSide = 1024;

    /// <summary>计算裁剪区域、生成上传用的局部图与遮罩图。</summary>
    public static InpaintCropJob Prepare(BitmapSource source, byte[]? mask, int maskWidth, int maskHeight,
        double expand, int targetLongSide = TargetLongSide, int alignMultiple = 16)
    {
        var (bgra, width, height) = ToBgra32(source);
        if (mask is null || mask.Length == 0 || maskWidth != width || maskHeight != height)
            throw new InvalidOperationException("请先在图片上涂抹需要修复的区域");

        var bounds = FindMaskBounds(mask, width, height);
        if (bounds is null)
            throw new InvalidOperationException("请先在图片上涂抹需要修复的区域");

        var (x0, y0, x1, y1) = bounds.Value;
        int bboxW = x1 - x0 + 1;
        int bboxH = y1 - y0 + 1;

        double side = Math.Max(bboxW, bboxH) * Math.Clamp(expand, 1.0, 3.0);
        side = Math.Max(side, 64);
        int cropW = Math.Max(16, Math.Min(width, (int)Math.Round(side)));
        int cropH = Math.Max(16, Math.Min(height, (int)Math.Round(side)));

        int centerX = (x0 + x1) / 2;
        int centerY = (y0 + y1) / 2;
        int cropX = Math.Clamp(centerX - cropW / 2, 0, width - cropW);
        int cropY = Math.Clamp(centerY - cropH / 2, 0, height - cropH);

        alignMultiple = Math.Clamp(alignMultiple, 1, 128);
        int longSide = Math.Max(alignMultiple, targetLongSide);
        double scale = (double)longSide / Math.Max(cropW, cropH);
        int targetW = AlignToMultiple(cropW * scale, longSide, alignMultiple);
        int targetH = AlignToMultiple(cropH * scale, longSide, alignMultiple);

        var croppedImage = ResizeBgra(bgra, width, height, cropX, cropY, cropW, cropH, targetW, targetH);
        var croppedMask = ResizeMask(mask, width, height, cropX, cropY, cropW, cropH, targetW, targetH);

        return new InpaintCropJob
        {
            OriginalImage = source as BitmapImage,
            OriginalBgra = bgra,
            OriginalWidth = width,
            OriginalHeight = height,
            FullMask = (byte[])mask.Clone(),
            CropX = cropX,
            CropY = cropY,
            CropWidth = cropW,
            CropHeight = cropH,
            TargetWidth = targetW,
            TargetHeight = targetH,
            ImagePng = EncodePng(croppedImage, targetW, targetH),
            MaskPng = EncodePng(croppedMask, targetW, targetH)
        };
    }

    /// <summary>把后端返回的局部修复图按羽化遮罩贴回原图，输出完整结果。</summary>
    public static (byte[] PngBytes, BitmapImage Image) Composite(BitmapSource patch, InpaintCropJob job)
    {
        var (patchBgra, pw, ph) = ToBgra32(patch);
        var restored = ResizeBgra(patchBgra, pw, ph, 0, 0, pw, ph,
            job.CropWidth, job.CropHeight);

        int cw = job.CropWidth;
        int ch = job.CropHeight;
        var maskCrop = new float[cw * ch];
        for (int y = 0; y < ch; y++)
        {
            int srcRow = (job.CropY + y) * job.OriginalWidth + job.CropX;
            int dstRow = y * cw;
            for (int x = 0; x < cw; x++)
                maskCrop[dstRow + x] = job.FullMask[srcRow + x];
        }

        // 羽化遮罩边缘，避免贴回原图时出现明显接缝
        int radius = Math.Clamp(Math.Min(cw, ch) / 100, 2, 12);
        BlurMask(maskCrop, cw, ch, radius);

        var result = (byte[])job.OriginalBgra.Clone();
        int stride = job.OriginalWidth * 4;
        for (int y = 0; y < ch; y++)
        {
            int srcRow = y * cw;
            int dstRow = (job.CropY + y) * stride + job.CropX * 4;
            for (int x = 0; x < cw; x++)
            {
                float alpha = Math.Clamp(maskCrop[srcRow + x] / 255f, 0f, 1f);
                if (alpha <= 0.001f) continue;

                int si = (srcRow + x) * 4;
                int di = dstRow + x * 4;
                float inv = 1f - alpha;
                result[di] = (byte)Math.Round(restored[si] * alpha + result[di] * inv);
                result[di + 1] = (byte)Math.Round(restored[si + 1] * alpha + result[di + 1] * inv);
                result[di + 2] = (byte)Math.Round(restored[si + 2] * alpha + result[di + 2] * inv);
                result[di + 3] = 255;
            }
        }

        var png = EncodePng(result, job.OriginalWidth, job.OriginalHeight);
        var image = ImageLoader.FromBytes(png)
                    ?? throw new InvalidOperationException("修复结果解码失败");
        return (png, image);
    }

    /// <summary>
    /// 支持输入缩放的移除 / 局部重绘回贴：
    /// 先在工作尺寸（可能已按输入缩放缩小）上把 patch 贴回裁剪区，再放大回未缩放原图尺寸，
    /// 最后仅用未缩放原图的遮罩区域参与混合，保证成品尺寸与原图一致且遮罩外像素完全不变。
    /// </summary>
    public static (byte[] PngBytes, BitmapImage Image) CompositeToOriginal(
        BitmapSource patch, InpaintCropJob job, BitmapSource originalSource,
        byte[] originalMask, int originalWidth, int originalHeight)
    {
        var (patchBgra, pw, ph) = ToBgra32(patch);
        var cropRestored = ResizeBgra(patchBgra, pw, ph, 0, 0, pw, ph, job.CropWidth, job.CropHeight);

        int cw = job.CropWidth;
        int ch = job.CropHeight;
        var workMask = new float[cw * ch];
        for (int y = 0; y < ch; y++)
        {
            int srcRow = (job.CropY + y) * job.OriginalWidth + job.CropX;
            int dstRow = y * cw;
            for (int x = 0; x < cw; x++)
                workMask[dstRow + x] = job.FullMask[srcRow + x];
        }
        int workRadius = Math.Clamp(Math.Min(cw, ch) / 100, 2, 12);
        BlurMask(workMask, cw, ch, workRadius);

        var workResult = (byte[])job.OriginalBgra.Clone();
        int workStride = job.OriginalWidth * 4;
        for (int y = 0; y < ch; y++)
        {
            int srcRow = y * cw;
            int dstRow = (job.CropY + y) * workStride + job.CropX * 4;
            for (int x = 0; x < cw; x++)
            {
                float alpha = Math.Clamp(workMask[srcRow + x] / 255f, 0f, 1f);
                if (alpha <= 0.001f) continue;
                int si = (srcRow + x) * 4;
                int di = dstRow + x * 4;
                float inv = 1f - alpha;
                workResult[di] = (byte)Math.Round(cropRestored[si] * alpha + workResult[di] * inv);
                workResult[di + 1] = (byte)Math.Round(cropRestored[si + 1] * alpha + workResult[di + 1] * inv);
                workResult[di + 2] = (byte)Math.Round(cropRestored[si + 2] * alpha + workResult[di + 2] * inv);
                workResult[di + 3] = 255;
            }
        }

        var (originalBgra, ow, oh) = ToBgra32(originalSource);
        var result = (byte[])originalBgra.Clone();
        if (originalMask is null || originalMask.Length == 0 || originalWidth != ow || originalHeight != oh)
        {
            var untouched = EncodePng(result, ow, oh);
            return (untouched, ImageLoader.FromBytes(untouched) ?? throw new InvalidOperationException("修复结果解码失败"));
        }

        // 把工作尺寸的结果放大回原始未缩放尺寸，再按原始遮罩只回贴操作区域
        byte[] restoredFull = job.OriginalWidth == ow && job.OriginalHeight == oh
            ? workResult
            : ResizeBgra(workResult, job.OriginalWidth, job.OriginalHeight, 0, 0,
                job.OriginalWidth, job.OriginalHeight, ow, oh);

        var targetMask = new float[ow * oh];
        for (int i = 0; i < targetMask.Length; i++)
            targetMask[i] = originalMask[i];
        int feather = Math.Clamp(Math.Min(ow, oh) / 150, 2, 12);
        BlurMask(targetMask, ow, oh, feather);
        // 羽化只向遮罩内部收敛：原始遮罩之外 alpha 必须严格为 0，确保遮罩外像素 100% 保持原样、不发生任何渗色
        for (int i = 0; i < targetMask.Length; i++)
            targetMask[i] = originalMask[i] == 0 ? 0f : targetMask[i] * (originalMask[i] / 255f);

        for (int i = 0, p = 0; i < targetMask.Length; i++, p += 4)
        {
            float alpha = Math.Clamp(targetMask[i] / 255f, 0f, 1f);
            if (alpha <= 0.001f) continue;
            float inv = 1f - alpha;
            result[p] = (byte)Math.Round(restoredFull[p] * alpha + result[p] * inv);
            result[p + 1] = (byte)Math.Round(restoredFull[p + 1] * alpha + result[p + 1] * inv);
            result[p + 2] = (byte)Math.Round(restoredFull[p + 2] * alpha + result[p + 2] * inv);
            result[p + 3] = 255;
        }

        var finalPng = EncodePng(result, ow, oh);
        var finalImage = ImageLoader.FromBytes(finalPng)
                         ?? throw new InvalidOperationException("修复结果解码失败");
        return (finalPng, finalImage);
    }

    /// <summary>把 0–255 灰度遮罩重采样到新的宽高（供输入缩放后继续按遮罩裁剪使用）。</summary>
    public static byte[] ResizeMaskPixels(byte[] mask, int srcW, int srcH, int dstW, int dstH)
    {
        if (srcW <= 0 || srcH <= 0 || dstW <= 0 || dstH <= 0) return Array.Empty<byte>();
        if (srcW == dstW && srcH == dstH) return (byte[])mask.Clone();
        var dst = new byte[dstW * dstH];
        for (int y = 0; y < dstH; y++)
        {
            double sy = (y + 0.5) * srcH / dstH - 0.5;
            int y0 = Math.Clamp((int)Math.Floor(sy), 0, srcH - 1);
            int y1 = Math.Clamp(y0 + 1, 0, srcH - 1);
            double fy = Math.Clamp(sy - Math.Floor(sy), 0.0, 1.0);
            for (int x = 0; x < dstW; x++)
            {
                double sx = (x + 0.5) * srcW / dstW - 0.5;
                int x0 = Math.Clamp((int)Math.Floor(sx), 0, srcW - 1);
                int x1 = Math.Clamp(x0 + 1, 0, srcW - 1);
                double fx = Math.Clamp(sx - Math.Floor(sx), 0.0, 1.0);
                double top = mask[y0 * srcW + x0] * (1 - fx) + mask[y0 * srcW + x1] * fx;
                double bottom = mask[y1 * srcW + x0] * (1 - fx) + mask[y1 * srcW + x1] * fx;
                dst[y * dstW + x] = (byte)Math.Round(top * (1 - fy) + bottom * fy);
            }
        }
        return dst;
    }

    /// <summary>按比例缩放整张图片（目标尺寸对齐到 16 的倍数），用于图生图输入缩放。</summary>
    public static (byte[] PngBytes, BitmapImage Image) Resize(BitmapSource source, double scale)
    {
        scale = Math.Clamp(scale, 0.0, 2.0);
        var (bgra, width, height) = ToBgra32(source);
        int targetW = Math.Max(16, (int)Math.Round(width * scale / 16.0) * 16);
        int targetH = Math.Max(16, (int)Math.Round(height * scale / 16.0) * 16);
        var resized = ResizeBgra(bgra, width, height, 0, 0, width, height, targetW, targetH);
        var png = EncodePng(resized, targetW, targetH);
        var image = ImageLoader.FromBytes(png)
                    ?? throw new InvalidOperationException("缩放图像解码失败");
        return (png, image);
    }

    /// <summary>缩放到指定像素尺寸（结构控制画布对齐用）。</summary>
    public static (byte[] PngBytes, BitmapImage Image) ResizeTo(BitmapSource source, int targetWidth, int targetHeight)
    {
        targetWidth = Math.Max(16, targetWidth);
        targetHeight = Math.Max(16, targetHeight);
        var (bgra, width, height) = ToBgra32(source);
        if (width == targetWidth && height == targetHeight)
            return Resize(source, 1.0);
        var resized = ResizeBgra(bgra, width, height, 0, 0, width, height, targetWidth, targetHeight);
        var png = EncodePng(resized, targetWidth, targetHeight);
        var image = ImageLoader.FromBytes(png)
                    ?? throw new InvalidOperationException("缩放图像解码失败");
        return (png, image);
    }

    private static (int X0, int Y0, int X1, int Y1)? FindMaskBounds(byte[] mask, int width, int height)
    {
        int minX = width, minY = height, maxX = -1, maxY = -1;
        for (int y = 0; y < height; y++)
        {
            int row = y * width;
            for (int x = 0; x < width; x++)
            {
                if (mask[row + x] < 8) continue;
                if (x < minX) minX = x;
                if (x > maxX) maxX = x;
                if (y < minY) minY = y;
                if (y > maxY) maxY = y;
            }
        }
        return maxX < 0 ? null : (minX, minY, maxX, maxY);
    }

    private static int Align16(double value, int max) => AlignToMultiple(value, max, 16);

    private static int AlignToMultiple(double value, int max, int multiple)
    {
        int step = Math.Max(1, multiple);
        int aligned = Math.Max(step, (int)Math.Round(value / step) * step);
        int cap = Math.Max(step, max / step * step);
        return Math.Min(aligned, cap);
    }

    /// <summary>
    /// 把遮罩图片（PNG 字节，任意尺寸）解码并转换为与原图同尺寸的 0–255 灰度遮罩像素。
    /// 供 Qwen 局部重绘 / 元素移除使用：既支持手绘遮罩，也支持用户上传的遮罩图。
    /// </summary>
    public static byte[] MaskPixelsFromImage(byte[] maskPng, int width, int height)
    {
        if (width <= 0 || height <= 0) throw new ArgumentOutOfRangeException(nameof(width));
        var bitmap = ImageLoader.FromBytes(maskPng)
                     ?? throw new InvalidOperationException("遮罩图解码失败");
        var (bgra, mw, mh) = ToBgra32(bitmap);
        var result = new byte[width * height];
        if (mw == width && mh == height)
        {
            for (int i = 0; i < result.Length; i++)
                result[i] = bgra[i * 4 + 2]; // 遮罩按红色通道解析（白 = 操作区域）
            return result;
        }
        for (int y = 0; y < height; y++)
        {
            int sy = Math.Clamp((int)((y + 0.5) * mh / height), 0, mh - 1);
            for (int x = 0; x < width; x++)
            {
                int sx = Math.Clamp((int)((x + 0.5) * mw / width), 0, mw - 1);
                result[y * width + x] = bgra[(sy * mw + sx) * 4 + 2];
            }
        }
        return result;
    }

    /// <summary>
    /// 在裁剪图的遮罩区域叠加半透明纯绿色（默认不透明度 0.4），供 Qwen 元素移除工作流按提示「移除绿色区域」采样。
    /// 裁剪图与遮罩图应具有相同像素尺寸。
    /// </summary>
    public static byte[] MarkMaskGreen(byte[] imagePng, byte[] maskPng, double opacity = 0.4)
    {
        var image = ImageLoader.FromBytes(imagePng)
                    ?? throw new InvalidOperationException("裁剪图解码失败");
        var maskBitmap = ImageLoader.FromBytes(maskPng)
                         ?? throw new InvalidOperationException("裁剪遮罩解码失败");
        var (pixels, width, height) = ToBgra32(image);
        var (maskPixels, mw, mh) = ToBgra32(maskBitmap);
        double strength = Math.Clamp(opacity, 0.05, 1.0);

        for (int y = 0; y < height; y++)
        {
            int my = Math.Clamp((int)((y + 0.5) * mh / height), 0, mh - 1);
            for (int x = 0; x < width; x++)
            {
                int mx = Math.Clamp((int)((x + 0.5) * mw / width), 0, mw - 1);
                float m = maskPixels[(my * mw + mx) * 4 + 2] / 255f * (float)strength;
                if (m <= 0.001f) continue;
                int di = (y * width + x) * 4;
                float inv = 1f - m;
                // BGRA：绿色 = (B 0, G 255, R 0)
                pixels[di] = (byte)Math.Round(pixels[di] * inv);
                pixels[di + 1] = (byte)Math.Round(pixels[di + 1] * inv + 255f * m);
                pixels[di + 2] = (byte)Math.Round(pixels[di + 2] * inv);
                pixels[di + 3] = 255;
            }
        }
        return EncodePng(pixels, width, height);
    }

    private static (byte[] Bgra, int Width, int Height) ToBgra32(BitmapSource source)
    {
        BitmapSource bgra = source.Format == PixelFormats.Bgra32
            ? source
            : new FormatConvertedBitmap(source, PixelFormats.Bgra32, null, 0);
        int width = bgra.PixelWidth;
        int height = bgra.PixelHeight;
        var pixels = new byte[width * height * 4];
        bgra.CopyPixels(pixels, width * 4, 0);
        return (pixels, width, height);
    }

    /// <summary>双线性重采样指定源区域为 BGRA 图像。</summary>
    private static byte[] ResizeBgra(byte[] src, int srcW, int srcH, int cropX, int cropY, int cropW, int cropH,
        int dstW, int dstH)
    {
        var dst = new byte[dstW * dstH * 4];
        double scaleX = (double)cropW / dstW;
        double scaleY = (double)cropH / dstH;
        for (int y = 0; y < dstH; y++)
        {
            double sy = cropY + (y + 0.5) * scaleY - 0.5;
            int y0 = (int)Math.Floor(sy);
            double fy = sy - y0;
            int y1 = Math.Clamp(y0 + 1, cropY, cropY + cropH - 1);
            y0 = Math.Clamp(y0, cropY, cropY + cropH - 1);

            for (int x = 0; x < dstW; x++)
            {
                double sx = cropX + (x + 0.5) * scaleX - 0.5;
                int x0 = (int)Math.Floor(sx);
                double fx = sx - x0;
                int x1 = Math.Clamp(x0 + 1, cropX, cropX + cropW - 1);
                x0 = Math.Clamp(x0, cropX, cropX + cropW - 1);

                int i00 = (y0 * srcW + x0) * 4;
                int i10 = (y0 * srcW + x1) * 4;
                int i01 = (y1 * srcW + x0) * 4;
                int i11 = (y1 * srcW + x1) * 4;
                int di = (y * dstW + x) * 4;

                for (int c = 0; c < 4; c++)
                {
                    double top = src[i00 + c] * (1 - fx) + src[i10 + c] * fx;
                    double bottom = src[i01 + c] * (1 - fx) + src[i11 + c] * fx;
                    dst[di + c] = (byte)Math.Round(top * (1 - fy) + bottom * fy);
                }
                dst[di + 3] = 255;
            }
        }
        return dst;
    }

    /// <summary>把遮罩区域重采样为黑白 RGB 图像（白 = 需要修复）。</summary>
    private static byte[] ResizeMask(byte[] mask, int srcW, int srcH, int cropX, int cropY, int cropW, int cropH,
        int dstW, int dstH)
    {
        var dst = new byte[dstW * dstH * 4];
        double scaleX = (double)cropW / dstW;
        double scaleY = (double)cropH / dstH;
        for (int y = 0; y < dstH; y++)
        {
            double sy = cropY + (y + 0.5) * scaleY - 0.5;
            int y0 = (int)Math.Floor(sy);
            double fy = sy - y0;
            int y1 = Math.Clamp(y0 + 1, cropY, cropY + cropH - 1);
            y0 = Math.Clamp(y0, cropY, cropY + cropH - 1);

            for (int x = 0; x < dstW; x++)
            {
                double sx = cropX + (x + 0.5) * scaleX - 0.5;
                int x0 = (int)Math.Floor(sx);
                double fx = sx - x0;
                int x1 = Math.Clamp(x0 + 1, cropX, cropX + cropW - 1);
                x0 = Math.Clamp(x0, cropX, cropX + cropW - 1);

                double top = mask[y0 * srcW + x0] * (1 - fx) + mask[y0 * srcW + x1] * fx;
                double bottom = mask[y1 * srcW + x0] * (1 - fx) + mask[y1 * srcW + x1] * fx;
                byte v = (byte)Math.Round(top * (1 - fy) + bottom * fy);
                int di = (y * dstW + x) * 4;
                dst[di] = v;
                dst[di + 1] = v;
                dst[di + 2] = v;
                dst[di + 3] = 255;
            }
        }
        return dst;
    }

    /// <summary>可分离高斯模糊，只用于遮罩羽化。</summary>
    private static void BlurMask(float[] mask, int width, int height, int radius)
    {
        var kernel = new float[radius * 2 + 1];
        double sigma = Math.Max(1.0, radius / 2.0);
        double sum = 0;
        for (int i = -radius; i <= radius; i++)
        {
            double w = Math.Exp(-(i * i) / (2 * sigma * sigma));
            kernel[i + radius] = (float)w;
            sum += w;
        }
        for (int i = 0; i < kernel.Length; i++) kernel[i] = (float)(kernel[i] / sum);

        var temp = new float[mask.Length];
        for (int y = 0; y < height; y++)
        {
            int row = y * width;
            for (int x = 0; x < width; x++)
            {
                float acc = 0;
                for (int k = -radius; k <= radius; k++)
                    acc += mask[row + Math.Clamp(x + k, 0, width - 1)] * kernel[k + radius];
                temp[row + x] = acc;
            }
        }
        for (int y = 0; y < height; y++)
        {
            for (int x = 0; x < width; x++)
            {
                float acc = 0;
                for (int k = -radius; k <= radius; k++)
                    acc += temp[Math.Clamp(y + k, 0, height - 1) * width + x] * kernel[k + radius];
                mask[y * width + x] = acc;
            }
        }
    }

    private static byte[] EncodePng(byte[] bgra, int width, int height)
    {
        var bitmap = BitmapSource.Create(width, height, 96, 96, PixelFormats.Bgra32, null, bgra, width * 4);
        bitmap.Freeze();
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var stream = new MemoryStream();
        encoder.Save(stream);
        return stream.ToArray();
    }
}
