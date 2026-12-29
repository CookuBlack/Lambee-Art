// ============================================================================
//  Lambee Art · 羊仔本地 AI 创作台
//  Copyright (c) 2026 Cooku Black (https://github.com/CookuBlack). All rights reserved.
//  Licensed under the Lambee Art Source-Available License 1.0 — output commercial use allowed; software resale prohibited.
//  Author fingerprint: LA-A700-C827-5951  ·  CookuBlack  ·  Lambee Art
// ============================================================================
namespace SheepComfy.Core.ComfyUI;

/// <summary>纯托管生成一张占位风景图（BMP），让 Mock 模式也有可预览的结果。无任何外部依赖。</summary>
public static class PlaceholderImage
{
    public static byte[] CreateLake(int width = 960, int height = 600, double progress = 1.0)
    {
        int rowSize = ((width * 3 + 3) / 4) * 4;
        int dataLen = rowSize * height;
        byte[] bytes = new byte[14 + 40 + dataLen];

        // progress < 1 时把画面与噪点混合，模拟采样过程中的“逐步清晰”
        double noise = Math.Clamp(1.0 - progress, 0, 1);
        uint seed = 12345u;

        using var ms = new MemoryStream(bytes);
        using var bw = new BinaryWriter(ms);
        bw.Write((byte)'B'); bw.Write((byte)'M');
        bw.Write(bytes.Length);
        bw.Write((short)0); bw.Write((short)0); // bfReserved1 / bfReserved2 各 2 字节
        bw.Write(54);
        bw.Write(40); bw.Write(width); bw.Write(height);
        bw.Write((short)1); bw.Write((short)24);
        bw.Write(0); bw.Write(dataLen);
        bw.Write(0); bw.Write(0); bw.Write(0); bw.Write(0);

        for (int row = 0; row < height; row++)
        {
            int y = height - 1 - row; // BMP 自下而上
            double ty = y / (double)height;
            for (int x = 0; x < width; x++)
            {
                var (r, g, b) = Sample(x / (double)width, ty);
                if (noise > 0.001)
                {
                    seed = seed * 1664525u + 1013904223u;
                    double n = ((seed >> 16) & 0xFF) / 255.0 * 2 - 1;
                    r = r * (1 - noise) + (128 + n * 90) * noise;
                    g = g * (1 - noise) + (128 + n * 90) * noise;
                    b = b * (1 - noise) + (128 + n * 90) * noise;
                }
                bw.Write((byte)b); bw.Write((byte)g); bw.Write((byte)r);
            }
            for (int p = 0; p < rowSize - width * 3; p++) bw.Write((byte)0);
        }
        return bytes;
    }

    private static (double r, double g, double b) Sample(double tx, double ty)
    {
        double ridge1 = 0.40 + 0.055 * Math.Sin(tx * 7.5) + 0.028 * Math.Sin(tx * 17 + 1.2);
        double ridge2 = 0.46 + 0.035 * Math.Sin(tx * 11 + 2.0);
        double horizon = 0.53;

        if (ty < ridge1)
        {
            double t = ty / ridge1;
            double r = Lerp(118, 244, t);
            double g = Lerp(143, 186, t);
            double b = Lerp(190, 148, t);
            double dx = tx - 0.72, dy = ty - 0.32;
            double glow = Math.Exp(-(dx * dx * 36 + dy * dy * 130));
            r += glow * 45; g += glow * 32; b += glow * 12;
            return Clamp(r, g, b);
        }
        if (ty < ridge2)
        {
            double shade = Lerp(96, 138, (ty - ridge1) / Math.Max(0.001, ridge2 - ridge1));
            return Clamp(shade * 0.78, shade * 0.92, shade);
        }
        if (ty < horizon)
        {
            double shade = Lerp(70, 52, (ty - ridge2) / Math.Max(0.001, horizon - ridge2));
            return Clamp(shade * 0.8, shade, shade * 1.05);
        }
        {
            double mt = Math.Clamp(1.0 - (ty - horizon) / (1.0 - horizon), 0, 1);
            double ripple = Math.Sin(ty * 420) * 3.5 + Math.Sin(tx * 58 + ty * 90) * 2.5;
            return Clamp(Lerp(72, 205, mt) + ripple, Lerp(88, 158, mt) + ripple, Lerp(106, 132, mt) + ripple);
        }
    }

    private static double Lerp(double a, double b, double t) => a + (b - a) * t;
    private static (double, double, double) Clamp(double r, double g, double b) =>
        (Math.Clamp(r, 0, 255), Math.Clamp(g, 0, 255), Math.Clamp(b, 0, 255));
}
