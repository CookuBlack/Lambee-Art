// ============================================================================
//  Lambee Art · 羊仔本地 AI 创作台
//  Copyright (c) 2026 Cooku Black (https://github.com/CookuBlack). All rights reserved.
//  Licensed under the Lambee Art Source-Available License 1.0 — output commercial use allowed; software resale prohibited.
//  Author fingerprint: LA-B517-750A-71C0  ·  CookuBlack  ·  Lambee Art
// ============================================================================
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace SheepComfy.App.Controls;

/// <summary>
/// 图库统一布局面板：同一个面板通过 LayoutMode 在瀑布流 / 自适应网格 / 流式三种排布之间切换。
/// 切换布局只触发一次测量与排列，不更换 ItemsPanel / ItemTemplate，也不会销毁重建卡片容器，
/// 因此切换布局、调整密度和排序时都能保持流畅。
/// </summary>
public sealed class GalleryLayoutPanel : Panel
{
    public const string ModeMasonry = "Masonry";
    public const string ModeGrid = "Grid";
    public const string ModeFlow = "Flow";

    public static readonly DependencyProperty LayoutModeProperty = DependencyProperty.Register(
        nameof(LayoutMode), typeof(string), typeof(GalleryLayoutPanel),
        new FrameworkPropertyMetadata(ModeMasonry,
            FrameworkPropertyMetadataOptions.AffectsMeasure | FrameworkPropertyMetadataOptions.AffectsArrange));

    public static readonly DependencyProperty ColumnWidthProperty = DependencyProperty.Register(
        nameof(ColumnWidth), typeof(double), typeof(GalleryLayoutPanel),
        new FrameworkPropertyMetadata(245.0, FrameworkPropertyMetadataOptions.AffectsMeasure | FrameworkPropertyMetadataOptions.AffectsArrange));

    public static readonly DependencyProperty MinItemWidthProperty = DependencyProperty.Register(
        nameof(MinItemWidth), typeof(double), typeof(GalleryLayoutPanel),
        new FrameworkPropertyMetadata(170.0, FrameworkPropertyMetadataOptions.AffectsMeasure | FrameworkPropertyMetadataOptions.AffectsArrange));

    public static readonly DependencyProperty FlowMaxWidthProperty = DependencyProperty.Register(
        nameof(FlowMaxWidth), typeof(double), typeof(GalleryLayoutPanel),
        new FrameworkPropertyMetadata(650.0, FrameworkPropertyMetadataOptions.AffectsMeasure | FrameworkPropertyMetadataOptions.AffectsArrange));

    public static readonly DependencyProperty SpacingProperty = DependencyProperty.Register(
        nameof(Spacing), typeof(double), typeof(GalleryLayoutPanel),
        new FrameworkPropertyMetadata(12.0, FrameworkPropertyMetadataOptions.AffectsMeasure | FrameworkPropertyMetadataOptions.AffectsArrange));

    /// <summary>网格模式：格子高度 / 宽度，默认 0.82（略偏横向，接近常见生图比例）。</summary>
    public static readonly DependencyProperty ItemHeightRatioProperty = DependencyProperty.Register(
        nameof(ItemHeightRatio), typeof(double), typeof(GalleryLayoutPanel),
        new FrameworkPropertyMetadata(0.82, FrameworkPropertyMetadataOptions.AffectsMeasure | FrameworkPropertyMetadataOptions.AffectsArrange));

    /// <summary>布局模式：Masonry（瀑布流）/ Grid（网格）/ Flow（流式）。</summary>
    public string LayoutMode
    {
        get => (string)GetValue(LayoutModeProperty);
        set => SetValue(LayoutModeProperty, value);
    }

    /// <summary>瀑布流期望列宽（列宽会随剩余空间均分拉伸以铺满整行）。</summary>
    public double ColumnWidth
    {
        get => (double)GetValue(ColumnWidthProperty);
        set => SetValue(ColumnWidthProperty, value);
    }

    /// <summary>网格期望最小格子宽度。</summary>
    public double MinItemWidth
    {
        get => (double)GetValue(MinItemWidthProperty);
        set => SetValue(MinItemWidthProperty, value);
    }

    /// <summary>流式布局大图的最大宽度。</summary>
    public double FlowMaxWidth
    {
        get => (double)GetValue(FlowMaxWidthProperty);
        set => SetValue(FlowMaxWidthProperty, value);
    }

    /// <summary>列间距与行间距。</summary>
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

    private string ResolvedMode()
    {
        var mode = LayoutMode;
        if (string.Equals(mode, ModeGrid, StringComparison.OrdinalIgnoreCase)) return ModeGrid;
        if (string.Equals(mode, ModeFlow, StringComparison.OrdinalIgnoreCase)) return ModeFlow;
        return ModeMasonry;
    }

