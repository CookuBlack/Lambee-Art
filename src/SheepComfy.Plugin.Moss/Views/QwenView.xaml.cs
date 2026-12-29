// ============================================================================
//  Lambee Art · 羊仔本地 AI 创作台
//  Copyright (c) 2026 Cooku Black (https://github.com/CookuBlack). All rights reserved.
//  Licensed under the Lambee Art Source-Available License 1.0 — output commercial use allowed; software resale prohibited.
//  Author fingerprint: LA-0EA1-95DD-E4E8  ·  CookuBlack  ·  Lambee Art
// ============================================================================
using System.ComponentModel;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using Microsoft.Win32;

namespace SheepComfy.Plugin.Moss;

public partial class QwenView : UserControl
{
    private bool _modeIndicatorReady;

    public QwenView()
    {
        InitializeComponent();
        Loaded += OnLoaded;
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        UpdateModeIndicator(false);
    }

    private QwenViewModel? Vm => DataContext as QwenViewModel;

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
        var tabs = new[] { ModeT2IRadio, ModeEditRadio, ModeOutpaintRadio, ModeRemoveRadio, ModeRedrawRadio };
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
        if (Vm is { IsGenerating: false } vm) vm.ClearSourceImage();
    }

    private void DeleteMaskImage_Click(object sender, RoutedEventArgs e)
    {
        if (Vm is { IsGenerating: false } vm) vm.ClearMaskImage();
    }

    private void EditReferenceImage_Click(object sender, MouseButtonEventArgs e)
    {
        if (sender is Image { DataContext: QwenReferenceImage item })
        {
            e.Handled = true;
            Views.ImageViewerWindow.Show(Window.GetWindow(this), item.Image, $"查看参考图 {item.Label}");
        }
    }

    private void PickSourceDisk_Click(object sender, RoutedEventArgs e)
    {
        if (Vm is not { IsGenerating: false } vm) return;
        var dialog = new OpenFileDialog
        {
            Title = "选择参考图",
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

    private void OpenOutpaintEditor_Click(object sender, RoutedEventArgs e)
    {
        if (Vm is not { IsGenerating: false } vm) return;
        if (vm.SourceImage is null)
        {
            vm.StatusMessage = "请先选择一张原图，再设置扩展区域";
            return;
        }
        var (baseW, baseH) = vm.OutpaintBasePixelSize;
        var window = new OutpaintEditorWindow(vm.SourceImage,
            vm.OutpaintLeft, vm.OutpaintTop, vm.OutpaintRight, vm.OutpaintBottom, baseW, baseH);
        var owner = Window.GetWindow(this);
        if (owner is not null) window.Owner = owner;
        if (window.ShowDialog() != true) return;
        vm.OutpaintLeft = window.ResultLeft;
        vm.OutpaintTop = window.ResultTop;
        vm.OutpaintRight = window.ResultRight;
        vm.OutpaintBottom = window.ResultBottom;
        vm.StatusMessage = "已更新扩展区域";
    }

    private void AddEditReferenceHistory_Click(object sender, RoutedEventArgs e)
    {
        if (Vm is not { IsGenerating: false } vm) return;
        var remaining = QwenViewModel.MaxEditReferenceCount - 1 - vm.EditReferences.Count;
        if (remaining <= 0)
        {
            vm.StatusMessage = $"最多支持 {QwenViewModel.MaxEditReferenceCount} 张参考图（含原图 image_1）";
            return;
        }
        var picker = new HistoryPickerWindow(vm.History);
        var owner = Window.GetWindow(this);
        if (owner is not null) picker.Owner = owner;
        if (picker.ShowDialog() != true || picker.SelectedImageBytes is null) return;
        vm.AddEditReferences(new[] { (picker.SelectedImageBytes, picker.SelectedFileName) });
    }

    private void AddEditReference_Click(object sender, RoutedEventArgs e)
    {
        if (Vm is not { IsGenerating: false } vm) return;
        var remaining = QwenViewModel.MaxEditReferenceCount - 1 - vm.EditReferences.Count;
        if (remaining <= 0)
        {
            vm.StatusMessage = $"最多支持 {QwenViewModel.MaxEditReferenceCount} 张参考图（含原图 image_1）";
            return;
        }
        var dialog = new OpenFileDialog
        {
            Title = $"添加参考图（还可添加 {remaining} 张）",
            Multiselect = true,
            Filter = "图片文件|*.png;*.jpg;*.jpeg;*.bmp;*.webp;*.tif;*.tiff|所有文件|*.*"
        };
        var owner = Window.GetWindow(this);
        var ok = owner is null ? dialog.ShowDialog() : dialog.ShowDialog(owner);
        if (ok != true) return;
        try
        {
            var items = dialog.FileNames.Take(remaining)
                .Select(f => (File.ReadAllBytes(f), Path.GetFileName(f)))
                .ToList();
            var added = vm.AddEditReferences(items);
            if (added < dialog.FileNames.Length)
                vm.StatusMessage = $"已添加 {added} 张，达到上限 {QwenViewModel.MaxEditReferenceCount} 张";
        }
        catch (Exception ex)
        {
            vm.StatusMessage = $"图片读取失败：{ex.Message}";
        }
    }

    private void RemoveEditReference_Click(object sender, RoutedEventArgs e)
    {
        if (Vm is not { IsGenerating: false } vm) return;
        if (sender is Button { DataContext: QwenReferenceImage item })
            vm.RemoveEditReference(item);
    }

    private void OpenQwenMaskEditor_Click(object sender, RoutedEventArgs e)
    {
        if (Vm is not { IsGenerating: false } vm) return;
        if (vm.SourceImage is null)
        {
            vm.StatusMessage = "请先选择原图，再绘制遮罩";
            return;
        }
        var window = new MaskEditorWindow(vm.SourceImage, vm.GetMaskPixels());
        var owner = Window.GetWindow(this);
        if (owner is not null) window.Owner = owner;
        if (window.ShowDialog() != true || window.ResultMask is null) return;
        vm.SetMaskFromDrawing(window.ResultMask, vm.SourceImage.PixelWidth, vm.SourceImage.PixelHeight);
    }

    private void ClearQwenMask_Click(object sender, RoutedEventArgs e)
    {
        if (Vm is { IsGenerating: false } vm) vm.ClearMaskImage();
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
