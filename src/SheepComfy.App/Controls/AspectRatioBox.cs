// ============================================================================
//  Lambee Art · 羊仔本地 AI 创作台
//  Copyright (c) 2026 Cooku Black (https://github.com/CookuBlack). All rights reserved.
//  Licensed under the Lambee Art Source-Available License 1.0 — output commercial use allowed; software resale prohibited.
//  Author fingerprint: LA-4E6E-7DD8-1351  ·  CookuBlack  ·  Lambee Art
// ============================================================================
using System.Windows;
using System.Windows.Controls;

namespace SheepComfy.App.Controls;

/// <summary>
/// 按原始宽高比自适应尺寸的图片容器：给定可用宽度后自动计算高度（并限制在合理范围内），
/// 避免图片切换为纯图展示后仍用固定高度导致裁切或拉伸。常用于瀑布流、流式卡片和详情预览。
/// </summary>
public sealed class AspectRatioBox : Decorator
{
    public static readonly DependencyProperty AspectRatioProperty = DependencyProperty.Register(
        nameof(AspectRatio), typeof(double), typeof(AspectRatioBox),
        new FrameworkPropertyMetadata(1.0, FrameworkPropertyMetadataOptions.AffectsMeasure));

    public static readonly DependencyProperty ClampMinHeightProperty = DependencyProperty.Register(
        nameof(ClampMinHeight), typeof(double), typeof(AspectRatioBox),
        new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsMeasure));

    public static readonly DependencyProperty ClampMaxHeightProperty = DependencyProperty.Register(
        nameof(ClampMaxHeight), typeof(double), typeof(AspectRatioBox),
        new FrameworkPropertyMetadata(double.PositiveInfinity, FrameworkPropertyMetadataOptions.AffectsMeasure));

    /// <summary>宽 / 高。非法值按 1:1 处理。</summary>
    public double AspectRatio
    {
        get => (double)GetValue(AspectRatioProperty);
        set => SetValue(AspectRatioProperty, value);
    }

    public double ClampMinHeight
    {
        get => (double)GetValue(ClampMinHeightProperty);
        set => SetValue(ClampMinHeightProperty, value);
    }

    public double ClampMaxHeight
    {
        get => (double)GetValue(ClampMaxHeightProperty);
        set => SetValue(ClampMaxHeightProperty, value);
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        var ratio = double.IsNaN(AspectRatio) || AspectRatio <= 0.01 ? 1.0 : AspectRatio;

        // 可用宽度由父容器（瀑布流列、列表宽度、详情面板）给出；极端情况下退回到一个稳定默认值。
        var width = double.IsInfinity(availableSize.Width) || availableSize.Width <= 0
            ? 320.0
            : availableSize.Width;

        var height = width / ratio;
        var minHeight = Math.Max(0.0, ClampMinHeight);
        var maxHeight = double.IsNaN(ClampMaxHeight) || ClampMaxHeight <= 0
            ? double.PositiveInfinity
            : ClampMaxHeight;

        height = Math.Clamp(height, minHeight, Math.Max(minHeight, maxHeight));
        if (!double.IsInfinity(availableSize.Height) && availableSize.Height > 0)
            height = Math.Min(height, availableSize.Height);

        var desired = new Size(width, Math.Max(0.0, height));
        Child?.Measure(desired);
        return desired;
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        Child?.Arrange(new Rect(finalSize));
        return finalSize;
    }
}