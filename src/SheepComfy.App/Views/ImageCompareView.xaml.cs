// ============================================================================
//  Lambee Art · 羊仔本地 AI 创作台
//  Copyright (c) 2026 Cooku Black (https://github.com/CookuBlack). All rights reserved.
//  Licensed under the Lambee Art Source-Available License 1.0 — output commercial use allowed; software resale prohibited.
//  Author fingerprint: LA-6BE9-C7B6-3383  ·  CookuBlack  ·  Lambee Art
// ============================================================================
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32;
using SheepComfy.App.ViewModels;
using SheepComfy.Core.Models;

namespace SheepComfy.App.Views;

/// <summary>
/// 独立图像对比页：两张图片各自等比适配同一比较区域（分割线）或各自适配左右面板（并排），
/// 分割线模式下移动鼠标即可实时移动对比条；支持滚轮/滑块缩放、拖动平移、双击复原、拖入文件与 Ctrl+V 粘贴。
/// 两图分辨率不同也会统一显示大小且保持比例、不拉伸变形。
/// </summary>
public partial class ImageCompareView : UserControl
{
    private const double MinZoom = 0.2;
    private const double MaxZoom = 16.0;
    private const double DragThreshold = 4;
    private const double StagePadding = 20;     // 分割线模式舞台内边距
    private const double PanePadding = 14;      // 并排模式面板内边距
    private const string ImageFilter = "图片文件|*.png;*.jpg;*.jpeg;*.webp;*.bmp;*.gif;*.tif;*.tiff|所有文件|*.*";

    private enum DragMode { None, PendingPan, Pan }

    private ImageCompareViewModel? _vm;
    private double _zoom = 1.0;
    private double _panX;
    private double _panY;
    private double _split = 0.5;

    // 当前布局结果（均以逻辑像素计），用于分割线裁剪与命中判断
    private double _frameWidth;
    private double _frameHeight;
    private double _dispAWidth;
    private double _dispAHeight;
    private double _dispBWidth;
    private double _dispBHeight;
    private double _fitScaleA = 1.0;
    private double _fitScaleB = 1.0;

    private bool _suppressSlider;
    private DragMode _dragMode;
    private Point _dragStart;
    private Point _panStart;

    public ImageCompareView()
    {
        InitializeComponent();
        DataContextChanged += (_, _) => HookViewModel();
        Loaded += (_, _) =>
        {
            HookViewModel();
            Focus();
            LayoutStage();
        };
        Unloaded += (_, _) => UnhookViewModel();

        Stage.SizeChanged += (_, _) => { if (_vm?.ShowSplitView == true) LayoutStage(); };
        PaneA.SizeChanged += (_, _) => { if (_vm?.ShowPaneLayout == true) LayoutStage(); };
        PaneB.SizeChanged += (_, _) => { if (_vm?.ShowPaneLayout == true) LayoutStage(); };
        StageContent.SizeChanged += (_, _) => ApplySplit();
    }

    private void HookViewModel()
    {
        UnhookViewModel();
        _vm = DataContext as ImageCompareViewModel;
        if (_vm is null) return;
        _vm.ImagesChanged += OnImagesChanged;
        _vm.ModeChanged += OnModeChanged;
        _vm.OnInvalidImage += NotifyError;
        if (IsLoaded) LayoutStage();
    }

    private void UnhookViewModel()
    {
        if (_vm is null) return;
        _vm.ImagesChanged -= OnImagesChanged;
        _vm.ModeChanged -= OnModeChanged;
        _vm.OnInvalidImage -= NotifyError;
        _vm = null;
    }

    private void OnImagesChanged() => LayoutStage();
    private void OnModeChanged() => LayoutStage();

    // ==================== 布局：统一适配、保持比例 ====================

