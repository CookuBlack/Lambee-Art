// ============================================================================
//  Lambee Art · 羊仔本地 AI 创作台
//  Copyright (c) 2026 Cooku Black (https://github.com/CookuBlack). All rights reserved.
//  Licensed under the Lambee Art Source-Available License 1.0 — output commercial use allowed; software resale prohibited.
//  Author fingerprint: LA-1FD5-2443-BB8F  ·  CookuBlack  ·  Lambee Art
// ============================================================================
using System.Text.Json.Serialization;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace SheepComfy.Core.Models;

/// <summary>CIELAB (D65) 与 sRGB 互转，以及 CIE76 色差计算，用于按色块搜索的感知色彩比较。</summary>
public static class ColorLab
{
    public static (double L, double A, double B) FromRgb(byte r, byte g, byte b)
    {
        static double Linear(byte c)
        {
            var v = c / 255.0;
            return v <= 0.04045 ? v / 12.92 : Math.Pow((v + 0.055) / 1.055, 2.4);
        }

        var rl = Linear(r);
        var gl = Linear(g);
        var bl = Linear(b);

        // sRGB D65 → XYZ (0..1)
        var x = (0.4124564 * rl + 0.3575761 * gl + 0.1804375 * bl) / 0.95047;
        var y = 0.2126729 * rl + 0.7151522 * gl + 0.0721750 * bl;
        var z = (0.0193339 * rl + 0.1191920 * gl + 0.9503041 * bl) / 1.08883;

        static double F(double t) => t > 0.008856 ? Math.Cbrt(t) : 7.787 * t + 16.0 / 116.0;
        var fx = F(x);
        var fy = F(y);
        var fz = F(z);

        return (116.0 * fy - 16.0, 500.0 * (fx - fy), 200.0 * (fy - fz));
    }

    public static (byte R, byte G, byte B) ToRgb(double l, double a, double b)
    {
        var fy = (l + 16.0) / 116.0;
        var fx = fy + a / 500.0;
        var fz = fy - b / 200.0;

        static double Inv(double t)
        {
            var t3 = t * t * t;
            return t3 > 0.008856 ? t3 : (t - 16.0 / 116.0) / 7.787;
        }

        var x = Inv(fx) * 0.95047;
        var y = Inv(fy);
        var z = Inv(fz) * 1.08883;

        var rl = 3.2404542 * x - 1.5371385 * y - 0.4985314 * z;
        var gl = -0.9692660 * x + 1.8760108 * y + 0.0415560 * z;
        var bl = 0.0556434 * x - 0.2040259 * y + 1.0572252 * z;

        static byte Gamma(double v)
        {
            v = v <= 0.0031308 ? 12.92 * v : 1.055 * Math.Pow(v, 1.0 / 2.4) - 0.055;
            return (byte)Math.Clamp(Math.Round(v * 255.0), 0, 255);
        }

        return (Gamma(rl), Gamma(gl), Gamma(bl));
    }

    /// <summary>CIE76 欧氏色差：ΔE 越小颜色越接近。</summary>
    public static double DeltaE(double l1, double a1, double b1, double l2, double a2, double b2)
    {
        var dl = l1 - l2;
        var da = a1 - a2;
        var db = b1 - b2;
        return Math.Sqrt(dl * dl + da * da + db * db);
    }

    public static bool TryParseHex(string? hex, out byte r, out byte g, out byte b)
    {
        r = g = b = 0;
        if (string.IsNullOrWhiteSpace(hex)) return false;
        var s = hex.Trim();
        if (s.StartsWith('#')) s = s[1..];
        if (s.Length == 3)
            s = $"{s[0]}{s[0]}{s[1]}{s[1]}{s[2]}{s[2]}";
        if (s.Length != 6) return false;
        if (!byte.TryParse(s[..2], System.Globalization.NumberStyles.HexNumber, null, out r)) return false;
        if (!byte.TryParse(s[2..4], System.Globalization.NumberStyles.HexNumber, null, out g)) return false;
        if (!byte.TryParse(s[4..6], System.Globalization.NumberStyles.HexNumber, null, out b)) return false;
        return true;
    }
}

