// ============================================================================
//  Lambee Art · 羊仔本地 AI 创作台
//  Copyright (c) 2026 Cooku Black (https://github.com/CookuBlack). All rights reserved.
//  Licensed under the Lambee Art Source-Available License 1.0 — output commercial use allowed; software resale prohibited.
//  Author fingerprint: LA-05E0-BA30-A0B3  ·  CookuBlack  ·  Lambee Art
// ============================================================================
using System.ComponentModel;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using Microsoft.Win32;

namespace SheepComfy.Plugin.Moss;

public partial class MossView : UserControl
{
    private Window? _hostWindow;
    private bool _modeIndicatorReady;

    public MossView()
    {
        InitializeComponent();
        PreviewKeyDown += OnPreviewKeyDown;
        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        _hostWindow = Window.GetWindow(this);
        UpdateModeIndicator(false);
    }

    private void OnUnloaded(object sender, RoutedEventArgs e) => _hostWindow = null;

    /// <summary>数值胶囊输入框按 Enter 立即提交并取消焦点。</summary>
    private void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter) return;
        if (e.OriginalSource is not TextBox box) return;
        if (box.AcceptsReturn) return;

        box.GetBindingExpression(TextBox.TextProperty)?.UpdateSource();
        Keyboard.ClearFocus();
        e.Handled = true;
    }

    /// <summary>点击悬浮在提示词输入框上的字数区域时，把焦点交还给输入框。</summary>
    private void PromptOverlay_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (!PromptBox.IsKeyboardFocusWithin)
        {
            PromptBox.Focus();
            PromptBox.CaretIndex = PromptBox.Text.Length;
        }
    }

    // ---------------------------------------------------------------------------
    // 顶部工作模式导航：滑动指示块
    // ---------------------------------------------------------------------------

    private void ModeNav_SizeChanged(object sender, SizeChangedEventArgs e) => UpdateModeIndicator(false);

    private void ControlPreview_Click(object sender, MouseButtonEventArgs e)
    {
        if (DataContext is MossViewModel vm && vm.OpenControlPreviewCommand.CanExecute(null))
            vm.OpenControlPreviewCommand.Execute(null);
    }

    /// <summary>点击输入的参考图 / 动漫原图 / 控制输入图，打开大图查看。</summary>
    private void ReferenceImage_Click(object sender, MouseButtonEventArgs e)
    {
        if (DataContext is MossViewModel vm && vm.OpenReferenceImageCommand.CanExecute(null))
            vm.OpenReferenceImageCommand.Execute(null);
        e.Handled = true;
    }

    private void ModeRadio_Checked(object sender, RoutedEventArgs e)
    {
        if (!IsLoaded) return;
        UpdateModeIndicator(true);
    }

    /// <summary>把选中指示块定位到当前模式；切换时平滑滑动，首次布局与窗口缩放时直接定位。</summary>
    private void UpdateModeIndicator(bool animate)
    {
        var tabs = new[] { ModeT2IRadio, ModeLayoutRadio, ModeI2IRadio, ModeAnimeRadio, ModeControlRadio };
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

    // ---------------------------------------------------------------------------
    // 图生图：参考图选择（历史 / 磁盘）
    // ---------------------------------------------------------------------------

    private void DeleteI2IImage_Click(object sender, RoutedEventArgs e)
    {
        if (DataContext is MossViewModel vm && !vm.IsGenerating) vm.ClearI2IImage();
    }

    private void PickI2IImage_Click(object sender, RoutedEventArgs e)
    {
        if (DataContext is not MossViewModel vm || vm.IsGenerating) return;
        var dialog = new OpenFileDialog
        {
            Title = "选择图生图参考图",
            Filter = "图片文件|*.png;*.jpg;*.jpeg;*.bmp;*.webp;*.tif;*.tiff|所有文件|*.*"
        };
        var owner = Window.GetWindow(this);
        var ok = owner is null ? dialog.ShowDialog() : dialog.ShowDialog(owner);
        if (ok != true) return;

        try
        {
            var bytes = File.ReadAllBytes(dialog.FileName);
            vm.LoadI2IImage(bytes, Path.GetFileName(dialog.FileName));
        }
        catch (Exception ex)
        {
            vm.StatusMessage = $"图片读取失败：{ex.Message}";
        }
    }

    private void PickI2IFromHistory_Click(object sender, RoutedEventArgs e)
    {
        if (DataContext is not MossViewModel vm || vm.IsGenerating) return;
        var picker = new HistoryPickerWindow(vm.History);
        var owner = Window.GetWindow(this);
        if (owner is not null) picker.Owner = owner;
        if (picker.ShowDialog() != true || picker.SelectedImageBytes is null) return;

        vm.LoadI2IImage(picker.SelectedImageBytes, picker.SelectedFileName);
    }

    /// <summary>打开独立的选框布局窗口，在画布上交互绘制 / 编辑选框。</summary>
    private void OpenLayoutEditor_Click(object sender, RoutedEventArgs e)
    {
        if (DataContext is not MossViewModel vm) return;
        vm.SyncLayoutCanvasSize();
        vm.Layout.RefreshJson();
        var window = new LayoutEditorWindow(vm.Layout);
        var owner = Window.GetWindow(this);
        if (owner is not null) window.Owner = owner;
        window.ShowDialog();
    }
}