    private void LayoutStage()
    {
        if (_vm is null) return;

        double wA = _vm.ImageA?.PixelWidth ?? 0;
        double hA = _vm.ImageA?.PixelHeight ?? 0;
        double wB = _vm.ImageB?.PixelWidth ?? 0;
        double hB = _vm.ImageB?.PixelHeight ?? 0;

        SplitImageA.Source = _vm.ImageA;
        SplitImageB.Source = _vm.ImageB;
        PaneAImage.Source = _vm.ImageA;
        PaneBImage.Source = _vm.ImageB;

        if (wA <= 0 || hA <= 0)
        {
            wA = hA = 0;
            SplitImageA.Width = SplitImageA.Height = 0;
            PaneAImage.Width = PaneAImage.Height = 0;
        }
        if (wB <= 0 || hB <= 0)
        {
            wB = hB = 0;
            SplitImageB.Width = SplitImageB.Height = 0;
            PaneBImage.Width = PaneBImage.Height = 0;
        }

        if (wA <= 0 && wB <= 0)
        {
            _frameWidth = _frameHeight = 0;
            _dispAWidth = _dispAHeight = _dispBWidth = _dispBHeight = 0;
            StageContent.Width = StageContent.Height = 0;
            SplitOverlay.Visibility = Visibility.Collapsed;
            ResetView();
            return;
        }

        if (_vm.ShowSplitView)
        {
            if (Stage.ActualWidth <= 0 || Stage.ActualHeight <= 0) return;
            LayoutSplit(wA, hA, wB, hB);
        }
        else
        {
            // 并排模式，以及只有一张图时的半屏布局（保留另一半空间给上传按钮）
            if (PaneA.ActualWidth <= 0 || PaneA.ActualHeight <= 0 ||
                PaneB.ActualWidth <= 0 || PaneB.ActualHeight <= 0) return;
            LayoutSideBySide(wA, hA, wB, hB);
        }

        SplitOverlay.Visibility = _vm.ShowSplitView ? Visibility.Visible : Visibility.Collapsed;
        ResetView();
    }

    /// <summary>分割线模式：两图分别等比缩放到同一可见区域内，取两者外接框作为比较画框。</summary>
    private void LayoutSplit(double wA, double hA, double wB, double hB)
    {
        double availW = Math.Max(1, Stage.ActualWidth - StagePadding * 2);
        double availH = Math.Max(1, Stage.ActualHeight - StagePadding * 2);

        _fitScaleA = FitScale(wA, hA, availW, availH);
        _fitScaleB = FitScale(wB, hB, availW, availH);
        _dispAWidth = wA * _fitScaleA;
        _dispAHeight = hA * _fitScaleA;
        _dispBWidth = wB * _fitScaleB;
        _dispBHeight = hB * _fitScaleB;

        SplitImageA.Width = _dispAWidth;
        SplitImageA.Height = _dispAHeight;
        SplitImageB.Width = _dispBWidth;
        SplitImageB.Height = _dispBHeight;

        _frameWidth = Math.Max(_dispAWidth, _dispBWidth);
        _frameHeight = Math.Max(_dispAHeight, _dispBHeight);
        StageContent.Width = _frameWidth;
        StageContent.Height = _frameHeight;
    }

    /// <summary>并排模式：两图各自等比适配各自面板，互不影响。</summary>
    private void LayoutSideBySide(double wA, double hA, double wB, double hB)
    {
        double availAW = Math.Max(1, PaneA.ActualWidth - PanePadding * 2);
        double availAH = Math.Max(1, PaneA.ActualHeight - PanePadding * 2);
        double availBW = Math.Max(1, PaneB.ActualWidth - PanePadding * 2);
        double availBH = Math.Max(1, PaneB.ActualHeight - PanePadding * 2);

        _fitScaleA = FitScale(wA, hA, availAW, availAH);
        _fitScaleB = FitScale(wB, hB, availBW, availBH);
        _dispAWidth = wA * _fitScaleA;
        _dispAHeight = hA * _fitScaleA;
        _dispBWidth = wB * _fitScaleB;
        _dispBHeight = hB * _fitScaleB;

        PaneAImage.Width = _dispAWidth;
        PaneAImage.Height = _dispAHeight;
        PaneBImage.Width = _dispBWidth;
        PaneBImage.Height = _dispBHeight;
    }

    private static double FitScale(double w, double h, double availW, double availH)
    {
        if (w <= 0 || h <= 0 || availW <= 0 || availH <= 0) return 1.0;
        return Math.Min(availW / w, availH / h);
    }

    // ==================== 视图变换（缩放 / 平移 / 分割线） ====================

    private void ResetView()
    {
        _zoom = 1.0;
        _panX = 0;
        _panY = 0;
        _split = 0.5;
        EndDrag();
        ApplyViewTransform();
        UpdateZoomText();
        ApplySplit();
        Stage.Cursor = Cursors.Hand;
    }

    private void ApplyViewTransform()
    {
        StageScale.ScaleX = StageScale.ScaleY = _zoom;
        StageTranslate.X = _panX;
        StageTranslate.Y = _panY;

        PaneAScale.ScaleX = PaneAScale.ScaleY = _zoom;
        PaneATranslate.X = _panX;
        PaneATranslate.Y = _panY;

        PaneBScale.ScaleX = PaneBScale.ScaleY = _zoom;
        PaneBTranslate.X = _panX;
        PaneBTranslate.Y = _panY;
    }

