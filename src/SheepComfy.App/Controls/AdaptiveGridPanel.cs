// ============================================================================
//  Lambee Art · 羊仔本地 AI 创作台
//  Copyright (c) 2026 Cooku Black (https://github.com/CookuBlack). All rights reserved.
//  Licensed under the Lambee Art Source-Available License 1.0 — output commercial use allowed; software resale prohibited.
//  Author fingerprint: LA-C492-D956-2FC3  ·  CookuBlack  ·  Lambee Art
// ============================================================================
using System.Windows;
using System.Windows.Controls;

namespace SheepComfy.App.Controls;

/// <summary>
/// 自适应网格面板：按可用宽度自动计算列数并均分列宽，始终铺满整行，右侧不再留下大片空白。
/// 每个格子使用统一的宽高比，配合纯图片卡片形成整齐、均匀的网格。
/// </summary>
public sealed class AdaptiveGridPanel : Panel
{
    public static readonly DependencyProperty MinItemWidthProperty = DependencyProperty.Register(
        nameof(MinItemWidth), typeof(double), typeof(AdaptiveGridPanel),
        new FrameworkPropertyMetadata(170.0, FrameworkPropertyMetadataOptions.AffectsMeasure | FrameworkPropertyMetadataOptions.AffectsArrange));

    public static readonly DependencyProperty SpacingProperty = DependencyProperty.Register(
        nameof(Spacing), typeof(double), typeof(AdaptiveGridPanel),
        new FrameworkPropertyMetadata(12.0, FrameworkPropertyMetadataOptions.AffectsMeasure | FrameworkPropertyMetadataOptions.AffectsArrange));

    /// <summary>格子高度 / 宽度，默认 0.82（略偏横向，接近常见生图比例）。</summary>
    public static readonly DependencyProperty ItemHeightRatioProperty = DependencyProperty.Register(
        nameof(ItemHeightRatio), typeof(double), typeof(AdaptiveGridPanel),
        new FrameworkPropertyMetadata(0.82, FrameworkPropertyMetadataOptions.AffectsMeasure | FrameworkPropertyMetadataOptions.AffectsArrange));

    /// <summary>期望的最小格子宽度，实际宽度会随窗口等分伸缩。</summary>
    public double MinItemWidth
    {
        get => (double)GetValue(MinItemWidthProperty);
        set => SetValue(MinItemWidthProperty, value);
    }

    public double Spacing
    {
        get => (double)GetValue(SpacingProperty);
        set => SetValue(SpacingProperty, value);
    }

    public double ItemHeightRatio
    {
        get => (double)GetValue(ItemHeightRatioProperty);
        set => SetValue(ItemHeightRatioProperty, value);
    }

    private void ComputeMetrics(double width, out int columns, out double itemWidth, out double itemHeight)
    {
        var gap = Math.Max(0.0, Spacing);
        var minWidth = Math.Max(40.0, MinItemWidth);
        columns = Math.Max(1, (int)Math.Floor((width + gap) / (minWidth + gap)));
        itemWidth = Math.Max(40.0, (width - gap * (columns - 1)) / columns);
        var ratio = double.IsNaN(ItemHeightRatio) || ItemHeightRatio <= 0.1 ? 0.82 : ItemHeightRatio;
        itemHeight = Math.Max(40.0, itemWidth * ratio);
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        var width = double.IsInfinity(availableSize.Width) || availableSize.Width <= 0
            ? Math.Max(40.0, MinItemWidth)
            : availableSize.Width;

        ComputeMetrics(width, out var columns, out var itemWidth, out var itemHeight);
        var cell = new Size(itemWidth, itemHeight);

        foreach (UIElement child in InternalChildren)
            child?.Measure(cell);

        var count = InternalChildren.Count;
        if (count == 0) return new Size(width, 0);

        var rows = (int)Math.Ceiling(count / (double)columns);
        var gap = Math.Max(0.0, Spacing);
        var totalHeight = rows * itemHeight + (rows - 1) * gap;
        return new Size(width, Math.Max(0.0, totalHeight));
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        var width = finalSize.Width > 0 ? finalSize.Width : Math.Max(40.0, MinItemWidth);
        ComputeMetrics(width, out var columns, out var itemWidth, out var itemHeight);
        var gap = Math.Max(0.0, Spacing);

        for (var i = 0; i < InternalChildren.Count; i++)
        {
            var child = InternalChildren[i];
            if (child is null) continue;
            var row = i / columns;
            var col = i % columns;
            var x = col * (itemWidth + gap);
            var y = row * (itemHeight + gap);
            child.Arrange(new Rect(x, y, itemWidth, itemHeight));
        }

        return finalSize;
    }
}