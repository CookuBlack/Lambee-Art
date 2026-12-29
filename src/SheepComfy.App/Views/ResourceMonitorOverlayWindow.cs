// ============================================================================
//  Lambee Art · 羊仔本地 AI 创作台
//  Copyright (c) 2026 Cooku Black (https://github.com/CookuBlack). All rights reserved.
//  Licensed under the Lambee Art Source-Available License 1.0 — output commercial use allowed; software resale prohibited.
//  Author fingerprint: LA-E953-2D31-C54E  ·  CookuBlack  ·  Lambee Art
// ============================================================================
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using SheepComfy.App.ViewModels;

namespace SheepComfy.App.Views;

/// <summary>
/// 全局资源监视悬浮球窗口：独立于主窗口的透明置顶小窗，可在整个桌面范围内自由拖动与展开，
/// 不进入任务栏 / Alt+Tab，也不抢主窗口焦点；主题资源随 App 资源字典实时切换。
/// </summary>
public sealed class ResourceMonitorOverlayWindow : Window
{
    private const int GwlExStyle = -20;
    private const int WsExToolWindow = 0x00000080;
    private const int WsExNoActivate = 0x08000000;

    private readonly ResourceMonitorViewModel _vm;

    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")]
    private static extern IntPtr GetWindowLongPtr(IntPtr hwnd, int index);

    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")]
    private static extern IntPtr SetWindowLongPtr(IntPtr hwnd, int index, IntPtr value);

    public ResourceMonitorOverlayWindow(ResourceMonitorViewModel viewModel)
    {
        _vm = viewModel;
        DataContext = viewModel;

        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        ShowActivated = false;
        Topmost = true;
        Focusable = false;
        SizeToContent = SizeToContent.WidthAndHeight;
        WindowStartupLocation = WindowStartupLocation.Manual;

        Content = new ResourceMonitorView();

        // 初始位置：按已保存的偏移量放在工作区右下角，避免窗口先在屏幕左上角闪一下
        var work = SystemParameters.WorkArea;
        var x = work.Right - 62 - 14 + viewModel.BallOffsetX;
        var y = work.Bottom - 62 - 14 + viewModel.BallOffsetY;
        Left = Math.Clamp(x, work.Left + 4, Math.Max(work.Left + 4, work.Right - 86)) - 12;
        Top = Math.Clamp(y, work.Top + 4, Math.Max(work.Top + 4, work.Bottom - 86)) - 12;
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        var hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd == IntPtr.Zero) return;
        try
        {
            var style = GetWindowLongPtr(hwnd, GwlExStyle).ToInt64();
            style |= WsExToolWindow | WsExNoActivate;
            SetWindowLongPtr(hwnd, GwlExStyle, new IntPtr(style));
        }
        catch
        {
            // 旧系统上设置扩展样式失败不影响显示
        }
    }

    protected override void OnClosed(EventArgs e)
    {
        if (Content is FrameworkElement element) element.DataContext = null;
        base.OnClosed(e);
    }
}