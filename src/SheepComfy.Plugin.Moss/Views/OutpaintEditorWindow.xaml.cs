// ============================================================================
//  Lambee Art · 羊仔本地 AI 创作台
//  Copyright (c) 2026 Cooku Black (https://github.com/CookuBlack). All rights reserved.
//  Licensed under the Lambee Art Source-Available License 1.0 — output commercial use allowed; software resale prohibited.
//  Author fingerprint: LA-B03A-00C9-5A9F  ·  CookuBlack  ·  Lambee Art
// ============================================================================
using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using System.Windows.Threading;

namespace SheepComfy.Plugin.Moss;

/// <summary>扩图画布独立窗口：拖动四边/四角调整外扩，可锁定画布比例，也可在选框内拖动原图调整构图。</summary>
public partial class OutpaintEditorWindow : Window
{
    private enum DragMode { None, Left, Right, Top, Bottom, TopLeft, TopRight, BottomLeft, BottomRight, MoveImage }

    private const int DwmwaWindowCornerPreference = 33;
    private const int MaxExpand = 2048;
    private const int AlignStep = 8;

    private static readonly Brush HandleFill = Frozen(Color.FromRgb(0xFF, 0xF9, 0xF3));
    private static readonly Brush HandleBorder = Frozen(Color.FromRgb(0xE8, 0x69, 0x5E));
    private static readonly Brush HandleActiveFill = Frozen(Color.FromRgb(0xE8, 0x69, 0x5E));

    private readonly BitmapImage _image;
    private readonly OutpaintDraft _draft;
    private readonly ScaleTransform _scale = new(1, 1);
    private readonly TranslateTransform _translate = new(0, 0);
    private readonly Dictionary<DragMode, Border> _handles;

    private double _scaleFactor = 1;
    private Rect _canvasRect;
    private Rect _imageRect;

    private DragMode _dragMode;
    private DragMode _hoverMode;
    private Point _lastDragPoint;
    private double _accumContentX;
    private double _accumContentY;
    private int _dragStartLeft, _dragStartTop, _dragStartRight, _dragStartBottom;
    private int _moveAppliedX, _moveAppliedY;
    private bool _redrawQueued;

    // 拖动期间的视图锚定：保持缩放稳定、以原图中心为锚点，松手后再平滑吸附回居中适配
    private double _dragStartScale = 1;
    private Point _dragStartCanvasOrigin;
    private Point _dragAnchorImageCenter;
    private bool _settling;
    private EventHandler? _settleHandler;
    private Stopwatch? _settleClock;
    private double _settleFromScale, _settleFromCx, _settleFromCy;
    private double _settleToScale, _settleToCx, _settleToCy;