/// <summary>图像主色特征：一个感知上具代表性的色块及其在整张图中的像素占比。</summary>
public sealed class DominantColor
{
    public byte R { get; set; }
    public byte G { get; set; }
    public byte B { get; set; }
    public double L { get; set; }
    public double A { get; set; }
    public double Bb { get; set; }
    /// <summary>该色块在图片中的覆盖比例（0–1）。</summary>
    public double Weight { get; set; }
}

/// <summary>单张图片的色彩特征记录，带文件长度与修改时间用于缓存校验。</summary>
public sealed class ImageColorFeature
{
    public string Path { get; set; } = string.Empty;
    public long Length { get; set; }
    public long WriteTicks { get; set; }
    public List<DominantColor> Colors { get; set; } = new();
}

/// <summary>
/// 独立实现的图像色彩特征算法：
/// 1) 把图片缩到最长边约 64px 的缩略像素并转 CIELAB（跳过透明像素）；
/// 2) 在 CIELAB 感知均匀空间用 k-means++ 初始化 + Lloyd 迭代聚成 5 个主色簇；
/// 3) 每簇取加权平均 Lab 作为主色并记录覆盖比例，合并过近的簇，按占比排序。
/// 该方案参考了“主色提取 + CIELAB / CIE76 感知色差”的图像检索常见做法。
/// </summary>
public static class ImageColorAnalyzer
{
    public const int AlgorithmVersion = 1;
    private const int SampleSize = 64;
    private const int ClusterCount = 5;
    private const int MaxIterations = 12;

