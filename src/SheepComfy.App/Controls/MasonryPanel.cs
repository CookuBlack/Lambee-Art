// ============================================================================
//  Lambee Art · 羊仔本地 AI 创作台
//  Copyright (c) 2026 Cooku Black (https://github.com/CookuBlack). All rights reserved.
//  Licensed under the Lambee Art Source-Available License 1.0 — output commercial use allowed; software resale prohibited.
//  Author fingerprint: LA-8EA4-6F68-3DDD  ·  CookuBlack  ·  Lambee Art
// ============================================================================
using System.Windows;
using System.Windows.Controls;

namespace SheepComfy.App.Controls;

/// <summary>
/// 瀑布流面板：按可用宽度自动决定列数（列宽固定），每个子项依次放入当前最矮的一列，
/// 从而形成高低错落的瀑布式排布。配合 ListBox 的 ItemTemplate 使用，子项高度由内容自行决定。
/// </summary>
public sealed class MasonryPanel : Panel
{
    public static readonly DependencyProperty ColumnWidthProperty = DependencyProperty.Register(
        nameof(ColumnWidth), typeof(double), typeof(MasonryPanel),
        new FrameworkPropertyMetadata(236.0, FrameworkPropertyMetadataOptions.AffectsMeasure | FrameworkPropertyMetadataOptions.AffectsArrange));

    public static readonly DependencyProperty SpacingProperty = DependencyProperty.Register(
        nameof(Spacing), typeof(double), typeof(MasonryPanel),
        new FrameworkPropertyMetadata(14.0, FrameworkPropertyMetadataOptions.AffectsMeasure | FrameworkPropertyMetadataOptions.AffectsArrange));

    /// <summary>期望列宽（实际列宽在剩余宽度上会略微拉伸以铺满整行）。</summary>
    public double ColumnWidth
    {
        get => (double)GetValue(ColumnWidthProperty);
        set => SetValue(ColumnWidthProperty, value);
    }

    /// <summary>列间距与行间距。</summary>
    public double Spacing
    {
        get => (double)GetValue(SpacingProperty);
        set => SetValue(SpacingProperty, value);
    }

    private int ColumnCount(double width)
    {
        var col = Math.Max(60.0, ColumnWidth);
        var gap = Math.Max(0.0, Spacing);
        return Math.Max(1, (int)Math.Floor((width + gap) / (col + gap)));
    }

    /// <summary>把可用宽度均分给各列，列宽可随窗口轻微伸缩，保证右侧不留大片空白。</summary>
    private double ActualColumnWidth(double width, int columns)
    {
        var gap = Math.Max(0.0, Spacing);
        return Math.Max(60.0, (width - gap * (columns - 1)) / columns);
    }

    private static int ShortestColumn(double[] heights)
    {
        var index = 0;
        for (var i = 1; i < heights.Length; i++)
            if (heights[i] < heights[index]) index = i;
        return index;
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        var gap = Math.Max(0.0, Spacing);
        var width = double.IsInfinity(availableSize.Width) || availableSize.Width <= 0
            ? Math.Max(60.0, ColumnWidth)
            : availableSize.Width;

        var columns = ColumnCount(width);
        var columnWidth = ActualColumnWidth(width, columns);
        var constraint = new Size(columnWidth, double.PositiveInfinity);
        var heights = new double[columns];

        foreach (UIElement child in InternalChildren)
        {
            if (child is null) continue;
            child.Measure(constraint);
            var index = ShortestColumn(heights);
            heights[index] += child.DesiredSize.Height + gap;
        }

        var total = 0.0;
        foreach (var h in heights) total = Math.Max(total, h);
        if (total > 0) total -= gap;
        return new Size(width, Math.Max(0, total));
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        var gap = Math.Max(0.0, Spacing);
        var width = finalSize.Width > 0 ? finalSize.Width : Math.Max(60.0, ColumnWidth);
        var columns = ColumnCount(width);
        var columnWidth = ActualColumnWidth(width, columns);
        var heights = new double[columns];

        foreach (UIElement child in InternalChildren)
        {
            if (child is null) continue;
            var index = ShortestColumn(heights);
            var x = index * (columnWidth + gap);
            var height = double.IsInfinity(child.DesiredSize.Height) ? 0 : child.DesiredSize.Height;
            child.Arrange(new Rect(x, heights[index], columnWidth, height));
            heights[index] += height + gap;
        }

        return finalSize;
    }
}
