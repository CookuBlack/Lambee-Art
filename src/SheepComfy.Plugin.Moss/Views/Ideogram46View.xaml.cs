// ============================================================================
//  Lambee Art · 羊仔本地 AI 创作台
//  Copyright (c) 2026 Cooku Black (https://github.com/CookuBlack). All rights reserved.
//  Licensed under the Lambee Art Source-Available License 1.0 — output commercial use allowed; software resale prohibited.
//  Author fingerprint: LA-5DB8-C4FD-4AC1  ·  CookuBlack  ·  Lambee Art
// ============================================================================
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using Microsoft.Win32;

namespace SheepComfy.Plugin.Moss;

public partial class Ideogram46View : UserControl
{
    private bool _modeIndicatorReady;

    public Ideogram46View()
    {
        InitializeComponent();
        Loaded += (_, _) =>
        {
            UpdateModeIndicator(false);
            ResetScroll();
        };
        IsVisibleChanged += (_, e) =>
        {
            if (e.NewValue is true)
            {
                UpdateModeIndicator(false);
                ResetScroll();
            }
        };
    }

    private Ideogram46ViewModel? Vm => DataContext as Ideogram46ViewModel;

    private void ResetScroll()
    {
        Dispatcher.BeginInvoke(new Action(() =>
        {
            if (ParamScroll.VerticalOffset > 0) ParamScroll.ScrollToTop();
        }), DispatcherPriority.ContextIdle);
    }

    // ---------------------------------------------------------------------------
    // 顶部工作模式导航：滑动指示块
    // ---------------------------------------------------------------------------

    private void ModeNav_SizeChanged(object sender, SizeChangedEventArgs e) => UpdateModeIndicator(false);

    private void ModeRadio_Checked(object sender, RoutedEventArgs e)
    {
        if (!IsLoaded) return;
        UpdateModeIndicator(true);
    }

    /// <summary>把选中指示块定位到当前模式；切换时平滑滑动，首次布局与窗口缩放时直接定位。</summary>
    private void UpdateModeIndicator(bool animate)
    {
        var tabs = new[] { ModeT2IRadio, ModeEditRadio };
        var index = Array.FindIndex(tabs, t => t.IsChecked == true);
        if (index < 0) index = 0;

        var width = ModeGrid.ActualWidth;
        if (width <= 0) return;

        const double inset = 3;
        var tabWidth = width / tabs.Length;
        ModeIndicator.Width = Math.Max(0, tabWidth - inset * 2);
        var targetX = index * tabWidth + inset;

        if (!animate || !_modeIndicatorReady || !SystemParameters.ClientAreaAnimation)
        {
            ModeIndicatorSlide.BeginAnimation(TranslateTransform.XProperty, null);
            ModeIndicatorSlide.X = targetX;
            _modeIndicatorReady = true;
            return;
        }

        var animation = new DoubleAnimation(ModeIndicatorSlide.X, targetX, TimeSpan.FromMilliseconds(280))
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
        };
        ModeIndicatorSlide.BeginAnimation(TranslateTransform.XProperty, animation);
    }

    private void DeleteSourceImage_Click(object sender, RoutedEventArgs e)
    {
        if (DataContext is Ideogram46ViewModel vm && !vm.IsGenerating) vm.ClearSourceImage();
    }

    private void PickSourceDisk_Click(object sender, RoutedEventArgs e)
    {
        if (Vm is not { IsGenerating: false } vm) return;
        var dialog = new OpenFileDialog
        {
            Title = "选择需要编辑的图片",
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

    private void PromptOverlay_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (sender is not Border border) return;
        if (border.Parent is not Grid grid) return;
        var box = grid.Children.OfType<TextBox>().FirstOrDefault();
        if (box is null) return;
        box.Focus();
        box.CaretIndex = box.Text.Length;
        e.Handled = true;
    }
}