// ============================================================================
//  Lambee Art · 羊仔本地 AI 创作台
//  Copyright (c) 2026 Cooku Black (https://github.com/CookuBlack). All rights reserved.
//  Licensed under the Lambee Art Source-Available License 1.0 — output commercial use allowed; software resale prohibited.
//  Author fingerprint: LA-A30E-6BF7-69D6  ·  CookuBlack  ·  Lambee Art
// ============================================================================
using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Media3D;
using System.Windows.Threading;
using SheepComfy.App.Controls;
using SheepComfy.App.ViewModels;

namespace SheepComfy.App.Views;

public partial class GalleryView : UserControl
{
    private GalleryViewModel? _vm;
    private GalleryPosterViewModel? _contextPoster;
    private readonly List<ColorSwatchViewModel> _hookedSwatches = new();
    private bool _swatchAnimScheduled;
    private bool _deleting;

    public GalleryView()
    {
        InitializeComponent();
        DataContextChanged += OnDataContextChanged;
        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
    }

    private Window? _filterHostWindow;

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        _vm?.Activate();
        // 筛选弹层用 StaysOpen=True 保持内部「插件 / 模式」下拉可正常选择，
        // 再由主窗口的点击与 Esc 统一收起，避免点到弹层外仍在页面上操作。
        _filterHostWindow = Window.GetWindow(this);
        if (_filterHostWindow is not null)
        {
            _filterHostWindow.PreviewMouseDown += FilterHost_PreviewMouseDown;
            _filterHostWindow.PreviewKeyDown += FilterHost_PreviewKeyDown;
        }
    }

    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        if (_filterHostWindow is not null)
        {
            _filterHostWindow.PreviewMouseDown -= FilterHost_PreviewMouseDown;
            _filterHostWindow.PreviewKeyDown -= FilterHost_PreviewKeyDown;
            _filterHostWindow = null;
        }
        FilterPopup.IsOpen = false;
        _vm?.Deactivate();
    }

    private void FilterHost_PreviewMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (!FilterPopup.IsOpen) return;
        var source = e.OriginalSource as DependencyObject;
        if (IsDescendantOf(source, FilterButton) || IsDescendantOf(source, FilterPopup.Child)) return;
        FilterPopup.IsOpen = false;
    }

    private void FilterHost_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (FilterPopup.IsOpen && e.Key == Key.Escape)
        {
            FilterPopup.IsOpen = false;
            e.Handled = true;
        }
    }

    private void FilterPopup_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (!FilterPopup.IsOpen || e.Key != Key.Escape) return;
        FilterPopup.IsOpen = false;
        e.Handled = true;
    }

    private static bool IsDescendantOf(DependencyObject? source, DependencyObject? root)
    {
        if (source is null || root is null) return false;
        var current = source;
        while (current is not null)
        {
            if (ReferenceEquals(current, root)) return true;
            current = current is Visual or Visual3D
                ? VisualTreeHelper.GetParent(current)
                : LogicalTreeHelper.GetParent(current);
        }
        return false;
    }

    private void OnDataContextChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        _vm = DataContext as GalleryViewModel;
        HookSwatchSelection();
        if (_vm is not null) _vm.Activate();
    }

    /// <summary>筛选色块中任意一枚的选中态变化（点击、清除、清空全部）都会触发轻微弹开放大与邻位让开。</summary>
    private void HookSwatchSelection()
    {
        foreach (var swatch in _hookedSwatches)
            swatch.PropertyChanged -= OnSwatchPropertyChanged;
        _hookedSwatches.Clear();
        if (_vm is null) return;
        foreach (var swatch in _vm.PresetSwatches)
        {
            swatch.PropertyChanged += OnSwatchPropertyChanged;
            _hookedSwatches.Add(swatch);
        }
    }

    private void OnSwatchPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(ColorSwatchViewModel.IsSelected) || _swatchAnimScheduled) return;
        _swatchAnimScheduled = true;
        Dispatcher.BeginInvoke(new Action(() =>
        {
            _swatchAnimScheduled = false;
            AnimateSwatchSelection();
        }), DispatcherPriority.Background);
    }

    /// <summary>
    /// 色块标签选中后略微放大，同行 / 同列邻近色块向两侧让开（只改变渲染层缩放与平移，不改变布局与顺序）。
    /// </summary>
    private void AnimateSwatchSelection()
    {
        if (!SystemParameters.ClientAreaAnimation || PresetSwatches is null) return;

        const int columns = 7;
        var entries = new List<(Button Button, ColorSwatchViewModel Item)>();
        var selectedIndex = -1;
        for (var i = 0; i < PresetSwatches.Items.Count; i++)
        {
            if (PresetSwatches.Items[i] is not ColorSwatchViewModel item) continue;
            var container = PresetSwatches.ItemContainerGenerator.ContainerFromIndex(i) as DependencyObject;
            var button = FindVisualChild<Button>(container);
            if (button is null) continue;
            entries.Add((button, item));
            if (item.IsSelected) selectedIndex = entries.Count - 1;
        }
        if (entries.Count == 0) return;

        var duration = TimeSpan.FromMilliseconds(220);
        var spring = new BackEase { EasingMode = EasingMode.EaseOut, Amplitude = 0.38 };
        var smooth = new CubicEase { EasingMode = EasingMode.EaseOut };

        for (var i = 0; i < entries.Count; i++)
        {
            var (button, _) = entries[i];
            var (scale, shift) = EnsureSwatchTransform(button);

            double targetScale = 1;
            double targetX = 0;
            double targetY = 0;
            var useSpring = false;

            if (selectedIndex >= 0)
            {
                if (i == selectedIndex)
                {
                    targetScale = 1.14;
                    useSpring = true;
                }
                else
                {
                    var dc = (i % columns) - (selectedIndex % columns);
                    var dr = (i / columns) - (selectedIndex / columns);
                    var distance = Math.Sqrt(dc * dc + dr * dr);
                    if (distance > 0.01 && distance <= 2.05)
                    {
                        var magnitude = distance <= 1.01 ? 3.2 : distance <= 1.5 ? 2.3 : 1.4;
                        targetX = dc / distance * magnitude;
                        targetY = dr / distance * magnitude;
                        useSpring = distance <= 1.01;
                    }
                }
            }

            IEasingFunction ease = useSpring ? spring : smooth;
            var length = useSpring ? duration : TimeSpan.FromMilliseconds(180);
            AnimateSwatchValue(scale, ScaleTransform.ScaleXProperty, targetScale, length, ease);
            AnimateSwatchValue(scale, ScaleTransform.ScaleYProperty, targetScale, length, ease);
            AnimateSwatchValue(shift, TranslateTransform.XProperty, targetX, length, ease);
            AnimateSwatchValue(shift, TranslateTransform.YProperty, targetY, length, ease);
        }
    }

    private static void AnimateSwatchValue(IAnimatable target, DependencyProperty property, double to, TimeSpan duration, IEasingFunction ease)
    {
        // 读取当前渲染值作为起点（含正在进行的动画值），快速连续点击时不会从初始值重新跳一次
        var current = to;
        if (target is ScaleTransform scale)
            current = property == ScaleTransform.ScaleXProperty ? scale.ScaleX : scale.ScaleY;
        else if (target is TranslateTransform translate)
            current = property == TranslateTransform.XProperty ? translate.X : translate.Y;
        target.BeginAnimation(property, new DoubleAnimation(current, to, duration) { EasingFunction = ease });
    }

    private static (ScaleTransform Scale, TranslateTransform Shift) EnsureSwatchTransform(Button button)
    {
        if (button.RenderTransform is TransformGroup { Children.Count: >= 2 } group
            && group.Children[0] is ScaleTransform existingScale
            && group.Children[1] is TranslateTransform existingShift)
            return (existingScale, existingShift);

        button.RenderTransformOrigin = new Point(0.5, 0.5);
        var scale = new ScaleTransform(1, 1);
        var shift = new TranslateTransform(0, 0);
        button.RenderTransform = new TransformGroup { Children = { scale, shift } };
        return (scale, shift);
    }

    /// <summary>详情栏出现时从右侧轻微滑入并淡入，避免整列内容硬切入。</summary>
    private void DetailPanel_IsVisibleChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        DetailPanel.BeginAnimation(OpacityProperty, null);
        DetailPanel.RenderTransform = null;
        if (!DetailPanel.IsVisible || !SystemParameters.ClientAreaAnimation) return;

        var slide = new TranslateTransform(14, 0);
        DetailPanel.RenderTransform = slide;
        DetailPanel.Opacity = 0;
        var fade = new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(190))
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
        };
        var move = new DoubleAnimation(14, 0, TimeSpan.FromMilliseconds(240))
        {
            EasingFunction = new QuinticEase { EasingMode = EasingMode.EaseOut }
        };
        move.Completed += (_, _) =>
        {
            if (!ReferenceEquals(DetailPanel.RenderTransform, slide)) return;
            DetailPanel.BeginAnimation(OpacityProperty, null);
            DetailPanel.RenderTransform = null;
            DetailPanel.Opacity = 1;
        };
        DetailPanel.BeginAnimation(OpacityProperty, fade);
        slide.BeginAnimation(TranslateTransform.XProperty, move);
    }

    /// <summary>
    /// 删除卡片：先弹窗确认（取消则界面完全不动）；确认并成功移入回收站后，
    /// 卡片在原地轻轻缩小淡出，退场结束后只移除这一项，其余卡片平滑滑到新位置。
    /// </summary>
    private void DeleteImage_Click(object sender, RoutedEventArgs e)
    {
        if (_deleting || DataContext is not GalleryViewModel vm || vm.Selected is not { } poster) return;
        if (!vm.ConfirmDelete(poster) || _deleting) return;

        var transition = vm.BeginDelete(poster);
        if (transition is null) return;

        _deleting = true;
        var panel = GalleryList is not null && GalleryList.Visibility == Visibility.Visible
            ? FindVisualChild<GalleryLayoutPanel>(GalleryList)
            : null;

        if (!SystemParameters.ClientAreaAnimation
            || panel is null
            || GalleryList!.ItemContainerGenerator.ContainerFromItem(poster) is not FrameworkElement container
            || !container.IsLoaded
            || container.ActualWidth < 1)
        {
            if (panel is not null) panel.CancelSmoothShift();
            vm.CompleteDelete(transition);
            _deleting = false;
            return;
        }

        PlayCardExit(container, () =>
        {
            _deleting = false;
            // 下一个布局回合让后续卡片从旧位置平滑滑到新位置（FLIP），不重建容器
            panel.PrepareSmoothShift();
            vm.CompleteDelete(transition);
        });
    }

    /// <summary>卡片退场：160ms 内轻微内收并淡出，配合后续布局平滑归位，克制不花哨。</summary>
    private static void PlayCardExit(FrameworkElement container, Action completed)
    {
        const double durationMs = 160;
        var finished = false;
        DispatcherTimer? fallback = null;

        var scale = new ScaleTransform(1, 1);
        container.RenderTransformOrigin = new Point(0.5, 0.5);
        container.RenderTransform = scale;

        void Finish()
        {
            if (finished) return;
            finished = true;
            fallback?.Stop();
            container.BeginAnimation(OpacityProperty, null);
            container.Opacity = 1;
            if (ReferenceEquals(container.RenderTransform, scale)) container.RenderTransform = null;
            completed();
        }

        var fade = new DoubleAnimation(1, 0, TimeSpan.FromMilliseconds(durationMs))
        {
            EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut }
        };
        fade.Completed += (_, _) => Finish();

        var scaleEase = new CubicEase { EasingMode = EasingMode.EaseIn };
        container.BeginAnimation(OpacityProperty, fade);
        scale.BeginAnimation(ScaleTransform.ScaleXProperty,
            new DoubleAnimation(1, 0.93, TimeSpan.FromMilliseconds(durationMs)) { EasingFunction = scaleEase });
        scale.BeginAnimation(ScaleTransform.ScaleYProperty,
            new DoubleAnimation(1, 0.93, TimeSpan.FromMilliseconds(durationMs)) { EasingFunction = scaleEase });

        // 兜底：极端情况下（窗口失焦/动画时钟被暂停）也保证数据一定会完成移除
        fallback = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(durationMs + 90) };
        fallback.Tick += (_, _) => Finish();
        fallback.Start();
    }

    /// <summary>文件夹卡片悬停：后两张照片向两侧散开再回弹，移出时合拢，保持“一沓照片”的厚度层次。</summary>
    private void FolderCard_MouseEnter(object sender, MouseEventArgs e)
    {
        if (sender is FrameworkElement card) AnimateFolderFan(card, expanded: true);
    }

    private void FolderCard_MouseLeave(object sender, MouseEventArgs e)
    {
        if (sender is FrameworkElement card) AnimateFolderFan(card, expanded: false);
    }

    private static void AnimateFolderFan(FrameworkElement card, bool expanded)
    {
        AnimateFolderLayer(card, "FolderFanLeft", -8, expanded ? -11.5 : -8, expanded);
        AnimateFolderLayer(card, "FolderFanRight", 7, expanded ? 10.5 : 7, expanded);
    }

    private static void AnimateFolderLayer(FrameworkElement card, string tag, double baseAngle, double target, bool expanded)
    {
        var layer = FindVisualChild<Border>(card, b => Equals(b.Tag, tag));
        if (layer is null) return;

        // 模板中内联的 RotateTransform 可能被冻结，这里换成可动画的实例
        if (layer.RenderTransform is not RotateTransform rotate || rotate.IsFrozen)
        {
            rotate = new RotateTransform(baseAngle);
            layer.RenderTransform = rotate;
        }

        if (!SystemParameters.ClientAreaAnimation)
        {
            rotate.BeginAnimation(RotateTransform.AngleProperty, null);
            rotate.Angle = target;
            return;
        }

        var current = rotate.Angle;
        IEasingFunction ease = expanded
            ? new BackEase { EasingMode = EasingMode.EaseOut, Amplitude = 0.4 }
            : new CubicEase { EasingMode = EasingMode.EaseOut };
        rotate.BeginAnimation(RotateTransform.AngleProperty,
            new DoubleAnimation(current, target, TimeSpan.FromMilliseconds(expanded ? 260 : 180))
            {
                EasingFunction = ease
            });
    }

    private static T? FindVisualChild<T>(DependencyObject? root, Func<T, bool> predicate) where T : DependencyObject
    {
        if (root is null) return null;
        var count = VisualTreeHelper.GetChildrenCount(root);
        for (var i = 0; i < count; i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T typed && predicate(typed)) return typed;
            var nested = FindVisualChild(child, predicate);
            if (nested is not null) return nested;
        }
        return null;
    }

    private static T? FindVisualChild<T>(DependencyObject? root) where T : DependencyObject
        => FindVisualChild<T>(root, _ => true);

    /// <summary>双击卡片打开全屏大图；单击仅由列表完成选中。批量管理模式下单击切换勾选。</summary>
    private void Item_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (DataContext is not GalleryViewModel vm) return;
        if ((sender as FrameworkElement)?.DataContext is not GalleryPosterViewModel item) return;
        if (vm.IsBatchMode)
        {
            if (e.ClickCount == 1) vm.ToggleBatchSelection(item);
            e.Handled = true;
            return;
        }
        if (e.ClickCount != 2) return;
        vm.OpenViewerCommand.Execute(item);
        e.Handled = true;
    }

    /// <summary>Ctrl + 鼠标滚轮快速调整图像大小（越大图片越大、越小越密），受最小/最大值限制；不按 Ctrl 时保持正常滚动。</summary>
    private void GalleryList_PreviewMouseWheel(object sender, MouseWheelEventArgs e)
    {
        if ((Keyboard.Modifiers & ModifierKeys.Control) == 0) return;
        if (DataContext is not GalleryViewModel vm) return;
        vm.AdjustImageSize(e.Delta > 0 ? 5 : -5);
        e.Handled = true;
    }

    /// <summary>单击文件夹卡片进入该文件夹（不触发列表选中）。</summary>
    private void FolderCard_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is not GalleryFolderViewModel folder) return;
        if (DataContext is not GalleryViewModel vm) return;
        vm.EnterFolderCommand.Execute(folder);
        e.Handled = true;
    }

    /// <summary>点击详情区预览图：全屏查看当前选中图片。</summary>
    private void Preview_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (DataContext is GalleryViewModel vm)
            vm.OpenViewerCommand.Execute(vm.Selected);
        e.Handled = true;
    }

    /// <summary>右键卡片：先选中该图片再弹出菜单，保证详情栏与菜单操作对象一致。</summary>
    private void Item_PreviewMouseRightButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (DataContext is GalleryViewModel batchVm && batchVm.IsBatchMode)
        {
            e.Handled = true;
            return;
        }
        if ((sender as FrameworkElement)?.DataContext is not GalleryPosterViewModel poster) return;
        _contextPoster = poster;
        if (DataContext is GalleryViewModel vm && !ReferenceEquals(vm.Selected, poster))
            vm.Selected = poster;
    }

    /// <summary>右键详情区预览图：菜单针对当前选中图片。</summary>
    private void Preview_PreviewMouseRightButtonDown(object sender, MouseButtonEventArgs e)
    {
        _contextPoster = (sender as FrameworkElement)?.DataContext as GalleryPosterViewModel
                         ?? (DataContext as GalleryViewModel)?.Selected;
    }

    private GalleryPosterViewModel? ResolveMenuPoster()
    {
        var poster = _contextPoster ?? (DataContext as GalleryViewModel)?.Selected;
        if (DataContext is GalleryViewModel vm && poster is not null && !ReferenceEquals(vm.Selected, poster))
            vm.Selected = poster;
        return poster;
    }

    private void ContextOpenMiniWindow_Click(object sender, RoutedEventArgs e)
    {
        if (DataContext is not GalleryViewModel vm) return;
        var poster = ResolveMenuPoster();
        if (poster is null) return;
        vm.OpenMiniWindowCommand.Execute(poster);
    }

    private void ContextOpenViewer_Click(object sender, RoutedEventArgs e)
    {
        if (DataContext is not GalleryViewModel vm) return;
        var poster = ResolveMenuPoster();
        if (poster is null) return;
        vm.OpenViewerCommand.Execute(poster);
    }

    private void ContextCopyPath_Click(object sender, RoutedEventArgs e)
    {
        if (DataContext is not GalleryViewModel vm) return;
        var poster = ResolveMenuPoster();
        if (poster is null) return;
        vm.CopyPathCommand.Execute(null);
    }

    /// <summary>画布模式双击卡片：打开全屏大图。</summary>
    private void CanvasHost_ItemActivated(object? sender, GalleryPosterViewModel poster)
    {
        if (DataContext is GalleryViewModel vm) vm.OpenViewerCommand.Execute(poster);
    }

    /// <summary>画布模式右键卡片：选中该图片并弹出与列表一致的上下文菜单。</summary>
    private void CanvasHost_ItemRightClicked(object? sender, GalleryPosterViewModel poster)
    {
        _contextPoster = poster;
        if (DataContext is GalleryViewModel vm && !ReferenceEquals(vm.Selected, poster))
            vm.Selected = poster;
        if (FindResource("GalleryImageContextMenu") is ContextMenu menu)
        {
            menu.PlacementTarget = CanvasHost;
            menu.IsOpen = true;
        }
    }

    /// <summary>重置无限画布视图到初始位置与 100% 缩放。</summary>
    private void CanvasReset_Click(object sender, RoutedEventArgs e) => CanvasHost.ResetView();

    /// <summary>打开 / 收起筛选面板（插件 / 模式 / 文件名 / 日期范围 / 色块）。</summary>
    private void FilterButton_Click(object sender, RoutedEventArgs e)
    {
        FilterPopup.IsOpen = !FilterPopup.IsOpen;
    }

    /// <summary>详情栏标签输入框：回车直接添加当前输入的标签。</summary>
    private void TagInput_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter) return;
        if (DataContext is not GalleryViewModel vm) return;
        vm.AddTagCommand.Execute(null);
        e.Handled = true;
    }
}
