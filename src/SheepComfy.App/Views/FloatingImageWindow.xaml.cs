// ============================================================================
//  Lambee Art · 羊仔本地 AI 创作台
//  Copyright (c) 2026 Cooku Black (https://github.com/CookuBlack). All rights reserved.
//  Licensed under the Lambee Art Source-Available License 1.0 — output commercial use allowed; software resale prohibited.
//  Author fingerprint: LA-F7CF-37F2-E5FF  ·  CookuBlack  ·  Lambee Art
// ============================================================================
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;

namespace SheepComfy.App.Views;

/// <summary>
/// 图库图片的独立小窗：顶部只有一条很窄的拖动栏和关闭按钮，可自由缩放窗口；
/// 窗口内滚轮以鼠标位置为锚点缩放图片，按住左键拖动平移，双击还原适配。
/// </summary>
public partial class FloatingImageWindow : Window
{
    private const double MinScale = 0.2;
    private const double MaxScale = 8.0;
    private const double ChromeHeight = 30;
    private const double MaxInitialWidth = 720;
    private const double MaxInitialHeight = 520;
    private const int DwmwaWindowCornerPreference = 33;
    private const int DwmwaUseImmersiveDarkMode = 20;

    private bool _dragging;
    private Point _dragStart;
    private Point _translateStart;

    public FloatingImageWindow()
    {
        InitializeComponent();
        MouseLeftButtonUp += Window_MouseLeftButtonUp;
    }

    /// <summary>以非模态小窗展示图片；有 owner 时始终浮在主窗口上方。</summary>
    public static void Show(Window? owner, ImageSource image, string title = "小窗查看")
    {
        var window = new FloatingImageWindow();
        if (owner is { IsVisible: true }) window.Owner = owner;
        window.Prepare(image, title, owner);
        window.Show();
    }

    private void Prepare(ImageSource image, string title, Window? owner)
    {
        Title = string.IsNullOrWhiteSpace(title) ? "小窗查看" : title;
        ViewerImage.Source = image;

        double aspect = 3.0 / 2.0;
        if (image is BitmapSource source && source.PixelWidth > 0 && source.PixelHeight > 0)
            aspect = (double)source.PixelWidth / source.PixelHeight;

        var workArea = SystemParameters.WorkArea;
        double maxContentW = Math.Min(MaxInitialWidth, Math.Max(360, workArea.Width * 0.56));
        double maxContentH = Math.Min(MaxInitialHeight, Math.Max(280, workArea.Height * 0.62));

        // 按原图比例算出贴合图片的初始尺寸，宽图和竖图都不浪费空间
        double contentW = maxContentW;
        double contentH = contentW / aspect;
        if (contentH > maxContentH)
        {
            contentH = maxContentH;
            contentW = contentH * aspect;
        }
        if (aspect >= 0.95 && contentW < 360 && 360 / aspect <= maxContentH)
        {
            contentW = 360;
            contentH = contentW / aspect;
        }

        Width = Math.Max(MinWidth, Math.Min(maxContentW, contentW) + 2);
        Height = Math.Max(MinHeight, Math.Min(maxContentH, contentH) + ChromeHeight + 2);

        double cx, cy;
        if (owner is { ActualWidth: > 0, ActualHeight: > 0 })
        {
            cx = owner.Left + owner.ActualWidth / 2;
            cy = owner.Top + owner.ActualHeight / 2;
        }
        else
        {
            cx = workArea.Left + workArea.Width / 2;
            cy = workArea.Top + workArea.Height / 2;
        }

        // 多个小窗依次错开，避免完全重叠
        int index = Application.Current?.Windows.OfType<FloatingImageWindow>().Count(w => w.IsLoaded) ?? 0;
        double offset = Math.Min(index, 6) * 26;
        double left = cx - Width / 2 + 30 + offset;
        double top = cy - Height / 2 + 20 + offset;

        double minLeft = SystemParameters.VirtualScreenLeft + 8;
        double minTop = SystemParameters.VirtualScreenTop + 8;
        double maxLeft = SystemParameters.VirtualScreenLeft + SystemParameters.VirtualScreenWidth - Width - 8;
        double maxTop = SystemParameters.VirtualScreenTop + SystemParameters.VirtualScreenHeight - Height - 8;
        Left = maxLeft >= minLeft ? Math.Clamp(left, minLeft, maxLeft) : minLeft;
        Top = maxTop >= minTop ? Math.Clamp(top, minTop, maxTop) : minTop;
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        var hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd == IntPtr.Zero) return;

        var corner = 2; // DWMWCP_ROUND：Win11 原生圆角，旧系统会静默忽略
        try { DwmSetWindowAttribute(hwnd, DwmwaWindowCornerPreference, ref corner, sizeof(int)); } catch { }
        var dark = 1;
        try { DwmSetWindowAttribute(hwnd, DwmwaUseImmersiveDarkMode, ref dark, sizeof(int)); } catch { }
    }

    private void Window_Loaded(object sender, RoutedEventArgs e)
    {
        Opacity = 0;
        BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(150))
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
        });
        Activate();
    }

    private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            Close();
            e.Handled = true;
        }
        else if (e.Key == Key.Add || e.Key == Key.OemPlus) Zoom(1.25);
        else if (e.Key == Key.Subtract || e.Key == Key.OemMinus) Zoom(1 / 1.25);
        else if (e.Key == Key.D0 || e.Key == Key.NumPad0) ResetView();
    }

    private void TopBar_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ButtonState != MouseButtonState.Pressed) return;
        if (IsInsideButton(e.OriginalSource as DependencyObject)) return;
        try { DragMove(); } catch (InvalidOperationException) { }
    }

    private static bool IsInsideButton(DependencyObject? source)
    {
        while (source is not null)
        {
            if (source is Button) return true;
            source = source is Visual or System.Windows.Media.Media3D.Visual3D
                ? VisualTreeHelper.GetParent(source)
                : LogicalTreeHelper.GetParent(source);
        }
        return false;
    }

    private void CloseButton_Click(object sender, RoutedEventArgs e) => Close();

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
    }

    private void ResetView()
    {
        Scale.ScaleX = Scale.ScaleY = 1;
        Translate.X = Translate.Y = 0;
        EndDrag();
    }

    private void Stage_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;

        if (e.ClickCount == 2)
        {
            ResetView();
            return;
        }

        _dragging = true;
        _dragStart = e.GetPosition(Stage);
        _translateStart = new Point(Translate.X, Translate.Y);
        Stage.CaptureMouse();
        Stage.Cursor = Cursors.SizeAll;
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

    private void Stage_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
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
        Stage.Cursor = Cursors.Hand;
    }

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);
}