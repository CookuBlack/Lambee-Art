// ============================================================================
//  Lambee Art · 羊仔本地 AI 创作台
//  Copyright (c) 2026 Cooku Black (https://github.com/CookuBlack). All rights reserved.
//  Licensed under the Lambee Art Source-Available License 1.0 — output commercial use allowed; software resale prohibited.
//  Author fingerprint: LA-CBD9-C317-4B52  ·  CookuBlack  ·  Lambee Art
// ============================================================================
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace SheepComfy.Plugin.Moss.Views;

/// <summary>
/// 全屏滑动对比窗口：两张图叠加，分割线左侧显示 A、右侧显示 B；
/// 鼠标在画面上移动时对比条直接跟随，无需点击或拖动。
/// 支持滚轮缩放、放大后拖拽平移、双击复原、←/→ 微调分割线、Esc 关闭。
/// </summary>
public partial class ImageCompareWindow : Window
{
    private const double MinScale = 0.2;
    private const double MaxScale = 8.0;

    private ImageSource? _imageA;
    private ImageSource? _imageB;
    private double _split = 0.5;

    private enum DragMode { None, PendingPan, Pan }
    private const double DragThreshold = 4;
    private DragMode _dragMode = DragMode.None;
    private Point _dragStart;
    private Point _translateStart;

    public ImageCompareWindow()
    {
        InitializeComponent();
        Loaded += OnLoaded;
        SizeChanged += (_, _) => LayoutContent();
        PreviewKeyDown += OnPreviewKeyDown;
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        LayoutContent();
        ResetAll();
        Stage.Focus();
    }

    /// <summary>以模态方式展示两张图的滑动对比。</summary>
    public static void Show(
        Window? owner,
        ImageSource imageA,
        ImageSource imageB,
        string? labelA = null,
        string? labelB = null)
    {
        var window = new ImageCompareWindow { Owner = owner };
        window._imageA = imageA;
        window._imageB = imageB;

        var titleA = string.IsNullOrWhiteSpace(labelA) ? "原图" : labelA!;
        var titleB = string.IsNullOrWhiteSpace(labelB) ? "结果" : labelB!;
        window.Title = $"图片对比 · {titleA} / {titleB}";
        window.LeftTitle.Text = titleA;
        window.RightTitle.Text = titleB;
        window.SizeA.Text = Dim(imageA);
        window.SizeB.Text = Dim(imageB);
        window.ImageA.Source = imageA;
        window.ImageB.Source = imageB;
        window.RatioHint.Visibility = AreAspectsDifferent(imageA, imageB)
            ? Visibility.Visible : Visibility.Collapsed;

        window.ShowDialog();
    }

    private static bool AreAspectsDifferent(ImageSource a, ImageSource b)
    {
        if (a is not BitmapSource { PixelWidth: > 0, PixelHeight: > 0 } sa ||
            b is not BitmapSource { PixelWidth: > 0, PixelHeight: > 0 } sb) return false;
        double ra = (double)sa.PixelWidth / sa.PixelHeight;
        double rb = (double)sb.PixelWidth / sb.PixelHeight;
        return Math.Abs(ra - rb) > 0.005 * Math.Max(ra, rb);
    }

    private static string Dim(ImageSource image) =>
        image is BitmapSource s && s.PixelWidth > 0 && s.PixelHeight > 0
            ? $"{s.PixelWidth} × {s.PixelHeight} px"
            : string.Empty;

    /// <summary>按结果图宽高比把内容层居中铺进舞台，分割线不会穿过黑边。</summary>
    private void LayoutContent()
    {
        double availW = Stage.ActualWidth;
        double availH = Stage.ActualHeight;
        if (availW <= 0 || availH <= 0) return;

        double aspect = 1;
        if (_imageB is BitmapSource b && b.PixelWidth > 0 && b.PixelHeight > 0)
            aspect = (double)b.PixelWidth / b.PixelHeight;
        else if (_imageA is BitmapSource a && a.PixelWidth > 0 && a.PixelHeight > 0)
            aspect = (double)a.PixelWidth / a.PixelHeight;

        double w = availW;
        double h = availH;
        if (w / h > aspect) w = h * aspect;
        else h = w / aspect;

        CompareContent.Width = w;
        CompareContent.Height = h;
        ApplySplit();
    }