    // ===== 平滑归位（FLIP）：删除卡片后，其余卡片从旧位置滑到新位置 =====

    private readonly Dictionary<UIElement, Rect> _lastRects = new();
    private readonly Dictionary<UIElement, TranslateTransform> _activeShifts = new();
    private bool _animateNextShift;

    /// <summary>下一次布局排列时，把仍可见的卡片从上一回合的位置平滑滑到新位置（仅动画一次）。</summary>
    public void PrepareSmoothShift()
    {
        if (!SystemParameters.ClientAreaAnimation) return;
        _animateNextShift = true;
    }

    public void CancelSmoothShift() => _animateNextShift = false;

    private double ResolveWidth(double availableWidth, double fallback)
    {
        return double.IsInfinity(availableWidth) || availableWidth <= 0
            ? Math.Max(60.0, fallback)
            : availableWidth;
    }

    // ===== 瀑布流 =====

    private static int MasonryColumns(double width, double columnWidth, double gap) =>
        Math.Max(1, (int)Math.Floor((width + gap) / (Math.Max(60.0, columnWidth) + gap)));

    private static double MasonryActualWidth(double width, int columns, double gap) =>
        Math.Max(60.0, (width - gap * (columns - 1)) / columns);

    private static int ShortestColumn(double[] heights)
    {
        var index = 0;
        for (var i = 1; i < heights.Length; i++)
            if (heights[i] < heights[index]) index = i;
        return index;
    }

    // ===== 自适应网格 =====

    private void ComputeGridMetrics(double width, out int columns, out double itemWidth, out double itemHeight)
    {
        var gap = Math.Max(0.0, Spacing);
        var minWidth = Math.Max(40.0, MinItemWidth);
        columns = Math.Max(1, (int)Math.Floor((width + gap) / (minWidth + gap)));
        itemWidth = Math.Max(40.0, (width - gap * (columns - 1)) / columns);
        var ratio = double.IsNaN(ItemHeightRatio) || ItemHeightRatio <= 0.1 ? 0.82 : ItemHeightRatio;
        itemHeight = Math.Max(40.0, itemWidth * ratio);
    }

