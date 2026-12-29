// ============================================================================
//  Lambee Art · 羊仔本地 AI 创作台
//  Copyright (c) 2026 Cooku Black (https://github.com/CookuBlack). All rights reserved.
//  Licensed under the Lambee Art Source-Available License 1.0 — output commercial use allowed; software resale prohibited.
//  Author fingerprint: LA-59E3-7EF5-622F  ·  CookuBlack  ·  Lambee Art
// ============================================================================
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using SheepComfy.App.ViewModels;

namespace SheepComfy.App.Views;

public partial class SettingsView : UserControl
{
    private bool _loaded;

    public SettingsView()
    {
        InitializeComponent();
        Loaded += (_, _) => _loaded = true;
    }

    /// <summary>主题选项：鼠标点击先截取旧主题画面，再从点击位置做圆形揭示切换。</summary>
    private void ThemeOption_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (DataContext is not SettingsViewModel vm) return;
        if (sender is not FrameworkElement element || element.Tag is not string mode) return;
        if (App.Services.Theme.ThemeMode == mode) return;
        if (Window.GetWindow(this) is not MainWindow main) return;

        // 返回 true 表示已由揭示层接管本次点击；系统关闭动画时走普通单选流程
        if (main.PlayThemeReveal(e.GetPosition(main.RootBorder), () => vm.SelectTheme(mode)))
            e.Handled = true;
    }

    /// <summary>供主窗口状态胶囊等外部入口直接定位到指定二级标签页。</summary>
    public void ShowTab(string tag)
    {
        RadioButton target = tag switch
        {
            "backend" => BackendTab,
            "models" => ModelsTab,
            "workflow" => WorkflowTab,
            "plugins" => PluginsTab,
            "recycle" => RecycleTab,
            "about" => AboutTab,
            _ => GeneralTab
        };
        target.IsChecked = true;
    }

    /// <summary>二级页面切换：所有页面只在首次加载时构建一次，切换时仅改 Visibility，不重建可视化树。</summary>
    private void SettingsTab_Checked(object sender, RoutedEventArgs e)
    {
        // InitializeComponent 解析 XAML 时 GeneralTab 的 Checked 会先触发，此时字段尚未挂接，保持 XAML 中的默认显隐
        if (GeneralPanel is null) return;

        var tag = (sender as FrameworkElement)?.Tag as string ?? "general";
        var target = tag switch
        {
            "backend" => BackendPanel,
            "models" => ModelsPanel,
            "workflow" => WorkflowPanel,
            "plugins" => PluginsPanel,
            "recycle" => RecyclePanel,
            "about" => AboutPanel,
            _ => GeneralPanel
        };

        GeneralPanel.Visibility = ReferenceEquals(target, GeneralPanel) ? Visibility.Visible : Visibility.Collapsed;
        BackendPanel.Visibility = ReferenceEquals(target, BackendPanel) ? Visibility.Visible : Visibility.Collapsed;
        ModelsPanel.Visibility = ReferenceEquals(target, ModelsPanel) ? Visibility.Visible : Visibility.Collapsed;
        WorkflowPanel.Visibility = ReferenceEquals(target, WorkflowPanel) ? Visibility.Visible : Visibility.Collapsed;
        PluginsPanel.Visibility = ReferenceEquals(target, PluginsPanel) ? Visibility.Visible : Visibility.Collapsed;
        RecyclePanel.Visibility = ReferenceEquals(target, RecyclePanel) ? Visibility.Visible : Visibility.Collapsed;
        AboutPanel.Visibility = ReferenceEquals(target, AboutPanel) ? Visibility.Visible : Visibility.Collapsed;

        // 每次进入回收站页都重新清理过期条目并刷新列表与缩略图；离开时停止缩略图解码。
        if (DataContext is SettingsViewModel settingsVm)
        {
            if (ReferenceEquals(target, RecyclePanel)) settingsVm.EnterRecycleTab();
            else settingsVm.LeaveRecycleTab();
        }

        TabScrollViewer?.ScrollToTop();
        AnimatePanelIn(target);
    }

    /// <summary>页面进入时轻微上滑淡入；只对当前可见页做一次渲染变换，不重建内容。</summary>
    private void AnimatePanelIn(StackPanel panel)
    {
        panel.BeginAnimation(OpacityProperty, null);
        panel.Opacity = 1;
        if (!_loaded || !SystemParameters.ClientAreaAnimation)
        {
            panel.RenderTransform = null;
            return;
        }

        var slide = new TranslateTransform(10, 0);
        panel.RenderTransform = slide;
        panel.Opacity = 0;

        var fade = new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(190))
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
        };
        var move = new DoubleAnimation(10, 0, TimeSpan.FromMilliseconds(240))
        {
            EasingFunction = new QuinticEase { EasingMode = EasingMode.EaseOut }
        };
        move.Completed += (_, _) =>
        {
            if (!ReferenceEquals(panel.RenderTransform, slide)) return;
            panel.BeginAnimation(OpacityProperty, null);
            panel.RenderTransform = null;
            panel.Opacity = 1;
        };
        panel.BeginAnimation(OpacityProperty, fade);
        slide.BeginAnimation(TranslateTransform.XProperty, move);
    }

    /// <summary>
    /// 导航栏管理中的多个启用开关属于同一组：切换其中一个时，附近开关依次轻微弹动，
    /// 只做渲染层反馈，不改变其它开关的实际开关状态。
    /// </summary>
    private void PluginSwitch_Click(object sender, RoutedEventArgs e)
    {
        if (!SystemParameters.ClientAreaAnimation || sender is not CheckBox source) return;
        if (PluginsPanel is null) return;

        var switches = new List<CheckBox>();
        CollectVisualChildren(PluginsPanel, switches);
        var index = switches.IndexOf(source);
        if (index < 0) return;

        for (var i = 0; i < switches.Count; i++)
        {
            if (i == index) continue;
            var distance = Math.Abs(i - index);
            if (distance > 3) continue;
            AnimateSwitchWave(switches[i], distance * 32);
        }
    }

    private static void AnimateSwitchWave(CheckBox box, int delayMs)
    {
        if (box.RenderTransform is not ScaleTransform scale)
        {
            box.RenderTransformOrigin = new Point(0.5, 0.5);
            scale = new ScaleTransform(1, 1);
            box.RenderTransform = scale;
        }

        var waveX = new DoubleAnimationUsingKeyFrames
        {
            BeginTime = TimeSpan.FromMilliseconds(delayMs),
            Duration = TimeSpan.FromMilliseconds(280)
        };
        waveX.KeyFrames.Add(new EasingDoubleKeyFrame(1.07, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(100)))
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
        });
        waveX.KeyFrames.Add(new EasingDoubleKeyFrame(1.0, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(280)))
        {
            EasingFunction = new BackEase { EasingMode = EasingMode.EaseOut, Amplitude = 0.4 }
        });

        var waveY = waveX.Clone();
        scale.BeginAnimation(ScaleTransform.ScaleXProperty, waveX);
        scale.BeginAnimation(ScaleTransform.ScaleYProperty, waveY);
    }

    /// <summary>模型下载分组箭头：首次加载直接对齐展开状态，点击切换时旋转 180° 与内容高度动画同步。</summary>
    private void ModelGroupHeaderToggle_Loaded(object sender, RoutedEventArgs e)
    {
        if (sender is ToggleButton toggle)
            AnimateGroupChevron(toggle, toggle.IsChecked == true ? 180 : 0, animate: false);
    }

    private void ModelGroupHeaderToggle_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not ToggleButton toggle) return;
        var expanded = toggle.IsChecked == true;
        var target = expanded ? 180d : 0d;
        Dispatcher.BeginInvoke(new Action(() => AnimateGroupChevron(toggle, target, animate: true)),
            DispatcherPriority.Loaded);
    }

    private static void AnimateGroupChevron(ToggleButton toggle, double target, bool animate)
    {
        var chevron = FindVisualChild<TextBlock>(toggle, tb => Equals(tb.Tag, "GroupChevron"));
        if (chevron is null) return;

        // 模板里的变换可能是冻结对象：动画前换成可写实例
        if (chevron.RenderTransform is not RotateTransform rotate || rotate.IsFrozen)
        {
            rotate = new RotateTransform(target);
            chevron.RenderTransform = rotate;
        }

        if (!animate || !SystemParameters.ClientAreaAnimation)
        {
            rotate.BeginAnimation(RotateTransform.AngleProperty, null);
            rotate.Angle = target;
            return;
        }

        var duration = TimeSpan.FromMilliseconds(target > 90 ? 220 : 180);
        rotate.BeginAnimation(RotateTransform.AngleProperty,
            new DoubleAnimation(rotate.Angle, target, duration)
            {
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
            });
    }

    private static T? FindVisualChild<T>(DependencyObject root, Func<T, bool> predicate) where T : DependencyObject
    {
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

    private static void CollectVisualChildren<T>(DependencyObject root, List<T> results) where T : DependencyObject
    {
        var count = VisualTreeHelper.GetChildrenCount(root);
        for (var i = 0; i < count; i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T typed) results.Add(typed);
            CollectVisualChildren(child, results);
        }
    }
}