// ============================================================================
//  Lambee Art · 羊仔本地 AI 创作台
//  Copyright (c) 2026 Cooku Black (https://github.com/CookuBlack). All rights reserved.
//  Licensed under the Lambee Art Source-Available License 1.0 — output commercial use allowed; software resale prohibited.
//  Author fingerprint: LA-5F2B-A4E5-10A4  ·  CookuBlack  ·  Lambee Art
// ============================================================================
using System.Collections.Specialized;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using SheepComfy.App.ViewModels;

namespace SheepComfy.App.Views;

public partial class HomeView : UserControl
{
    private const double HeroAspect = 992.0 / 2304.0;
    private const double HeroWindowWidthRatio = 0.86;
    private const double MinHeroWidth = 320.0;
    private const double SidePadding = 24.0;
    private const double TopMargin = 14.0;
    private const double InfoBarGap = 12.0;
    private const double InfoBarHeight = 64.0;
    private const double DashboardGap = 12.0;
    private const double MinDashboardHeight = 196.0;
    private const double PreferredMaxDashboardHeight = 340.0;
    private const double QuickActionsGap = 12.0;
    private const double QuickActionsHeight = 58.0;
    private const double BottomPadding = 10.0;
    // 主视觉保持扁一些：高度最多占可用高度的 50%，宽度铺满列宽，超出部分上下居中裁切
    private const double HeroMaxHeightRatio = 0.50;
    // 仪表盘三卡布局：窗口够宽时展示「创作足迹」，窄窗口自动收起，保证最近作品仍有足够空间
    private const double InsightBreakpoint = 1080.0;
    private const double InsightWidth = 286.0;
    private const double QuickStartWidth = 330.0;
    // 最近作品胶片卡片：宽度随原图比例与当前卡片高度自适应（HomeRecentWork.TileWidth），间距与 ListBoxItem Margin 保持一致
    private const double RecentTileWidth = HomeRecentWork.DefaultTileHeight;
    private const double RecentTileGap = 10.0;
    private const double RecentCardChromeHeight = 43.0;
    private const double RecentScrollSpeed = 32.0; // DIP / 秒

    public HomeView()
    {
        InitializeComponent();
        Loaded += (_, _) =>
        {
            UpdateHeroLayout();
            _recentScroll = FindVisualChild<ScrollViewer>(RecentStrip);
            AttachRecentCollection();
            if (DataContext is HomeViewModel vm) vm.Refresh();
            ResetRecentMarquee();
        };
        Unloaded += (_, _) =>
        {
            StopRecentMarquee();
            DetachRecentCollection();
            _recentScroll = null;
        };
        DataContextChanged += (_, _) =>
        {
            if (!IsLoaded) return;
            UpdateHeroLayout();
            AttachRecentCollection();
            ResetRecentMarquee();
        };
    }

    // ==================== 最近作品电影带：自动循环 / 左右拖动 / 滚轮浏览 ====================

    private ScrollViewer? _recentScroll;
    private bool _recentPointerDown;
    private bool _recentDragging;
    private bool _recentDragMoved;
    private Point _recentDownPoint;
    private double _recentStartOffset;
    private DispatcherTimer? _recentTimer;
    private DateTime _recentLastTick = DateTime.UtcNow;
    private DateTime _recentResumeAt = DateTime.MinValue;
    private INotifyCollectionChanged? _recentObserved;
    private bool _recentResetPending;

    private void AttachRecentCollection()
    {
        DetachRecentCollection();
        if (DataContext is not HomeViewModel vm) return;
        _recentObserved = vm.RecentWorks;
        _recentObserved.CollectionChanged += RecentWorks_CollectionChanged;
    }

    private void DetachRecentCollection()
    {
        if (_recentObserved is null) return;
        _recentObserved.CollectionChanged -= RecentWorks_CollectionChanged;
        _recentObserved = null;
    }

