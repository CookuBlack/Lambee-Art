// ============================================================================
//  Lambee Art · 羊仔本地 AI 创作台
//  Copyright (c) 2026 Cooku Black (https://github.com/CookuBlack). All rights reserved.
//  Licensed under the Lambee Art Source-Available License 1.0 — output commercial use allowed; software resale prohibited.
//  Author fingerprint: LA-8DED-AEBC-51C2  ·  CookuBlack  ·  Lambee Art
// ============================================================================
using System.Collections.Specialized;
using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using SheepComfy.Plugin.Moss.Services;

namespace SheepComfy.Plugin.Moss;

/// <summary>
/// MOSS 选框生图的可视化画布：按画面尺寸等比显示，支持拖拽新建、移动、四角缩放与右键删除选框。
/// 所有选框坐标以 0–1000 归一化存储，与输出像素尺寸解耦；提交时转换为 MOSS-Image 官方 abs_centralized / yxyx JSON。
/// </summary>
public partial class LayoutCanvas : UserControl
{
    public static readonly DependencyProperty IsEditableProperty =
        DependencyProperty.Register(nameof(IsEditable), typeof(bool), typeof(LayoutCanvas),
            new PropertyMetadata(true, OnIsEditableChanged));

    private enum DragMode { None, Draw, Move, Resize }

    private LayoutEditorViewModel? _vm;
    private DragMode _dragMode;
    private LayoutBoxViewModel? _dragBox;
    private int _resizeCorner = -1;
    private (int X, int Y) _dragStart;
    private (int X0, int Y0, int X1, int Y1) _dragOrigin;
    private (int X0, int Y0, int X1, int Y1) _draft;
    private LayoutBoxViewModel? _lastSelected;

    public LayoutCanvas()
    {
        InitializeComponent();
        DataContextChanged += OnDataContextChanged;
        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
        PreviewKeyDown += OnPreviewKeyDown;
    }

    /// <summary>是否允许交互编辑；为 False 时仅作布局预览展示。</summary>
    public bool IsEditable
    {
        get => (bool)GetValue(IsEditableProperty);
        set => SetValue(IsEditableProperty, value);
    }

