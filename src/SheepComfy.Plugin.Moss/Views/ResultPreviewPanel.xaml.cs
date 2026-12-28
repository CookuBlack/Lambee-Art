// ============================================================================
//  Lambee Art · 羊仔本地 AI 创作台
//  Copyright (c) 2026 Cooku Black (https://github.com/CookuBlack). All rights reserved.
//  Licensed under the PolyForm Noncommercial License 1.0.0 — commercial use prohibited.
//  Author fingerprint: LA-7288-5978-BE23  ·  CookuBlack  ·  Lambee Art
// ============================================================================
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using SheepComfy.Plugin.Moss.Views;

namespace SheepComfy.Plugin.Moss;

/// <summary>各生图页面共用的结果预览服务契约（舞台交互所需的最小约定）。</summary>
public interface IResultPreviewViewModel : INotifyPropertyChanged
{
    /// <summary>生成图像文件名前缀（可编辑，结果预览顶部展示）。</summary>
    string ImagePrefix { get; set; }

    /// <summary>生成图像保存文件夹（空值表示内置图库）。</summary>
    string ImageSaveFolder { get; set; }

    /// <summary>实际保存目录的绝对路径。</summary>
    string ResolvedSaveFolder { get; }

    /// <summary>图库中已经配置过的目录，可在保存目录菜单中直接复用。</summary>
    IReadOnlyList<string> ReusableGalleryFolders { get; }

    BitmapImage? DisplayImage { get; }
    BitmapImage? ResultImage { get; }
    BitmapImage? FirstPassImage { get; }
    string FirstPassLabel { get; }
    string SecondPassLabel { get; }
    bool IsGenerating { get; }
    bool IsCompareMode { get; }
    ICommand CompareCommand { get; }
    ICommand OpenImageViewerCommand { get; }
    ICommand SelectRecentCommand { get; }
}

/// <summary>最近作品缩略图角标：切换查看首图 / 主图。</summary>
public interface IResultThumbActions
{
    void ShowFirstPass(MossThumbViewModel thumb);
    void ShowSecondPass(MossThumbViewModel thumb);
}

/// <summary>
/// 统一的结果预览面板：标题、状态、对比/复原/查看大图/终止、可缩放平移舞台、
/// 进度、尺寸徽标、最近作品缩略图与生成按钮。Moss / Qwen / Z-Image / 局部修复 / 图像放大共用，
/// 避免各页面布局与交互出现差异。
/// </summary>
public partial class ResultPreviewPanel : UserControl
{
    private const double MinScale = 0.2;
    private const double MaxScale = 8.0;

    private IResultPreviewViewModel? _vm;
    private bool _syncingImagePrefix;
    private double _split = 0.5;
    private MossThumbViewModel? _layersThumb;
    private IResultThumbActions? _layersActions;

    private enum DragMode { None, PendingPan, Pan }
    private const double DragThreshold = 4;
    private DragMode _dragMode = DragMode.None;
    private Point _dragStart;
    private Point _translateStart;

    public ResultPreviewPanel()
    {
        InitializeComponent();
        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
        DataContextChanged += (_, _) => HookViewModel();
        PreviewKeyDown += OnPanelPreviewKeyDown;
        Stage.SizeChanged += (_, _) => LayoutStage();
        StageContent.SizeChanged += (_, _) => ApplySplit();
    }