    private void RecentWorks_CollectionChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (_recentResetPending) return;
        _recentResetPending = true;
        Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() =>
        {
            _recentResetPending = false;
            if (!IsLoaded) return;
            ResetRecentMarquee();
        }));
    }

    private void ResetRecentMarquee()
    {
        _recentScroll ??= FindVisualChild<ScrollViewer>(RecentStrip);
        if (_recentScroll is null) return;
        _recentScroll.ScrollToHorizontalOffset(0);
        _recentLastTick = DateTime.UtcNow;
        _recentResumeAt = DateTime.UtcNow;
        StartRecentMarquee();
    }

    private void StartRecentMarquee()
    {
        if (!IsLoaded) return;
        if (_recentTimer is null)
        {
            _recentTimer = new DispatcherTimer(DispatcherPriority.Background, Dispatcher)
            {
                Interval = TimeSpan.FromMilliseconds(33)
            };
            _recentTimer.Tick += RecentMarquee_Tick;
        }
        _recentLastTick = DateTime.UtcNow;
        if (!_recentTimer.IsEnabled) _recentTimer.Start();
    }

    private void StopRecentMarquee()
    {
        _recentTimer?.Stop();
    }

    private void RecentMarquee_Tick(object? sender, EventArgs e)
    {
        var now = DateTime.UtcNow;
        var dt = (now - _recentLastTick).TotalSeconds;
        _recentLastTick = now;
        if (dt <= 0 || dt > 0.25) return;
        // 悬停 / 拖动 / 滚轮 / 刚离开时暂停，避免抢走点击与拖动；窗口不在前台时也暂停，降低占用
        if (!IsVisible || _recentPointerDown || _recentDragging || RecentStrip.IsMouseOver
            || now < _recentResumeAt) return;
        _recentScroll ??= FindVisualChild<ScrollViewer>(RecentStrip);
        if (_recentScroll is null) return;
        var window = Window.GetWindow(this);
        if (window is null || !window.IsVisible || !window.IsActive) return;

        // 视图模型把循环组复制了两份：走到第一份末尾时减去循环宽度，画面与起点完全一致
        var cycleCount = RecentStrip.Items.Count / 2;
        if (cycleCount <= 0) return;
        // 卡片宽度按原图比例各自不同，循环宽度取第一份循环组所有卡片宽度之和
        var loopWidth = 0.0;
        var items = RecentStrip.Items;
        for (var i = 0; i < cycleCount && i < items.Count; i++)
            loopWidth += (items[i] is HomeRecentWork work ? work.TileWidth : RecentTileWidth) + RecentTileGap;
        if (loopWidth <= 0.5) return;
        var max = _recentScroll.ScrollableWidth;
        if (max <= 0.5) return;

        var offset = _recentScroll.HorizontalOffset;
        if (offset >= loopWidth) offset -= Math.Floor(offset / loopWidth) * loopWidth;
        var next = offset + RecentScrollSpeed * dt;
        if (next >= loopWidth) next -= loopWidth;
        if (next > max) next = 0;
        _recentScroll.ScrollToHorizontalOffset(next);
    }

    private void RecentStrip_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton != MouseButton.Left) return;
        _recentPointerDown = true;
        _recentDragging = false;
        _recentDragMoved = false;
        _recentDownPoint = e.GetPosition(RecentStrip);
        _recentStartOffset = _recentScroll?.HorizontalOffset ?? 0;
    }

    private void RecentStrip_PreviewMouseMove(object sender, MouseEventArgs e)
    {
        if (!_recentPointerDown) return;
        if (e.LeftButton != MouseButtonState.Pressed)
        {
            EndRecentDrag(releaseCapture: true);
            return;
        }

        var pos = e.GetPosition(RecentStrip);
        var dx = pos.X - _recentDownPoint.X;
        var dy = pos.Y - _recentDownPoint.Y;
        if (!_recentDragging)
        {
            if (Math.Abs(dx) < 6 || Math.Abs(dx) < Math.Abs(dy)) return;
            _recentDragging = true;
            _recentDragMoved = true;
            RecentStrip.CaptureMouse();
            RecentStrip.Cursor = Cursors.SizeWE;
        }

        if (_recentScroll is not null)
        {
            var max = Math.Max(0, _recentScroll.ScrollableWidth);
            var target = Math.Clamp(_recentStartOffset - dx, 0, max);
            _recentScroll.ScrollToHorizontalOffset(target);
        }
        e.Handled = true;
    }

    private void RecentStrip_PreviewMouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (_recentDragMoved) e.Handled = true;
        EndRecentDrag(releaseCapture: true);
    }

    private void RecentStrip_LostMouseCapture(object sender, MouseEventArgs e)
    {
        if (_recentDragging) EndRecentDrag(releaseCapture: false);
    }

    private void EndRecentDrag(bool releaseCapture)
    {
        _recentPointerDown = false;
        var wasDragging = _recentDragging;
        _recentDragging = false;
        if (releaseCapture && wasDragging && RecentStrip.IsMouseCaptured) RecentStrip.ReleaseMouseCapture();
        if (wasDragging)
        {
            RecentStrip.ClearValue(CursorProperty);
            // 拖动结束的这一次 MouseUp 不应触发卡片点击
            if (_recentDragMoved) _recentDragMoved = false;
        }
        _recentResumeAt = DateTime.UtcNow.AddMilliseconds(650);
        _recentLastTick = DateTime.UtcNow;
    }

    private void RecentStrip_MouseLeave(object sender, MouseEventArgs e)
    {
        if (_recentPointerDown) return;
        _recentResumeAt = DateTime.UtcNow.AddMilliseconds(450);
        _recentLastTick = DateTime.UtcNow;
    }

    private void RecentStrip_PreviewMouseWheel(object sender, MouseWheelEventArgs e)
    {
        if (_recentScroll is null) return;
        var max = _recentScroll.ScrollableWidth;
        if (max <= 0) return;
        var target = Math.Clamp(_recentScroll.HorizontalOffset - e.Delta * 0.75, 0, max);
        _recentScroll.ScrollToHorizontalOffset(target);
        _recentResumeAt = DateTime.UtcNow.AddMilliseconds(1200);
        _recentLastTick = DateTime.UtcNow;
        e.Handled = true;
    }

    private static T? FindVisualChild<T>(DependencyObject root) where T : DependencyObject
    {
        var count = VisualTreeHelper.GetChildrenCount(root);
        for (var i = 0; i < count; i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T match) return match;
            var nested = FindVisualChild<T>(child);
            if (nested is not null) return nested;
        }
        return null;
    }

    private void HomeView_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        UpdateHeroLayout();
    }

    // ==================== 启动衔接 ====================

    /// <summary>首页主视觉外框，供开场窗口精确计算落位矩形。</summary>
    public FrameworkElement HeroElement => HeroStage;

    /// <summary>开场过渡前：先只保留主视觉，信息条、最近作品与快捷入口稍后依次浮现。</summary>
    public void PrepareStartupReveal()
    {
        if (!SystemParameters.ClientAreaAnimation) return;
        InfoBar.Opacity = 0;
        DashboardRow.Opacity = 0;
        QuickActions.Opacity = 0;
        HeroVignette.Opacity = 0;
        HeroBadge.Opacity = 0;
    }

    /// <summary>主视觉落位到首页后，下方各区块依次上浮渐显，让软件自然展开可用。</summary>
    public void PlayStartupRevealAnimation()
    {
        if (!SystemParameters.ClientAreaAnimation)
        {
            InfoBar.Opacity = 1;
            DashboardRow.Opacity = 1;
            QuickActions.Opacity = 1;
            HeroVignette.Opacity = 1;
            HeroBadge.Opacity = 1;
            return;
        }

        // 主视觉上的暗角与角标：先柔和淡入，避免开场窗口交接瞬间“凭空出现”
        AnimateOpacityIn(HeroVignette, 0, 460);
        AnimateOpacityIn(HeroBadge, 40, 480);

        AnimateBlockIn(InfoBar, 40, 520, 14);
        AnimateBlockIn(DashboardRow, 120, 560, 16);
        AnimateBlockIn(QuickActions, 210, 560, 14);
    }

    private static void AnimateOpacityIn(FrameworkElement element, int delayMs, int durationMs)
    {
        var ease = new QuinticEase { EasingMode = EasingMode.EaseOut };
        var fade = new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(durationMs))
        {
            BeginTime = TimeSpan.FromMilliseconds(delayMs),
            EasingFunction = ease
        };
        fade.Completed += (_, _) =>
        {
            element.BeginAnimation(OpacityProperty, null);
            element.Opacity = 1;
        };
        element.BeginAnimation(OpacityProperty, fade);
    }

    private static void AnimateBlockIn(FrameworkElement element, int delayMs, int durationMs, double riseFrom)
    {
        var slide = new TranslateTransform(0, riseFrom);
        element.RenderTransform = slide;
        var ease = new QuinticEase { EasingMode = EasingMode.EaseOut };
        var delay = TimeSpan.FromMilliseconds(delayMs);
        var duration = TimeSpan.FromMilliseconds(durationMs);

        var fade = new DoubleAnimation(0, 1, duration) { BeginTime = delay, EasingFunction = ease };
        fade.Completed += (_, _) =>
        {
            if (!ReferenceEquals(element.RenderTransform, slide)) return;
            element.BeginAnimation(OpacityProperty, null);
            element.Opacity = 1;
            element.RenderTransform = null;
        };
        element.BeginAnimation(OpacityProperty, fade);
        slide.BeginAnimation(TranslateTransform.YProperty,
            new DoubleAnimation(riseFrom, 0, duration) { BeginTime = delay, EasingFunction = ease });
    }

    /// <summary>
    /// 首页整体顶部对齐并充分利用窗口：列宽为窗口宽度的 86%（受可用宽度约束），
    /// 主视觉保持原图比例（高度最多占 50%，超出时居中裁切）；
    /// 下方「最近作品 / 创作足迹 / 快速开始」仪表盘吸收全部剩余高度，
    /// 最近作品卡片随仪表盘高度同步放大，目录快捷入口贴底，整页不出现滚动条。
    /// </summary>
    private void UpdateHeroLayout()
    {
        var availW = HomeRoot.ActualWidth;
        var availH = HomeRoot.ActualHeight;
        if (availW <= 0 || availH <= 0) return;

        var window = Window.GetWindow(this);
        var windowWidth = window is not null && window.ActualWidth > 0 ? window.ActualWidth : availW;

        var columnWidth = Math.Max(MinHeroWidth, windowWidth * HeroWindowWidthRatio);
        var maxWidth = Math.Max(MinHeroWidth, availW - SidePadding * 2);
        if (columnWidth > maxWidth) columnWidth = maxWidth;

        // 宽屏展示「创作足迹」；窗口变窄时自动收起该列，把空间让给最近作品
        var showInsight = columnWidth >= InsightBreakpoint;
        if (InsightCard is not null)
        {
            var insightVisibility = showInsight ? Visibility.Visible : Visibility.Collapsed;
            if (InsightCard.Visibility != insightVisibility) InsightCard.Visibility = insightVisibility;
            var insightColumnWidth = new GridLength(showInsight ? InsightWidth : 0);
            if (InsightColumn.Width != insightColumnWidth) InsightColumn.Width = insightColumnWidth;
            var insightGapWidth = new GridLength(showInsight ? 12 : 0);
            if (InsightGapColumn.Width != insightGapWidth) InsightGapColumn.Width = insightGapWidth;
        }

        // 外框含 1px 描边，按主视觉原图宽高比换算整体高度
        var naturalHeight = (columnWidth - 2) * HeroAspect + 2;
        // 固定占据的高度：顶部留白、信息条、间隔、目录快捷入口与底部留白
        var fixedChrome = TopMargin + InfoBarGap + InfoBarHeight + DashboardGap
                          + QuickActionsGap + QuickActionsHeight + BottomPadding;
        var flexibleHeight = Math.Max(120 + MinDashboardHeight, availH - fixedChrome);
        var proportionCap = Math.Max(120, availH * HeroMaxHeightRatio);

        // 先给主视觉理想高度，剩余空间全部交给仪表盘（至少 196，富裕时优先放大最近作品）
        var heroHeight = Math.Min(naturalHeight, proportionCap);
        var dashboardHeight = flexibleHeight - heroHeight;
        if (dashboardHeight < MinDashboardHeight)
        {
            heroHeight = Math.Max(120, flexibleHeight - MinDashboardHeight);
            dashboardHeight = flexibleHeight - heroHeight;
        }
        else if (dashboardHeight > PreferredMaxDashboardHeight)
        {
            // 主视觉还可按原图比例完整展开时优先让它少裁切，其余仍留给仪表盘撑满页面
            var growHero = Math.Min(naturalHeight - heroHeight, dashboardHeight - PreferredMaxDashboardHeight);
            if (growHero > 0)
            {
                heroHeight += growHero;
                dashboardHeight -= growHero;
            }
        }

        if (double.IsNaN(HomeColumn.Width) || Math.Abs(HomeColumn.Width - columnWidth) > 0.4)
        {
            HomeColumn.Width = columnWidth;
        }
        if (double.IsNaN(HeroStage.Height) || Math.Abs(HeroStage.Height - heroHeight) > 0.4)
        {
            HeroStage.Height = heroHeight;
        }
        if (double.IsNaN(DashboardRow.Height) || Math.Abs(DashboardRow.Height - dashboardHeight) > 0.4)
        {
            DashboardRow.Height = dashboardHeight;
        }

        // 最近作品卡片跟随仪表盘高度放大 / 缩小，内部人物画面保持比例不裁切
        if (DataContext is HomeViewModel vm)
        {
            vm.SetRecentTileHeight(dashboardHeight - RecentCardChromeHeight);
        }
    }

    private void HeroClip_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        UpdateHeroClip();
    }

    private void UpdateHeroClip()
    {
        var w = HeroClip.ActualWidth;
        var h = HeroClip.ActualHeight;
        if (w <= 0 || h <= 0) return;
        // 外层圆角 22、描边 1px，内容区按 21px 圆角裁切
        HeroClip.Clip = new RectangleGeometry(new Rect(0, 0, w, h), 21, 21);
    }
}
