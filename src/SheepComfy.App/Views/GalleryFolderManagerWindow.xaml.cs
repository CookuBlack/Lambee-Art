// ============================================================================
//  Lambee Art · 羊仔本地 AI 创作台
//  Copyright (c) 2026 Cooku Black (https://github.com/CookuBlack). All rights reserved.
//  Licensed under the Lambee Art Source-Available License 1.0 — output commercial use allowed; software resale prohibited.
//  Author fingerprint: LA-AB53-B2BE-799C  ·  CookuBlack  ·  Lambee Art
// ============================================================================
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using SheepComfy.App.ViewModels;

namespace SheepComfy.App.Views;

/// <summary>图库文件夹独立管理窗口：集中添加 / 移除本地图片来源（不会删除磁盘文件）。</summary>
public partial class GalleryFolderManagerWindow : Window
{
    private const int DwmwaWindowCornerPreference = 33;
    private readonly GalleryViewModel _vm;

    public GalleryFolderManagerWindow(GalleryViewModel vm)
    {
        InitializeComponent();
        _vm = vm;
        DataContext = vm;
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

    private void TitleBar_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ButtonState != MouseButtonState.Pressed) return;
        if (e.ClickCount == 2) return;
        DragMove();
    }

    private void Add_Click(object sender, RoutedEventArgs e)
    {
        _vm.AddFolderInteractive(this);
    }

    private void Remove_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement fe && fe.DataContext is GallerySourceItem source)
            _vm.RemoveFolderSource(source, this);
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Close();
}