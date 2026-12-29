// ============================================================================
//  Lambee Art · 羊仔本地 AI 创作台
//  Copyright (c) 2026 Cooku Black (https://github.com/CookuBlack). All rights reserved.
//  Licensed under the Lambee Art Source-Available License 1.0 — output commercial use allowed; software resale prohibited.
//  Author fingerprint: LA-4296-E102-9C61  ·  CookuBlack  ·  Lambee Art
// ============================================================================
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media.Animation;
using System.Windows.Threading;

namespace SheepComfy.Core.Wpf;

/// <summary>
/// 让 ScrollViewer 的滚动条默认隐藏，仅在滚动或鼠标悬停时淡入，静止一段时间后自动淡出。
/// 用法：&lt;ScrollViewer core:AutoHideScrollBar.Enable="True"&gt; ... &lt;/ScrollViewer&gt;
/// </summary>
public static class AutoHideScrollBar
{
    private const double VisibleOpacity = 0.9;
    private const double HiddenOpacity = 0.0;
    private static readonly Duration FadeIn = new(TimeSpan.FromMilliseconds(130));
    private static readonly Duration FadeOut = new(TimeSpan.FromMilliseconds(380));

    public static readonly DependencyProperty EnableProperty =
        DependencyProperty.RegisterAttached(
            "Enable",
            typeof(bool),
            typeof(AutoHideScrollBar),
            new PropertyMetadata(false, OnEnableChanged));

    /// <summary>附加状态：保证同一个 ScrollViewer 只挂一次事件，避免页面反复切换后越挂越多。</summary>
    private static readonly DependencyProperty StateProperty =
        DependencyProperty.RegisterAttached(
            "State",
            typeof(AttachState),
            typeof(AutoHideScrollBar),
            new PropertyMetadata(null));

    public static void SetEnable(DependencyObject element, bool value) =>
        element.SetValue(EnableProperty, value);

    public static bool GetEnable(DependencyObject element) =>
        (bool)element.GetValue(EnableProperty);

    private sealed class AttachState
    {
        public required ScrollBar Bar { get; init; }
        public required DispatcherTimer Timer { get; init; }
        public ScrollChangedEventHandler? ScrollHandler { get; set; }
        public MouseEventHandler? ShowHandler { get; set; }
    }

    private static void OnEnableChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not ScrollViewer viewer) return;

        viewer.Loaded -= OnLoaded;
        viewer.Unloaded -= OnUnloaded;
        if ((bool)e.NewValue)
        {
            viewer.Loaded += OnLoaded;
            viewer.Unloaded += OnUnloaded;
            if (viewer.IsLoaded) Attach(viewer);
        }
        else
        {
            Detach(viewer);
        }
    }

    private static void OnLoaded(object sender, RoutedEventArgs e) => Attach((ScrollViewer)sender);

    private static void OnUnloaded(object sender, RoutedEventArgs e) => Detach((ScrollViewer)sender);

    private static void Attach(ScrollViewer viewer)
    {
        if (viewer.GetValue(StateProperty) is AttachState) return;
        if (viewer.Template.FindName("PART_VerticalScrollBar", viewer) is not ScrollBar bar) return;

        bar.Opacity = HiddenOpacity;

        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(1000) };
        var state = new AttachState { Bar = bar, Timer = timer };

        void Fade(double to, Duration duration)
        {
            bar.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation
            {
                To = to,
                Duration = duration
            });
        }

        void Show()
        {
            timer.Stop();
            Fade(VisibleOpacity, FadeIn);
            timer.Start();
        }

        timer.Tick += (_, _) =>
        {
            timer.Stop();
            if (bar.IsMouseOver) return;
            Fade(HiddenOpacity, FadeOut);
        };

        // 只有真正的滚动位移才触发淡入；内容变长 / 窗口缩放导致的 ScrollChanged 不打扰
        ScrollChangedEventHandler scrollHandler = (_, args) =>
        {
            if (args.VerticalChange == 0 && args.HorizontalChange == 0) return;
            Show();
        };
        MouseEventHandler showHandler = (_, _) => Show();

        viewer.ScrollChanged += scrollHandler;
        bar.MouseEnter += showHandler;
        bar.MouseLeave += showHandler;
        viewer.MouseLeave += showHandler;

        state.ScrollHandler = scrollHandler;
        state.ShowHandler = showHandler;
        viewer.SetValue(StateProperty, state);
    }

    private static void Detach(ScrollViewer viewer)
    {
        if (viewer.GetValue(StateProperty) is not AttachState state) return;
        viewer.ClearValue(StateProperty);

        state.Timer.Stop();
        if (state.ScrollHandler is not null) viewer.ScrollChanged -= state.ScrollHandler;
        if (state.ShowHandler is not null)
        {
            state.Bar.MouseEnter -= state.ShowHandler;
            state.Bar.MouseLeave -= state.ShowHandler;
            viewer.MouseLeave -= state.ShowHandler;
        }
    }
}
