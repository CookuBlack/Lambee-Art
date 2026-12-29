// ============================================================================
//  Lambee Art · 羊仔本地 AI 创作台
//  Copyright (c) 2026 Cooku Black (https://github.com/CookuBlack). All rights reserved.
//  Licensed under the Lambee Art Source-Available License 1.0 — output commercial use allowed; software resale prohibited.
//  Author fingerprint: LA-F29D-890D-F465  ·  CookuBlack  ·  Lambee Art
// ============================================================================
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using SheepComfy.App.Converters;
using SheepComfy.App.ViewModels;

namespace SheepComfy.App.Views;

/// <summary>
/// 全局资源监视悬浮球视图：承载在独立的透明置顶窗口中，只负责拖动窗口、展开定位与 CPU 环形进度绘制。
/// 窗口外框尺寸完全由可见内容（悬浮球 62×62 或展开面板 344 宽）决定，透明边距不拦截鼠标。
/// </summary>
public partial class ResourceMonitorView : UserControl
{
    private const double OrbSize = 62;
    private const double ShadowMargin = 12;
    private const double EdgeMargin = 14;
    private const double DragThreshold = 4;

    [StructLayout(LayoutKind.Sequential)]
    private struct NativePoint
    {
        public int X;
        public int Y;
    }

    [DllImport("user32.dll")]
    private static extern bool GetCursorPos(out NativePoint point);

    private ResourceMonitorViewModel? _vm;
    private Window? _window;
    private double _orbLeft;
    private double _orbTop;
    private bool _orbPositioned;

    private bool _pointerDown;
    private bool _dragMoved;
    private NativePoint _dragStartCursor;
    private double _dragStartWindowLeft;
    private double _dragStartWindowTop;
    private double _dragDpiX = 1;
    private double _dragDpiY = 1;
    private bool _positioning;

    public ResourceMonitorView()
    {
        InitializeComponent();
        Loaded += OnLoaded;
        Unloaded += (_, _) => AttachViewModel(null);
        SizeChanged += OnSizeChanged;
        DataContextChanged += OnDataContextChanged;
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        _window = Window.GetWindow(this);
        AttachViewModel(DataContext as ResourceMonitorViewModel);
        Dispatcher.BeginInvoke(new Action(() =>
        {
            UpdateCpuArc();
            if (!_orbPositioned) InitializeOrbPosition();
            ApplyWindowLayout(forceCollapsed: true);
        }), DispatcherPriority.Loaded);
    }