    private void ApplySplit()
    {
        if (_frameWidth <= 0 || _frameHeight <= 0)
        {
            SplitClip.Rect = Rect.Empty;
            return;
        }

        double x = _vm?.HasBoth == true
            ? Math.Clamp(_split, 0, 1) * _frameWidth
            : (_vm?.HasA == true ? _frameWidth : 0);

        // 分割线与圆点（已移除圆球手柄）反向缩放，保证缩放图片时界面元素在屏幕上大小不变
        double inv = 1.0 / Math.Max(0.05, _zoom);
        double lineWidth = 2.0 * inv;
        SplitDivider.Width = lineWidth;
        SplitDivider.Height = _frameHeight;
        Canvas.SetLeft(SplitDivider, x - lineWidth / 2);

        // 图 A 在比较画框内居中；按画框坐标换算分割线在图 A 自身坐标里的裁剪宽度
        double offsetA = (_frameWidth - _dispAWidth) / 2;
        double clipW = _dispAWidth > 0
            ? Math.Clamp(x - offsetA, 0, _dispAWidth)
            : 0;
        SplitClip.Rect = new Rect(0, 0, clipW, Math.Max(0, _dispAHeight));
    }

    /// <summary>对比条直接跟随鼠标位置：把鼠标在画框内容坐标里的 X 比例映射为分割位置。</summary>
    private void UpdateSplitFromMouse(Point contentPoint)
    {
        if (_frameWidth <= 0 || _vm?.HasBoth != true) return;
        var next = Math.Clamp(contentPoint.X / _frameWidth, 0, 1);
        if (Math.Abs(next - _split) < 0.00005) return;
        _split = next;
        ApplySplit();
    }

    private void UpdateZoomText()
    {
        double percent = _zoom * 100;
        ZoomText.Text = $"{percent:F0}%";
        _suppressSlider = true;
        ZoomSlider.Value = Math.Clamp(percent, ZoomSlider.Minimum, ZoomSlider.Maximum);
        _suppressSlider = false;
    }

    private void ZoomAt(double factor, Point anchor, Size viewport)
    {
        if (viewport.Width <= 0 || viewport.Height <= 0) return;
        double target = Math.Clamp(_zoom * factor, MinZoom, MaxZoom);
        if (Math.Abs(target - _zoom) < 0.0001) return;

        double ratio = target / _zoom;
        double kx = anchor.X - viewport.Width / 2;
        double ky = anchor.Y - viewport.Height / 2;
        _panX = ratio * _panX + (1 - ratio) * kx;
        _panY = ratio * _panY + (1 - ratio) * ky;
        _zoom = target;

        ApplyViewTransform();
        UpdateZoomText();
        ApplySplit();
    }

    private void ZoomCentered(double factor)
    {
        if (_vm?.ShowSplitView == true)
        {
            ZoomAt(factor,
                new Point(Stage.ActualWidth / 2, Stage.ActualHeight / 2),
                new Size(Stage.ActualWidth, Stage.ActualHeight));
        }
        else if (_vm?.ShowPaneLayout == true)
        {
            var pane = _vm.HasA ? PaneA : PaneB;
            ZoomAt(factor,
                new Point(pane.ActualWidth / 2, pane.ActualHeight / 2),
                new Size(pane.ActualWidth, pane.ActualHeight));
        }
    }

    /// <summary>并排 / 单图布局下，滚轮以光标所在且有图片的面板缩放中心。</summary>
    private FrameworkElement ResolveZoomPane(DependencyObject? source)
    {
        var pane = IsInside(source, PaneB) ? PaneB : PaneA;
        if (pane == PaneB && _vm?.HasB != true) pane = PaneA;
        else if (pane == PaneA && _vm?.HasA != true) pane = PaneB;
        return pane;
    }

    // ===== 缩放按钮 / 滑块 =====

    private void ZoomIn_Click(object sender, RoutedEventArgs e) => ZoomCentered(1.25);
    private void ZoomOut_Click(object sender, RoutedEventArgs e) => ZoomCentered(1 / 1.25);
    private void Fit_Click(object sender, RoutedEventArgs e) => ResetView();

    private void ActualSize_Click(object sender, RoutedEventArgs e)
    {
        if (_vm is null) return;
        double fit = MinFitScale();
        if (fit <= 0) return;

        // 以较大像素的图片为基准按原始像素 1:1 显示（居中）；两张图仍保持同一比较画框
        _zoom = Math.Clamp(1.0 / fit, MinZoom, MaxZoom);
        _panX = 0;
        _panY = 0;
        ApplyViewTransform();
        UpdateZoomText();
        ApplySplit();
    }

