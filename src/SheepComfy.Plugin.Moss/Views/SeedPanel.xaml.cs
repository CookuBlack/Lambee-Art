// ============================================================================
//  Lambee Art · 羊仔本地 AI 创作台
//  Copyright (c) 2026 Cooku Black (https://github.com/CookuBlack). All rights reserved.
//  Licensed under the Lambee Art Source-Available License 1.0 — output commercial use allowed; software resale prohibited.
//  Author fingerprint: LA-54C0-6930-D393  ·  CookuBlack  ·  Lambee Art
// ============================================================================
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;

namespace SheepComfy.Plugin.Moss;

/// <summary>各生成模式共用的“种子”区块：点击输入框弹出历史随机数，支持点击外部 / Esc 关闭。</summary>
public partial class SeedPanel : UserControl
{
    private Window? _hostWindow;

    public SeedPanel()
    {
        InitializeComponent();
        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
        SeedHistoryPopup.Opened += OnSeedPopupOpened;
        SeedHistoryPopup.Closed += OnSeedPopupClosed;
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        _hostWindow = Window.GetWindow(this);
        if (_hostWindow is not null)
            _hostWindow.PreviewMouseDown += OnWindowPreviewMouseDown;
    }

    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        if (_hostWindow is not null)
            _hostWindow.PreviewMouseDown -= OnWindowPreviewMouseDown;
        _hostWindow = null;
        CloseSeedHistory();
    }

    private void SeedBox_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (DataContext is ISeedViewModel vm && vm.SeedOptions.RecentSeeds.Count > 0)
            SeedHistoryPopup.IsOpen = true;
    }

    private void SeedHistoryItem_Click(object sender, RoutedEventArgs e) => CloseSeedHistory();

    private void OnSeedPopupOpened(object? sender, EventArgs e)
    {
        if (SeedHistoryPopup.Child is UIElement child)
            child.PreviewKeyDown += OnSeedPopupPreviewKeyDown;
    }

    private void OnSeedPopupClosed(object? sender, EventArgs e)
    {
        if (SeedHistoryPopup.Child is UIElement child)
            child.PreviewKeyDown -= OnSeedPopupPreviewKeyDown;
    }

    private void OnSeedPopupPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Escape) return;
        CloseSeedHistory();
        e.Handled = true;
    }

    private void OnWindowPreviewMouseDown(object sender, MouseButtonEventArgs e)
    {
        // 浮层状态属于控件实例：Moss 页面内有多个 SeedPanel，隐藏实例不能误关当前浮层
        if (!SeedHistoryPopup.IsOpen) return;
        var source = e.OriginalSource as DependencyObject;
        if (IsInside(source, SeedBox) || IsInside(source, SeedHistoryPopup.Child)) return;
        CloseSeedHistory();
    }

    private void CloseSeedHistory() => SeedHistoryPopup.IsOpen = false;

    private static bool IsInside(DependencyObject? source, DependencyObject? ancestor)
    {
        if (source is null || ancestor is null) return false;
        while (source is not null)
        {
            if (ReferenceEquals(source, ancestor)) return true;
            source = source is Visual or System.Windows.Media.Media3D.Visual3D
                ? VisualTreeHelper.GetParent(source)
                : LogicalTreeHelper.GetParent(source);
        }
        return false;
    }
}