    private void OnLoaded(object sender, RoutedEventArgs e) => HookViewModel();

    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        if (_vm is not null) _vm.PropertyChanged -= OnVmPropertyChanged;
        _vm = null;
    }

    private void HookViewModel()
    {
        if (_vm is not null) _vm.PropertyChanged -= OnVmPropertyChanged;
        _vm = DataContext as IResultPreviewViewModel;
        if (_vm is not null)
        {
            _vm.PropertyChanged += OnVmPropertyChanged;
            // 各插件页面共用同一个图像前缀：面板每次载入 / 切换页面时都从共享设置重新读取当前值
            _syncingImagePrefix = true;
            ImagePrefixBox.Text = _vm.ImagePrefix;
            _syncingImagePrefix = false;
            SyncSaveFolder();
        }

        UpdateImageSources();
        UpdateCompareInfo();
        UpdateStageHint();
        if (IsLoaded) LayoutStage();
    }

    private void ImagePrefixBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (_syncingImagePrefix || _vm is null) return;
        _vm.ImagePrefix = ImagePrefixBox.Text;
    }

    private void SyncSaveFolder()
    {
        var vm = _vm;
        if (vm is null) return;
        var folder = vm.ImageSaveFolder;
        var resolved = vm.ResolvedSaveFolder;
        string name;
        try
        {
            name = string.IsNullOrWhiteSpace(folder)
                ? "内置图库"
                : Path.GetFileName(Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder)));
        }
        catch
        {
            name = "内置图库";
        }
        SaveFolderNameText.Text = $"保存目录 · {(string.IsNullOrWhiteSpace(name) ? "内置图库" : name)}";
        SaveFolderButton.ToolTip = string.IsNullOrWhiteSpace(folder)
            ? $"当前保存目录：内置图库（软件默认目录）\n{resolved}\n点击可选择其他文件夹，或直接复用图库中已配置的目录"
            : $"当前保存目录：{resolved}\n点击可更换文件夹、选择其他文件夹，或复用图库中已配置的目录";
    }

    private static string NormalizeFolder(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return string.Empty;
        try { return Path.TrimEndingDirectorySeparator(Path.GetFullPath(raw.Trim())); }
        catch { return raw.Trim(); }
    }

    private static string FolderMenuName(string path)
    {
        var trimmed = Path.TrimEndingDirectorySeparator(path);
        var name = Path.GetFileName(trimmed);
        return string.IsNullOrWhiteSpace(name) ? trimmed : name;
    }

    private void SaveFolderButton_Click(object sender, RoutedEventArgs e) => ShowSaveFolderMenu();

    private void SaveFolderButton_RightClick(object sender, MouseButtonEventArgs e)
    {
        ShowSaveFolderMenu();
        e.Handled = true;
    }

    /// <summary>保存目录菜单：默认软件内置图库、复用图库已配置的目录、选择其他文件夹。</summary>
    private void ShowSaveFolderMenu()
    {
        var vm = _vm;
        if (vm is null) return;

        var isDefault = string.IsNullOrWhiteSpace(vm.ImageSaveFolder);
        var current = NormalizeFolder(vm.ResolvedSaveFolder);
        var reusable = (vm.ReusableGalleryFolders ?? Array.Empty<string>())
            .Where(p => !string.IsNullOrWhiteSpace(p))
            .Select(NormalizeFolder)
            .Where(p => p.Length > 0)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        var menu = new ContextMenu
        {
            PlacementTarget = SaveFolderButton,
            Placement = PlacementMode.Bottom,
            VerticalOffset = 2,
            HorizontalOffset = -6,
            Style = (Style)FindResource("SaveFolderMenuStyle")
        };
        var itemStyle = (Style)FindResource("SaveFolderMenuItemStyle");
        var headerStyle = (Style)FindResource("SaveFolderMenuHeaderStyle");
        var separatorStyle = (Style)FindResource("SaveFolderMenuSeparatorStyle");

        var defaultItem = new MenuItem
        {
            Header = "内置图库（软件默认目录）",
            Style = itemStyle,
            IsCheckable = true,
            IsChecked = isDefault,
            ToolTip = "默认保存到软件内部的 WorkData\\Gallery 目录，方便统一管理作品"
        };
        defaultItem.Click += (_, _) => ApplySaveFolder(string.Empty);
        menu.Items.Add(defaultItem);

        if (reusable.Count > 0)
        {
            menu.Items.Add(new Separator { Style = separatorStyle });
            menu.Items.Add(new MenuItem
            {
                Header = "复用图库中已配置的目录",
                Style = headerStyle,
                IsEnabled = false
            });
            var names = reusable.Select(FolderMenuName).ToList();
            foreach (var path in reusable)
            {
                var name = FolderMenuName(path);
                var duplicates = names.Count(n => string.Equals(n, name, StringComparison.OrdinalIgnoreCase)) > 1;
                var header = duplicates
                    ? $"{name}  ·  {Path.GetFileName(Path.GetDirectoryName(path))}"
                    : name;
                var item = new MenuItem
                {
                    Header = header,
                    Style = itemStyle,
                    ToolTip = path,
                    IsCheckable = true,
                    IsChecked = !isDefault && string.Equals(current, path, StringComparison.OrdinalIgnoreCase)
                };
                var target = path;
                item.Click += (_, _) => ApplySaveFolder(target);
                menu.Items.Add(item);
            }
        }

        menu.Items.Add(new Separator { Style = separatorStyle });
        var chooseItem = new MenuItem { Header = "选择其他文件夹…", Style = itemStyle };
        chooseItem.Click += (_, _) => ChooseOtherSaveFolder();
        menu.Items.Add(chooseItem);

        var openItem = new MenuItem
        {
            Header = "打开当前保存目录",
            Style = itemStyle,
            IsEnabled = Directory.Exists(current)
        };
        openItem.Click += (_, _) => OpenSaveFolder_Click(openItem, new RoutedEventArgs());
        menu.Items.Add(openItem);

        menu.IsOpen = true;
    }

    private void ApplySaveFolder(string folder)
    {
        if (_vm is null) return;
        _vm.ImageSaveFolder = folder;
        SyncSaveFolder();
    }

    private void ChooseOtherSaveFolder()
    {
        if (_vm is null) return;
        var initial = _vm.ResolvedSaveFolder;
        var dialog = new Microsoft.Win32.OpenFolderDialog
        {
            Title = "选择生成图像的保存目录（默认保存到软件内置图库）",
            InitialDirectory = Directory.Exists(initial) ? initial : null
        };
        if (dialog.ShowDialog(Window.GetWindow(this)) != true) return;
        ApplySaveFolder(dialog.FolderName);
    }

    private void OpenSaveFolder_Click(object sender, RoutedEventArgs e)
    {
        if (_vm is null) return;
        var path = _vm.ResolvedSaveFolder;
        if (!Directory.Exists(path)) return;
        try
        {
            Process.Start(new ProcessStartInfo("explorer.exe", $"\"{path}\"") { UseShellExecute = true });
        }
        catch
        {
            // 资源管理器未就绪时忽略
        }
    }

    private void OnVmPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(IResultPreviewViewModel.DisplayImage))
        {
            UpdateImageSources();
            if (_vm?.IsCompareMode != true) LayoutStage();
        }
        else if (e.PropertyName == nameof(IResultPreviewViewModel.ResultImage))
        {
            UpdateImageSources();
            UpdateCompareInfo();
            LayoutStage();
        }
        else if (e.PropertyName is nameof(IResultPreviewViewModel.FirstPassImage)
                 or nameof(IResultPreviewViewModel.FirstPassLabel)
                 or nameof(IResultPreviewViewModel.SecondPassLabel))
        {
            UpdateCompareInfo();
        }
        else if (e.PropertyName == "LivePreviewImage")
        {
            // 没有结果图时，第一帧预览到达后把内容层从 0 撑开到舞台大小
            if (_vm?.DisplayImage is null && (double.IsNaN(StageContent.Width) || StageContent.Width <= 0))
                LayoutStage();
        }
        else if (e.PropertyName is nameof(IResultPreviewViewModel.IsCompareMode) or "CanCompare")
        {
            if (_vm?.IsCompareMode == true) _split = 0.5;
            UpdateImageSources();
            UpdateCompareInfo();
            UpdateStageHint();
            LayoutStage();
            ApplySplit();
        }
    }

    /// <summary>主图在“查看首图 / 结果图”之间切换；进入对比时固定以结果图作右侧底图。</summary>
    private void UpdateImageSources()
    {
        var vm = _vm;
        ResultImageView.Source = vm is null ? null : (vm.IsCompareMode ? vm.ResultImage : vm.DisplayImage);
    }

    private void UpdateCompareInfo()
    {
        CompareLeftSize.Text = Dim(_vm?.FirstPassImage);
        CompareRightSize.Text = Dim(_vm?.ResultImage);
        CompareLeftSize.Visibility = string.IsNullOrEmpty(CompareLeftSize.Text)
            ? Visibility.Collapsed : Visibility.Visible;
        CompareRightSize.Visibility = string.IsNullOrEmpty(CompareRightSize.Text)
            ? Visibility.Collapsed : Visibility.Visible;
        CompareRatioHint.Visibility = AreAspectsDifferent(_vm?.FirstPassImage, _vm?.ResultImage)
            ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>两张图像素宽高比差异超过 0.5% 时视为画幅不同（显示“等比完整显示”提示）。</summary>
    private static bool AreAspectsDifferent(BitmapImage? a, BitmapImage? b)
    {
        if (a is not { PixelWidth: > 0, PixelHeight: > 0 } ||
            b is not { PixelWidth: > 0, PixelHeight: > 0 }) return false;
        double ra = (double)a.PixelWidth / a.PixelHeight;
        double rb = (double)b.PixelWidth / b.PixelHeight;
        return Math.Abs(ra - rb) > 0.005 * Math.Max(ra, rb);
    }

    private static string Dim(BitmapImage? image) =>
        image is { PixelWidth: > 0, PixelHeight: > 0 }
            ? $"{image.PixelWidth} × {image.PixelHeight} px"
            : string.Empty;

    private void UpdateStageHint()
    {
        Stage.ToolTip = _vm?.IsCompareMode == true
            ? "移动鼠标即可实时滑动对比 · 长按拖动平移画面 · 滚轮缩放 · 双击复原 · ←/→ 微调 · Esc 退出对比"
            : "滚轮缩放 · 拖动平移 · 双击查看大图";
    }

    /// <summary>按舞台可用空间与图片宽高比，计算内容矩形并复位视图。</summary>
    private void LayoutStage()
    {
        double stageW = Stage.ActualWidth;
        double stageH = Stage.ActualHeight;
        if (stageW <= 0 || stageH <= 0) return;

        BitmapImage? img = _vm?.IsCompareMode == true ? _vm.ResultImage : _vm?.DisplayImage;
        if (img is null || img.PixelWidth <= 0 || img.PixelHeight <= 0)
        {
            // 没有结果图时（首次生成 / 实时预览阶段）内容层铺满舞台，保证实时预览可见
            StageContent.Width = stageW;
            StageContent.Height = stageH;
            ResetView();
            return;
        }

        double aspect = (double)img.PixelWidth / img.PixelHeight;
        double w = stageW;
        double h = stageH;
        if (w / h > aspect) w = h * aspect;
        else h = w / aspect;

        StageContent.Width = w;
        StageContent.Height = h;
        ResetView();
    }

    /// <summary>标题栏“复原”：撤销滚轮缩放与拖动平移，回到原始图片大小。</summary>
    private void ResetViewButton_Click(object sender, RoutedEventArgs e) => ResetView();

    private void ResetView()
    {
        StageScale.ScaleX = StageScale.ScaleY = 1;
        StageTranslate.X = StageTranslate.Y = 0;
        ApplySplit();
    }

    /// <summary>按 _split 比例更新首图裁剪区与分割线位置（内容层本地坐标）；纯细线，不叠加圆球手柄。</summary>
    private void ApplySplit()
    {
        double width = StageContent.ActualWidth;
        double height = StageContent.ActualHeight;
        if (width <= 0 || height <= 0) return;

        double scale = Math.Max(0.01, StageScale.ScaleX);
        double dividerWidth = 2 / scale;
        double x = Math.Clamp(_split, 0, 1) * width;
        CompareClip.Rect = new Rect(0, 0, x, height);

        CompareDivider.Width = dividerWidth;
        CompareDivider.Height = height;
        Canvas.SetLeft(CompareDivider, x - dividerWidth / 2);
    }

    private void UpdateSplitFromMouse(Point contentPoint)
    {
        if (_vm?.IsCompareMode != true) return;
        double width = StageContent.ActualWidth;
        if (width <= 0) return;
        var next = Math.Clamp(contentPoint.X / width, 0, 1);
        if (Math.Abs(next - _split) < 0.00005) return;
        _split = next;
        ApplySplit();
    }

    private void Stage_MouseDown(object sender, MouseButtonEventArgs e)
    {
        if (HasAncestor<Button>(e.OriginalSource as DependencyObject)) return;
        Stage.Focus();

        var compareMode = _vm?.IsCompareMode == true;
        if (e.ClickCount == 2)
        {
            if (compareMode)
            {
                // 对比模式下双击直接复原缩放/平移与分割位置
                EndDrag();
                _split = 0.5;
                ResetView();
            }
            else if (_vm?.OpenImageViewerCommand is ICommand command && command.CanExecute(null))
            {
                command.Execute(null);
            }
            e.Handled = true;
            return;
        }

        if (compareMode)
        {
            // 对比模式：悬停时分割线随鼠标实时移动；长按后拖动可平移画面（任意缩放级别都生效，超过阈值才算拖动，避免轻点误触）
            UpdateSplitFromMouse(e.GetPosition(StageContent));
            Stage.CaptureMouse();
            _dragMode = DragMode.PendingPan;
            _dragStart = e.GetPosition(Stage);
            _translateStart = new Point(StageTranslate.X, StageTranslate.Y);
            e.Handled = true;
            return;
        }

        Stage.CaptureMouse();
        _dragMode = DragMode.PendingPan;
        _dragStart = e.GetPosition(Stage);
        _translateStart = new Point(StageTranslate.X, StageTranslate.Y);
        e.Handled = true;
    }

    private void Stage_MouseMove(object sender, MouseEventArgs e)
    {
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
                Cursor = Cursors.SizeAll;
                Stage.ToolTip = "拖动平移 · 松开后继续悬停对比 · 双击复原";
            }

            StageTranslate.X = _translateStart.X + (pos.X - _dragStart.X);
            StageTranslate.Y = _translateStart.Y + (pos.Y - _dragStart.Y);
            e.Handled = true;
            return;
        }

        // 对比模式：鼠标在画面上移动时对比条直接跟随，无需点击或拖动
        if (_vm?.IsCompareMode == true &&
            !HasAncestor<Button>(e.OriginalSource as DependencyObject))
        {
            UpdateSplitFromMouse(e.GetPosition(StageContent));
        }
        Cursor = Cursors.Hand;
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
        if (Stage.IsMouseCaptured) Stage.ReleaseMouseCapture();
        Cursor = Cursors.Hand;
        UpdateStageHint();
    }

    private void Stage_MouseWheel(object sender, MouseWheelEventArgs e)
    {
        var factor = e.Delta > 0 ? 1.18 : 1 / 1.18;
        Zoom(factor, e.GetPosition(Stage));
        e.Handled = true;
    }

    private void OnPanelPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (_vm?.IsCompareMode != true) return;

        double step = (Keyboard.Modifiers & ModifierKeys.Shift) != 0 ? 0.1 : 0.02;
        switch (e.Key)
        {
            case Key.Left:
                _split = Math.Clamp(_split - step, 0, 1);
                ApplySplit();
                e.Handled = true;
                break;
            case Key.Right:
                _split = Math.Clamp(_split + step, 0, 1);
                ApplySplit();
                e.Handled = true;
                break;
            case Key.Home:
                _split = 0;
                ApplySplit();
                e.Handled = true;
                break;
            case Key.End:
                _split = 1;
                ApplySplit();
                e.Handled = true;
                break;
            case Key.Escape:
                if (_vm.CompareCommand.CanExecute(null))
                    _vm.CompareCommand.Execute(null);
                e.Handled = true;
                break;
        }
    }

    private void Zoom(double factor, Point anchor)
    {
        double current = StageScale.ScaleX;
        double target = Math.Clamp(current * factor, MinScale, MaxScale);
        if (Math.Abs(target - current) < 0.0001) return;

        var center = new Point(Stage.ActualWidth / 2, Stage.ActualHeight / 2);
        var k = new Point(anchor.X - center.X, anchor.Y - center.Y);
        double ratio = target / current;
        StageTranslate.X = k.X - ratio * (k.X - StageTranslate.X);
        StageTranslate.Y = k.Y - ratio * (k.Y - StageTranslate.Y);
        StageScale.ScaleX = StageScale.ScaleY = target;
        ApplySplit();
    }

    private void OpenCompareWindow_Click(object sender, RoutedEventArgs e)
    {
        if (_vm?.FirstPassImage is null || _vm.ResultImage is null) return;
        var labelA = string.IsNullOrWhiteSpace(_vm.FirstPassLabel) ? "对比原图" : _vm.FirstPassLabel;
        var labelB = string.IsNullOrWhiteSpace(_vm.SecondPassLabel) ? "结果" : _vm.SecondPassLabel;
        ImageCompareWindow.Show(Window.GetWindow(this), _vm.FirstPassImage, _vm.ResultImage, labelA, labelB);
    }

    /// <summary>判断点击源是否位于指定类型的祖先控件内（用于排除按钮等交互元素）。</summary>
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

    /// <summary>最近结果缩略图点击切换：除命令绑定外再由代码后置兜底，确保任何数据上下文下都能切换。</summary>
    private void RecentThumb_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement fe || fe.DataContext is not MossThumbViewModel thumb) return;
        if (DataContext is not IResultPreviewViewModel vm || !vm.SelectRecentCommand.CanExecute(thumb)) return;
        vm.SelectRecentCommand.Execute(thumb);
    }

    /// <summary>复合图角标：弹出图层面板切换查看首图 / 主图（文案按来源区分画布 / 原图 / 一次采样）。</summary>
    private void ThumbLayers_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement fe || fe.DataContext is not MossThumbViewModel thumb) return;
        if (!thumb.HasFirstPass) return;
        if (DataContext is not IResultThumbActions actions) return;

        _layersThumb = thumb;
        _layersActions = actions;

        var firstActive = false;
        var prop = DataContext?.GetType().GetProperty("IsShowingFirstPass");
        if (prop?.PropertyType == typeof(bool)) firstActive = prop.GetValue(DataContext) is true;

        LayersPopup.DataContext = new LayersPanelState
        {
            FirstImage = thumb.FirstPassImage,
            FirstTitle = thumb.FirstPassTitle,
            FirstSize = thumb.FirstPassSizeText,
            SecondImage = thumb.Image,
            SecondTitle = thumb.SecondPassTitle,
            SecondSize = thumb.SizeText,
            FirstActive = firstActive
        };
        LayersPopup.PlacementTarget = fe;
        LayersPopup.IsOpen = true;
        e.Handled = true;
    }

    private void LayersFirst_Click(object sender, RoutedEventArgs e)
    {
        if (_layersThumb is null || _layersActions is null) return;
        _layersActions.ShowFirstPass(_layersThumb);
        LayersPopup.IsOpen = false;
    }

    private void LayersSecond_Click(object sender, RoutedEventArgs e)
    {
        if (_layersThumb is null || _layersActions is null) return;
        _layersActions.ShowSecondPass(_layersThumb);
        LayersPopup.IsOpen = false;
    }

    /// <summary>图层面板展示数据：首图 / 主图的缩略预览、标题、尺寸与当前激活指示。</summary>
    private sealed class LayersPanelState
    {
        public BitmapImage? FirstImage { get; init; }
        public string FirstTitle { get; init; } = string.Empty;
        public string FirstSize { get; init; } = string.Empty;
        public BitmapImage? SecondImage { get; init; }
        public string SecondTitle { get; init; } = string.Empty;
        public string SecondSize { get; init; } = string.Empty;
        public bool FirstActive { get; init; }

        public Visibility FirstCheckVisibility => FirstActive ? Visibility.Visible : Visibility.Collapsed;
        public Visibility SecondCheckVisibility => FirstActive ? Visibility.Collapsed : Visibility.Visible;
        public Visibility FirstChevronVisibility => FirstActive ? Visibility.Collapsed : Visibility.Visible;
        public Visibility SecondChevronVisibility => FirstActive ? Visibility.Visible : Visibility.Collapsed;
    }
}