    private void OnDataContextChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        AttachViewModel(e.NewValue as ResourceMonitorViewModel);
        UpdateCpuArc();
        if (IsLoaded)
        {
            if (!_orbPositioned) InitializeOrbPosition();
            ApplyWindowLayout(forceCollapsed: true);
        }
    }

    private void AttachViewModel(ResourceMonitorViewModel? vm)
    {
        if (ReferenceEquals(_vm, vm)) return;
        if (_vm is not null) _vm.PropertyChanged -= Vm_PropertyChanged;
        _vm = vm;
        if (_vm is not null) _vm.PropertyChanged += Vm_PropertyChanged;
    }

    private void Vm_PropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(ResourceMonitorViewModel.CpuPercent))
        {
            UpdateCpuArc();
        }
        else if (e.PropertyName == nameof(ResourceMonitorViewModel.IsExpanded))
        {
            // 等绑定完成可见性切换后再布局，确保拿到的是展开面板或悬浮球的最终尺寸
            Dispatcher.BeginInvoke(new Action(() =>
            {
                if (!_orbPositioned) InitializeOrbPosition();
                ApplyWindowLayout(forceCollapsed: false);
            }), DispatcherPriority.Loaded);
        }
    }

    private void OnSizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (!IsLoaded || _vm is null || _positioning || !_vm.IsExpanded) return;
        // 展开面板高度会随“正在释放…”提示行变化，尺寸变化后重新把面板贴回悬浮球附近
        Dispatcher.BeginInvoke(new Action(() =>
        {
            if (_vm is { IsExpanded: true }) PositionExpanded();
        }), DispatcherPriority.Loaded);
    }

    // ===== 全局窗口定位 =====

    private static Rect WorkArea => SystemParameters.WorkArea;

    private static double DefaultOrbLeft => WorkArea.Right - OrbSize - EdgeMargin;
    private static double DefaultOrbTop => WorkArea.Bottom - OrbSize - EdgeMargin;

    private void InitializeOrbPosition()
    {
        if (_vm is null) return;
        var work = WorkArea;
        var x = DefaultOrbLeft + _vm.BallOffsetX;
        var y = DefaultOrbTop + _vm.BallOffsetY;
        _orbLeft = Math.Clamp(x, work.Left + 4, Math.Max(work.Left + 4, work.Right - OrbSize - 4));
        _orbTop = Math.Clamp(y, work.Top + 4, Math.Max(work.Top + 4, work.Bottom - OrbSize - 4));
        _orbPositioned = true;
    }

    private void ApplyWindowLayout(bool forceCollapsed)
    {
        if (_window is null) return;
        _window.UpdateLayout();
        if (forceCollapsed)
        {
            PositionCollapsed();
            return;
        }
        if (_vm is { IsExpanded: true }) PositionExpanded();
        else PositionCollapsed();
    }

    private void PositionCollapsed()
    {
        if (_window is null) return;
        _positioning = true;
        try
        {
            _window.Left = _orbLeft - ShadowMargin;
            _window.Top = _orbTop - ShadowMargin;
        }
        finally
        {
            _positioning = false;
        }
    }

    private void PositionExpanded()
    {
        if (_window is null) return;
        _positioning = true;
        try
        {
            _window.UpdateLayout();
            var w = _window.ActualWidth;
            var h = _window.ActualHeight;
            if (w <= 0 || h <= 0) return;

            var work = WorkArea;
            var left = _orbLeft + OrbSize / 2.0 - w / 2.0;
            left = Math.Clamp(left, work.Left + 4, Math.Max(work.Left + 4, work.Right - w - 4));

            // 优先把面板放在悬浮球上方（面板底部与悬浮球底部对齐）；上方放不下时改放到悬浮球下方
            var aboveTop = _orbTop + OrbSize + ShadowMargin - h;
            double top;
            if (aboveTop >= work.Top + 4) top = aboveTop;
            else top = _orbTop + OrbSize;
            top = Math.Clamp(top, work.Top + 4, Math.Max(work.Top + 4, work.Bottom - h - 4));

            _window.Left = left;
            _window.Top = top;
        }
        finally
        {
            _positioning = false;
        }
    }

    // ===== 悬浮球拖动 =====

    private void Monitor_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (_vm is null || _vm.IsExpanded || _window is null) return;
        if (!IsPointerOverOrb(e.OriginalSource as DependencyObject)) return;
        if (!GetCursorPos(out _dragStartCursor)) return;

        _pointerDown = true;
        _dragMoved = false;
        _dragStartWindowLeft = _window.Left;
        _dragStartWindowTop = _window.Top;
        var dpi = VisualTreeHelper.GetDpi(this);
        _dragDpiX = dpi.DpiScaleX <= 0 ? 1 : dpi.DpiScaleX;
        _dragDpiY = dpi.DpiScaleY <= 0 ? 1 : dpi.DpiScaleY;

        // 捕获在静止的 UserControl 上：拖动时移动的是整个全局窗口，不依赖窗口内部坐标
        CaptureMouse();
        e.Handled = true;
    }

    private void Monitor_PreviewMouseMove(object sender, MouseEventArgs e)
    {
        if (!_pointerDown || _window is null) return;
        if (!GetCursorPos(out var cursor)) return;

        var dx = (cursor.X - _dragStartCursor.X) / _dragDpiX;
        var dy = (cursor.Y - _dragStartCursor.Y) / _dragDpiY;
        if (!_dragMoved && (Math.Abs(dx) > DragThreshold || Math.Abs(dy) > DragThreshold))
        {
            _dragMoved = true;
            Mouse.OverrideCursor = Cursors.SizeAll;
        }
        if (!_dragMoved) return;

        _window.Left = _dragStartWindowLeft + dx;
        _window.Top = _dragStartWindowTop + dy;
        _orbLeft = _window.Left + ShadowMargin;
        _orbTop = _window.Top + ShadowMargin;
        e.Handled = true;
    }

    private void Monitor_PreviewMouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (!_pointerDown) return;
        // 先记录并清理状态，再释放鼠标捕获，避免 LostMouseCapture 同步触发后把拖动误当成点击
        var wasDragged = _dragMoved;
        _pointerDown = false;
        _dragMoved = false;
        if (IsMouseCaptured) ReleaseMouseCapture();
        Mouse.OverrideCursor = null;

        if (wasDragged && _window is not null)
        {
            _orbLeft = _window.Left + ShadowMargin;
            _orbTop = _window.Top + ShadowMargin;
            _vm?.SaveBallOffset(_orbLeft - DefaultOrbLeft, _orbTop - DefaultOrbTop);
            e.Handled = true;
            return;
        }

        // 未拖动视为点击：切换展开 / 收起
        _vm?.ToggleCommand.Execute(null);
        e.Handled = true;
    }

    private void Monitor_LostMouseCapture(object sender, MouseEventArgs e)
    {
        if (!_pointerDown) return;
        _pointerDown = false;
        _dragMoved = false;
        Mouse.OverrideCursor = null;
    }

    private bool IsPointerOverOrb(DependencyObject? source)
    {
        // 点击事件源可能是 Run / Paragraph 等内容元素（不是 Visual），直接调用 VisualTreeHelper.GetParent 会抛异常导致闪退；
        // 这里对 Visual 与内容元素分别沿对应的父链向上查找，直到命中悬浮球按钮。
        var current = source;
        var guard = 0;
        while (current is not null && guard++ < 128)
        {
            if (ReferenceEquals(current, OrbButton)) return true;
            if (current is Visual || current is System.Windows.Media.Media3D.Visual3D)
            {
                current = VisualTreeHelper.GetParent(current);
            }
            else if (current is FrameworkContentElement contentElement)
            {
                current = contentElement.Parent;
            }
            else if (current is System.Windows.ContentElement element)
            {
                current = System.Windows.ContentOperations.GetParent(element);
            }
            else
            {
                current = LogicalTreeHelper.GetParent(current);
            }
        }
        return false;
    }

    // ===== CPU 环形进度 =====

    private void UpdateCpuArc()
    {
        if (OrbArc is null) return;
        if (_vm is null)
        {
            OrbArc.Data = Geometry.Empty;
            return;
        }

        var percent = Math.Clamp(_vm.CpuPercent, 0, 100);
        // 弧线颜色跟随负载语义：正常绿 / 偏高琥珀 / 高负载才变红，不再固定用品牌红
        OrbArc.Stroke = LoadMeterBrushConverter.BrushFor(percent);
        if (percent < 0.5)
        {
            OrbArc.Data = Geometry.Empty;
            return;
        }

        const double center = OrbSize / 2.0;
        const double radius = 25.0;
        var sweep = Math.Min(359.6, percent / 100.0 * 360.0);
        var startAngle = -90.0;
        var endAngle = startAngle + sweep;
        var startPoint = PointOnCircle(center, center, radius, startAngle);
        var endPoint = PointOnCircle(center, center, radius, endAngle);

        var geometry = new StreamGeometry();
        using (var ctx = geometry.Open())
        {
            ctx.BeginFigure(startPoint, isFilled: false, isClosed: false);
            ctx.ArcTo(endPoint, new Size(radius, radius), 0, sweep > 180,
                SweepDirection.Clockwise, isStroked: true, isSmoothJoin: false);
        }
        geometry.Freeze();
        OrbArc.Data = geometry;
    }

    private static Point PointOnCircle(double cx, double cy, double radius, double angleDegrees)
    {
        var rad = angleDegrees * Math.PI / 180.0;
        return new Point(cx + radius * Math.Cos(rad), cy + radius * Math.Sin(rad));
    }
}