    private static void OnIsEditableChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var canvas = (LayoutCanvas)d;
        canvas.ApplyEditableState();
        canvas.Rebuild();
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        Attach(DataContext as LayoutEditorViewModel);
        ApplyEditableState();
        FitCanvas();
    }

    private void OnUnloaded(object sender, RoutedEventArgs e) => Detach();

    private void OnDataContextChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (!IsLoaded) return;
        Detach();
        Attach(e.NewValue as LayoutEditorViewModel);
        FitCanvas();
    }

    private void Attach(LayoutEditorViewModel? vm)
    {
        if (ReferenceEquals(_vm, vm)) return;
        Detach();
        _vm = vm;
        if (_vm is null) return;
        _vm.Boxes.CollectionChanged += OnBoxesChanged;
        _vm.PropertyChanged += OnVmPropertyChanged;
        foreach (var box in _vm.Boxes) box.Changed += OnBoxChanged;
    }

    private void Detach()
    {
        if (_vm is null) return;
        _vm.Boxes.CollectionChanged -= OnBoxesChanged;
        _vm.PropertyChanged -= OnVmPropertyChanged;
        foreach (var box in _vm.Boxes) box.Changed -= OnBoxChanged;
        _vm = null;
    }

    private void ApplyEditableState()
    {
        CanvasHost.Cursor = IsEditable ? Cursors.Cross : Cursors.Arrow;
        CanvasHost.IsHitTestVisible = IsEditable;
    }

    private void OnBoxesChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (e.NewItems is not null)
            foreach (LayoutBoxViewModel box in e.NewItems) box.Changed += OnBoxChanged;
        if (e.OldItems is not null)
            foreach (LayoutBoxViewModel box in e.OldItems) box.Changed -= OnBoxChanged;
        Rebuild();
    }

    private void OnVmPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(LayoutEditorViewModel.CanvasWidth)
            or nameof(LayoutEditorViewModel.CanvasHeight))
        {
            // 画面比例/尺寸变化时必须重新适配画布宽高，否则会沿用旧比例（如换 16:9 仍显示 1:1）
            FitCanvas();
            return;
        }
        if (e.PropertyName == nameof(LayoutEditorViewModel.SelectedBox))
            Rebuild();
    }

    private void OnBoxChanged() => Rebuild();

    private void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (!IsEditable || _vm is null) return;
        if (e.Key == Key.Delete && _vm.SelectedBox is not null)
        {
            _vm.RemoveBox(_vm.SelectedBox);
            e.Handled = true;
            return;
        }
        if (_vm.SelectedBox is { } box && e.Key is Key.Left or Key.Right or Key.Up or Key.Down)
        {
            var step = (Keyboard.Modifiers & ModifierKeys.Shift) == ModifierKeys.Shift ? 50 : 10;
            var dx = e.Key == Key.Left ? -step : e.Key == Key.Right ? step : 0;
            var dy = e.Key == Key.Up ? -step : e.Key == Key.Down ? step : 0;
            box.MoveBy(dx, dy);
            e.Handled = true;
        }
    }

    private void Root_SizeChanged(object sender, SizeChangedEventArgs e) => FitCanvas();

    private void FitCanvas()
    {
        var ratio = _vm is not null && _vm.CanvasHeight > 0
            ? _vm.CanvasWidth / (double)_vm.CanvasHeight
            : 1.0;
        var maxW = Math.Max(60, Root.ActualWidth - 24);
        var maxH = Math.Max(60, Root.ActualHeight - 24);
        double w, h;
        if (maxW / maxH > ratio)
        {
            h = maxH;
            w = h * ratio;
        }
        else
        {
            w = maxW;
            h = w / ratio;
        }
        CanvasHost.Width = Math.Max(60, w);
        CanvasHost.Height = Math.Max(60, h);
        Rebuild();
    }

    private void Rebuild()
    {
        GuidesLayer.Children.Clear();
        BoxesLayer.Children.Clear();
        DraftLayer.Children.Clear();
        var w = CanvasHost.Width;
        var h = CanvasHost.Height;
        if (w <= 0 || h <= 0 || _vm is null) return;

        if (IsEditable)
        {
            // 三分线 + 中心十字，辅助构图（仅编辑模式显示，预览保持干净）
            var guideBrush = new SolidColorBrush(Color.FromArgb(0x26, 0x80, 0x80, 0x80));
            var dashes = new DoubleCollection { 4, 3 };
            for (var i = 1; i <= 2; i++)
            {
                GuidesLayer.Children.Add(new Line
                {
                    X1 = w * i / 3, Y1 = 0, X2 = w * i / 3, Y2 = h,
                    Stroke = guideBrush, StrokeThickness = 1, StrokeDashArray = dashes
                });
                GuidesLayer.Children.Add(new Line
                {
                    X1 = 0, Y1 = h * i / 3, X2 = w, Y2 = h * i / 3,
                    Stroke = guideBrush, StrokeThickness = 1, StrokeDashArray = dashes
                });
            }
        }

        var selected = _vm.SelectedBox;
        var selectionChanged = !ReferenceEquals(_lastSelected, selected);

        // 图层顺序：普通选框在下，当前选中的选框置顶，保证高亮与四角手柄不被遮挡
        foreach (var box in _vm.Boxes)
        {
            if (ReferenceEquals(box, selected)) continue;
            DrawBox(box, w, h, false, false);
        }
        if (selected is not null)
            DrawBox(selected, w, h, true, selectionChanged && IsEditable && _dragMode == DragMode.None);
        _lastSelected = selected;

        if (_dragMode == DragMode.Draw)
            DrawDraft();
    }

    private void DrawBox(LayoutBoxViewModel box, double w, double h, bool selected, bool animate)
    {
        var left = box.X0 / 1000.0 * w;
        var top = box.Y0 / 1000.0 * h;
        var bw = box.Width / 1000.0 * w;
        var bh = box.Height / 1000.0 * h;
        var color = LayoutBoxPalette.GetColor(box.ColorIndex);
        var brush = LayoutBoxPalette.GetBrush(box.ColorIndex);
        var fill = new SolidColorBrush(Color.FromArgb(selected ? (byte)0x3A : (byte)0x22, color.R, color.G, color.B));
        fill.Freeze();

        if (selected)
        {
            // 选中光晕：与选框同色，外扩柔化，突出当前选框位置
            var glowBrush = new SolidColorBrush(Color.FromArgb(0x45, color.R, color.G, color.B));
            glowBrush.Freeze();
            var glow = new Border
            {
                Width = bw + 8,
                Height = bh + 8,
                BorderBrush = glowBrush,
                BorderThickness = new Thickness(4),
                CornerRadius = new CornerRadius(8),
                IsHitTestVisible = false
            };
            Canvas.SetLeft(glow, left - 4);
            Canvas.SetTop(glow, top - 4);
            BoxesLayer.Children.Add(glow);
        }

        var border = new Border
        {
            Width = bw,
            Height = bh,
            Background = fill,
            BorderBrush = brush,
            BorderThickness = selected ? new Thickness(2.5) : new Thickness(1.5),
            CornerRadius = new CornerRadius(5),
            IsHitTestVisible = false,
            ToolTip = string.IsNullOrWhiteSpace(box.Caption)
                ? box.TitleText
                : $"{box.TitleText} · {box.Caption}"
        };
        Canvas.SetLeft(border, left);
        Canvas.SetTop(border, top);
        BoxesLayer.Children.Add(border);

        // 序号徽标独立绘制在框上层，不放进框内部，避免选框较小时文字被裁成「#」
        var badge = new Border
        {
            Background = brush,
            CornerRadius = new CornerRadius(5),
            Padding = new Thickness(6, 2, 6, 2),
            IsHitTestVisible = false
        };
        badge.Child = new TextBlock
        {
            Text = $"#{box.Index}",
            Foreground = Brushes.White,
            FontSize = 10,
            FontWeight = FontWeights.SemiBold
        };
        Canvas.SetLeft(badge, Math.Min(left + 3, Math.Max(0, w - 34)));
        Canvas.SetTop(badge, top + 3);
        BoxesLayer.Children.Add(badge);

        if (selected)
        {
            if (animate && SystemParameters.ClientAreaAnimation)
            {
                border.Opacity = 0.55;
                border.BeginAnimation(OpacityProperty, new DoubleAnimation(1, TimeSpan.FromMilliseconds(180))
                {
                    EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
                });
            }

            if (IsEditable)
            {
                // 四角手柄：任意角均可拖动调整大小
                DrawHandle(left, top, brush);
                DrawHandle(left + bw, top, brush);
                DrawHandle(left, top + bh, brush);
                DrawHandle(left + bw, top + bh, brush);
            }
        }
    }

    private void DrawHandle(double x, double y, Brush brush)
    {
        var handle = new Border
        {
            Width = 12,
            Height = 12,
            Background = Brushes.White,
            BorderBrush = brush,
            BorderThickness = new Thickness(2),
            CornerRadius = new CornerRadius(3),
            IsHitTestVisible = false
        };
        Canvas.SetLeft(handle, x - 6);
        Canvas.SetTop(handle, y - 6);
        BoxesLayer.Children.Add(handle);
    }

    private (int X, int Y) ToNorm(Point point)
    {
        var w = Math.Max(1.0, CanvasHost.ActualWidth);
        var h = Math.Max(1.0, CanvasHost.ActualHeight);
        return ((int)Math.Round(Math.Clamp(point.X / w, 0, 1) * 1000),
                (int)Math.Round(Math.Clamp(point.Y / h, 0, 1) * 1000));
    }

    private LayoutBoxViewModel? HitBox(Point point, out int corner)
    {
        corner = -1;
        if (_vm is null) return null;
        var w = Math.Max(1.0, CanvasHost.ActualWidth);
        var h = Math.Max(1.0, CanvasHost.ActualHeight);

        if (_vm.SelectedBox is { } s)
        {
            var corners = new[]
            {
                (s.X0 / 1000.0 * w, s.Y0 / 1000.0 * h),
                (s.X1 / 1000.0 * w, s.Y0 / 1000.0 * h),
                (s.X0 / 1000.0 * w, s.Y1 / 1000.0 * h),
                (s.X1 / 1000.0 * w, s.Y1 / 1000.0 * h)
            };
            for (var i = 0; i < corners.Length; i++)
            {
                if (Math.Abs(point.X - corners[i].Item1) <= 14 && Math.Abs(point.Y - corners[i].Item2) <= 14)
                {
                    corner = i;
                    return s;
                }
            }
        }

        for (var i = _vm.Boxes.Count - 1; i >= 0; i--)
        {
            var b = _vm.Boxes[i];
            var left = b.X0 / 1000.0 * w;
            var top = b.Y0 / 1000.0 * h;
            var right = b.X1 / 1000.0 * w;
            var bottom = b.Y1 / 1000.0 * h;
            if (point.X >= left && point.X <= right && point.Y >= top && point.Y <= bottom)
                return b;
        }
        return null;
    }

    private void Canvas_MouseDown(object sender, MouseButtonEventArgs e)
    {
        if (!IsEditable || e.ChangedButton != MouseButton.Left || _vm is null) return;
        CanvasHost.Focus();
        Keyboard.Focus(CanvasHost);
        CanvasHost.CaptureMouse();
        var p = e.GetPosition(CanvasHost);
        var n = ToNorm(p);
        var hit = HitBox(p, out var corner);
        _dragStart = n;

        if (corner >= 0 && hit is not null)
        {
            _dragMode = DragMode.Resize;
            _resizeCorner = corner;
            _dragBox = hit;
            _dragOrigin = (hit.X0, hit.Y0, hit.X1, hit.Y1);
        }
        else if (hit is not null)
        {
            _vm.SelectedBox = hit;
            _dragMode = DragMode.Move;
            _dragBox = hit;
            _dragOrigin = (hit.X0, hit.Y0, hit.X1, hit.Y1);
        }
        else
        {
            _dragMode = DragMode.Draw;
            _dragBox = null;
            _draft = (n.X, n.Y, n.X, n.Y);
            DrawDraft();
        }
        e.Handled = true;
    }

    private void Canvas_MouseMove(object sender, MouseEventArgs e)
    {
        if (!IsEditable || _vm is null) return;
        var p = e.GetPosition(CanvasHost);
        var n = ToNorm(p);

        if (_dragMode == DragMode.None)
        {
            var hover = HitBox(p, out var hoverCorner);
            if (hoverCorner >= 0)
                CanvasHost.Cursor = hoverCorner is 0 or 3 ? Cursors.SizeNWSE : Cursors.SizeNESW;
            else if (hover is not null)
                CanvasHost.Cursor = Cursors.SizeAll;
            else
                CanvasHost.Cursor = Cursors.Cross;
            return;
        }

        switch (_dragMode)
        {
            case DragMode.Draw:
                _draft = (_dragStart.X, _dragStart.Y, n.X, n.Y);
                DrawDraft();
                break;
            case DragMode.Move when _dragBox is not null:
                var dx = n.X - _dragStart.X;
                var dy = n.Y - _dragStart.Y;
                _dragBox.SetRect(_dragOrigin.X0 + dx, _dragOrigin.Y0 + dy,
                                 _dragOrigin.X1 + dx, _dragOrigin.Y1 + dy);
                break;
            case DragMode.Resize when _dragBox is not null:
                switch (_resizeCorner)
                {
                    case 0: _dragBox.SetRect(n.X, n.Y, _dragOrigin.X1, _dragOrigin.Y1); break;
                    case 1: _dragBox.SetRect(_dragOrigin.X0, n.Y, n.X, _dragOrigin.Y1); break;
                    case 2: _dragBox.SetRect(n.X, _dragOrigin.Y0, _dragOrigin.X1, n.Y); break;
                    case 3: _dragBox.SetRect(_dragOrigin.X0, _dragOrigin.Y0, n.X, n.Y); break;
                }
                break;
        }
    }

    private void Canvas_MouseUp(object sender, MouseButtonEventArgs e)
    {
        if (_dragMode == DragMode.Draw && _vm is not null)
        {
            var x0 = Math.Min(_draft.X0, _draft.X1);
            var y0 = Math.Min(_draft.Y0, _draft.Y1);
            var x1 = Math.Max(_draft.X0, _draft.X1);
            var y1 = Math.Max(_draft.Y0, _draft.Y1);
            if (x1 - x0 < 60 || y1 - y0 < 60)
            {
                // 单击：在点击位置放一个默认大小的框
                x0 = Math.Clamp(_dragStart.X - 200, 0, 700);
                y0 = Math.Clamp(_dragStart.Y - 250, 0, 700);
                x1 = x0 + 400;
                y1 = y0 + 500;
            }
            _vm.AddBox(x0, y0, x1, y1);
            DraftLayer.Children.Clear();
        }
        EndDrag();
        e.Handled = true;
    }

    private void Canvas_LostMouseCapture(object sender, MouseEventArgs e)
    {
        if (_dragMode == DragMode.Draw) DraftLayer.Children.Clear();
        EndDrag();
    }

    private void EndDrag()
    {
        _dragMode = DragMode.None;
        _dragBox = null;
        _resizeCorner = -1;
        if (CanvasHost.IsMouseCaptured) CanvasHost.ReleaseMouseCapture();
        ApplyEditableState();
    }

    private void Canvas_RightClick(object sender, MouseButtonEventArgs e)
    {
        if (!IsEditable || _vm is null) return;
        var hit = HitBox(e.GetPosition(CanvasHost), out _);
        if (hit is not null) _vm.RemoveBox(hit);
        e.Handled = true;
    }

    private void DrawDraft()
    {
        DraftLayer.Children.Clear();
        var w = CanvasHost.Width;
        var h = CanvasHost.Height;
        var left = Math.Min(_draft.X0, _draft.X1) / 1000.0 * w;
        var top = Math.Min(_draft.Y0, _draft.Y1) / 1000.0 * h;
        var bw = Math.Abs(_draft.X1 - _draft.X0) / 1000.0 * w;
        var bh = Math.Abs(_draft.Y1 - _draft.Y0) / 1000.0 * h;
        var color = LayoutBoxPalette.GetColor(_vm?.Boxes.Count ?? 0);
        var fill = new SolidColorBrush(Color.FromArgb(0x26, color.R, color.G, color.B));
        fill.Freeze();
        var penBrush = new SolidColorBrush(color);
        penBrush.Freeze();
        var rect = new Rectangle
        {
            Width = bw,
            Height = bh,
            Fill = fill,
            Stroke = penBrush,
            StrokeThickness = 1.5,
            StrokeDashArray = new DoubleCollection { 4, 3 }
        };
        Canvas.SetLeft(rect, left);
        Canvas.SetTop(rect, top);
        DraftLayer.Children.Add(rect);
    }
}
