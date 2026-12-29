// ============================================================================
//  Lambee Art · 羊仔本地 AI 创作台
//  Copyright (c) 2026 Cooku Black (https://github.com/CookuBlack). All rights reserved.
//  Licensed under the Lambee Art Source-Available License 1.0 — output commercial use allowed; software resale prohibited.
//  Author fingerprint: LA-ACB0-4A3C-6C05  ·  CookuBlack  ·  Lambee Art
// ============================================================================
using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using SheepComfy.App.ViewModels;

namespace SheepComfy.App;

public partial class MainWindow : Window
{
    private const double NavCollapsedWidth = 48;
    private const double NavExpandedWidth = 116;

    /// <summary>导航磁贴高度：随可用高度自适应，既保证内容完整显示不出现滚动条，也不让间距过度松散。</summary>
    public static readonly DependencyProperty NavTileHeightProperty = DependencyProperty.Register(
        nameof(NavTileHeight), typeof(double), typeof(MainWindow), new PropertyMetadata(56d));

    public double NavTileHeight
    {
        get => (double)GetValue(NavTileHeightProperty);
        set => SetValue(NavTileHeightProperty, value);
    }

    /// <summary>折叠态下内层导航内容的水平位移：让 116 宽的内容中心对齐 48 宽的可见区域中心。</summary>
    private const double NavSlideCollapsed = (NavCollapsedWidth - NavExpandedWidth) / 2;

    private readonly MainViewModel _viewModel;
    private bool _navHover;
    private bool _allowClose;
    private bool _closeDialogOpen;
    private Views.ResourceMonitorOverlayWindow? _resourceOverlay;

    // 导航动画状态：避免重复触发同一方向的动画
    private bool? _navAnimatedExpanded;
    private int _pinFadeToken;
    private int _navLeaveToken;

    // 最小化 / 还原动画状态
    private bool _wasMinimized;
    private bool _minimizeAnimating;

