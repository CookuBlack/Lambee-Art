// ============================================================================
//  Lambee Art · 羊仔本地 AI 创作台
//  Copyright (c) 2026 Cooku Black (https://github.com/CookuBlack). All rights reserved.
//  Licensed under the Lambee Art Source-Available License 1.0 — output commercial use allowed; software resale prohibited.
//  Author fingerprint: LA-375C-BD05-9A0B  ·  CookuBlack  ·  Lambee Art
// ============================================================================
using System.Collections;
using System.Collections.Specialized;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using SheepComfy.App.ViewModels;
using SheepComfy.Core.Wpf;

namespace SheepComfy.App.Controls;

/// <summary>
/// 无限画布：把图库图片按瀑布流列排布，并在平面两个方向上周期平铺，
/// 鼠标按住可 360° 拖动平移、滚轮以指针为中心缩放；拖动到边缘时自动循环补充其余图片，没有边界。
/// 只创建视口附近（含预取缓冲）的卡片，拖动/缩放时复用卡片池，保持流畅。
/// </summary>
public sealed class InfiniteCanvasView : Grid
{
    private const double MinZoom = 0.5;
    private const double MaxZoom = 2.0;
    private const double DragThreshold = 5.0;
    private const double ViewPadding = 0.0;
    private const int MaxUniqueColumns = 14;

    public static readonly DependencyProperty ItemsSourceProperty = DependencyProperty.Register(
        nameof(ItemsSource), typeof(IEnumerable), typeof(InfiniteCanvasView),
        new PropertyMetadata(null, OnItemsSourceChanged));

    public static readonly DependencyProperty ColumnWidthProperty = DependencyProperty.Register(
        nameof(ColumnWidth), typeof(double), typeof(InfiniteCanvasView),
        new PropertyMetadata(245.0, OnLayoutMetricChanged));

    public static readonly DependencyProperty SpacingProperty = DependencyProperty.Register(
        nameof(Spacing), typeof(double), typeof(InfiniteCanvasView),
        new PropertyMetadata(12.0, OnLayoutMetricChanged));