    private static double FlowWidth(double availableWidth, double maxWidth)
    {
        var cap = Math.Max(120.0, maxWidth);
        return Math.Min(availableWidth, cap);
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        var mode = ResolvedMode();
        var gap = Math.Max(0.0, Spacing);

        if (mode == ModeFlow)
        {
            var available = ResolveWidth(availableSize.Width, FlowMaxWidth);
            var width = FlowWidth(available, FlowMaxWidth);
            var constraint = new Size(width, double.PositiveInfinity);
            double total = 0;
            var count = 0;
            foreach (UIElement child in InternalChildren)
            {
                if (child is null) continue;
                child.Measure(constraint);
                total += child.DesiredSize.Height;
                count++;
            }
            if (count > 1) total += gap * (count - 1);
            return new Size(available, Math.Max(0, total));
        }

        if (mode == ModeGrid)
        {
            var width = ResolveWidth(availableSize.Width, MinItemWidth);
            ComputeGridMetrics(width, out var columns, out var itemWidth, out var itemHeight);
            var cell = new Size(itemWidth, itemHeight);
            var count = 0;
            foreach (UIElement child in InternalChildren)
            {
                if (child is null) continue;
                child.Measure(cell);
                count++;
            }
            if (count == 0) return new Size(width, 0);
            var rows = (int)Math.Ceiling(count / (double)columns);
            return new Size(width, Math.Max(0.0, rows * itemHeight + (rows - 1) * gap));
        }

        // Masonry
        {
            var width = ResolveWidth(availableSize.Width, ColumnWidth);
            var columns = MasonryColumns(width, ColumnWidth, gap);
            var columnWidth = MasonryActualWidth(width, columns, gap);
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
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        var mode = ResolvedMode();
        var gap = Math.Max(0.0, Spacing);
        var width = finalSize.Width > 0 ? finalSize.Width : ResolveWidth(finalSize.Width, ColumnWidth);
        var placements = new List<(UIElement Child, Rect Rect)>(InternalChildren.Count);

        if (mode == ModeFlow)
        {
            var columnWidth = FlowWidth(width, FlowMaxWidth);
            var x = Math.Max(0, (width - columnWidth) / 2);
            var y = 0.0;
            foreach (UIElement child in InternalChildren)
            {
                if (child is null) continue;
                var height = double.IsInfinity(child.DesiredSize.Height) ? 0 : child.DesiredSize.Height;
                placements.Add((child, new Rect(x, y, columnWidth, height)));
                y += height + gap;
            }
        }
        else if (mode == ModeGrid)
        {
            ComputeGridMetrics(width, out var gridColumns, out var itemWidth, out var itemHeight);
            for (var i = 0; i < InternalChildren.Count; i++)
            {
                var child = InternalChildren[i];
                if (child is null) continue;
                var x = (i % gridColumns) * (itemWidth + gap);
                var y = (i / gridColumns) * (itemHeight + gap);
                placements.Add((child, new Rect(x, y, itemWidth, itemHeight)));
            }
        }
        else
        {
            var columns = MasonryColumns(width, ColumnWidth, gap);
            var columnWidth = MasonryActualWidth(width, columns, gap);
            var heights = new double[columns];
            foreach (UIElement child in InternalChildren)
            {
                if (child is null) continue;
                var index = ShortestColumn(heights);
                var x = index * (columnWidth + gap);
                var height = double.IsInfinity(child.DesiredSize.Height) ? 0 : child.DesiredSize.Height;
                placements.Add((child, new Rect(x, heights[index], columnWidth, height)));
                heights[index] += height + gap;
            }
        }

        ApplyPlacements(placements);
        return finalSize;
    }

    private void ApplyPlacements(List<(UIElement Child, Rect Rect)> placements)
    {
        var animate = _animateNextShift && SystemParameters.ClientAreaAnimation && _lastRects.Count > 0;
        _animateNextShift = false;

        if (!animate)
        {
            foreach (var (child, rect) in placements) child.Arrange(rect);
            RememberRects(placements);
            return;
        }

        var scroll = FindAncestorScrollViewer();
        var viewTop = scroll is not null ? scroll.VerticalOffset - 140 : -1e6;
        var viewBottom = scroll is not null
            ? scroll.VerticalOffset + Math.Max(scroll.ViewportHeight, ActualHeight) + 140
            : 1e6;

        foreach (var (child, rect) in placements)
        {
            child.Arrange(rect);
            if (!_lastRects.TryGetValue(child, out var oldRect)) continue;

            var dx = oldRect.X - rect.X;
            var dy = oldRect.Y - rect.Y;
            if (Math.Abs(dx) < 0.5 && Math.Abs(dy) < 0.5) continue;
            // 尺寸变化（例如列宽改变）不做位移动画，避免拉伸时叠加错位感
            if (Math.Abs(oldRect.Width - rect.Width) > 1 || Math.Abs(oldRect.Height - rect.Height) > 1) continue;
            if (oldRect.Bottom < viewTop && rect.Bottom < viewTop) continue;
            if (oldRect.Y > viewBottom && rect.Y > viewBottom) continue;

            StartShift(child, dx, dy);
        }

        RememberRects(placements);

        if (_activeShifts.Count > 0)
        {
            foreach (var stale in _activeShifts.Keys.Where(k => !_lastRects.ContainsKey(k)).ToList())
                _activeShifts.Remove(stale);
        }
    }

    private void RememberRects(List<(UIElement Child, Rect Rect)> placements)
    {
        _lastRects.Clear();
        foreach (var (child, rect) in placements) _lastRects[child] = rect;
    }

    private ScrollViewer? FindAncestorScrollViewer()
    {
        DependencyObject? current = this;
        while (current is not null)
        {
            if (current is ScrollViewer viewer) return viewer;
            current = VisualTreeHelper.GetParent(current);
        }
        return null;
    }

    private void StartShift(UIElement child, double dx, double dy)
    {
        if (child is not FrameworkElement element) return;

        // 上一次归位动画可能尚未结束：把当前残留偏移叠加到新的起点，连续删除也不会跳一下
        var currentX = 0.0;
        var currentY = 0.0;
        if (_activeShifts.TryGetValue(child, out var existing))
        {
            currentX = existing.X;
            currentY = existing.Y;
        }

        var fromX = dx + currentX;
        var fromY = dy + currentY;
        var translate = new TranslateTransform(fromX, fromY);
        _activeShifts[child] = translate;
        element.RenderTransform = translate;

        var distance = Math.Sqrt(fromX * fromX + fromY * fromY);
        var duration = TimeSpan.FromMilliseconds(Math.Clamp(240 + distance * 0.2, 250, 380));
        var ease = new QuinticEase { EasingMode = EasingMode.EaseOut };
        var slideY = new DoubleAnimation(fromY, 0, duration) { EasingFunction = ease };
        slideY.Completed += (_, _) =>
        {
            if (!_activeShifts.TryGetValue(child, out var current) || !ReferenceEquals(current, translate)) return;
            _activeShifts.Remove(child);
            if (ReferenceEquals(element.RenderTransform, translate)) element.RenderTransform = null;
        };
        translate.BeginAnimation(TranslateTransform.XProperty,
            new DoubleAnimation(fromX, 0, duration) { EasingFunction = ease });
        translate.BeginAnimation(TranslateTransform.YProperty, slideY);
    }
}