    public OutpaintEditorWindow(BitmapImage image, int left, int top, int right, int bottom,
        int baseWidth = 0, int baseHeight = 0)
    {
        InitializeComponent();
        _image = image;
        var bw = baseWidth > 0 ? baseWidth : image.PixelWidth;
        var bh = baseHeight > 0 ? baseHeight : image.PixelHeight;
        _draft = new OutpaintDraft(bw, bh, left, top, right, bottom);
        _draft.PropertyChanged += OnDraftPropertyChanged;
        DataContext = _draft;

        SourceImageView.Source = _image;
        _handles = new Dictionary<DragMode, Border>
        {
            [DragMode.Left] = HandleLeft,
            [DragMode.Right] = HandleRight,
            [DragMode.Top] = HandleTop,
            [DragMode.Bottom] = HandleBottom,
            [DragMode.TopLeft] = HandleTopLeft,
            [DragMode.TopRight] = HandleTopRight,
            [DragMode.BottomLeft] = HandleBottomLeft,
            [DragMode.BottomRight] = HandleBottomRight
        };

        var group = new TransformGroup();
        group.Children.Add(_scale);
        group.Children.Add(_translate);
        RootBorder.RenderTransformOrigin = new Point(0.5, 0.5);
        RootBorder.RenderTransform = group;

        Loaded += (_, _) =>
        {
            PlayOpenAnimation();
            UpdateRatioUi();
            CancelSettle(false);
            UpdateVisuals();
        };
        Closed += (_, _) => CancelSettle(false);
        KeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape) Cancel_Click(this, new RoutedEventArgs());
        };
    }

    public int ResultLeft => _draft.Left;
    public int ResultTop => _draft.Top;
    public int ResultRight => _draft.Right;
    public int ResultBottom => _draft.Bottom;

    private static Brush Frozen(Color color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        var hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd == IntPtr.Zero) return;
        var corner = 2;
        try { DwmSetWindowAttribute(hwnd, DwmwaWindowCornerPreference, ref corner, sizeof(int)); } catch { }
    }

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);

    private void PlayOpenAnimation()
    {
        RootBorder.Opacity = 1;
        if (!SystemParameters.ClientAreaAnimation)
        {
            FadeCover.Visibility = Visibility.Collapsed;
            return;
        }

        _scale.ScaleX = 0.97;
        _scale.ScaleY = 0.97;
        _translate.Y = 12;

        var ease = new QuinticEase { EasingMode = EasingMode.EaseOut };
        var duration = TimeSpan.FromMilliseconds(240);

        // 用顶层遮罩做淡入，避免对 RootBorder 做整体 Opacity 动画导致圆角 / 阴影控件在过渡中变成直角
        FadeCover.Visibility = Visibility.Visible;
        var coverFade = new DoubleAnimation(1, 0, TimeSpan.FromMilliseconds(180))
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
        };
        coverFade.Completed += (_, _) =>
        {
            FadeCover.BeginAnimation(OpacityProperty, null);
            FadeCover.Opacity = 1;
            FadeCover.Visibility = Visibility.Collapsed;
        };
        FadeCover.BeginAnimation(OpacityProperty, coverFade);

        _scale.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(1, duration) { EasingFunction = ease });
        _scale.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(1, duration) { EasingFunction = ease });
        _translate.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(0, duration) { EasingFunction = ease });
    }

    private void TitleBar_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ButtonState != MouseButtonState.Pressed) return;
        if (e.ClickCount == 2) return;
        DragMove();
    }

    private void StageCanvas_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (_dragMode != DragMode.None) return;
        CancelSettle(false);
        RequestRedraw();
    }

    // ===== 数据变更 → 合并到每帧一次重绘 =====

    private void OnDraftPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(OutpaintDraft.IsRatioLocked) or nameof(OutpaintDraft.RatioLabel))
        {
            UpdateRatioUi();
            return;
        }

        if (e.PropertyName is nameof(OutpaintDraft.Left) or nameof(OutpaintDraft.Top)
            or nameof(OutpaintDraft.Right) or nameof(OutpaintDraft.Bottom))
        {
            // 拖动过程中由鼠标事件同步渲染，保证跟手不滞后一帧
            if (_dragMode != DragMode.None) return;
            CancelSettle(false);
            RequestRedraw();
        }
    }

    private void RequestRedraw()
    {
        if (_redrawQueued) return;
        _redrawQueued = true;
        Dispatcher.BeginInvoke(DispatcherPriority.Render, new Action(() =>
        {
            _redrawQueued = false;
            if (IsLoaded && IsVisible) UpdateVisuals();
        }));
    }

    // ===== 画布绘制：所有元素只创建一次，拖动时仅更新尺寸与位置 =====

    private void ComputeTargetLayout(out double scale, out double cx, out double cy)
    {
        var vw = StageCanvas.ActualWidth;
        var vh = StageCanvas.ActualHeight;
        var srcW = (double)_draft.SourceWidth;
        var srcH = (double)_draft.SourceHeight;
        var totalW = srcW + _draft.Left + _draft.Right;
        var totalH = srcH + _draft.Top + _draft.Bottom;

        const double pad = 56;
        scale = Math.Min((vw - pad * 2) / totalW, (vh - pad * 2) / totalH);
        if (scale <= 0) scale = 0.01;
        var cw = totalW * scale;
        var ch = totalH * scale;
        cx = (vw - cw) / 2;
        cy = (vh - ch) / 2;
    }

    private void UpdateVisuals()
    {
        var vw = StageCanvas.ActualWidth;
        var vh = StageCanvas.ActualHeight;
        if (vw < 60 || vh < 60 || _draft.SourceWidth <= 0 || _draft.SourceHeight <= 0) return;

        CancelSettle(false);
        ComputeTargetLayout(out var scale, out var cx, out var cy);
        RenderLayout(scale, cx, cy);
    }

    /// <summary>按给定的缩放与画布左上角位置刷新所有画布元素；只改尺寸和坐标，不重建元素。</summary>
    private void RenderLayout(double scale, double cx, double cy)
    {
        if (scale <= 0) return;
        var srcW = (double)_draft.SourceWidth;
        var srcH = (double)_draft.SourceHeight;
        var totalW = srcW + _draft.Left + _draft.Right;
        var totalH = srcH + _draft.Top + _draft.Bottom;

        _scaleFactor = scale;
        var cw = totalW * scale;
        var ch = totalH * scale;
        _canvasRect = new Rect(cx, cy, cw, ch);

        var ix = cx + _draft.Left * scale;
        var iy = cy + _draft.Top * scale;
        var iw = srcW * scale;
        var ih = srcH * scale;
        _imageRect = new Rect(ix, iy, iw, ih);

        // 外扩区域：透明占位（不再填充红色）
        SetRect(ExpandTop, cx, cy, cw, iy - cy);
        SetRect(ExpandBottom, cx, iy + ih, cw, cy + ch - (iy + ih));
        SetRect(ExpandLeft, cx, iy, ix - cx, ih);
        SetRect(ExpandRight, ix + iw, iy, cx + cw - (ix + iw), ih);

        // 原图与边框
        Canvas.SetLeft(SourceImageView, ix);
        Canvas.SetTop(SourceImageView, iy);
        SourceImageView.Width = iw;
        SourceImageView.Height = ih;
        Canvas.SetLeft(SourceBorder, ix);
        Canvas.SetTop(SourceBorder, iy);
        SourceBorder.Width = iw;
        SourceBorder.Height = ih;

        // 外轮廓
        Canvas.SetLeft(CanvasOutline, cx);
        Canvas.SetTop(CanvasOutline, cy);
        CanvasOutline.Width = cw;
        CanvasOutline.Height = ch;

        // 四边手柄
        PlaceHandle(DragMode.Left, cx - 3.5, cy + ch / 2 - 20);
        PlaceHandle(DragMode.Right, cx + cw - 3.5, cy + ch / 2 - 20);
        PlaceHandle(DragMode.Top, cx + cw / 2 - 20, cy - 3.5);
        PlaceHandle(DragMode.Bottom, cx + cw / 2 - 20, cy + ch - 3.5);

        // 四角手柄
        PlaceHandle(DragMode.TopLeft, cx - 6, cy - 6);
        PlaceHandle(DragMode.TopRight, cx + cw - 6, cy - 6);
        PlaceHandle(DragMode.BottomLeft, cx - 6, cy + ch - 6);
        PlaceHandle(DragMode.BottomRight, cx + cw - 6, cy + ch - 6);
    }

    // ===== 松手后的平滑归位动画 =====

    private void StartSettle(double toScale, double toCx, double toCy, double durationMs)
    {
        CancelSettle(false);
        _settleFromScale = _scaleFactor;
        _settleFromCx = _canvasRect.Left;
        _settleFromCy = _canvasRect.Top;
        _settleToScale = toScale;
        _settleToCx = toCx;
        _settleToCy = toCy;
        _settling = true;
        _settleClock = Stopwatch.StartNew();
        _settleHandler = (_, _) =>
        {
            if (!_settling) return;
            var t = Math.Clamp(_settleClock!.Elapsed.TotalMilliseconds / durationMs, 0, 1);
            var e = 1 - Math.Pow(1 - t, 3);
            var s = _settleFromScale + (_settleToScale - _settleFromScale) * e;
            var x = _settleFromCx + (_settleToCx - _settleFromCx) * e;
            var y = _settleFromCy + (_settleToCy - _settleFromCy) * e;
            if (t >= 1)
            {
                CancelSettle(false);
                RenderLayout(_settleToScale, _settleToCx, _settleToCy);
                return;
            }
            RenderLayout(s, x, y);
        };
        CompositionTarget.Rendering += _settleHandler;
    }

    private void CancelSettle(bool renderFinal)
    {
        if (_settleHandler is not null)
        {
            CompositionTarget.Rendering -= _settleHandler;
            _settleHandler = null;
        }
        _settleClock?.Stop();
        _settleClock = null;
        var wasSettling = _settling;
        _settling = false;
        if (renderFinal && wasSettling)
        {
            var vw = StageCanvas.ActualWidth;
            var vh = StageCanvas.ActualHeight;
            if (vw >= 60 && vh >= 60) RenderLayout(_settleToScale, _settleToCx, _settleToCy);
        }
    }

    private void SettleAfterDrag()
    {
        var vw = StageCanvas.ActualWidth;
        var vh = StageCanvas.ActualHeight;
        if (vw < 60 || vh < 60 || !SystemParameters.ClientAreaAnimation)
        {
            UpdateVisuals();
            return;
        }
        ComputeTargetLayout(out var ts, out var tx, out var ty);
        var needsMove = Math.Abs(ts - _scaleFactor) > 0.0006
                        || Math.Abs(tx - _canvasRect.Left) > 0.5
                        || Math.Abs(ty - _canvasRect.Top) > 0.5;
        if (needsMove) StartSettle(ts, tx, ty, 190);
        else RenderLayout(ts, tx, ty);
    }

    private static void SetRect(Rectangle rect, double x, double y, double w, double h)
    {
        if (w <= 0.4 || h <= 0.4)
        {
            rect.Visibility = Visibility.Collapsed;
            return;
        }
        rect.Visibility = Visibility.Visible;
        Canvas.SetLeft(rect, x);
        Canvas.SetTop(rect, y);
        rect.Width = w;
        rect.Height = h;
    }

    private void PlaceHandle(DragMode mode, double x, double y)
    {
        if (!_handles.TryGetValue(mode, out var handle)) return;
        Canvas.SetLeft(handle, x);
        Canvas.SetTop(handle, y);
    }

    // ===== 拖动交互 =====

    private DragMode HitTest(Point p)
    {
        if (_canvasRect.Width <= 0 || _canvasRect.Height <= 0) return DragMode.None;
        const double edgeHit = 12;
        const double cornerHit = 18;
        var r = _canvasRect;

        var cornerTL = Math.Abs(p.X - r.Left) <= cornerHit && Math.Abs(p.Y - r.Top) <= cornerHit;
        var cornerTR = Math.Abs(p.X - r.Right) <= cornerHit && Math.Abs(p.Y - r.Top) <= cornerHit;
        var cornerBL = Math.Abs(p.X - r.Left) <= cornerHit && Math.Abs(p.Y - r.Bottom) <= cornerHit;
        var cornerBR = Math.Abs(p.X - r.Right) <= cornerHit && Math.Abs(p.Y - r.Bottom) <= cornerHit;

        if (cornerTL) return DragMode.TopLeft;
        if (cornerTR) return DragMode.TopRight;
        if (cornerBL) return DragMode.BottomLeft;
        if (cornerBR) return DragMode.BottomRight;

        var nearLeft = Math.Abs(p.X - r.Left) <= edgeHit && p.Y >= r.Top - 8 && p.Y <= r.Bottom + 8;
        var nearRight = Math.Abs(p.X - r.Right) <= edgeHit && p.Y >= r.Top - 8 && p.Y <= r.Bottom + 8;
        var nearTop = Math.Abs(p.Y - r.Top) <= edgeHit && p.X >= r.Left - 8 && p.X <= r.Right + 8;
        var nearBottom = Math.Abs(p.Y - r.Bottom) <= edgeHit && p.X >= r.Left - 8 && p.X <= r.Right + 8;

        if (nearLeft) return DragMode.Left;
        if (nearRight) return DragMode.Right;
        if (nearTop) return DragMode.Top;
        if (nearBottom) return DragMode.Bottom;

        // 选框内部任意位置均可拖动原图，调整原图在输出画布中的位置
        return r.Contains(p) ? DragMode.MoveImage : DragMode.None;
    }

    private static Cursor CursorFor(DragMode mode) => mode switch
    {
        DragMode.Left or DragMode.Right => Cursors.SizeWE,
        DragMode.Top or DragMode.Bottom => Cursors.SizeNS,
        DragMode.TopLeft or DragMode.BottomRight => Cursors.SizeNWSE,
        DragMode.TopRight or DragMode.BottomLeft => Cursors.SizeNESW,
        DragMode.MoveImage => Cursors.SizeAll,
        _ => Cursors.Arrow
    };

    private void StageCanvas_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        var p = e.GetPosition(StageCanvas);
        var mode = HitTest(p);
        if (mode == DragMode.None) return;

        CancelSettle(true);
        _dragMode = mode;
        _lastDragPoint = p;
        _accumContentX = 0;
        _accumContentY = 0;
        _dragStartLeft = _draft.Left;
        _dragStartTop = _draft.Top;
        _dragStartRight = _draft.Right;
        _dragStartBottom = _draft.Bottom;
        _moveAppliedX = 0;
        _moveAppliedY = 0;
        _dragStartScale = _scaleFactor;
        _dragStartCanvasOrigin = new Point(_canvasRect.Left, _canvasRect.Top);
        _dragAnchorImageCenter = new Point(_imageRect.Left + _imageRect.Width / 2, _imageRect.Top + _imageRect.Height / 2);

        // 拖动期间使用线性采样以保持高帧率，松手后恢复高质量缩放
        RenderOptions.SetBitmapScalingMode(SourceImageView, BitmapScalingMode.Linear);
        StageCanvas.CaptureMouse();
        UpdateHandleHighlight(mode);
        e.Handled = true;
    }

    private void StageCanvas_MouseMove(object sender, MouseEventArgs e)
    {
        var p = e.GetPosition(StageCanvas);
        if (_dragMode == DragMode.None)
        {
            var mode = HitTest(p);
            if (mode != _hoverMode)
            {
                _hoverMode = mode;
                StageCanvas.Cursor = CursorFor(mode);
                UpdateHandleHighlight(mode);
            }
            return;
        }
        if (e.LeftButton != MouseButtonState.Pressed)
        {
            EndDrag();
            return;
        }

        var dxScreen = p.X - _lastDragPoint.X;
        var dyScreen = p.Y - _lastDragPoint.Y;
        _lastDragPoint = p;
        if (Math.Abs(dxScreen) < 0.001 && Math.Abs(dyScreen) < 0.001) return;

        // 按当前显示比例换算为内容像素并累计，画布自动缩放时也不会跳变或丢失位移
        _accumContentX += dxScreen / _scaleFactor;
        _accumContentY += dyScreen / _scaleFactor;

        if (_dragMode == DragMode.MoveImage)
        {
            ApplyImageMove();
            // 画布位置与缩放保持不变，只是原图在框内跟手移动
            RenderLayout(_dragStartScale, _dragStartCanvasOrigin.X, _dragStartCanvasOrigin.Y);
        }
        else
        {
            ApplyHandleResize();
            RenderResizeLayout();
        }
        e.Handled = true;
    }

    /// <summary>
    /// 调整边框时的视图：以原图中心为锚点、尽量保持当前缩放（仅在画布超出可视区域时平滑缩小），
    /// 再把画布夹在舞台内，拖动过程中不再每个像素都重新居中，因此跟手且不跳动。
    /// </summary>
    private void RenderResizeLayout()
    {
        var vw = StageCanvas.ActualWidth;
        var vh = StageCanvas.ActualHeight;
        if (vw < 60 || vh < 60) return;

        var srcW = (double)_draft.SourceWidth;
        var srcH = (double)_draft.SourceHeight;
        var totalW = srcW + _draft.Left + _draft.Right;
        var totalH = srcH + _draft.Top + _draft.Bottom;
        const double dragPad = 16;
        var fit = Math.Min((vw - dragPad * 2) / totalW, (vh - dragPad * 2) / totalH);
        if (fit <= 0) fit = 0.01;
        var scale = Math.Min(_dragStartScale, fit);
        var cw = totalW * scale;
        var ch = totalH * scale;
        var cx = _dragAnchorImageCenter.X - (_draft.Left + srcW / 2.0) * scale;
        var cy = _dragAnchorImageCenter.Y - (_draft.Top + srcH / 2.0) * scale;
        cx = Math.Clamp(cx, dragPad, Math.Max(dragPad, vw - cw - dragPad));
        cy = Math.Clamp(cy, dragPad, Math.Max(dragPad, vh - ch - dragPad));
        RenderLayout(scale, cx, cy);
    }

    /// <summary>在选框内拖动原图：总画布尺寸与比例保持不变，仅在对侧扩展量之间转移。</summary>
    private void ApplyImageMove()
    {
        var minDx = Math.Max(-_dragStartLeft, _dragStartRight - MaxExpand);
        var maxDx = Math.Min(_dragStartRight, MaxExpand - _dragStartLeft);
        var minDy = Math.Max(-_dragStartTop, _dragStartBottom - MaxExpand);
        var maxDy = Math.Min(_dragStartBottom, MaxExpand - _dragStartTop);

        // 1px 连续跟手，松手后不再重新对齐造成回弹跳动（输出时由主界面统一按 8 对齐）
        var dx = Math.Clamp((int)Math.Round(_accumContentX), minDx, maxDx);
        var dy = Math.Clamp((int)Math.Round(_accumContentY), minDy, maxDy);
        if (dx == _moveAppliedX && dy == _moveAppliedY) return;
        _moveAppliedX = dx;
        _moveAppliedY = dy;

        _draft.SetMargins(_dragStartLeft + dx, _dragStartTop + dy, _dragStartRight - dx, _dragStartBottom - dy);
    }

    private void ApplyHandleResize()
    {
        if (!_draft.IsRatioLocked)
        {
            double left = _dragStartLeft, top = _dragStartTop, right = _dragStartRight, bottom = _dragStartBottom;
            switch (_dragMode)
            {
                case DragMode.Left: left = _dragStartLeft - _accumContentX; break;
                case DragMode.Right: right = _dragStartRight + _accumContentX; break;
                case DragMode.Top: top = _dragStartTop - _accumContentY; break;
                case DragMode.Bottom: bottom = _dragStartBottom + _accumContentY; break;
                case DragMode.TopLeft:
                    left = _dragStartLeft - _accumContentX; top = _dragStartTop - _accumContentY; break;
                case DragMode.TopRight:
                    right = _dragStartRight + _accumContentX; top = _dragStartTop - _accumContentY; break;
                case DragMode.BottomLeft:
                    left = _dragStartLeft - _accumContentX; bottom = _dragStartBottom + _accumContentY; break;
                case DragMode.BottomRight:
                    right = _dragStartRight + _accumContentX; bottom = _dragStartBottom + _accumContentY; break;
            }
            _draft.SetMargins(ClampMargin(left), ClampMargin(top), ClampMargin(right), ClampMargin(bottom));
            return;
        }

        var (l, t, r, b) = ComputeLockedMargins(_dragMode, _accumContentX, _accumContentY);
        _draft.SetMargins(l, t, r, b);
    }

    private static int ClampMargin(double v) => Math.Clamp((int)Math.Round(v), 0, MaxExpand);

    private static (int A, int B) DistributeExtra(int extra, int startA, int startB)
    {
        extra = Math.Clamp(extra, 0, MaxExpand * 2);
        var sum = startA + startB;
        var a = sum > 0 ? (int)Math.Round(extra * (double)startA / sum) : extra / 2;
        a = Math.Clamp(a, Math.Max(0, extra - MaxExpand), Math.Min(MaxExpand, extra));
        return (a, extra - a);
    }

    /// <summary>
    /// 比例锁定下的连续缩放：按 1px 粒度实时跟手，另一维按目标比例精确跟随；
    /// 拖边时保持对边位置并按原有构图比例分配另一维，拖角时固定对角。
    /// </summary>
    private (int L, int T, int R, int B) ComputeLockedMargins(DragMode mode, double dx, double dy)
    {
        double q = (double)_draft.RatioW / _draft.RatioH;
        double sw = _draft.SourceWidth;
        double sh = _draft.SourceHeight;
        int sL = _dragStartLeft, sT = _dragStartTop, sR = _dragStartRight, sB = _dragStartBottom;

        if (mode is DragMode.Left or DragMode.Right)
        {
            var dragLeft = mode == DragMode.Left;
            var fixedSide = dragLeft ? sR : sL;
            var wanted = dragLeft ? sL - dx : sR + dx;
            wanted = Math.Clamp(wanted, 0, MaxExpand);
            var minW = Math.Max(sw + fixedSide, q * sh);
            var maxW = Math.Min(sw + fixedSide + MaxExpand, q * (sh + 2.0 * MaxExpand));
            if (maxW < minW) maxW = minW;
            var totalW = Math.Clamp(sw + fixedSide + wanted, minW, maxW);
            var varMargin = Math.Clamp((int)Math.Round(totalW - sw - fixedSide), 0, MaxExpand);
            int l = dragLeft ? varMargin : fixedSide;
            int r = dragLeft ? fixedSide : varMargin;
            var totalH = (sw + l + r) / q;
            var extraH = Math.Clamp((int)Math.Round(totalH - sh), 0, MaxExpand * 2);
            var (t, b) = DistributeExtra(extraH, sT, sB);
            return (l, t, r, b);
        }

        if (mode is DragMode.Top or DragMode.Bottom)
        {
            var dragTop = mode == DragMode.Top;
            var fixedSide = dragTop ? sB : sT;
            var wanted = dragTop ? sT - dy : sB + dy;
            wanted = Math.Clamp(wanted, 0, MaxExpand);
            var minH = Math.Max(sh + fixedSide, sw / q);
            var maxH = Math.Min(sh + fixedSide + MaxExpand, (sw + 2.0 * MaxExpand) / q);
            if (maxH < minH) maxH = minH;
            var totalH = Math.Clamp(sh + fixedSide + wanted, minH, maxH);
            var varMargin = Math.Clamp((int)Math.Round(totalH - sh - fixedSide), 0, MaxExpand);
            int t0 = dragTop ? varMargin : fixedSide;
            int b0 = dragTop ? fixedSide : varMargin;
            var totalW = (sh + t0 + b0) * q;
            var extraW = Math.Clamp((int)Math.Round(totalW - sw), 0, MaxExpand * 2);
            var (l, r) = DistributeExtra(extraW, sL, sR);
            return (l, t0, r, b0);
        }

        // 四角：固定对角，按移动更明显的一维决定新尺寸，另一维等比跟随
        var dragLeftCorner = mode is DragMode.TopLeft or DragMode.BottomLeft;
        var dragTopCorner = mode is DragMode.TopLeft or DragMode.TopRight;
        int fixedH = dragLeftCorner ? sR : sL;
        int fixedV = dragTopCorner ? sB : sT;
        var wantedVarH = (dragLeftCorner ? sL - dx : sR + dx);
        var wantedVarV = (dragTopCorner ? sT - dy : sB + dy);
        wantedVarH = Math.Clamp(wantedVarH, 0, MaxExpand);
        wantedVarV = Math.Clamp(wantedVarV, 0, MaxExpand);
        var desiredW = sw + fixedH + wantedVarH;
        var desiredH = sh + fixedV + wantedVarV;
        var changeW = Math.Abs(desiredW - (sw + sL + sR));
        var changeH = Math.Abs(desiredH - (sh + sT + sB)) * q;

        int lc, tc, rc, bc;
        if (changeW >= changeH)
        {
            var minW = Math.Max(sw + fixedH, q * (sh + fixedV));
            var maxW = Math.Min(sw + fixedH + MaxExpand, q * (sh + fixedV + MaxExpand));
            if (maxW < minW) maxW = minW;
            var totalW = Math.Clamp(desiredW, minW, maxW);
            var varW = Math.Clamp((int)Math.Round(totalW - sw - fixedH), 0, MaxExpand);
            lc = dragLeftCorner ? varW : fixedH;
            rc = dragLeftCorner ? fixedH : varW;
            var totalH = (sw + lc + rc) / q;
            var varV = Math.Clamp((int)Math.Round(totalH - sh - fixedV), 0, MaxExpand);
            tc = dragTopCorner ? varV : fixedV;
            bc = dragTopCorner ? fixedV : varV;
        }
        else
        {
            var minH = Math.Max(sh + fixedV, (sw + fixedH) / q);
            var maxH = Math.Min(sh + fixedV + MaxExpand, (sw + fixedH + MaxExpand) / q);
            if (maxH < minH) maxH = minH;
            var totalH = Math.Clamp(desiredH, minH, maxH);
            var varV = Math.Clamp((int)Math.Round(totalH - sh - fixedV), 0, MaxExpand);
            tc = dragTopCorner ? varV : fixedV;
            bc = dragTopCorner ? fixedV : varV;
            var totalW = (sh + tc + bc) * q;
            var varW = Math.Clamp((int)Math.Round(totalW - sw - fixedH), 0, MaxExpand);
            lc = dragLeftCorner ? varW : fixedH;
            rc = dragLeftCorner ? fixedH : varW;
        }
        return (lc, tc, rc, bc);
    }

    private void StageCanvas_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (_dragMode == DragMode.None) return;
        EndDrag();
        e.Handled = true;
    }

    private void StageCanvas_MouseLeave(object sender, MouseEventArgs e)
    {
        if (_dragMode != DragMode.None) return;
        _hoverMode = DragMode.None;
        StageCanvas.Cursor = Cursors.Arrow;
        UpdateHandleHighlight(DragMode.None);
    }

    private void EndDrag()
    {
        var wasDragging = _dragMode != DragMode.None;
        _dragMode = DragMode.None;
        if (StageCanvas.IsMouseCaptured) StageCanvas.ReleaseMouseCapture();
        _hoverMode = DragMode.None;
        StageCanvas.Cursor = Cursors.Arrow;
        RenderOptions.SetBitmapScalingMode(SourceImageView, BitmapScalingMode.HighQuality);
        UpdateHandleHighlight(DragMode.None);
        if (wasDragging) SettleAfterDrag();
        else RequestRedraw();
    }

    private void UpdateHandleHighlight(DragMode mode)
    {
        foreach (var (dragMode, handle) in _handles)
        {
            var active = dragMode == mode;
            handle.Background = active ? HandleActiveFill : HandleFill;
            handle.BorderBrush = active ? Brushes.White : HandleBorder;
        }
    }

    private static int Snap(double value)
    {
        var snapped = RoundToStep(value, AlignStep);
        return Math.Clamp(snapped, 0, MaxExpand);
    }

    private static int RoundToStep(double value, int step) =>
        (int)Math.Round(value / step, MidpointRounding.AwayFromZero) * step;

    private static int ClampStep(double value, int step)
    {
        var max = MaxExpand * 2;
        if (value <= 0) return 0;
        if (value >= max) return max;
        var snapped = RoundToStep(value, step);
        return Math.Clamp(snapped, 0, max);
    }

    /// <summary>按已有比例分配扩展量；两侧均为 0 时均分。</summary>
    private static (int A, int B) SplitProportional(int extra, int baseA, int baseB, int step)
    {
        extra = Math.Clamp(extra, 0, MaxExpand * 2);
        var weight = baseA + baseB;
        var a = weight > 0 ? (int)Math.Round(extra * (double)baseA / weight) : extra / 2;
        a = AlignInRange(a, extra, step);
        return (a, extra - a);
    }

    /// <summary>保持另一侧（第二侧）不动，把变化量交给被拖动的一侧（第一侧）。</summary>
    private static (int Dragged, int Anchored) SplitAnchoredSecond(int extra, int anchoredSecond, int step)
    {
        extra = Math.Clamp(extra, 0, MaxExpand * 2);
        var dragged = extra - Math.Clamp(anchoredSecond, 0, MaxExpand);
        dragged = AlignInRange(dragged, extra, step);
        return (dragged, extra - dragged);
    }

    /// <summary>保持第一侧不动，把变化量交给第二侧。</summary>
    private static (int Anchored, int Dragged) SplitAnchoredFirst(int extra, int anchoredFirst, int step)
    {
        extra = Math.Clamp(extra, 0, MaxExpand * 2);
        var dragged = extra - Math.Clamp(anchoredFirst, 0, MaxExpand);
        dragged = AlignInRange(dragged, extra, step);
        return (extra - dragged, dragged);
    }

    /// <summary>把数值限制在 [max(0, extra-Max), min(Max, extra)] 且尽量对齐 step。</summary>
    private static int AlignInRange(int value, int extra, int step)
    {
        var lo = Math.Max(0, extra - MaxExpand);
        var hi = Math.Min(MaxExpand, extra);
        value = Math.Clamp(value, lo, hi);
        if (step <= 1) return value;
        var alignedLo = ((lo + step - 1) / step) * step;
        var alignedHi = (hi / step) * step;
        if (alignedLo > alignedHi) return value;
        var aligned = RoundToStep(value, step);
        return Math.Clamp(aligned, alignedLo, alignedHi);
    }

    /// <summary>由画布总宽推算按比例所需的总高度扩展量（8 对齐）。</summary>
    private static int ExtraForWidth(double totalW, double q, double sourceHeight, int step) =>
        ClampStep(totalW / q - sourceHeight, step);

    /// <summary>由画布总高推算按比例所需的总宽度扩展量（8 对齐）。</summary>
    private static int ExtraForHeight(double totalH, double q, double sourceWidth, int step) =>
        ClampStep(totalH * q - sourceWidth, step);

    // ===== 按钮 =====

    private void Preset128_Click(object sender, RoutedEventArgs e) => ApplyQuickPreset(128);
    private void Preset256_Click(object sender, RoutedEventArgs e) => ApplyQuickPreset(256);
    private void Clear_Click(object sender, RoutedEventArgs e) => ApplyQuickPreset(0);

    /// <summary>比例锁定期间快速设置不可用，必须先点击当前比例按钮取消锁定，保证锁定语义不被绕过。</summary>
    private void ApplyQuickPreset(int value)
    {
        if (_draft.IsRatioLocked) return;
        RatioStatus.Visibility = Visibility.Collapsed;
        _draft.SetAll(value);
    }

    private void RatioPreset_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { Tag: string tag }) return;
        var parts = tag.Split(':');
        if (parts.Length != 2 || !int.TryParse(parts[0], out var rw) || !int.TryParse(parts[1], out var rh)) return;

        if (_draft.IsRatioLocked && _draft.RatioW == rw && _draft.RatioH == rh)
        {
            _draft.UnlockRatio();
            RatioStatus.Visibility = Visibility.Collapsed;
        }
        else if (_draft.TryLockRatio(rw, rh))
        {
            RatioStatus.Visibility = Visibility.Collapsed;
        }
        else
        {
            RatioStatus.Text = "原图与目标比例差距过大，扩展像素超出上限（每边最多 2048 px）";
            RatioStatus.Visibility = Visibility.Visible;
        }
        UpdateRatioUi();
    }

    private void UpdateRatioUi()
    {
        var locked = _draft.IsRatioLocked;
        var label = _draft.RatioLabel;
        foreach (var button in RatioGrid.Children.OfType<ToggleButton>())
            button.IsChecked = locked && string.Equals(button.Tag as string, label, StringComparison.Ordinal);

        RatioLockBadge.Visibility = locked ? Visibility.Visible : Visibility.Collapsed;
        RatioLockText.Text = locked ? $"已锁定 {label}" : string.Empty;
        HintText.Text = locked
            ? $"比例已锁定 {label} · 拖四边 / 四角等比缩放 · 拖画面移动构图"
            : "拖动边缘 / 四角调整画布 · 拖动画面移动构图";

        foreach (var quick in new[] { Quick128Button, Quick256Button, ClearButton })
        {
            quick.IsEnabled = !locked;
            quick.Opacity = locked ? 0.45 : 1.0;
        }
    }

    private void Apply_Click(object sender, RoutedEventArgs e)
    {
        DialogResult = true;
    }

    private void Cancel_Click(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
    }

    // ===== 草稿数据：扩图窗口内部的修改在点“完成”前都不会写回主界面 =====

    private sealed class OutpaintDraft : INotifyPropertyChanged
    {
        public event PropertyChangedEventHandler? PropertyChanged;

        private int _left, _top, _right, _bottom;
        private int _ratioW, _ratioH;

        public int SourceWidth { get; }
        public int SourceHeight { get; }

        public bool IsRatioLocked => _ratioW > 0 && _ratioH > 0;
        public int RatioW => _ratioW;
        public int RatioH => _ratioH;
        public string RatioLabel => IsRatioLocked ? $"{_ratioW}:{_ratioH}" : string.Empty;

        public OutpaintDraft(int sourceWidth, int sourceHeight, int left, int top, int right, int bottom)
        {
            SourceWidth = sourceWidth;
            SourceHeight = sourceHeight;
            _left = Math.Clamp(left, 0, MaxExpand);
            _top = Math.Clamp(top, 0, MaxExpand);
            _right = Math.Clamp(right, 0, MaxExpand);
            _bottom = Math.Clamp(bottom, 0, MaxExpand);
        }

        public int Left
        {
            get => _left;
            set => SetSingleMargin(0, value);
        }
        public int Top
        {
            get => _top;
            set => SetSingleMargin(1, value);
        }
        public int Right
        {
            get => _right;
            set => SetSingleMargin(2, value);
        }
        public int Bottom
        {
            get => _bottom;
            set => SetSingleMargin(3, value);
        }

        public string CanvasSummary => $"扩图后 {CanvasWidth} × {CanvasHeight} px（16 对齐）";
        public string SourceSummary => $"基础图：{SourceWidth} × {SourceHeight} px（输入缩放后）";
        public int CanvasWidth => AlignUp16(SourceWidth + _left + _right);
        public int CanvasHeight => AlignUp16(SourceHeight + _top + _bottom);
        private static int AlignUp16(int value) => Math.Max(16, (value + 15) / 16 * 16);
        public string ResultSummary
        {
            get
            {
                var w = CanvasWidth;
                var h = CanvasHeight;
                // 画布宽高向上对齐 16，多出的对齐像素补到右 / 下，与主界面实际发送给工作流的边距一致
                var actualRight = Math.Max(0, w - SourceWidth - _left);
                var actualBottom = Math.Max(0, h - SourceHeight - _top);
                return $"左 {_left} · 上 {_top} · 右 {actualRight} · 下 {actualBottom} px\n" +
                       $"扩图后：{w} × {h} px（{DescribeAspect(w, h)}）";
            }
        }

        private static readonly (int W, int H, string Name)[] KnownRatios =
        {
            (1, 1, "1:1"), (4, 3, "4:3"), (3, 4, "3:4"), (16, 9, "16:9"),
            (9, 16, "9:16"), (3, 2, "3:2"), (2, 3, "2:3")
        };

        private static string DescribeAspect(int w, int h)
        {
            if (w <= 0 || h <= 0) return "—";
            double ratio = (double)w / h;
            var bestName = string.Empty;
            var bestError = double.MaxValue;
            foreach (var (rw, rh, name) in KnownRatios)
            {
                var target = (double)rw / rh;
                var error = Math.Abs(ratio - target) / target;
                if (error < bestError)
                {
                    bestError = error;
                    bestName = name;
                }
            }
            return bestError <= 0.012 ? $"≈ {bestName}" : $"{ratio:F2} : 1";
        }

        // ===== 比例锁定 =====

        public void UnlockRatio()
        {
            if (!IsRatioLocked) return;
            _ratioW = _ratioH = 0;
            NotifyRatioLock();
        }

        /// <summary>锁定到指定比例：先按比例居中扩展成功后再记录锁定状态。</summary>
        public bool TryLockRatio(int rw, int rh)
        {
            if (!TryFindAspectMargins(rw, rh, out var left, out var top, out var right, out var bottom)) return false;
            _ratioW = rw;
            _ratioH = rh;
            _left = left;
            _top = top;
            _right = right;
            _bottom = bottom;
            NotifyRatioLock();
            NotifyMargins();
            return true;
        }

        private void SetSingleMargin(int side, int value)
        {
            value = Math.Clamp(value, 0, MaxExpand);
            if (!IsRatioLocked)
            {
                var changed = false;
                switch (side)
                {
                    case 0 when _left != value: _left = value; changed = true; break;
                    case 1 when _top != value: _top = value; changed = true; break;
                    case 2 when _right != value: _right = value; changed = true; break;
                    case 3 when _bottom != value: _bottom = value; changed = true; break;
                }
                if (changed) NotifyMargins();
                return;
            }

            double q = (double)_ratioW / _ratioH;
            if (side is 0 or 2)
            {
                // 修改左右扩展时保持另一侧不动，上下扩展自动跟随目标比例
                var fixedOpposite = side == 0 ? _right : _left;
                var minW = Math.Max(SourceWidth, SourceHeight * q);
                var maxW = Math.Min(SourceWidth + 2.0 * MaxExpand, q * (SourceHeight + 2.0 * MaxExpand));
                var lo = (int)Math.Clamp(Math.Ceiling(minW - SourceWidth - fixedOpposite), 0, MaxExpand);
                var hi = (int)Math.Clamp(Math.Floor(maxW - SourceWidth - fixedOpposite), 0, MaxExpand);
                value = Math.Clamp(value, Math.Min(lo, hi), Math.Max(lo, hi));

                var current = side == 0 ? _left : _right;
                if (current == value) return;
                if (side == 0) _left = value; else _right = value;

                var extraH = ClampStep((SourceWidth + _left + _right) / q - SourceHeight, 1);
                var (t, b) = SplitProportional(extraH, _top, _bottom, 1);
                _top = t;
                _bottom = b;
            }
            else
            {
                // 修改上下扩展时保持另一侧不动，左右扩展自动跟随目标比例
                var fixedOpposite = side == 1 ? _bottom : _top;
                var minH = Math.Max(SourceHeight, SourceWidth / q);
                var maxH = Math.Min(SourceHeight + 2.0 * MaxExpand, (SourceWidth + 2.0 * MaxExpand) / q);
                var lo = (int)Math.Clamp(Math.Ceiling(minH - SourceHeight - fixedOpposite), 0, MaxExpand);
                var hi = (int)Math.Clamp(Math.Floor(maxH - SourceHeight - fixedOpposite), 0, MaxExpand);
                value = Math.Clamp(value, Math.Min(lo, hi), Math.Max(lo, hi));

                var current = side == 1 ? _top : _bottom;
                if (current == value) return;
                if (side == 1) _top = value; else _bottom = value;

                var extraW = ClampStep((SourceHeight + _top + _bottom) * q - SourceWidth, 1);
                var (l, r) = SplitProportional(extraW, _left, _right, 1);
                _left = l;
                _right = r;
            }
            NotifyMargins();
        }

        public void SetMargins(int left, int top, int right, int bottom)
        {
            left = Math.Clamp(left, 0, MaxExpand);
            top = Math.Clamp(top, 0, MaxExpand);
            right = Math.Clamp(right, 0, MaxExpand);
            bottom = Math.Clamp(bottom, 0, MaxExpand);
            if (_left == left && _top == top && _right == right && _bottom == bottom) return;
            _left = left;
            _top = top;
            _right = right;
            _bottom = bottom;
            NotifyMargins();
        }

        public void SetAll(int value)
        {
            value = Math.Clamp(value, 0, MaxExpand);
            var unlock = IsRatioLocked;
            _ratioW = _ratioH = 0;
            _left = _top = _right = _bottom = value;
            if (unlock) NotifyRatioLock();
            NotifyMargins();
        }

        /// <summary>
        /// 按目标比例居中扩展画布：仅增不减，四向扩展均为 8 的倍数，在 1.2% 误差内取扩展量最小的方案。
        /// </summary>
        private bool TryFindAspectMargins(int ratioW, int ratioH, out int outLeft, out int outTop, out int outRight, out int outBottom)
        {
            outLeft = outTop = outRight = outBottom = 0;
            if (SourceWidth <= 0 || SourceHeight <= 0 || ratioW <= 0 || ratioH <= 0) return false;

            double target = (double)ratioW / ratioH;
            const int maxTotal = MaxExpand * 2;
            int bestExtraW = -1, bestExtraH = -1, bestSum = int.MaxValue;
            double bestError = double.MaxValue;

            // 先要求误差 ≤ 0.5%，在可接受范围内取扩展量最小的方案；无法命中时再放宽到 1.2%
            foreach (var tolerance in new[] { 0.005, 0.012 })
            {
                for (var extraW = 0; extraW <= maxTotal; extraW += AlignStep)
                {
                    var totalW = SourceWidth + extraW;
                    var idealH = totalW * ratioH / (double)ratioW;
                    var centerJ = (int)Math.Round((idealH - SourceHeight) / AlignStep);
                    for (var delta = -1; delta <= 1; delta++)
                    {
                        var j = centerJ + delta;
                        if (j < 0 || j * AlignStep > maxTotal) continue;
                        var extraH = j * AlignStep;
                        var totalH = SourceHeight + extraH;
                        var error = Math.Abs((double)totalW / totalH - target) / target;
                        if (error > tolerance) continue;
                        var sum = extraW + extraH;
                        if (sum < bestSum || (sum == bestSum && error < bestError))
                        {
                            bestSum = sum;
                            bestError = error;
                            bestExtraW = extraW;
                            bestExtraH = extraH;
                        }
                    }
                }
                if (bestExtraW >= 0) break;
            }

            if (bestExtraW < 0) return false;

            var left = bestExtraW / 2 / AlignStep * AlignStep;
            var top = bestExtraH / 2 / AlignStep * AlignStep;
            outLeft = Math.Clamp(left, 0, MaxExpand);
            outRight = Math.Clamp(bestExtraW - left, 0, MaxExpand);
            outTop = Math.Clamp(top, 0, MaxExpand);
            outBottom = Math.Clamp(bestExtraH - top, 0, MaxExpand);
            return true;
        }

        private void NotifyMargins()
        {
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Left)));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Top)));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Right)));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Bottom)));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(CanvasSummary)));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(ResultSummary)));
        }

        private void NotifyRatioLock()
        {
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsRatioLocked)));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(RatioLabel)));
        }
    }
}