// ============================================================================
//  Lambee Art · 羊仔本地 AI 创作台
//  Copyright (c) 2026 Cooku Black (https://github.com/CookuBlack). All rights reserved.
//  Licensed under the PolyForm Noncommercial License 1.0.0 — commercial use prohibited.
//  Author fingerprint: LA-C983-860E-26C0  ·  CookuBlack  ·  Lambee Art
// ============================================================================
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace SheepComfy.Plugin.Moss.Views;

/// <summary>结果图查看器：滚轮缩放、按住左键拖拽平移、双击还原、Esc 关闭。</summary>
public partial class ImageViewerWindow : Window
{
    private const double MinScale = 0.2;
    private const double MaxScale = 8.0;

    private bool _dragging;
    private Point _dragStart;
    private Point _translateStart;

    public ImageViewerWindow()
    {
        InitializeComponent();
        PreviewKeyDown += OnPreviewKeyDown;
        MouseLeftButtonUp += Window_MouseLeftButtonUp;
    }

    /// <summary>以模态方式展示图片。</summary>
    public static void Show(Window? owner, ImageSource image) => Show(owner, image, "查看图片");

    /// <summary>以模态方式展示图片，并可指定标题。</summary>
    public static void Show(Window? owner, ImageSource image, string title)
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
        if (e.Key == Key.Escape) Close();
        else if (e.Key == Key.Add || e.Key == Key.OemPlus) Zoom(1.25);
        else if (e.Key == Key.Subtract || e.Key == Key.OemMinus) Zoom(1 / 1.25);
    }

    private void Stage_MouseWheel(object sender, MouseWheelEventArgs e)
    {
        var factor = e.Delta > 0 ? 1.18 : 1 / 1.18;
        Zoom(factor, e.GetPosition(Stage));
        e.Handled = true;
    }

    private void Zoom(double factor, Point? anchor = null)
    {
        double current = Scale.ScaleX;
        double target = Math.Clamp(current * factor, MinScale, MaxScale);
        if (Math.Abs(target - current) < 0.0001) return;

        if (anchor is null)
        {
            Scale.ScaleX = Scale.ScaleY = target;
            ZoomText.Text = $"{target * 100:F0}%";
            return;
        }

        // 让鼠标位置下的画面保持不动
        var center = new Point(Stage.ActualWidth / 2, Stage.ActualHeight / 2);
        var k = new Point(anchor.Value.X - center.X, anchor.Value.Y - center.Y);
        double ratio = target / current;

        var tx = Translate.X;
        var ty = Translate.Y;
        Translate.X = k.X - ratio * (k.X - tx);
        Translate.Y = k.Y - ratio * (k.Y - ty);

        Scale.ScaleX = Scale.ScaleY = target;
        ZoomText.Text = $"{target * 100:F0}%";
    }

    private void Image_Click(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;

        if (e.ClickCount == 2)
        {
            Scale.ScaleX = Scale.ScaleY = 1;
            Translate.X = Translate.Y = 0;
            ZoomText.Text = "100%";
            return;
        }

        _dragging = true;
        _dragStart = e.GetPosition(Stage);
        _translateStart = new Point(Translate.X, Translate.Y);
        Stage.CaptureMouse();
        Cursor = Cursors.SizeAll;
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
        Translate.X = _translateStart.X + (position.X - _dragStart.X);
        Translate.Y = _translateStart.Y + (position.Y - _dragStart.Y);
        e.Handled = true;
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

    private void Backdrop_Click(object sender, MouseButtonEventArgs e) => Close();

    private void Close_Click(object sender, RoutedEventArgs e) => Close();
}