    private double MinFitScale()
    {
        double fit = double.MaxValue;
        if (_vm?.HasA == true && _fitScaleA > 0) fit = Math.Min(fit, _fitScaleA);
        if (_vm?.HasB == true && _fitScaleB > 0) fit = Math.Min(fit, _fitScaleB);
        return fit == double.MaxValue ? 0 : fit;
    }

    private void ZoomSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        // XAML 解析阶段 Minimum/Maximum 变更会先触发 ValueChanged，此时模板控件尚未生成
        if (_suppressSlider || StageScale is null || ZoomText is null) return;
        double target = Math.Clamp(ZoomSlider.Value / 100, MinZoom, MaxZoom);
        if (Math.Abs(target - _zoom) < 0.0001) return;
        ZoomCentered(target / _zoom);
    }

    // ===== 舞台交互 =====

    private void Stage_MouseWheel(object sender, MouseWheelEventArgs e)
    {
        if (_vm is null || (!_vm.HasA && !_vm.HasB)) return;
        double factor = e.Delta > 0 ? 1.18 : 1 / 1.18;

        if (_vm.ShowSplitView)
        {
            ZoomAt(factor, e.GetPosition(Stage), new Size(Stage.ActualWidth, Stage.ActualHeight));
        }
        else
        {
            var pane = ResolveZoomPane(e.OriginalSource as DependencyObject);
            ZoomAt(factor, e.GetPosition(pane), new Size(pane.ActualWidth, pane.ActualHeight));
        }
        e.Handled = true;
    }

    private void Stage_MouseDown(object sender, MouseButtonEventArgs e)
    {
        if (_vm is null || (!_vm.HasA && !_vm.HasB)) return;
        if (HasAncestor<Button>(e.OriginalSource as DependencyObject)) return;

        Focus();

        if (e.ClickCount == 2)
        {
            ResetView();
            e.Handled = true;
            return;
        }

        if (_vm.ShowSplitView)
        {
            // 分割线模式下对比条实时跟随鼠标；左键长按移动超过阈值即可在任意缩放级别拖动平移画面
            UpdateSplitFromMouse(e.GetPosition(StageContent));
            StartPan(e.GetPosition(Stage));
            e.Handled = true;
            return;
        }

        StartPan(e.GetPosition(Stage));
        e.Handled = true;
    }

    private void StartPan(Point stagePoint)
    {
        Stage.CaptureMouse();
        _dragMode = DragMode.PendingPan;
        _dragStart = stagePoint;
        _panStart = new Point(_panX, _panY);
    }

    private void Stage_MouseMove(object sender, MouseEventArgs e)
    {
        if (_vm is null) return;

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
                Stage.Cursor = Cursors.SizeAll;
            }

            _panX = _panStart.X + (pos.X - _dragStart.X);
            _panY = _panStart.Y + (pos.Y - _dragStart.Y);
            ApplyViewTransform();
            e.Handled = true;
            return;
        }

        // 分割线模式：鼠标在画面上移动时对比条实时跟随，无需点击或拖动
        if (_vm.ShowSplitView && _vm.HasBoth && !HasAncestor<Button>(e.OriginalSource as DependencyObject))
        {
            UpdateSplitFromMouse(e.GetPosition(StageContent));
            Stage.Cursor = Cursors.Hand;
            return;
        }

        Stage.Cursor = Cursors.Hand;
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
        if (Stage is not null)
        {
            if (Stage.IsMouseCaptured) Stage.ReleaseMouseCapture();
            Stage.Cursor = Cursors.Hand;
        }
    }

    // ===== 上传 / 移除：槽位点击、空态入口、拖放、粘贴 =====

    private void SlotA_Click(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
        PickFiles(true);
    }

    private void SlotB_Click(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
        PickFiles(false);
    }

    private void UploadMissingA_Click(object sender, RoutedEventArgs e) => PickFiles(true);
    private void UploadMissingB_Click(object sender, RoutedEventArgs e) => PickFiles(false);

    private void PickHistoryA_Click(object sender, RoutedEventArgs e) => PickHistory(true);
    private void PickHistoryB_Click(object sender, RoutedEventArgs e) => PickHistory(false);

    /// <summary>从本次会话的生成历史中选择一张图片填入指定一侧。</summary>
    private void PickHistory(bool isA)
    {
        if (_vm is null) return;
        var history = (Application.Current?.MainWindow?.DataContext as MainViewModel)?.Services.History;
        if (history is null)
        {
            NotifyError("暂时无法读取生成历史");
            return;
        }
        var picker = new ImageHistoryPickerWindow(history)
        {
            Owner = Window.GetWindow(this)
        };
        if (picker.ShowDialog() != true) return;
        var bytes = picker.SelectedImageBytes;
        if (bytes is null || bytes.Length == 0)
        {
            NotifyError("所选历史图片已不可用");
            return;
        }
        _vm.LoadImageBytes(isA, bytes, picker.SelectedFileName);
    }

    private void ClearA_Click(object sender, RoutedEventArgs e) => _vm?.ClearSlot(true);
    private void ClearB_Click(object sender, RoutedEventArgs e) => _vm?.ClearSlot(false);

    /// <summary>为指定一侧选择一张图片（替换该侧原有图片，或补上缺失的一侧）。</summary>
    private void PickFiles(bool isA)
    {
        var dialog = new OpenFileDialog
        {
            Title = "选择图片",
            Filter = ImageFilter,
            Multiselect = false
        };
        if (dialog.ShowDialog() != true) return;
        _vm?.LoadImage(isA, dialog.FileName);
    }

    private void Root_Drop(object sender, DragEventArgs e)
    {
        if (_vm is null) return;
        e.Handled = true;
        if (e.Data.GetData(DataFormats.FileDrop) is not string[] files || files.Length == 0) return;

        // 优先补空位（单图时只补缺的一侧，不覆盖已有图片）；两张都在时从 A 开始替换
        var targets = new List<bool>(2);
        if (!_vm.HasA) targets.Add(true);
        if (!_vm.HasB) targets.Add(false);
        if (targets.Count == 0)
        {
            targets.Add(true);
            targets.Add(false);
        }

        for (var i = 0; i < files.Length && i < targets.Count; i++)
            _vm.LoadImage(targets[i], files[i]);
    }

    private void Root_DragOver(object sender, DragEventArgs e)
    {
        e.Handled = true;
        e.Effects = e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None;
    }

    private void Root_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.V && Keyboard.Modifiers == ModifierKeys.Control)
        {
            var image = Clipboard.GetImage();
            if (image is not null)
            {
                // 优先填到空位；两张都在时替换图 B
                bool isA = _vm is not null && !_vm.HasA;
                _vm?.LoadImage(isA, ToBitmapImage(image), "剪贴板图片");
                e.Handled = true;
            }
        }
        else if (e.Key == Key.Add || e.Key == Key.OemPlus)
        {
            ZoomCentered(1.25);
            e.Handled = true;
        }
        else if (e.Key == Key.Subtract || e.Key == Key.OemMinus)
        {
            ZoomCentered(1 / 1.25);
            e.Handled = true;
        }
        else if (e.Key == Key.D0 || e.Key == Key.NumPad0)
        {
            ResetView();
            e.Handled = true;
        }
        else if (_vm?.ShowSplitView == true && e.Key is Key.Left or Key.Right)
        {
            _split = Math.Clamp(_split + (e.Key == Key.Left ? -0.01 : 0.01), 0, 1);
            ApplySplit();
            e.Handled = true;
        }
    }

    private static void NotifyError(string message)
    {
        if (Application.Current?.MainWindow?.DataContext is MainViewModel vm)
            vm.ShowToast(message);
        else
            MessageBox.Show(message, "图像对比", MessageBoxButton.OK, MessageBoxImage.Warning);
    }

    private static BitmapImage ToBitmapImage(BitmapSource source)
    {
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(source));
        using var ms = new MemoryStream();
        encoder.Save(ms);
        ms.Position = 0;

        var image = new BitmapImage();
        image.BeginInit();
        image.CacheOption = BitmapCacheOption.OnLoad;
        image.StreamSource = ms;
        image.EndInit();
        image.Freeze();
        return image;
    }

    private static bool HasAncestor<T>(DependencyObject? source) where T : DependencyObject
    {
        while (source is not null)
        {
            if (source is T) return true;
            source = source is Visual or System.Windows.Media.Media3D.Visual3D
                ? VisualTreeHelper.GetParent(source)
                : LogicalTreeHelper.GetParent(source);
        }
        return false;
    }

    private static bool IsInside(DependencyObject? source, DependencyObject target)
    {
        while (source is not null)
        {
            if (ReferenceEquals(source, target)) return true;
            source = source is Visual or System.Windows.Media.Media3D.Visual3D
                ? VisualTreeHelper.GetParent(source)
                : LogicalTreeHelper.GetParent(source);
        }
        return false;
    }
}