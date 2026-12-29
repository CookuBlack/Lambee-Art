// ============================================================================
//  Lambee Art · 羊仔本地 AI 创作台
//  Copyright (c) 2026 Cooku Black (https://github.com/CookuBlack). All rights reserved.
//  Licensed under the Lambee Art Source-Available License 1.0 — output commercial use allowed; software resale prohibited.
//  Author fingerprint: LA-A5B2-03CB-3291  ·  CookuBlack  ·  Lambee Art
// ============================================================================
using System.ComponentModel;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32;

namespace SheepComfy.Plugin.Moss;

public partial class InpaintView : UserControl
{
    private InpaintViewModel? _vm;

    public InpaintView()
    {
        InitializeComponent();
        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        _vm = DataContext as InpaintViewModel;
        if (_vm is not null)
        {
            _vm.PropertyChanged += OnVmPropertyChanged;
            _vm.InpaintMaskChanged += OnInpaintMaskChanged;
            UpdateMaskPreview();
        }
    }

    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        if (_vm is not null)
        {
            _vm.PropertyChanged -= OnVmPropertyChanged;
            _vm.InpaintMaskChanged -= OnInpaintMaskChanged;
            _vm = null;
        }
    }

    private void OnVmPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (DataContext is not InpaintViewModel vm) return;
        else if (e.PropertyName == nameof(InpaintViewModel.InpaintSourceImage))
        {
            UpdateMaskPreview();
        }
    }

    // ---------------------------------------------------------------------------
    // 原图选择与遮罩预览
    // ---------------------------------------------------------------------------

    private WriteableBitmap? _maskPreview;

    private void UpdateMaskPreview()
    {
        var vm = DataContext as InpaintViewModel;
        var image = vm?.InpaintSourceImage;
        var mask = vm?.GetInpaintMask();
        if (image is null || image.PixelWidth <= 0 || image.PixelHeight <= 0
            || mask is null || mask.Length != image.PixelWidth * image.PixelHeight)
        {
            _maskPreview = null;
            InpaintUploadCard.OverlayImageSource = null;
            return;
        }

        int w = image.PixelWidth;
        int h = image.PixelHeight;
        if (_maskPreview is null || _maskPreview.PixelWidth != w || _maskPreview.PixelHeight != h)
        {
            _maskPreview = new WriteableBitmap(w, h, 96, 96, PixelFormats.Pbgra32, null);
            InpaintUploadCard.OverlayImageSource = _maskPreview;
        }

        var pixels = new byte[w * h * 4];
        for (int i = 0; i < mask.Length; i++)
        {
            byte m = mask[i];
            if (m == 0) continue;
            byte a = (byte)(m * 0.55);
            int di = i * 4;
            // Pbgra32：预乘 alpha 的珊瑚红遮罩
            pixels[di] = (byte)(66 * a / 255);
            pixels[di + 1] = (byte)(100 * a / 255);
            pixels[di + 2] = (byte)(245 * a / 255);
            pixels[di + 3] = a;
        }
        _maskPreview.WritePixels(new Int32Rect(0, 0, w, h), pixels, w * 4, 0);
    }

    private void OnInpaintMaskChanged(object? sender, EventArgs e)
    {
        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.Invoke(UpdateMaskPreview);
            return;
        }
        UpdateMaskPreview();
    }

    private void DeleteInpaintImage_Click(object sender, RoutedEventArgs e)
    {
        if (DataContext is not InpaintViewModel vm || vm.IsGenerating) return;
        vm.ClearInpaintImage();
        _maskPreview = null;
        InpaintUploadCard.OverlayImageSource = null;
    }

    private void PickInpaintImage_Click(object sender, RoutedEventArgs e)
    {
        if (DataContext is not InpaintViewModel vm || vm.IsGenerating) return;
        var dialog = new OpenFileDialog
        {
            Title = "选择要修复的图片",
            Filter = "图片文件|*.png;*.jpg;*.jpeg;*.bmp;*.webp;*.tif;*.tiff|所有文件|*.*"
        };
        var owner = Window.GetWindow(this);
        var ok = owner is null ? dialog.ShowDialog() : dialog.ShowDialog(owner);
        if (ok != true) return;

        try
        {
            var bytes = File.ReadAllBytes(dialog.FileName);
            vm.LoadInpaintImage(bytes, Path.GetFileName(dialog.FileName));
            UpdateMaskPreview();
            OpenMaskEditor(vm);
        }
        catch (Exception ex)
        {
            vm.StatusMessage = $"图片读取失败：{ex.Message}";
        }
    }

    private void PickInpaintFromHistory_Click(object sender, RoutedEventArgs e)
    {
        if (DataContext is not InpaintViewModel vm || vm.IsGenerating) return;
        var picker = new HistoryPickerWindow(vm.History);
        var owner = Window.GetWindow(this);
        if (owner is not null) picker.Owner = owner;
        if (picker.ShowDialog() != true || picker.SelectedImageBytes is null) return;

        vm.LoadInpaintImage(picker.SelectedImageBytes, picker.SelectedFileName);
        UpdateMaskPreview();
        OpenMaskEditor(vm);
    }

    private void OpenMaskEditor_Click(object sender, RoutedEventArgs e)
    {
        if (DataContext is InpaintViewModel vm) OpenMaskEditor(vm);
    }

    /// <summary>
    /// 选定原图后直接进入涂抹面板；面部修复的下一步必然是标记区域，
    /// 不再先停留在修复页面等待用户再点一次按钮。
    /// </summary>
    private void OpenMaskEditor(InpaintViewModel vm)
    {
        if (vm.IsGenerating || vm.InpaintSourceImage is null) return;

        var window = new MaskEditorWindow(vm.InpaintSourceImage, vm.GetInpaintMask());
        var owner = Window.GetWindow(this);
        if (owner is not null) window.Owner = owner;
        if (window.ShowDialog() == true && window.ResultMask is not null)
        {
            vm.SetInpaintMask(window.ResultMask,
                vm.InpaintSourceImage.PixelWidth, vm.InpaintSourceImage.PixelHeight);
            UpdateMaskPreview();
        }
    }

    private void ClearMask_Click(object sender, RoutedEventArgs e)
    {
        if (DataContext is not InpaintViewModel vm || vm.InpaintSourceImage is null) return;
        int w = vm.InpaintSourceImage.PixelWidth;
        int h = vm.InpaintSourceImage.PixelHeight;
        vm.SetInpaintMask(new byte[w * h], w, h);
        UpdateMaskPreview();
    }
}
