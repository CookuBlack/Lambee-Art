// ============================================================================
//  Lambee Art · 羊仔本地 AI 创作台
//  Copyright (c) 2026 Cooku Black (https://github.com/CookuBlack). All rights reserved.
//  Licensed under the Lambee Art Source-Available License 1.0 — output commercial use allowed; software resale prohibited.
//  Author fingerprint: LA-3469-31B4-CB31  ·  CookuBlack  ·  Lambee Art
// ============================================================================
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using SheepComfy.Core.Models;

namespace SheepComfy.Plugin.Moss.Services;

/// <summary>
/// 把选框布局（画布 + 选框 + 序号徽标）渲染为一张位图，用于「选框画布 / 生成结果」滑动对比。
/// 画布按输出宽高比例渲染（长边最多 1280 px），配色与 LayoutCanvas 保持一致。
/// </summary>
public static class LayoutSnapshotRenderer
{
    public static BitmapImage? Render(LayoutEditorViewModel? layout)
    {
        if (layout is null) return null;
        var canvasW = Math.Max(16, layout.CanvasWidth);
        var canvasH = Math.Max(16, layout.CanvasHeight);
        var scale = Math.Min(1.0, 1280.0 / Math.Max(canvasW, canvasH));
        var pw = Math.Max(16, (int)Math.Round(canvasW * scale));
        var ph = Math.Max(16, (int)Math.Round(canvasH * scale));

        var background = ResolveBrush("InputBackground", Color.FromRgb(0xF7, 0xF4, 0xEE));
        var borderBrush = ResolveBrush("BorderSoft", Color.FromRgb(0xE3, 0xDD, 0xD2));

        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            dc.DrawRectangle(background, null, new Rect(0, 0, pw, ph));
            dc.DrawRectangle(null, new Pen(borderBrush, 1), new Rect(0.5, 0.5, Math.Max(0, pw - 1), Math.Max(0, ph - 1)));

            foreach (var box in layout.Boxes)
            {
                var x = box.X0 / 1000.0 * pw;
                var y = box.Y0 / 1000.0 * ph;
                var bw = Math.Max(2.0, box.Width / 1000.0 * pw);
                var bh = Math.Max(2.0, box.Height / 1000.0 * ph);
                var color = LayoutBoxPalette.GetColor(box.ColorIndex);
                var fill = new SolidColorBrush(Color.FromArgb(0x30, color.R, color.G, color.B));
                fill.Freeze();
                var border = new SolidColorBrush(color);
                border.Freeze();
                var thickness = Math.Max(1.5, 2.0 * Math.Max(scale, 0.5));
                var radius = Math.Max(3.0, 5.0 * scale);
                dc.DrawRoundedRectangle(fill, new Pen(border, thickness),
                    new Rect(x, y, bw, bh), radius, radius);

                // 序号徽标：与编辑画布一致，左上角彩色圆角标签
                var fontSize = Math.Max(9.0, 10.5 * Math.Max(scale, 0.8));
                var text = new FormattedText(
                    $"#{box.Index}", CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
                    new Typeface(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal),
                    fontSize, Brushes.White, 1.0);
                var padX = 6.0 * Math.Max(scale, 0.8);
                var padY = 2.0 * Math.Max(scale, 0.8);
                var badgeW = text.WidthIncludingTrailingWhitespace + padX * 2;
                var badgeH = text.Height + padY * 1.2;
                var bx = Math.Min(x + 3 * Math.Max(scale, 0.7), Math.Max(0, pw - badgeW));
                var by = Math.Min(y + 3 * Math.Max(scale, 0.7), Math.Max(0, ph - badgeH));
                dc.DrawRoundedRectangle(border, null, new Rect(bx, by, badgeW, badgeH), 4, 4);
                dc.DrawText(text, new Point(bx + padX, by + padY * 0.5));
            }
        }

        var rtb = new RenderTargetBitmap(pw, ph, 96, 96, PixelFormats.Pbgra32);
        rtb.Render(visual);
        rtb.Freeze();

        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(rtb));
        using var ms = new MemoryStream();
        encoder.Save(ms);
        return ImageLoader.FromBytes(ms.ToArray());
    }

    private static Brush ResolveBrush(string key, Color fallback)
    {
        if (Application.Current?.TryFindResource(key) is Brush brush) return brush;
        var solid = new SolidColorBrush(fallback);
        solid.Freeze();
        return solid;
    }
}