    public MainWindow()
    {
        InitializeComponent();
        _viewModel = new ViewModels.MainViewModel(App.Services);
        DataContext = _viewModel;
        StateChanged += OnWindowStateChanged;
        Loaded += OnLoaded;
        NavClip.SizeChanged += (_, _) => UpdateNavMetrics();
        _viewModel.NavGroups.CollectionChanged += (_, _) => Dispatcher.BeginInvoke(new Action(UpdateNavMetrics));
        _viewModel.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(MainViewModel.IsNavExpanded))
                Dispatcher.BeginInvoke(new Action(() => AnimateNav(_viewModel.IsNavExpanded)));
            if (e.PropertyName == nameof(MainViewModel.CurrentView))
                Dispatcher.BeginInvoke(new Action(AnimateCurrentView));
        };

        // 主题切换后刷新固定按钮配色
        App.Services.Theme.ThemeChanged += (_, _) => Dispatcher.BeginInvoke(new Action(() => UpdatePinAppearance(animate: false)));
    }

    /// <summary>主窗口显示后挂载全局资源监视悬浮球（独立置顶透明窗口，不局限在主窗口内部）。</summary>
    public void ShowGlobalResourceOverlay()
    {
        if (_resourceOverlayHooked) return;
        _resourceOverlayHooked = true;
        _viewModel.Resources.VisibilityChanged += (_, _) => ApplyResourceOverlayVisibility();
        ApplyResourceOverlayVisibility();
    }

    private bool _resourceOverlayHooked;

    /// <summary>按设置创建或关闭资源监视悬浮球窗口（设置页开关实时生效）。</summary>
    private void ApplyResourceOverlayVisibility()
    {
        if (_viewModel.Resources.IsMonitorVisible)
        {
            if (_resourceOverlay is not null) return;
            _resourceOverlay = new Views.ResourceMonitorOverlayWindow(_viewModel.Resources);
            _resourceOverlay.Show();
        }
        else if (_resourceOverlay is not null)
        {
            var overlay = _resourceOverlay;
            _resourceOverlay = null;
            try { overlay.Close(); } catch { }
        }
    }

    /// <summary>首次启动时在主界面展开后自动弹出教学引导；已看过或跳过的用户不会再次看到。</summary>
    public void ShowFirstRunGuideIfNeeded()
    {
        if (_viewModel.Guide.ShouldAutoShow)
            _viewModel.Guide.Open(firstRun: true);
    }

    private void MainWindow_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (!_viewModel.Guide.IsOpen) return;
        switch (e.Key)
        {
            case Key.Escape:
                _viewModel.Guide.Close();
                e.Handled = true;
                break;
            case Key.Left:
                if (_viewModel.Guide.PreviousCommand.CanExecute(null))
                    _viewModel.Guide.PreviousCommand.Execute(null);
                e.Handled = true;
                break;
            case Key.Right:
                _viewModel.Guide.NextCommand.Execute(null);
                e.Handled = true;
                break;
        }
    }

    protected override void OnClosed(EventArgs e)
    {
        try { _viewModel.Shutdown(); } catch { }
        if (_resourceOverlay is not null)
        {
            try { _resourceOverlay.Close(); } catch { }
            _resourceOverlay = null;
        }
        base.OnClosed(e);
    }

    // ==================== 启动衔接 ====================

    /// <summary>首页主视觉是否已完成布局，开场窗口据此计算精确落位矩形。</summary>
    public bool IsHomeHeroReady =>
        ContentHost.Content is Views.HomeView home && home.HeroElement.ActualWidth > 1 && home.HeroElement.ActualHeight > 1;

    /// <summary>首页主视觉在窗口内的布局矩形，供开场动画窗口精确过渡对齐。</summary>
    public Rect GetHomeHeroRectInWindow()
    {
        if (ContentHost.Content is Views.HomeView home)
        {
            var hero = home.HeroElement;
            if (hero.ActualWidth > 0 && hero.ActualHeight > 0)
            {
                var origin = hero.TranslatePoint(new Point(0, 0), this);
                return new Rect(origin.X, origin.Y, hero.ActualWidth, hero.ActualHeight);
            }
        }
        // 顶部对齐：标题栏 46 + 上边距 14 = 60；默认窗口宽度 1320 时列宽 1056、高 387
        return new Rect(132, 60, 1056, 387);
    }

    /// <summary>开场收尾前的预备：只保留首页主视觉，其余界面先隐藏，由开场窗口完成过渡后再渐显。</summary>
    public void PrepareStartupReveal()
    {
        if (!SystemParameters.ClientAreaAnimation) return;
        TitleBar.Opacity = 0;
        NavClip.Opacity = 0;
        QueueRailButton.Opacity = 0;
        if (ContentHost.Content is Views.HomeView home) home.PrepareStartupReveal();
    }

    /// <summary>主视觉落位到首页后，标题栏、导航与首页其余内容围绕主视觉依次渐显，软件逐渐展开可用。</summary>
    public void PlayStartupRevealAnimation()
    {
        if (ContentHost.Content is Views.HomeView home) home.PlayStartupRevealAnimation();

        if (!SystemParameters.ClientAreaAnimation)
        {
            TitleBar.Opacity = 1;
            NavClip.Opacity = 1;
            QueueRailButton.Opacity = 1;
            return;
        }

        var ease = new QuinticEase { EasingMode = EasingMode.EaseOut };

        // 标题栏：自上方轻落入位（与导航/首页内容交叠渐显，节奏更连贯）
        var titleSlide = new TranslateTransform(0, -6);
        TitleBar.RenderTransform = titleSlide;
        var titleFade = new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(380)) { EasingFunction = ease };
        titleFade.Completed += (_, _) =>
        {
            TitleBar.BeginAnimation(OpacityProperty, null);
            TitleBar.Opacity = 1;
            if (!ReferenceEquals(TitleBar.RenderTransform, titleSlide)) return;
            titleSlide.BeginAnimation(TranslateTransform.YProperty, null);
            TitleBar.RenderTransform = null;
        };
        TitleBar.BeginAnimation(OpacityProperty, titleFade);
        titleSlide.BeginAnimation(TranslateTransform.YProperty,
            new DoubleAnimation(-6, 0, TimeSpan.FromMilliseconds(440)) { EasingFunction = ease });

        // 左侧导航：自左侧轻滑入位
        var navSlideIn = new TranslateTransform(-10, 0);
        NavClip.RenderTransform = navSlideIn;
        var navDelay = TimeSpan.FromMilliseconds(70);
        var navFade = new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(440)) { BeginTime = navDelay, EasingFunction = ease };
        navFade.Completed += (_, _) =>
        {
            NavClip.BeginAnimation(OpacityProperty, null);
            NavClip.Opacity = 1;
            if (!ReferenceEquals(NavClip.RenderTransform, navSlideIn)) return;
            navSlideIn.BeginAnimation(TranslateTransform.XProperty, null);
            NavClip.RenderTransform = null;
        };
        NavClip.BeginAnimation(OpacityProperty, navFade);
        navSlideIn.BeginAnimation(TranslateTransform.XProperty,
            new DoubleAnimation(-10, 0, TimeSpan.FromMilliseconds(480)) { BeginTime = navDelay, EasingFunction = ease });

        // 右侧队列条：最后柔和浮现
        var railFade = new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(360))
        {
            BeginTime = TimeSpan.FromMilliseconds(260),
            EasingFunction = ease
        };
        railFade.Completed += (_, _) =>
        {
            QueueRailButton.BeginAnimation(OpacityProperty, null);
            QueueRailButton.Opacity = 1;
        };
        QueueRailButton.BeginAnimation(OpacityProperty, railFade);
    }

    // ==================== 启动 / 关闭 ====================

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        UpdateNavMetrics();
        UpdatePinAppearance(animate: false);
        // 固定态在启动时就应保持展开，避免内容区已让位而导航栏仍停在折叠宽度
        if (_viewModel.IsNavPinned) _viewModel.IsNavExpanded = true;
        ApplyNavInstant(_viewModel.IsNavExpanded);
        // 窗口已经显示后再启动资源监视后台采样，避免影响启动速度
        _viewModel.StartResourceMonitor();
    }

    /// <summary>
    /// 根据导航栏可用高度计算磁贴高度：头部、分组标题、分割线与底部固定区之外的剩余高度
    /// 平均分配给全部磁贴（含底部设置项），高度限制在 42–88 之间，保证任何窗口高度都不出现滚动条。
    /// </summary>
    private void UpdateNavMetrics()
    {
        var available = NavClip.ActualHeight;
        if (available <= 0) return;

        var tileCount = _viewModel.NavGroups.Sum(g => g.Items.Count) + _viewModel.BottomNavItems.Count
                        + (_viewModel.HomeNavItem is null ? 0 : 1);
        if (tileCount <= 0) return;

        // 除磁贴外的固定垂直占用：置顶主页上边距 6 + 剩余分组的标题 / 分隔线约 62
        // + 底部固定区分割线与品牌字样约 36 + 内容左右容器边距与磁贴上下外边距 2 * tileCount。
        const double fixedHeight = 112;
        var raw = (available - fixedHeight) / tileCount - 2;
        NavTileHeight = Math.Clamp(Math.Floor(raw), 32, 88);
    }

    /// <summary>导航栏不参与滚动：吞掉滚轮事件，避免鼠标位于导航栏时内容发生位移。</summary>
    private void NavPanel_PreviewMouseWheel(object sender, MouseWheelEventArgs e)
    {
        e.Handled = true;
    }

    private void Close_Click(object sender, RoutedEventArgs e)
    {
        // 统一走 OnClosing 的退出确认流程
        Close();
    }

    /// <summary>关闭前弹出确认框；用户确认后放行，取消或再次点击关闭按钮则保持窗口。</summary>
    protected override void OnClosing(CancelEventArgs e)
    {
        if (_allowClose)
        {
            base.OnClosing(e);
            return;
        }

        e.Cancel = true;
        if (_closeDialogOpen) return;
        _closeDialogOpen = true;

        Dispatcher.BeginInvoke(new Action(() =>
        {
            try
            {
                var dialog = new Views.CloseConfirmDialog { Owner = this };
                if (dialog.ShowDialog() == true)
                {
                    _allowClose = true;
                    Close();
                }
            }
            finally
            {
                _closeDialogOpen = false;
            }
        }));
    }

    // ==================== 导航展开 / 收起 ====================

    private void NavPanel_MouseEnter(object sender, MouseEventArgs e)
    {
        _navLeaveToken++;
        _navHover = true;
        UpdateNavExpansion();
    }

    private void NavPanel_MouseLeave(object sender, MouseEventArgs e)
    {
        // 拖动排序或落位动画期间保持导航展开，避免拖到边界外时导航收起
        if (_navDragging || _navSettling) return;

        // 展开动画期间 WPF 偶尔会误报一次 MouseLeave：延迟确认鼠标确实离开了导航区域再收起
        var token = ++_navLeaveToken;
        _ = Task.Delay(80).ContinueWith(_ => Dispatcher.BeginInvoke(new Action(() =>
        {
            if (token != _navLeaveToken || NavClip.IsMouseOver || _navDragging || _navSettling) return;
            _navHover = false;
            UpdateNavExpansion();
        })));
    }

    // ==================== 导航磁贴长按拖动排序（仅同组内，纯渲染变换动画） ====================

    private const int NavLongPressMs = 400;
    private const double NavDragThreshold = 6;
    private const double NavDragOverscroll = 8;

    private static readonly CubicEase NavDragEaseOut = CreateNavDragEase(EasingMode.EaseOut);

    private static CubicEase CreateNavDragEase(EasingMode mode)
    {
        var ease = new CubicEase { EasingMode = mode };
        ease.Freeze();
        return ease;
    }

    /// <summary>单个导航磁贴的拖动动画载体：只改 Scale + Translate 渲染变换，不触发布局重排。</summary>
    private sealed class NavDragVisual
    {
        public Button Button { get; }
        public ScaleTransform Scale { get; } = new(1, 1);
        public TranslateTransform Translate { get; } = new(0, 0);
        public TransformGroup Transform { get; }

        public NavDragVisual(Button button)
        {
            Button = button;
            Transform = new TransformGroup();
            Transform.Children.Add(Scale);
            Transform.Children.Add(Translate);
        }
    }

    private DispatcherTimer? _navPressTimer;
    private Point _navPressPoint;
    private Button? _navDragButton;
    private NavItemViewModel? _navDragItem;
    private NavGroupViewModel? _navDragGroup;
    private UIElement? _navDragLiftContainer;
    private Border? _navDragLiftCard;
    private DropShadowEffect? _navDragShadow;
    private readonly Dictionary<Button, NavDragVisual> _navDragVisuals = new();
    private NavDragVisual? _navDragMainVisual;
    private readonly List<(int Index, NavDragVisual Visual)> _navDragOtherVisuals = new();
    private double _navDragPitch;
    private double _navDragListTop;
    private double _navDragGrabOffsetY;
    private int _navDragFromIndex;
    private int _navDragTargetIndex;
    private int _navSettleToken;
    private bool _navCapturingSelf;
    private bool _navDragArmed;
    private bool _navDragging;
    private bool _navSettling;
    private (NavGroupViewModel Group, int From, int To)? _pendingNavMove;

    private void NavClip_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (_navDragging) return;

        // 上一次拖动若还在落位动画中，先立即完成落位，避免两套变换叠加
        CompletePendingNavSettle();
        CancelNavPress();
        ResetAllNavVisuals();

        // 折叠态只做展开，不进入拖动；悬停展开后再长按
        if (!_viewModel.IsNavExpanded) return;

        var button = FindNavButton(e.OriginalSource as DependencyObject);
        if (button?.DataContext is not NavItemViewModel item) return;

        StartNavPress(button, item, e.GetPosition(NavPanel));
    }

    /// <summary>开始长按预备：按下即轻微下压，达到长按阈值后进入拖动。</summary>
    private void StartNavPress(Button button, NavItemViewModel item, Point pressPoint)
    {
        var group = _viewModel.NavGroups.FirstOrDefault(g => g.Items.Contains(item));
        if (group is null || group.Items.Count < 2) return;

        _navPressPoint = pressPoint;
        _navDragButton = button;
        _navDragItem = item;
        _navDragGroup = group;
        _navDragArmed = true;
        _navDragging = false;

        // 长按预备：轻微下压，提示磁贴已被按住
        var visual = EnsureNavVisual(button);
        AnimateNavScale(visual.Scale, 0.965, 90);

        _navPressTimer = new DispatcherTimer(DispatcherPriority.Input)
        {
            Interval = TimeSpan.FromMilliseconds(NavLongPressMs)
        };
        _navPressTimer.Tick += (_, _) => BeginNavDrag();
        _navPressTimer.Start();
    }

    private void NavClip_PreviewMouseMove(object sender, MouseEventArgs e)
    {
        if (!_navDragArmed && !_navDragging) return;

        if (e.LeftButton != MouseButtonState.Pressed)
        {
            if (_navDragging) EndNavDrag();
            else CancelNavPress();
            return;
        }

        if (!_navDragging)
        {
            // 长按判定前移动过多：视为普通点击或滚轮拖动，取消长按
            var pos = e.GetPosition(NavPanel);
            if (Math.Abs(pos.X - _navPressPoint.X) > NavDragThreshold ||
                Math.Abs(pos.Y - _navPressPoint.Y) > NavDragThreshold)
            {
                CancelNavPress();
            }
            return;
        }

        e.Handled = true;
        UpdateNavDragVisual(e.GetPosition(NavPanel));
    }

    private void NavClip_PreviewMouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (_navDragging)
        {
            // 拖动结束后吞掉抬起事件，避免误触发导航跳转
            e.Handled = true;
            EndNavDrag();
            return;
        }
        CancelNavPress();
    }

    private void NavClip_LostMouseCapture(object sender, MouseEventArgs e)
    {
        // 主动把捕获从磁贴切到导航面板时，Button 的 LostMouseCapture 会冒泡到此处；这是正常流程
        if (_navCapturingSelf) return;

        if (!_navDragging)
        {
            if (_navDragArmed) CancelNavPress();
            return;
        }

        // 捕获转移到导航面板本身属于正常流程，只有意外丢失捕获才结束拖动
        if (ReferenceEquals(Mouse.Captured, NavPanel)) return;
        EndNavDrag();
    }

    private void BeginNavDrag()
    {
        _navPressTimer?.Stop();
        _navPressTimer = null;
        if (!_navDragArmed || _navDragButton is null || _navDragItem is null || _navDragGroup is null) return;

        if (Mouse.LeftButton != MouseButtonState.Pressed)
        {
            CancelNavPress();
            return;
        }

        var button = _navDragButton;
        var group = _navDragGroup;
        var item = _navDragItem;

        var list = FindAncestorItemsControl(button);
        if (list is null)
        {
            CancelNavPress();
            return;
        }

        // 预先收集同组全部磁贴与几何信息；拖动期间只改渲染变换，不修改集合、不触发布局
        var buttons = new List<Button>(group.Items.Count);
        foreach (var groupItem in group.Items)
        {
            var b = FindButtonForItem(list, groupItem);
            if (b is null)
            {
                CancelNavPress();
                return;
            }
            buttons.Add(b);
        }

        var pitch = button.ActualHeight + button.Margin.Top + button.Margin.Bottom;
        var from = group.Items.IndexOf(item);
        if (from < 0 || pitch <= 1)
        {
            CancelNavPress();
            return;
        }

        _navDragPitch = pitch;
        _navDragFromIndex = from;
        _navDragTargetIndex = from;
        // 用列表顶部 + 首块磁贴上边距作为槽位基准，避免按下时缩放动画影响坐标读数
        _navDragListTop = list.TransformToAncestor(NavPanel).Transform(new Point(0, 0)).Y + buttons[0].Margin.Top;
        _navDragGrabOffsetY = _navPressPoint.Y - (_navDragListTop + from * pitch);

        // 一次性缓存磁贴 → 动画载体映射；拖动中不再查视觉树、不做布局查询
        _navDragOtherVisuals.Clear();
        _navDragMainVisual = null;
        for (var i = 0; i < buttons.Count; i++)
        {
            var v = EnsureNavVisual(buttons[i]);
            v.Translate.BeginAnimation(TranslateTransform.YProperty, null);
            v.Translate.Y = 0;
            if (i == from) _navDragMainVisual = v;
            else _navDragOtherVisuals.Add((i, v));
        }

        var mainVisual = _navDragMainVisual;
        if (mainVisual is null)
        {
            CancelNavPress();
            return;
        }

        _navDragArmed = false;
        _navDragging = true;
        _navSettling = false;
        _pendingNavMove = null;

        // 拖动时保持导航展开，并接管鼠标
        _navHover = true;
        UpdateNavExpansion();
        // 从 Button 切换捕获到 NavPanel 会触发 Button.LostMouseCapture 并冒泡；用标记忽略这次自身切换
        _navCapturingSelf = true;
        try { Mouse.Capture(NavPanel, CaptureMode.Element); }
        finally { _navCapturingSelf = false; }
        Mouse.OverrideCursor = Cursors.SizeAll;

        // 仅把被拖磁贴的列表容器提到最上层，保证滑动过程中绘制在其他磁贴之上
        _navDragLiftContainer = list.ItemContainerGenerator.ContainerFromItem(item) as UIElement;
        if (_navDragLiftContainer is not null) Panel.SetZIndex(_navDragLiftContainer, 100);
        Panel.SetZIndex(button, 100);

        // 抬起时把透明磁贴临时变成带底色的悬浮卡片，拖动经过其他项时层次清晰
        button.ApplyTemplate();
        if (button.Template.FindName("Bd", button) is Border liftCard)
        {
            _navDragLiftCard = liftCard;
            liftCard.SetResourceReference(Border.BackgroundProperty, "CardBackground");
            liftCard.SetResourceReference(Border.BorderBrushProperty, "BorderSoft");
            liftCard.BorderThickness = new Thickness(1);
        }

        mainVisual.Translate.BeginAnimation(TranslateTransform.YProperty, null);
        mainVisual.Translate.Y = 0;

        // 抬起：柔和放大 + 投影淡入，全部是合成层动画
        var shadow = new DropShadowEffect
        {
            Color = Colors.Black,
            BlurRadius = 16,
            ShadowDepth = 2,
            Direction = 270,
            Opacity = 0,
            RenderingBias = RenderingBias.Performance
        };
        _navDragShadow = shadow;
        button.Effect = shadow;
        shadow.BeginAnimation(DropShadowEffect.OpacityProperty,
            new DoubleAnimation(0, 0.32, TimeSpan.FromMilliseconds(150)) { EasingFunction = NavDragEaseOut });
        AnimateNavScale(mainVisual.Scale, 1.045, 150);

        UpdateNavDragVisual(Mouse.GetPosition(NavPanel));
    }

    /// <summary>拖动过程中：磁贴精准跟随指针，并按最近槽位平滑让同组其他磁贴让位。</summary>
    private void UpdateNavDragVisual(Point pointInNavPanel)
    {
        if (!_navDragging || _navDragGroup is null || _navDragMainVisual is null || _navDragPitch <= 0) return;
        var mainVisual = _navDragMainVisual;

        var count = _navDragGroup.Items.Count;
        var desiredTop = pointInNavPanel.Y - _navDragGrabOffsetY;

        // 限制在组内并允许轻微越界，避免磁贴飞出导航列
        var minTop = _navDragListTop - NavDragOverscroll;
        var maxTop = _navDragListTop + (count - 1) * _navDragPitch + NavDragOverscroll;
        desiredTop = Math.Clamp(desiredTop, minTop, maxTop);

        // 跟手阶段直接写渲染位移，不走动画、不触发布局，保证零延迟跟手
        mainVisual.Translate.Y = desiredTop - (_navDragListTop + _navDragFromIndex * _navDragPitch);

        var target = (int)Math.Floor((desiredTop - _navDragListTop) / _navDragPitch + 0.5);
        target = Math.Clamp(target, 0, count - 1);
        if (target == _navDragTargetIndex) return;

        _navDragTargetIndex = target;
        AnimateNavSiblingGap();
    }

    /// <summary>按当前目标槽位计算同组每个磁贴的位移并做补间，来回快速拖动时从当前值平滑衔接。</summary>
    private void AnimateNavSiblingGap()
    {
        var from = _navDragFromIndex;
        var to = _navDragTargetIndex;
        var pitch = _navDragPitch;
        foreach (var (index, visual) in _navDragOtherVisuals)
        {
            double offset = 0;
            if (from < to && index > from && index <= to) offset = -pitch;
            else if (from > to && index >= to && index < from) offset = pitch;

            AnimateNavTranslate(visual.Translate, offset, 190);
        }
    }

    private void EndNavDrag()
    {
        if (!_navDragging)
        {
            CancelNavPress();
            return;
        }

        _navDragging = false;
        _navDragArmed = false;
        _navPressTimer?.Stop();
        _navPressTimer = null;

        if (ReferenceEquals(Mouse.Captured, NavPanel))
        {
            _navCapturingSelf = true;
            try { Mouse.Capture(null); }
            finally { _navCapturingSelf = false; }
        }
        Mouse.OverrideCursor = null;

        if (_navDragButton is null || _navDragGroup is null || _navDragPitch <= 0 || _navDragMainVisual is null)
        {
            FinalizeNavSettle();
            return;
        }

        // 落位：被拖磁贴滑入目标槽位，同时收拢缩放与投影；动画结束后再真正提交集合顺序
        // 兄弟磁贴的让位动画在拖动阶段已朝最终目标运行，这里不重新启动，避免打断缓动节奏
        var from = _navDragFromIndex;
        var to = _navDragTargetIndex;
        var targetOffset = (to - from) * _navDragPitch;
        // 落位用轻微弹性回正：滑入槽位时有一点点过冲再收住，像被吸回原位
        var settleEase = new BackEase { EasingMode = EasingMode.EaseOut, Amplitude = 0.22 };
        _navDragMainVisual.Translate.BeginAnimation(TranslateTransform.YProperty,
            new DoubleAnimation(_navDragMainVisual.Translate.Y, targetOffset, TimeSpan.FromMilliseconds(250))
            {
                EasingFunction = settleEase
            });
        AnimateNavScale(_navDragMainVisual.Scale, 1.0, 210);

        if (_navDragShadow is not null)
        {
            var currentOpacity = _navDragShadow.Opacity;
            _navDragShadow.BeginAnimation(DropShadowEffect.OpacityProperty,
                new DoubleAnimation(currentOpacity, 0, TimeSpan.FromMilliseconds(160)) { EasingFunction = NavDragEaseOut });
        }

        _pendingNavMove = to != from ? (_navDragGroup, from, to) : null;
        _navSettling = true;
        var token = ++_navSettleToken;
        _ = Task.Delay(260).ContinueWith(_ => Dispatcher.BeginInvoke(new Action(() =>
        {
            if (token != _navSettleToken || !_navSettling) return;
            FinalizeNavSettle();
        })));
    }

    /// <summary>如果上一次落位动画尚未结束（例如用户立刻再次按下），先立即完成它。</summary>
    private void CompletePendingNavSettle()
    {
        if (!_navSettling) return;
        _navSettleToken++;
        FinalizeNavSettle();
    }

    private void FinalizeNavSettle()
    {
        if (_pendingNavMove is { } move)
        {
            _pendingNavMove = null;
            if (move.Group.Items.Count > move.To && move.Group.Items.Count > move.From &&
                move.From >= 0 && move.To >= 0 && move.From != move.To)
            {
                move.Group.Items.Move(move.From, move.To);
                _viewModel.SaveNavOrder();
            }
        }

        _navSettling = false;
        ResetAllNavVisuals();
        ClearNavDragState();

        // 拖动结束时鼠标可能已在导航区域外：此时没有新的 MouseLeave，主动确认并收起
        if (!NavClip.IsMouseOver)
        {
            var token = ++_navLeaveToken;
            _ = Task.Delay(120).ContinueWith(_ => Dispatcher.BeginInvoke(new Action(() =>
            {
                if (token != _navLeaveToken || NavClip.IsMouseOver || _navDragging || _navSettling) return;
                _navHover = false;
                UpdateNavExpansion();
            })));
        }
    }

    private void CancelNavPress()
    {
        _navPressTimer?.Stop();
        _navPressTimer = null;
        if (_navDragging) return;

        var button = _navDragButton;
        _navDragArmed = false;
        _navDragButton = null;
        _navDragItem = null;
        _navDragGroup = null;

        if (button is not null && _navDragVisuals.TryGetValue(button, out var visual))
            AnimateNavScale(visual.Scale, 1.0, 120);
    }

    private NavDragVisual EnsureNavVisual(Button button)
    {
        if (_navDragVisuals.TryGetValue(button, out var existing)) return existing;

        var visual = new NavDragVisual(button);
        button.RenderTransformOrigin = new Point(0.5, 0.5);
        button.RenderTransform = visual.Transform;
        _navDragVisuals[button] = visual;
        return visual;
    }

    private static void AnimateNavScale(ScaleTransform scale, double to, int milliseconds)
    {
        var duration = TimeSpan.FromMilliseconds(milliseconds);
        scale.BeginAnimation(ScaleTransform.ScaleXProperty,
            new DoubleAnimation(scale.ScaleX, to, duration) { EasingFunction = NavDragEaseOut });
        scale.BeginAnimation(ScaleTransform.ScaleYProperty,
            new DoubleAnimation(scale.ScaleY, to, duration) { EasingFunction = NavDragEaseOut });
    }

    private static void AnimateNavTranslate(TranslateTransform translate, double to, int milliseconds)
    {
        // 即使当前值恰好等于目标值，也要用新动画覆盖仍在运行的旧动画（快速来回拖动时会出现）
        var current = translate.Y;
        translate.BeginAnimation(TranslateTransform.YProperty,
            new DoubleAnimation(current, to, TimeSpan.FromMilliseconds(milliseconds)) { EasingFunction = NavDragEaseOut });
    }

    private void ResetAllNavVisuals()
    {
        foreach (var visual in _navDragVisuals.Values)
        {
            visual.Scale.BeginAnimation(ScaleTransform.ScaleXProperty, null);
            visual.Scale.BeginAnimation(ScaleTransform.ScaleYProperty, null);
            visual.Translate.BeginAnimation(TranslateTransform.YProperty, null);
            visual.Scale.ScaleX = 1;
            visual.Scale.ScaleY = 1;
            visual.Translate.Y = 0;
            if (ReferenceEquals(visual.Button.RenderTransform, visual.Transform))
            {
                visual.Button.RenderTransform = null;
                visual.Button.RenderTransformOrigin = new Point(0, 0);
            }
            visual.Button.ClearValue(UIElement.EffectProperty);
            visual.Button.Opacity = 1;
            Panel.SetZIndex(visual.Button, 0);
        }

        if (_navDragLiftContainer is not null) Panel.SetZIndex(_navDragLiftContainer, 0);
        if (_navDragLiftCard is not null)
        {
            _navDragLiftCard.ClearValue(Border.BackgroundProperty);
            _navDragLiftCard.ClearValue(Border.BorderBrushProperty);
            _navDragLiftCard.ClearValue(Border.BorderThicknessProperty);
            _navDragLiftCard = null;
        }
        _navDragVisuals.Clear();
        _navDragOtherVisuals.Clear();
        _navDragMainVisual = null;
        _navDragPitch = 0;
        _navDragListTop = 0;
    }

    private void ClearNavDragState()
    {
        _navDragButton = null;
        _navDragItem = null;
        _navDragGroup = null;
        _navDragLiftContainer = null;
        _navDragLiftCard = null;
        _navDragShadow = null;
        _navDragMainVisual = null;
        _navDragOtherVisuals.Clear();
        _navDragFromIndex = 0;
        _navDragTargetIndex = 0;
        _navDragGrabOffsetY = 0;
    }

    private static DependencyObject? GetHitParent(DependencyObject source)
    {
        if (source is Visual) return VisualTreeHelper.GetParent(source);
        return LogicalTreeHelper.GetParent(source);
    }

    private static ItemsControl? FindAncestorItemsControl(DependencyObject? source)
    {
        while (source is not null)
        {
            if (source is ItemsControl itemsControl) return itemsControl;
            source = GetHitParent(source);
        }
        return null;
    }

    private static Button? FindButtonForItem(ItemsControl list, object item)
    {
        if (list.ItemContainerGenerator.ContainerFromItem(item) is not DependencyObject container) return null;
        return FindButtonInSubtree(container);
    }

    private static Button? FindButtonInSubtree(DependencyObject root)
    {
        if (root is Button { DataContext: NavItemViewModel } button) return button;
        var count = VisualTreeHelper.GetChildrenCount(root);
        for (var i = 0; i < count; i++)
        {
            var found = FindButtonInSubtree(VisualTreeHelper.GetChild(root, i));
            if (found is not null) return found;
        }
        return null;
    }

    private static Button? FindNavButton(DependencyObject? source)
    {
        while (source is not null)
        {
            if (source is Button { DataContext: NavItemViewModel } button) return button;
            source = GetHitParent(source);
        }
        return null;
    }

    private void PinButton_Click(object sender, RoutedEventArgs e)
    {
        _viewModel.IsNavPinned = !_viewModel.IsNavPinned;
        UpdateNavExpansion();
        UpdatePinAppearance(animate: true);
    }

    /// <summary>固定态：图钉高亮为品牌红并向下旋转 45°，提示文案同步切换。</summary>
    private void UpdatePinAppearance(bool animate = true)
    {
        var pinned = _viewModel.IsNavPinned;

        // 图钉图标原方向针尖偏左下，固定时逆时针（向下）旋转 45° 让针尖朝下，表示「钉住」
        var angle = pinned ? -45d : 0d;
        if (animate)
        {
            PinRotate.BeginAnimation(RotateTransform.AngleProperty, new DoubleAnimation(angle, TimeSpan.FromMilliseconds(200))
            {
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
            });
        }
        else
        {
            PinRotate.BeginAnimation(RotateTransform.AngleProperty, null);
            PinRotate.Angle = angle;
        }

        if (pinned)
        {
            PinButton.Foreground = Application.Current?.TryFindResource("BrandRed") as Brush ?? Brushes.IndianRed;
            PinButton.ToolTip = "取消固定导航栏";
            PinButton.Background = Application.Current?.TryFindResource("BrandRedSoft") as Brush ?? Brushes.MistyRose;
        }
        else
        {
            PinButton.Foreground = Application.Current?.TryFindResource("TextSecondary") as Brush ?? Brushes.Gray;
            PinButton.ToolTip = "固定导航栏";
            PinButton.Background = Brushes.Transparent;
        }
    }

    private void UpdateNavExpansion()
    {
        _viewModel.IsNavExpanded = _viewModel.IsNavPinned || _navHover;
    }

    /// <summary>无动画地应用导航状态（初始化时使用）。</summary>
    private void ApplyNavInstant(bool expanded)
    {
        _navAnimatedExpanded = expanded;
        NavClip.BeginAnimation(WidthProperty, null);
        NavClip.Width = expanded ? NavExpandedWidth : NavCollapsedWidth;
        NavSlide.BeginAnimation(TranslateTransform.XProperty, null);
        NavSlide.X = expanded ? 0 : NavSlideCollapsed;
        PinButton.BeginAnimation(OpacityProperty, null);
        PinButton.Opacity = expanded ? 1 : 0;
        PinButton.Visibility = expanded ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>
    /// 导航栏展开 / 收起动画。
    /// 内层导航固定 116 宽，动画只改外层裁剪宽度与内层位移（渲染变换），
    /// 磁贴、文字、滚动区每帧都不需要重新测量与排版。
    /// </summary>
    private void AnimateNav(bool expanded)
    {
        if (_navAnimatedExpanded == expanded) return;
        _navAnimatedExpanded = expanded;

        var duration = TimeSpan.FromMilliseconds(expanded ? 300 : 240);
        // 宽度与位移共用同一条缓动曲线，保证展开/收起过程中图标始终精确居中，不出现错位抖动；
        // 从当前动画值继续过渡，快速来回悬停时也不会瞬跳
        IEasingFunction ease = expanded
            ? new QuinticEase { EasingMode = EasingMode.EaseOut }
            : new CubicEase { EasingMode = EasingMode.EaseInOut };

        var fromWidth = double.IsNaN(NavClip.Width)
            ? (expanded ? NavCollapsedWidth : NavExpandedWidth)
            : NavClip.Width;
        var fromSlide = NavSlide.X;

        NavClip.BeginAnimation(WidthProperty,
            new DoubleAnimation(fromWidth, expanded ? NavExpandedWidth : NavCollapsedWidth, duration) { EasingFunction = ease });

        NavSlide.BeginAnimation(TranslateTransform.XProperty,
            new DoubleAnimation(fromSlide, expanded ? 0 : NavSlideCollapsed, duration) { EasingFunction = ease });

        AnimatePinButton(expanded);
    }

    private void AnimatePinButton(bool expanded)
    {
        _pinFadeToken++;
        var token = _pinFadeToken;

        if (expanded)
        {
            PinButton.Visibility = Visibility.Visible;
            PinButton.BeginAnimation(OpacityProperty, new DoubleAnimation(PinButton.Opacity, 1, TimeSpan.FromMilliseconds(180))
            {
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
            });
        }
        else
        {
            var fade = new DoubleAnimation(PinButton.Opacity, 0, TimeSpan.FromMilliseconds(100));
            fade.Completed += (_, _) =>
            {
                if (token == _pinFadeToken && !_viewModel.IsNavExpanded)
                    PinButton.Visibility = Visibility.Collapsed;
            };
            PinButton.BeginAnimation(OpacityProperty, fade);
        }
    }

    // ==================== 界面切换动画 ====================

    /// <summary>
    /// 页面切换只做 10px 的位移动画（纯渲染变换，不触发重排，也不对整页做透明度合成），
    /// 即使在复杂页面上也能稳定满帧。
    /// </summary>
    private void AnimateCurrentView()
    {
        if (ContentHost.Content is not FrameworkElement element) return;

        var translate = new TranslateTransform(0, 12);
        element.RenderTransform = translate;

        // 页面进入：轻微回弹的弹簧位移，纯渲染变换不触发重排
        var animation = new DoubleAnimation(0, TimeSpan.FromMilliseconds(260))
        {
            EasingFunction = new BackEase { EasingMode = EasingMode.EaseOut, Amplitude = 0.12 }
        };
        animation.Completed += (_, _) =>
        {
            if (ReferenceEquals(element.RenderTransform, translate))
                element.RenderTransform = null;
        };
        translate.BeginAnimation(TranslateTransform.YProperty, animation);
    }

    // ==================== 主题切换：圆形揭示 ====================

    /// <summary>
    /// 圆形主题切换：以触发位置为圆心，新主题通过圆形遮罩从圆心扩散到最远窗口角落。
    /// 两层画面尺寸与位置完全一致，只裁切上层旧主题快照，不缩放页面内容；
    /// 标题栏与设置页的主题选项共用这一入口，系统关闭动画时直接切换。
    /// </summary>
    public bool PlayThemeReveal(Point originInRoot, Action apply)
    {
        if (!SystemParameters.ClientAreaAnimation
            || RootBorder.ActualWidth < 1 || RootBorder.ActualHeight < 1)
        {
            apply();
            return false;
        }

        var width = RootBorder.ActualWidth;
        var height = RootBorder.ActualHeight;

        // 清掉上一次尚未结束的揭示层，保证快照只包含当前已落定的主题
        for (var i = RootGrid.Children.Count - 1; i >= 0; i--)
        {
            if (RootGrid.Children[i] is FrameworkElement { Tag: "ThemeReveal" } stale)
                RootGrid.Children.RemoveAt(i);
        }

        // 旧主题快照（覆盖在新主题之上，再按圆形裁出缺口）
        var snapshot = new RenderTargetBitmap((int)Math.Ceiling(width), (int)Math.Ceiling(height), 96, 96, PixelFormats.Pbgra32);
        snapshot.Render(RootBorder);
        snapshot.Freeze();

        var center = new Point(
            Math.Clamp(originInRoot.X, 0, width),
            Math.Clamp(originInRoot.Y, 0, height));
        var maxRadius = Math.Max(
            Math.Max(Distance(center, 0, 0), Distance(center, width, 0)),
            Math.Max(Distance(center, 0, height), Distance(center, width, height)));

        // 切换主题（底层立即变为新主题）
        apply();

        var circle = new EllipseGeometry(center, 0, 0);
        var clip = new GeometryGroup { FillRule = FillRule.EvenOdd };
        clip.Children.Add(new RectangleGeometry(new Rect(0, 0, width, height)));
        clip.Children.Add(circle);

        var overlay = new Image
        {
            Source = snapshot,
            Stretch = Stretch.Fill,
            Width = width,
            Height = height,
            IsHitTestVisible = false,
            Clip = clip,
            Tag = "ThemeReveal"
        };
        Grid.SetRowSpan(overlay, 2);
        Panel.SetZIndex(overlay, 100);
        RootGrid.Children.Add(overlay);

        // 以较从容的缓出扩散到最远角，避免大窗口下圆形一闪而过
        var duration = TimeSpan.FromMilliseconds(680);
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        var animX = new DoubleAnimation(0, maxRadius, duration) { EasingFunction = ease };
        animX.Completed += (_, _) =>
        {
            if (RootGrid.Children.Contains(overlay)) RootGrid.Children.Remove(overlay);
        };
        var animY = new DoubleAnimation(0, maxRadius, duration) { EasingFunction = ease };
        circle.BeginAnimation(EllipseGeometry.RadiusXProperty, animX);
        circle.BeginAnimation(EllipseGeometry.RadiusYProperty, animY);
        return true;
    }

    private Point? _themeClickPoint;
    private long _themeClickTick;

    private void ThemeToggle_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        _themeClickPoint = e.GetPosition(RootBorder);
        _themeClickTick = Environment.TickCount64;
    }

    private void ThemeToggle_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement button)
        {
            _viewModel.ToggleThemeCommand.Execute(null);
            return;
        }

        // 鼠标点击从真实点击位置扩散；键盘 / 自动化触发时回退到按钮中心
        var origin = button.TranslatePoint(new Point(button.ActualWidth / 2, button.ActualHeight / 2), RootBorder);
        if (_themeClickPoint is { } clickPoint && Environment.TickCount64 - _themeClickTick < 1200)
            origin = clickPoint;

        PlayThemeReveal(origin, () => _viewModel.ToggleThemeCommand.Execute(null));
    }

    private static double Distance(Point p, double x, double y) =>
        Math.Sqrt((p.X - x) * (p.X - x) + (p.Y - y) * (p.Y - y));

    // ==================== 最大化 / 还原 ====================

    private void OnWindowStateChanged(object? sender, EventArgs e)
    {
        var maximized = WindowState == WindowState.Maximized;
        MaxButton.Content = maximized ? "\uE923" : "\uE922";
        MaxButton.ToolTip = maximized ? "还原" : "最大化";

        if (WindowState == WindowState.Minimized)
        {
            _wasMinimized = true;
            _minimizeAnimating = false;
            // 最小化后清理过渡动画，还原时从干净状态开始
            BeginAnimation(OpacityProperty, null);
            Opacity = 1;
            RootBorder.RenderTransform = null;
            RootBorder.RenderTransformOrigin = new Point(0, 0);
            return;
        }

        if (_wasMinimized)
        {
            _wasMinimized = false;
            PlayRestoreAnimation(maximized);
        }
    }

    /// <summary>
    /// 从任务栏还原时的登场动画：窗口淡入 + 内容从小尺寸平滑落位，避免生硬地一下子出现。
    /// </summary>
    private void PlayRestoreAnimation(bool maximized)
    {
        if (!SystemParameters.ClientAreaAnimation) return;

        var from = maximized ? 0.97 : 0.96;
        var scale = new ScaleTransform(from, from);
        RootBorder.RenderTransformOrigin = new Point(0.5, 0.5);
        RootBorder.RenderTransform = scale;

        var duration = TimeSpan.FromMilliseconds(300);
        var ease = new QuinticEase { EasingMode = EasingMode.EaseOut };

        var fade = new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(230))
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
        };
        fade.Completed += (_, _) =>
        {
            BeginAnimation(OpacityProperty, null);
            Opacity = 1;
        };
        BeginAnimation(OpacityProperty, fade);

        var scaleX = new DoubleAnimation(1, duration) { EasingFunction = ease };
        scaleX.Completed += (_, _) =>
        {
            if (ReferenceEquals(RootBorder.RenderTransform, scale))
            {
                RootBorder.RenderTransform = null;
                RootBorder.RenderTransformOrigin = new Point(0, 0);
            }
        };
        scale.BeginAnimation(ScaleTransform.ScaleXProperty, scaleX);
        scale.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(1, duration) { EasingFunction = ease });
    }

    /// <summary>点击浮层外的空白区域：收起标题栏的历史 / 队列浮层。</summary>
    private void PanelBackdrop_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        _viewModel.ClosePanels();
        e.Handled = true;
    }

    private void TitleBar_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ButtonState != MouseButtonState.Pressed) return;
        if (e.ClickCount == 2)
        {
            ToggleMaximize();
            return;
        }

        // 最大化状态下拖动标题栏：先还原到原始大小，并让窗口跟随鼠标
        if (WindowState == WindowState.Maximized)
        {
            var mouse = PointToScreen(e.GetPosition(this));
            var ratio = ActualWidth > 0 ? e.GetPosition(this).X / ActualWidth : 0.5;
            var restore = RestoreBounds;
            WindowState = WindowState.Normal;
            var dpi = VisualTreeHelper.GetDpi(this);
            Left = mouse.X / dpi.DpiScaleX - restore.Width * ratio;
            Top = mouse.Y / dpi.DpiScaleY - 16;
        }

        try { DragMove(); } catch { /* 拖拽被中断时忽略 */ }
    }

    private void Minimize_Click(object sender, RoutedEventArgs e)
    {
        if (WindowState == WindowState.Minimized) return;
        if (!SystemParameters.ClientAreaAnimation || _minimizeAnimating)
        {
            WindowState = WindowState.Minimized;
            return;
        }

        // 先做一次「缩小 + 淡出」再真正最小化，避免窗口生硬地瞬间消失
        _minimizeAnimating = true;
        var scale = new ScaleTransform(1, 1);
        RootBorder.RenderTransformOrigin = new Point(0.5, 0.5);
        RootBorder.RenderTransform = scale;

        var ease = new CubicEase { EasingMode = EasingMode.EaseIn };
        var duration = TimeSpan.FromMilliseconds(170);
        var fade = new DoubleAnimation(1, 0, duration) { EasingFunction = ease };
        fade.Completed += (_, _) =>
        {
            _minimizeAnimating = false;
            WindowState = WindowState.Minimized;
        };
        BeginAnimation(OpacityProperty, fade);
        scale.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(0.92, duration) { EasingFunction = ease });
        scale.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(0.92, duration) { EasingFunction = ease });
    }

    private void Maximize_Click(object sender, RoutedEventArgs e) => ToggleMaximize();

    /// <summary>
    /// 最大化 / 还原：窗口状态立即切换，内容做一次很轻的缩放落位 + 淡入（最大化 0.982→1、还原 1.018→1），
    /// 幅度刻意保持克制，避免整页文字大幅缩放带来的“呼吸感”。纯渲染变换，不逐帧改窗口尺寸，也不触发重排。
    /// </summary>
    private void ToggleMaximize()
    {
        if (WindowState == WindowState.Minimized) return;

        var target = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
        WindowState = target;

        if (!SystemParameters.ClientAreaAnimation) return;

        // 清掉可能残留的最小化 / 还原过渡，避免叠加
        RootBorder.BeginAnimation(OpacityProperty, null);
        BeginAnimation(OpacityProperty, null);
        Opacity = 1;
        RootBorder.Opacity = 1;

        var from = target == WindowState.Maximized ? 0.982 : 1.018;
        var scale = new ScaleTransform(from, from);
        RootBorder.RenderTransformOrigin = new Point(0.5, 0.5);
        RootBorder.RenderTransform = scale;

        var duration = TimeSpan.FromMilliseconds(300);
        var ease = new QuinticEase { EasingMode = EasingMode.EaseOut };
        var animX = new DoubleAnimation(1, duration) { EasingFunction = ease };
        animX.Completed += (_, _) =>
        {
            if (ReferenceEquals(RootBorder.RenderTransform, scale))
            {
                RootBorder.RenderTransform = null;
                RootBorder.RenderTransformOrigin = new Point(0, 0);
            }
        };
        scale.BeginAnimation(ScaleTransform.ScaleXProperty, animX);
        scale.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(1, duration) { EasingFunction = ease });

        // 注意：不要在这里对 RootBorder 做整页 Opacity 淡入。
        // WPF 的合成规则下，祖先元素处于半透明层（Opacity < 1）时，子树中带 DropShadowEffect / 位图特效的圆角元素
        // 会被渲染成直角色块（圆角失效、只剩一条内侧描边弧线）。最大化 / 还原只保留轻量缩放落位，保证所有圆角控件始终正常。
    }

    // ==================== 原生窗口外观 ====================

    private const int DwmwaWindowCornerPreference = 33;
    private const int DwmwaUseImmersiveDarkMode = 20;
    private const int WmGetMinMaxInfo = 0x0024;
    private const uint MonitorDefaultToNearest = 2;

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);

    [DllImport("user32.dll")]
    private static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint flags);

    [DllImport("user32.dll")]
    private static extern bool GetMonitorInfo(IntPtr monitor, ref MonitorInfo info);

    [StructLayout(LayoutKind.Sequential)]
    private struct NativePoint
    {
        public int X, Y;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeRect
    {
        public int Left, Top, Right, Bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MonitorInfo
    {
        public int cbSize;
        public NativeRect rcMonitor;
        public NativeRect rcWork;
        public uint dwFlags;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MinMaxInfo
    {
        public NativePoint Reserved;
        public NativePoint MaxSize;
        public NativePoint MaxPosition;
        public NativePoint MinTrackSize;
        public NativePoint MaxTrackSize;
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        var source = HwndSource.FromHwnd(new WindowInteropHelper(this).Handle);
        source?.AddHook(WndProc);
        ApplyNativeAppearance();
        App.Services.Theme.ThemeChanged += (_, _) => ApplyNativeAppearance();
    }

    /// <summary>限制最大化范围到当前显示器工作区（不含任务栏），避免 WindowChrome 最大化时溢出屏幕。</summary>
    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg != WmGetMinMaxInfo) return IntPtr.Zero;

        var monitor = MonitorFromWindow(hwnd, MonitorDefaultToNearest);
        var info = new MonitorInfo { cbSize = Marshal.SizeOf<MonitorInfo>() };
        if (monitor == IntPtr.Zero || !GetMonitorInfo(monitor, ref info)) return IntPtr.Zero;

        var mmi = Marshal.PtrToStructure<MinMaxInfo>(lParam);
        mmi.MaxPosition = new NativePoint
        {
            X = info.rcWork.Left - info.rcMonitor.Left,
            Y = info.rcWork.Top - info.rcMonitor.Top
        };
        mmi.MaxSize = new NativePoint
        {
            X = info.rcWork.Right - info.rcWork.Left,
            Y = info.rcWork.Bottom - info.rcWork.Top
        };

        var dpi = VisualTreeHelper.GetDpi(this);
        mmi.MinTrackSize = new NativePoint
        {
            X = (int)Math.Round(MinWidth * dpi.DpiScaleX),
            Y = (int)Math.Round(MinHeight * dpi.DpiScaleY)
        };
        Marshal.StructureToPtr(mmi, lParam, false);
        handled = true;
        return IntPtr.Zero;
    }

    /// <summary>Win11 原生圆角与深色标题栏（不支持的旧系统会静默忽略）。</summary>
    private void ApplyNativeAppearance()
    {
        var hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd == IntPtr.Zero) return;

        var corner = 2; // DWMWCP_ROUND
        try { DwmSetWindowAttribute(hwnd, DwmwaWindowCornerPreference, ref corner, sizeof(int)); } catch { }

        var dark = _viewModel.IsDarkTheme ? 1 : 0;
        try { DwmSetWindowAttribute(hwnd, DwmwaUseImmersiveDarkMode, ref dark, sizeof(int)); } catch { }
    }
}
