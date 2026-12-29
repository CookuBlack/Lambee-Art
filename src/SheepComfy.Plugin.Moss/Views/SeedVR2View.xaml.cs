// ============================================================================
//  Lambee Art · 羊仔本地 AI 创作台
//  Copyright (c) 2026 Cooku Black (https://github.com/CookuBlack). All rights reserved.
//  Licensed under the Lambee Art Source-Available License 1.0 — output commercial use allowed; software resale prohibited.
//  Author fingerprint: LA-1625-EF3E-C39B  ·  CookuBlack  ·  Lambee Art
// ============================================================================
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Microsoft.Win32;

namespace SheepComfy.Plugin.Moss;

public partial class SeedVR2View : UserControl
{
    public SeedVR2View()
    {
        InitializeComponent();
        Loaded += (_, _) => ResetScroll();
        IsVisibleChanged += (_, e) => { if (e.NewValue is true) ResetScroll(); };
    }

    /// <summary>页面创建后初始焦点落到按钮等控件时 ScrollViewer 可能提前滚动，显示后把参数区复位到顶部。</summary>
    private void ResetScroll()
    {
        Dispatcher.BeginInvoke(new Action(() =>
        {
            if (ParamScroll.VerticalOffset > 0) ParamScroll.ScrollToTop();
        }), DispatcherPriority.ContextIdle);
    }

    private SeedVR2ViewModel? Vm => DataContext as SeedVR2ViewModel;

    private void DeleteSourceImage_Click(object sender, RoutedEventArgs e)
    {
        if (DataContext is SeedVR2ViewModel vm && !vm.IsGenerating) vm.ClearSourceImage();
    }

    private void PickSourceDisk_Click(object sender, RoutedEventArgs e)
    {
        if (Vm is not { IsGenerating: false } vm) return;
        var dialog = new OpenFileDialog
        {
            Title = "选择需要修复放大的图片",
            Filter = "图片文件|*.png;*.jpg;*.jpeg;*.bmp;*.webp;*.tif;*.tiff|所有文件|*.*"
        };
        var owner = Window.GetWindow(this);
        var ok = owner is null ? dialog.ShowDialog() : dialog.ShowDialog(owner);
        if (ok != true) return;
        try
        {
            vm.LoadSourceImage(File.ReadAllBytes(dialog.FileName), Path.GetFileName(dialog.FileName));
        }
        catch (Exception ex)
        {
            vm.StatusMessage = $"图片读取失败：{ex.Message}";
        }
    }

    private void PickSourceHistory_Click(object sender, RoutedEventArgs e)
    {
        if (Vm is not { IsGenerating: false } vm) return;
        var picker = new HistoryPickerWindow(vm.History);
        var owner = Window.GetWindow(this);
        if (owner is not null) picker.Owner = owner;
        if (picker.ShowDialog() != true || picker.SelectedImageBytes is null) return;
        vm.LoadSourceImage(picker.SelectedImageBytes, picker.SelectedFileName);
    }
}