    public static ImageColorFeature? Analyze(string path, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path)) return null;
        FileInfo info;
        try { info = new FileInfo(path); }
        catch { return null; }

        var pixels = LoadSampledPixels(path, cancellationToken);
        if (pixels is null || pixels.Count == 0)
        {
            return new ImageColorFeature
            {
                Path = path,
                Length = info.Length,
                WriteTicks = info.LastWriteTimeUtc.Ticks,
                Colors = new List<DominantColor>()
            };
        }

        var clusters = Cluster(pixels);
        var feature = new ImageColorFeature
        {
            Path = path,
            Length = info.Length,
            WriteTicks = info.LastWriteTimeUtc.Ticks,
            Colors = clusters
        };
        return feature;
    }

    private readonly record struct LabPixel(double L, double A, double B);

    private static List<LabPixel>? LoadSampledPixels(string path, CancellationToken cancellationToken)
    {
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            var image = new BitmapImage();
            image.BeginInit();
            image.CacheOption = BitmapCacheOption.OnLoad;
            image.StreamSource = stream;
            image.DecodePixelWidth = SampleSize;
            image.EndInit();
            image.Freeze();

            var converted = new FormatConvertedBitmap(image, PixelFormats.Bgra32, null, 0);
            converted.Freeze();
            var width = converted.PixelWidth;
            var height = converted.PixelHeight;
            if (width <= 0 || height <= 0) return null;

            var stride = width * 4;
            var buffer = new byte[stride * height];
            converted.CopyPixels(buffer, stride, 0);

            var total = width * height;
            // 均匀下采样到约 1600 个像素，计算量固定且覆盖整张图
            var step = Math.Max(1, total / 1600);
            var samples = new List<LabPixel>(Math.Min(total, 1700));
            for (var i = 0; i < total; i += step)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var offset = i * 4;
                var alpha = buffer[offset + 3];
                if (alpha < 96) continue; // 跳过透明背景
                var b = buffer[offset];
                var g = buffer[offset + 1];
                var r = buffer[offset + 2];
                var (l, a, bb) = ColorLab.FromRgb(r, g, b);
                samples.Add(new LabPixel(l, a, bb));
            }
            return samples;
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch
        {
            return null;
        }
    }

    private static List<DominantColor> Cluster(List<LabPixel> samples)
    {
        if (samples.Count == 0) return new List<DominantColor>();

        var k = Math.Min(ClusterCount, samples.Count);
        var centers = InitializeCenters(samples, k);
        var assignments = new int[samples.Count];

        for (var iteration = 0; iteration < MaxIterations; iteration++)
        {
            // 分配每个采样像素到最近的中心
            for (var i = 0; i < samples.Count; i++)
            {
                var p = samples[i];
                var best = 0;
                var bestDist = double.MaxValue;
                for (var c = 0; c < k; c++)
                {
                    var center = centers[c];
                    var dl = p.L - center.L;
                    var da = p.A - center.A;
                    var db = p.B - center.B;
                    var dist = dl * dl + da * da + db * db;
                    if (dist < bestDist)
                    {
                        bestDist = dist;
                        best = c;
                    }
                }
                assignments[i] = best;
            }

            // 更新中心为簇内均值
            var sumL = new double[k];
            var sumA = new double[k];
            var sumB = new double[k];
            var counts = new int[k];
            for (var i = 0; i < samples.Count; i++)
            {
                var c = assignments[i];
                var p = samples[i];
                sumL[c] += p.L;
                sumA[c] += p.A;
                sumB[c] += p.B;
                counts[c]++;
            }

            var maxMove = 0.0;
            for (var c = 0; c < k; c++)
            {
                if (counts[c] == 0) continue;
                var next = new LabPixel(sumL[c] / counts[c], sumA[c] / counts[c], sumB[c] / counts[c]);
                var old = centers[c];
                maxMove = Math.Max(maxMove, ColorLab.DeltaE(old.L, old.A, old.B, next.L, next.A, next.B));
                centers[c] = next;
            }
            if (maxMove < 0.4) break;
        }

        var weights = new int[k];
        for (var i = 0; i < samples.Count; i++) weights[assignments[i]]++;

        var clusters = new List<DominantColor>();
        for (var c = 0; c < k; c++)
        {
            if (weights[c] == 0) continue;
            var weight = weights[c] / (double)samples.Count;
            if (weight < 0.025) continue;
            var center = centers[c];
            var (r, g, b) = ColorLab.ToRgb(center.L, center.A, center.B);
            clusters.Add(new DominantColor
            {
                R = r,
                G = g,
                B = b,
                L = center.L,
                A = center.A,
                Bb = center.B,
                Weight = weight
            });
        }

        // 合并视觉上几乎一样的簇（ΔE < 8），按占比加权合并
        clusters.Sort((x, y) => y.Weight.CompareTo(x.Weight));
        var merged = new List<DominantColor>();
        foreach (var item in clusters)
        {
            var target = merged.FirstOrDefault(m =>
                ColorLab.DeltaE(m.L, m.A, m.Bb, item.L, item.A, item.Bb) < 8.0);
            if (target is null)
            {
                merged.Add(item);
                continue;
            }
            var total = target.Weight + item.Weight;
            target.L = (target.L * target.Weight + item.L * item.Weight) / total;
            target.A = (target.A * target.Weight + item.A * item.Weight) / total;
            target.Bb = (target.Bb * target.Weight + item.Bb * item.Weight) / total;
            target.Weight = total;
            var (r, g, b) = ColorLab.ToRgb(target.L, target.A, target.Bb);
            target.R = r;
            target.G = g;
            target.B = b;
        }

        merged.Sort((x, y) => y.Weight.CompareTo(x.Weight));
        return merged.Take(ClusterCount).ToList();
    }

    /// <summary>确定性 k-means++ 初始化：第一个中心取第一个采样，后续选择离已有中心最远的样本。</summary>
    private static LabPixel[] InitializeCenters(List<LabPixel> samples, int k)
    {
        var centers = new LabPixel[k];
        centers[0] = samples[0];
        var minDistances = new double[samples.Count];
        for (var i = 0; i < samples.Count; i++)
            minDistances[i] = double.MaxValue;

        for (var c = 1; c < k; c++)
        {
            var prev = centers[c - 1];
            var farthestIndex = 0;
            var farthestDistance = -1.0;
            for (var i = 0; i < samples.Count; i++)
            {
                var p = samples[i];
                var dl = p.L - prev.L;
                var da = p.A - prev.A;
                var db = p.B - prev.B;
                var dist = dl * dl + da * da + db * db;
                if (dist < minDistances[i]) minDistances[i] = dist;
                if (minDistances[i] > farthestDistance)
                {
                    farthestDistance = minDistances[i];
                    farthestIndex = i;
                }
            }
            centers[c] = samples[farthestIndex];
        }
        return centers;
    }
}