    private void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            Close();
            e.Handled = true;
        }
        else if (e.Key is Key.Add or Key.OemPlus)
        {
            Zoom(1.25);
            e.Handled = true;
        }
        else if (e.Key is Key.Subtract or Key.OemMinus)
        {
            Zoom(1 / 1.25);
            e.Handled = true;
        }
        else if (e.Key is Key.D0 or Key.NumPad0)
        {
            ResetAll();
            e.Handled = true;
        }
        else if (e.Key == Key.Left || e.Key == Key.Right || e.Key == Key.Home || e.Key == Key.End)
        {
            double step = (Keyboard.Modifiers & ModifierKeys.Shift) != 0 ? 0.1 : 0.02;
            _split = e.Key switch
            {
                Key.Left => Math.Clamp(_split - step, 0, 1),
                Key.Right => Math.Clamp(_split + step, 0, 1),
                Key.Home => 0,
                _ => 1
            };
            ApplySplit();
            e.Handled = true;
        }
    }

    /// <summary>按 _split 比例更新裁剪区域、分割线与底部百分比（不绘制圆球手柄）。</summary>
    private void ApplySplit()
    {
        double width = CompareContent.ActualWidth;
        double height = CompareContent.ActualHeight;
        if (width <= 0 || height <= 0) return;

        double scale = Math.Max(0.01, Scale.ScaleX);
        double dividerWidth = 2 / scale;
        double x = Math.Clamp(_split, 0, 1) * width;
        ClipA.Rect = new Rect(0, 0, x, height);

        Divider.Width = dividerWidth;
        Divider.Height = height;
        Canvas.SetLeft(Divider, x - dividerWidth / 2);

        SplitText.Text = $"{_split * 100:F0}%";
    }

    private void UpdateSplitFromMouse(Point contentPoint)
    {
        double width = CompareContent.ActualWidth;
        if (width <= 0) return;
        var next = Math.Clamp(contentPoint.X / width, 0, 1);
        if (Math.Abs(next - _split) < 0.00005) return;
        _split = next;
        ApplySplit();
    }

    private void Stage_MouseDown(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
        Stage.Focus();
        var p = e.GetPosition(CompareContent);

        if (e.ClickCount == 2)
        {
            ResetAll();
            return;
        }

        // 对比条由鼠标移动实时驱动；左键长按后移动超过阈值即可拖动平移画面（任意缩放级别均生效）
        UpdateSplitFromMouse(p);
        Stage.CaptureMouse();
        _dragMode = DragMode.PendingPan;
        _dragStart = e.GetPosition(Stage);
        _translateStart = new Point(Translate.X, Translate.Y);
    }

    private void Stage_MouseMove(object sender, MouseEventArgs e)
    {
        if (_dragMode != DragMode.None)
        {
            if (e.LeftButton != MouseButtonState.Pressed)
            {
                EndDrag();
                return;
            }

            var pos = e.GetPosition(Stage);
            if (_dragMode == DragMode.PendingPan)
            {
                if (Math.Abs(pos.X - _dragStart.X) < DragThreshold &&
                    Math.Abs(pos.Y - _dragStart.Y) < DragThreshold)
                {
                    return;
                }
                _dragMode = DragMode.Pan;
                Cursor = Cursors.SizeAll;
            }

            Translate.X = _translateStart.X + (pos.X - _dragStart.X);
            Translate.Y = _translateStart.Y + (pos.Y - _dragStart.Y);
            e.Handled = true;
            return;
        }

        // 鼠标在舞台上移动时，对比条实时跟随，无需按住或拖动
        UpdateSplitFromMouse(e.GetPosition(CompareContent));
        Cursor = Cursors.Hand;
    }

    private void Stage_MouseUp(object sender, MouseButtonEventArgs e)
    {
        if (_dragMode == DragMode.None) return;
        EndDrag();
        e.Handled = true;
    }

    private void Stage_LostMouseCapture(object sender, MouseEventArgs e) => EndDrag();

    private void EndDrag()
    {
        _dragMode = DragMode.None;
        if (Stage.IsMouseCaptured) Stage.ReleaseMouseCapture();
        Cursor = Cursors.Hand;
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

        if (anchor is not null)
        {
            var center = new Point(Stage.ActualWidth / 2, Stage.ActualHeight / 2);
            var k = new Point(anchor.Value.X - center.X, anchor.Value.Y - center.Y);
            double ratio = target / current;
            Translate.X = k.X - ratio * (k.X - Translate.X);
            Translate.Y = k.Y - ratio * (k.Y - Translate.Y);
        }

        Scale.ScaleX = Scale.ScaleY = target;
        ZoomText.Text = $"{target * 100:F0}%";
        ApplySplit();
    }

    private void ResetView()
    {
        Scale.ScaleX = Scale.ScaleY = 1;
        Translate.X = Translate.Y = 0;
        ZoomText.Text = "100%";
        ApplySplit();
    }

    private void ResetAll()
    {
        _split = 0.5;
        EndDrag();
        ResetView();
    }

    private void Backdrop_Click(object sender, MouseButtonEventArgs e) => Close();

    private void Reset_Click(object sender, RoutedEventArgs e) => ResetAll();

    private void Close_Click(object sender, RoutedEventArgs e) => Close();
}