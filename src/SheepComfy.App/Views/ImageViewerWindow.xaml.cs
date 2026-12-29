// ============================================================================
//  Lambee Art · 羊仔本地 AI 创作台
//  Copyright (c) 2026 Cooku Black (https://github.com/CookuBlack). All rights reserved.
//  Licensed under the Lambee Art Source-Available License 1.0 — output commercial use allowed; software resale prohibited.
//  Author fingerprint: LA-7084-42CA-07DB  ·  CookuBlack  ·  Lambee Art
// ============================================================================
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;

namespace SheepComfy.App.Views;

/// <summary>历史记录大图查看器：以鼠标为中心平滑滚轮缩放、边界内拖拽平移、双击还原、Esc 关闭。</summary>
public partial class ImageViewerWindow : Window
{
    private const double MinScale = 0.2;
    private const double MaxScale = 8.0;
    private const double WheelZoomStep = 1.16;

    private bool _dragging;
    private bool _closing;
    private Point _lastDragPoint;
    private int _animationVersion;

    // 目标视图状态：滚轮/键盘缩放与拖拽都基于它计算，动画只负责视觉过渡
    private double _viewScale = 1.0;
    private double _viewX;
    private double _viewY;

    public ImageViewerWindow()
    {
        InitializeComponent();
        PreviewKeyDown += OnPreviewKeyDown;
        MouseLeftButtonUp += Window_MouseLeftButtonUp;
        Loaded += OnLoaded;
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        // 模态窗口弹出时确保立刻拿到键盘/鼠标焦点，避免首次点击仅用于激活窗口
        Activate();
        Focus();
        Keyboard.Focus(this);
        if (!SystemParameters.ClientAreaAnimation) return;

        // 全屏查看器登场：背景柔和淡入，画面小幅上浮，避免瞬间硬切到全屏
        Root.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(220))
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
        });
        var slide = new TranslateTransform(0, 14);
        Stage.RenderTransform = slide;
        var move = new DoubleAnimation(0, TimeSpan.FromMilliseconds(280))
        {
            EasingFunction = new QuinticEase { EasingMode = EasingMode.EaseOut }
        };
        move.Completed += (_, _) =>
        {
            if (ReferenceEquals(Stage.RenderTransform, slide)) Stage.RenderTransform = null;
        };
        slide.BeginAnimation(TranslateTransform.YProperty, move);
    }

    private void CloseAnimated()
    {
        if (_closing) return;
        _closing = true;
        // 关闭不再等待动画 Completed：淡出动画遇到窗口失焦/系统关闭动画时会延迟或丢失回调，
        // 表现为需要再点一次关闭。直接 Close() 保证单击一次立即关闭。
        Close();
    }

    private void CloseButton_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
        CloseAnimated();
    }

    /// <summary>判断鼠标是否落在当前缩放/平移后真正显示出来的图像矩形内；图像外的暗色留白单次点击即关闭。</summary>
    private bool IsPointInsideDisplayedImage(Point point)
    {
        var stageW = Stage.ActualWidth;
        var stageH = Stage.ActualHeight;
        if (stageW <= 0 || stageH <= 0) return false;
        if (ViewerImage.Source is not BitmapSource bitmap || bitmap.PixelWidth <= 0 || bitmap.PixelHeight <= 0)
            return false;

        var fit = Math.Min(stageW / bitmap.PixelWidth, stageH / bitmap.PixelHeight);
        var contentW = bitmap.PixelWidth * fit;
        var contentH = bitmap.PixelHeight * fit;
        var left = (stageW - contentW) / 2;
        var top = (stageH - contentH) / 2;
        var scale = Math.Max(0.0001, Scale.ScaleX);

        // 变换顺序：先绕画面中心缩放，再平移屏幕像素
        var imageX = (point.X - stageW / 2 - Translate.X) / scale + stageW / 2;
        var imageY = (point.Y - stageH / 2 - Translate.Y) / scale + stageH / 2;
        return imageX >= left && imageX <= left + contentW && imageY >= top && imageY <= top + contentH;
    }

    /// <summary>以模态方式展示图片，并可指定标题。</summary>
    public static void Show(Window? owner, ImageSource image, string title = "查看图片")
    {
        var window = new ImageViewerWindow { Owner = owner, Title = title };
        window.ViewerImage.Source = image;
        if (image is BitmapSource source && source.PixelWidth > 0 && source.PixelHeight > 0)
            window.SizeText.Text = $"{source.PixelWidth} × {source.PixelHeight} px";
        else
            window.SizeText.Visibility = Visibility.Collapsed;
        window.ShowDialog();
    }

    private void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape) CloseAnimated();
        else if (e.Key == Key.Add || e.Key == Key.OemPlus) Zoom(1.18, null, animate: true, fromKey: true);
        else if (e.Key == Key.Subtract || e.Key == Key.OemMinus) Zoom(1 / 1.18, null, animate: true, fromKey: true);
        else if (e.Key == Key.D0 || e.Key == Key.NumPad0) ResetView(animate: true);
    }

    /// <summary>整个窗口接管滚轮，鼠标在画面外缘或提示条上也能继续缩放。</summary>
    private void Window_PreviewMouseWheel(object sender, MouseWheelEventArgs e)
    {
        if (e.Delta == 0) return;
        var width = Stage.ActualWidth;
        var height = Stage.ActualHeight;
        var anchor = width > 0 && height > 0 ? e.GetPosition(Stage) : new Point();
        if (width > 0 && height > 0)
        {
            anchor = new Point(Math.Clamp(anchor.X, 0, width), Math.Clamp(anchor.Y, 0, height));
        }
        // 按实际滚动量换算，兼容高精度触摸板与一次滚动多格的鼠标
        var notches = Math.Clamp(e.Delta / 120.0, -4.0, 4.0);
        Zoom(Math.Pow(WheelZoomStep, notches), anchor, animate: true);
        e.Handled = true;
    }

    private void Zoom(double factor, Point? anchor = null, bool animate = false, bool fromKey = false)
    {
        if (double.IsNaN(factor) || double.IsInfinity(factor) || factor <= 0) return;

        var current = _viewScale;
        var target = Math.Clamp(current * factor, MinScale, MaxScale);
        if (Math.Abs(target - current) < 0.0005) return;

        var tx = _viewX;
        var ty = _viewY;
        var stageW = Stage.ActualWidth;
        var stageH = Stage.ActualHeight;
        if (stageW > 0 && stageH > 0)
        {
            var centerX = stageW / 2;
            var centerY = stageH / 2;
            var anchorPoint = anchor ?? new Point(centerX, centerY);
            var kx = anchorPoint.X - centerX;
            var ky = anchorPoint.Y - centerY;
            var ratio = target / current;
            // 让鼠标（或画面中心）下的图像点在缩放前后保持在屏幕同一位置
            tx = kx - ratio * (kx - tx);
            ty = ky - ratio * (ky - ty);
        }

        (tx, ty) = ClampTranslation(tx, ty, target);
        _viewScale = target;
        _viewX = tx;
        _viewY = ty;
        ZoomText.Text = $"{target * 100:F0}%";

        if (animate && SystemParameters.ClientAreaAnimation)
            AnimateToView(TimeSpan.FromMilliseconds(fromKey ? 150 : 110));
        else
            ApplyViewImmediately();
    }

    private void ResetView(bool animate)
    {
        EndDrag();
        _viewScale = 1;
        _viewX = 0;
        _viewY = 0;
        ZoomText.Text = "100%";
        if (animate && SystemParameters.ClientAreaAnimation)
            AnimateToView(TimeSpan.FromMilliseconds(160));
        else
            ApplyViewImmediately();
    }

    /// <summary>限制平移范围：放大时图像始终铺满舞台，缩小时图像不会被拖出舞台外。</summary>
    private (double X, double Y) ClampTranslation(double tx, double ty, double scale)
    {
        var stageW = Stage.ActualWidth;
        var stageH = Stage.ActualHeight;
        if (stageW <= 0 || stageH <= 0) return (tx, ty);

        double contentW = stageW;
        double contentH = stageH;
        if (ViewerImage.Source is BitmapSource bitmap && bitmap.PixelWidth > 0 && bitmap.PixelHeight > 0)
        {
            var fit = Math.Min(stageW / bitmap.PixelWidth, stageH / bitmap.PixelHeight);
            contentW = bitmap.PixelWidth * fit;
            contentH = bitmap.PixelHeight * fit;
        }

        var shownW = contentW * scale;
        var shownH = contentH * scale;
        var limitX = Math.Max(0, Math.Abs(shownW - stageW) / 2);
        var limitY = Math.Max(0, Math.Abs(shownH - stageH) / 2);
        return (Math.Clamp(tx, -limitX, limitX), Math.Clamp(ty, -limitY, limitY));
    }

    private void AnimateToView(TimeSpan duration)
    {
        var fromScale = Scale.ScaleX;
        var fromX = Translate.X;
        var fromY = Translate.Y;
        ClearTransformAnimations();
        // 把当前画面定格为基础值，再从当前状态平滑动画到新的目标状态
        Scale.ScaleX = Scale.ScaleY = fromScale;
        Translate.X = fromX;
        Translate.Y = fromY;

        var version = _animationVersion;
        var toScale = _viewScale;
        var toX = _viewX;
        var toY = _viewY;
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        var animScaleX = new DoubleAnimation(fromScale, toScale, duration) { EasingFunction = ease };
        var animScaleY = new DoubleAnimation(fromScale, toScale, duration) { EasingFunction = ease };
        var animX = new DoubleAnimation(fromX, toX, duration) { EasingFunction = ease };
        var animY = new DoubleAnimation(fromY, toY, duration) { EasingFunction = ease };
        animX.Completed += (_, _) =>
        {
            if (version != _animationVersion) return;
            ClearTransformAnimations();
            Scale.ScaleX = Scale.ScaleY = _viewScale;
            Translate.X = _viewX;
            Translate.Y = _viewY;
        };

        Scale.BeginAnimation(ScaleTransform.ScaleXProperty, animScaleX);
        Scale.BeginAnimation(ScaleTransform.ScaleYProperty, animScaleY);
        Translate.BeginAnimation(TranslateTransform.XProperty, animX);
        Translate.BeginAnimation(TranslateTransform.YProperty, animY);
    }

    private void ApplyViewImmediately()
    {
        ClearTransformAnimations();
        Scale.ScaleX = Scale.ScaleY = _viewScale;
        Translate.X = _viewX;
        Translate.Y = _viewY;
    }

    private void ClearTransformAnimations()
    {
        _animationVersion++;
        Scale.BeginAnimation(ScaleTransform.ScaleXProperty, null);
        Scale.BeginAnimation(ScaleTransform.ScaleYProperty, null);
        Translate.BeginAnimation(TranslateTransform.XProperty, null);
        Translate.BeginAnimation(TranslateTransform.YProperty, null);
    }

    /// <summary>开始拖动前把动画中的画面定格，并把目标状态同步为当前显示状态。</summary>
    private void CommitCurrentViewForDrag()
    {
        var scale = Scale.ScaleX;
        var x = Translate.X;
        var y = Translate.Y;
        ClearTransformAnimations();
        Scale.ScaleX = Scale.ScaleY = scale;
        Translate.X = x;
        Translate.Y = y;
        _viewScale = Math.Clamp(scale, MinScale, MaxScale);
        _viewX = x;
        _viewY = y;
        ZoomText.Text = $"{_viewScale * 100:F0}%";
    }

    private void Image_Click(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
        if (_closing) return;

        // 点击图像外的暗色背景：单次点击直接关闭（与主流看图工具一致）
        if (!IsPointInsideDisplayedImage(e.GetPosition(Stage)))
        {
            CloseAnimated();
            return;
        }

        if (e.ClickCount == 2)
        {
            ResetView(animate: true);
            return;
        }

        CommitCurrentViewForDrag();
        _dragging = true;
        _lastDragPoint = e.GetPosition(Stage);
        Stage.CaptureMouse();
    }

    private void Stage_MouseMove(object sender, MouseEventArgs e)
    {
        if (!_dragging) return;
        if (e.LeftButton != MouseButtonState.Pressed)
        {
            EndDrag();
            return;
        }

        var position = e.GetPosition(Stage);
        var dx = position.X - _lastDragPoint.X;
        var dy = position.Y - _lastDragPoint.Y;
        _lastDragPoint = position;
        if (Math.Abs(dx) < 0.001 && Math.Abs(dy) < 0.001) return;

        // 平移量直接使用屏幕像素增量，缩放后拖动依旧跟手，不会按缩放倍率放大
        ApplyDragDelta(dx, dy);
        e.Handled = true;
    }

    private void ApplyDragDelta(double dx, double dy)
    {
        var (x, y) = ClampTranslation(_viewX + dx, _viewY + dy, _viewScale);
        _viewX = x;
        _viewY = y;
        Translate.X = x;
        Translate.Y = y;
    }

    private void Stage_MouseButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (!_dragging) return;
        EndDrag();
        e.Handled = true;
    }

    private void Window_MouseLeftButtonUp(object sender, MouseButtonEventArgs e) => EndDrag();

    private void Stage_LostMouseCapture(object sender, MouseEventArgs e) => EndDrag();

    private void EndDrag()
    {
        if (!_dragging) return;
        _dragging = false;
        if (Stage.IsMouseCaptured) Stage.ReleaseMouseCapture();
    }

    private void Backdrop_Click(object sender, MouseButtonEventArgs e) => CloseAnimated();

    private void Close_Click(object sender, RoutedEventArgs e) => CloseAnimated();
}