    public static readonly DependencyProperty SelectedItemProperty = DependencyProperty.Register(
        nameof(SelectedItem), typeof(GalleryPosterViewModel), typeof(InfiniteCanvasView),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.BindsTwoWayByDefault, OnSelectedItemChanged));

    /// <summary>图库列表数据源（仅取其中的图片条目参与平铺）。</summary>
    public IEnumerable? ItemsSource
    {
        get => (IEnumerable?)GetValue(ItemsSourceProperty);
        set => SetValue(ItemsSourceProperty, value);
    }

    /// <summary>瀑布流列宽（世界坐标，缩放前）。</summary>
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

    /// <summary>当前选中的图片（与图库详情联动）。</summary>
    public GalleryPosterViewModel? SelectedItem
    {
        get => (GalleryPosterViewModel?)GetValue(SelectedItemProperty);
        set => SetValue(SelectedItemProperty, value);
    }

    /// <summary>双击卡片：打开大图查看。</summary>
    public event EventHandler<GalleryPosterViewModel>? ItemActivated;

    /// <summary>右键卡片：请求显示上下文菜单。</summary>
    public event EventHandler<GalleryPosterViewModel>? ItemRightClicked;

    private readonly record struct TileKey(int Column, int Repeat, int Entry);

    private sealed class ColumnLayout
    {
        public int[] ItemIndices = Array.Empty<int>();
        public double[] Tops = Array.Empty<double>();
        public double[] Heights = Array.Empty<double>();
        public double TotalHeight;
    }

    private sealed class TileVisual
    {
        public TileVisual(Border border, Image image)
        {
            Border = border;
            Image = image;
        }

        public Border Border { get; }
        public Image Image { get; }
        public GalleryPosterViewModel? Poster { get; set; }
        public bool IsSelected { get; set; }
    }

    private readonly Canvas _world;
    private readonly ScaleTransform _scale = new(1, 1);
    private readonly TranslateTransform _translate = new(0, 0);
    private readonly TransformGroup _transform = new();
    private readonly Dictionary<TileKey, TileVisual> _active = new();
    private readonly Stack<TileVisual> _pool = new();
    private readonly List<GalleryPosterViewModel> _items = new();

    private ColumnLayout[] _columns = Array.Empty<ColumnLayout>();
    private int _columnPeriod;
    private double _colWidth = 245;
    private double _gap = 12;
    private double _zoom = 1;
    private double _tx;
    private double _ty;
    private Rect _bufferedWorld = Rect.Empty;
    private bool _viewInitialized;
    private bool _pressed;
    private bool _panning;
    private Point _downPoint;
    private Point _lastPoint;
    private GalleryPosterViewModel? _pressedPoster;

    public InfiniteCanvasView()
    {
        ClipToBounds = true;
        Background = Brushes.Transparent;
        Focusable = false;

        _transform.Children.Add(_scale);
        _transform.Children.Add(_translate);
        _world = new Canvas { RenderTransform = _transform, ClipToBounds = false };
        Children.Add(_world);

        Loaded += (_, _) => UpdateTiles(force: true);
        IsVisibleChanged += (_, _) =>
        {
            if (IsVisible) UpdateTiles(force: true);
        };
    }

    /// <summary>重置视图：回到初始位置与 100% 缩放。</summary>
    public void ResetView()
    {
        ResetViewInternal();
        UpdateTiles(force: true);
    }

    private void ResetViewInternal()
    {
        _zoom = 1;
        _tx = ViewPadding;
        _ty = ViewPadding;
        _bufferedWorld = Rect.Empty;
        ApplyTransform();
    }

    // ==================== 依赖属性回调 ====================

    private static void OnItemsSourceChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var view = (InfiniteCanvasView)d;
        if (e.OldValue is INotifyCollectionChanged oldNotify) oldNotify.CollectionChanged -= view.OnSourceCollectionChanged;
        if (e.NewValue is INotifyCollectionChanged newNotify) newNotify.CollectionChanged += view.OnSourceCollectionChanged;
        view.RebuildFromSource();
    }

    private static void OnLayoutMetricChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var view = (InfiniteCanvasView)d;
        view.RebuildLayout();
        view.RecycleAll();
        view.UpdateTiles(force: true);
    }

    private static void OnSelectedItemChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        ((InfiniteCanvasView)d).UpdateSelectionVisuals();
    }

    private void OnSourceCollectionChanged(object? sender, NotifyCollectionChangedEventArgs e) => RebuildFromSource();

    // ==================== 数据与周期布局 ====================

    private void RebuildFromSource()
    {
        _items.Clear();
        if (ItemsSource is not null)
        {
            foreach (var entry in ItemsSource)
            {
                if (entry is GalleryPosterViewModel poster) _items.Add(poster);
            }
        }

        RebuildLayout();
        RecycleAll();
        _bufferedWorld = Rect.Empty;

        if (_items.Count == 0)
        {
            _viewInitialized = false;
            return;
        }

        if (!_viewInitialized)
        {
            _viewInitialized = true;
            ResetViewInternal();
        }
        UpdateTiles(force: true);
    }

    /// <summary>
    /// 为若干列生成周期性的瀑布流布局：每列都包含全部图片（顺序按列号错开），
    /// 列高由图片宽高比决定；同一列图案在横向上每 N 列重复一次、纵向上按列总高重复，从而无限平铺。
    /// </summary>
    private void RebuildLayout()
    {
        _colWidth = Math.Max(80, double.IsNaN(ColumnWidth) ? 245 : ColumnWidth);
        _gap = Math.Max(0, double.IsNaN(Spacing) ? 12 : Spacing);

        var count = _items.Count;
        if (count == 0)
        {
            _columns = Array.Empty<ColumnLayout>();
            _columnPeriod = 0;
            return;
        }

        _columnPeriod = Math.Min(count, MaxUniqueColumns);
        var columns = new ColumnLayout[_columnPeriod];
        for (var cm = 0; cm < _columnPeriod; cm++)
        {
            var offset = (cm * 5 + (cm * cm) / 2) % count;
            var layout = new ColumnLayout
            {
                ItemIndices = new int[count],
                Tops = new double[count],
                Heights = new double[count]
            };
            double y = 0;
            for (var k = 0; k < count; k++)
            {
                var index = (offset + k) % count;
                var aspect = _items[index].AspectRatio;
                if (double.IsNaN(aspect) || aspect <= 0.05) aspect = 1;
                var height = Math.Clamp(_colWidth / aspect, _colWidth * 0.6, _colWidth * 2.3);
                layout.ItemIndices[k] = index;
                layout.Tops[k] = y;
                layout.Heights[k] = height;
                y += height + _gap;
            }
            layout.TotalHeight = Math.Max(y, 1);
            columns[cm] = layout;
        }
        _columns = columns;
    }

    // ==================== 视口虚拟化与平铺 ====================

    private void ApplyTransform()
    {
        _scale.ScaleX = _zoom;
        _scale.ScaleY = _zoom;
        _translate.X = _tx;
        _translate.Y = _ty;
    }

    private void UpdateTiles(bool force = false)
    {
        if (_items.Count == 0 || _columnPeriod == 0 || _columns.Length == 0)
        {
            if (_active.Count > 0) RecycleAll();
            _bufferedWorld = Rect.Empty;
            return;
        }

        var width = ActualWidth;
        var height = ActualHeight;
        if (width <= 1 || height <= 1) return;

        var viewX0 = (0 - _tx) / _zoom;
        var viewY0 = (0 - _ty) / _zoom;
        var viewX1 = (width - _tx) / _zoom;
        var viewY1 = (height - _ty) / _zoom;
        var visible = new Rect(viewX0, viewY0, Math.Max(0, viewX1 - viewX0), Math.Max(0, viewY1 - viewY0));
        if (!force && !_bufferedWorld.IsEmpty && _bufferedWorld.Contains(visible)) return;

        // 视口四周预取一段缓冲：拖动时在到达边缘前就准备好下一批循环图片
        var marginX = Math.Min(420, visible.Width * 0.45);
        var marginY = Math.Min(420, visible.Height * 0.45);
        var x0 = viewX0 - marginX;
        var x1 = viewX1 + marginX;
        var y0 = viewY0 - marginY;
        var y1 = viewY1 + marginY;
        _bufferedWorld = new Rect(x0, y0, Math.Max(0, x1 - x0), Math.Max(0, y1 - y0));

        var pitchX = _colWidth + _gap;
        var cStart = (int)Math.Floor(x0 / pitchX);
        var cEnd = (int)Math.Floor(x1 / pitchX);
        if (cEnd - cStart > 40) cEnd = cStart + 40;

        var desired = new HashSet<TileKey>();
        var pending = new List<(TileKey Key, GalleryPosterViewModel Poster, double X, double Y, double W, double H)>();

        for (var c = cStart; c <= cEnd; c++)
        {
            var cm = ((c % _columnPeriod) + _columnPeriod) % _columnPeriod;
            var layout = _columns[cm];
            var colX = c * pitchX;
            var periodH = layout.TotalHeight;
            var tStart = (int)Math.Floor(y0 / periodH);
            var tEnd = (int)Math.Floor(y1 / periodH);
            if (tEnd - tStart > 12) tEnd = tStart + 12;

            var entries = layout.ItemIndices.Length;
            for (var t = tStart; t <= tEnd; t++)
            {
                var baseY = t * periodH;
                for (var k = 0; k < entries; k++)
                {
                    var top = baseY + layout.Tops[k];
                    if (top > y1) break;
                    var tileHeight = layout.Heights[k];
                    if (top + tileHeight < y0) continue;

                    var key = new TileKey(c, t, k);
                    if (_active.ContainsKey(key))
                    {
                        desired.Add(key);
                        continue;
                    }
                    pending.Add((key, _items[layout.ItemIndices[k]], colX, top, _colWidth, tileHeight));
                }
            }
        }

        // 回收已经移出缓冲区的卡片，放回池中复用
        List<TileKey>? stale = null;
        foreach (var key in _active.Keys)
        {
            if (!desired.Contains(key)) (stale ??= new List<TileKey>()).Add(key);
        }
        if (stale is not null)
        {
            foreach (var key in stale)
            {
                if (!_active.Remove(key, out var tile)) continue;
                ReleaseTile(tile);
            }
        }

        // 为进入缓冲区的新位置复用 / 新建卡片
        foreach (var spec in pending)
        {
            var tile = AcquireTile();
            BindTile(tile, spec.Poster);
            tile.Border.Width = spec.W;
            tile.Border.Height = spec.H;
            Canvas.SetLeft(tile.Border, spec.X);
            Canvas.SetTop(tile.Border, spec.Y);
            _world.Children.Add(tile.Border);
            _active[spec.Key] = tile;
            UpdateTileSelection(tile);
        }
    }

    // ==================== 卡片池 ====================

    private TileVisual AcquireTile()
    {
        if (_pool.Count > 0) return _pool.Pop();
        return CreateTile();
    }

    private TileVisual CreateTile()
    {
        var border = new Border
        {
            CornerRadius = new CornerRadius(14),
            BorderThickness = new Thickness(2),
            ClipToBounds = true,
            Cursor = Cursors.Hand,
            SnapsToDevicePixels = true
        };
        RoundedClip.SetCornerRadius(border, new CornerRadius(14));
        border.SetResourceReference(Border.BackgroundProperty, "PreviewStage");

        var image = new Image
        {
            Stretch = Stretch.UniformToFill,
            IsHitTestVisible = false
        };
        RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.Linear);
        border.Child = image;

        var tile = new TileVisual(border, image);
        border.MouseEnter += (_, _) =>
        {
            if (!tile.IsSelected) border.SetResourceReference(Border.BorderBrushProperty, "ScrollThumbHover");
        };
        border.MouseLeave += (_, _) =>
        {
            if (!tile.IsSelected) border.SetResourceReference(Border.BorderBrushProperty, "BorderSoft");
        };
        return tile;
    }

    private void BindTile(TileVisual tile, GalleryPosterViewModel poster)
    {
        tile.Poster = poster;
        tile.Border.Tag = poster;
        tile.Image.SetBinding(Image.SourceProperty, new Binding(nameof(GalleryPosterViewModel.Thumbnail)) { Source = poster });
        tile.Border.SetBinding(FrameworkElement.ToolTipProperty, new Binding(nameof(GalleryPosterViewModel.PromptPreviewText)) { Source = poster });
    }

    private void ReleaseTile(TileVisual tile)
    {
        _world.Children.Remove(tile.Border);
        BindingOperations.ClearBinding(tile.Image, Image.SourceProperty);
        tile.Image.Source = null;
        BindingOperations.ClearBinding(tile.Border, FrameworkElement.ToolTipProperty);
        tile.Border.ToolTip = null;
        tile.Border.Tag = null;
        tile.Poster = null;
        tile.IsSelected = false;
        _pool.Push(tile);
    }

    private void RecycleAll()
    {
        if (_active.Count == 0) return;
        foreach (var tile in _active.Values) ReleaseTile(tile);
        _active.Clear();
    }

    // ==================== 选中与命中 ====================

    private void UpdateSelectionVisuals()
    {
        foreach (var tile in _active.Values) UpdateTileSelection(tile);
    }

    private void UpdateTileSelection(TileVisual tile)
    {
        var selected = tile.Poster is not null && ReferenceEquals(tile.Poster, SelectedItem);
        tile.IsSelected = selected;
        tile.Border.SetResourceReference(Border.BorderBrushProperty, selected ? "Accent" : "BorderSoft");
    }

    private static GalleryPosterViewModel? FindPoster(DependencyObject? source)
    {
        while (source is not null)
        {
            if (source is Border { Tag: GalleryPosterViewModel poster }) return poster;
            source = source is Visual ? VisualTreeHelper.GetParent(source) : LogicalTreeHelper.GetParent(source);
        }
        return null;
    }

    // ==================== 交互：拖动平移 / 滚轮缩放 / 点击选中 ====================

    protected override void OnRenderSizeChanged(SizeChangedInfo sizeInfo)
    {
        base.OnRenderSizeChanged(sizeInfo);
        UpdateTiles(force: true);
    }

    protected override void OnPreviewMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnPreviewMouseLeftButtonDown(e);
        var poster = FindPoster(e.OriginalSource as DependencyObject);
        if (e.ClickCount == 2)
        {
            _pressed = false;
            _panning = false;
            _pressedPoster = null;
            if (poster is not null)
            {
                SelectedItem = poster;
                ItemActivated?.Invoke(this, poster);
                e.Handled = true;
            }
            return;
        }

        _pressed = true;
        _panning = false;
        _pressedPoster = poster;
        _downPoint = _lastPoint = e.GetPosition(this);
    }

    protected override void OnPreviewMouseMove(MouseEventArgs e)
    {
        base.OnPreviewMouseMove(e);
        if (!_pressed) return;
        if (e.LeftButton != MouseButtonState.Pressed)
        {
            EndPress(releaseCapture: true);
            return;
        }

        var pos = e.GetPosition(this);
        if (!_panning)
        {
            if (Math.Abs(pos.X - _downPoint.X) < DragThreshold && Math.Abs(pos.Y - _downPoint.Y) < DragThreshold)
                return;
            _panning = true;
            Cursor = Cursors.SizeAll;
            ForceCursor = true;
            CaptureMouse();
        }

        _tx += pos.X - _lastPoint.X;
        _ty += pos.Y - _lastPoint.Y;
        _lastPoint = pos;
        ApplyTransform();
        UpdateTiles();
        e.Handled = true;
    }

    protected override void OnPreviewMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        base.OnPreviewMouseLeftButtonUp(e);
        if (!_pressed) return;
        var wasPanning = _panning;
        var poster = _pressedPoster;
        EndPress(releaseCapture: true);
        if (!wasPanning && poster is not null)
        {
            SelectedItem = poster;
            e.Handled = true;
        }
    }

    protected override void OnLostMouseCapture(MouseEventArgs e)
    {
        base.OnLostMouseCapture(e);
        if (_pressed) EndPress(releaseCapture: false);
    }

    protected override void OnPreviewMouseWheel(MouseWheelEventArgs e)
    {
        base.OnPreviewMouseWheel(e);
        if (_items.Count == 0) return;

        // 画布模式只在按住 Ctrl 时用滚轮缩放；普通滚轮用于上下（Shift 左右）平移画布，避免误触缩放
        if ((Keyboard.Modifiers & ModifierKeys.Control) == 0)
        {
            var step = e.Delta * 0.75;
            if ((Keyboard.Modifiers & ModifierKeys.Shift) != 0) _tx += step;
            else _ty += step;
            ApplyTransform();
            UpdateTiles();
            e.Handled = true;
            return;
        }

        var factor = e.Delta > 0 ? 1.12 : 1 / 1.12;
        var newZoom = Math.Clamp(_zoom * factor, MinZoom, MaxZoom);
        if (Math.Abs(newZoom - _zoom) < 0.0005)
        {
            e.Handled = true;
            return;
        }

        // 以鼠标指针为中心缩放：指针下的画面位置保持不动
        var p = e.GetPosition(this);
        var ratio = newZoom / _zoom;
        _tx = p.X - (p.X - _tx) * ratio;
        _ty = p.Y - (p.Y - _ty) * ratio;
        _zoom = newZoom;
        ApplyTransform();
        UpdateTiles(force: true);
        e.Handled = true;
    }

    protected override void OnPreviewMouseRightButtonDown(MouseButtonEventArgs e)
    {
        base.OnPreviewMouseRightButtonDown(e);
        var poster = FindPoster(e.OriginalSource as DependencyObject);
        if (poster is null) return;
        SelectedItem = poster;
        ItemRightClicked?.Invoke(this, poster);
        e.Handled = true;
    }

    private void EndPress(bool releaseCapture)
    {
        _pressed = false;
        _panning = false;
        _pressedPoster = null;
        if (releaseCapture && IsMouseCaptured) ReleaseMouseCapture();
        ForceCursor = false;
        Cursor = Cursors.Arrow;
    }
}
