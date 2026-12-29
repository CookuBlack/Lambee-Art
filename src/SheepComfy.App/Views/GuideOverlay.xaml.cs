// ============================================================================
//  Lambee Art · 羊仔本地 AI 创作台
//  Copyright (c) 2026 Cooku Black (https://github.com/CookuBlack). All rights reserved.
//  Licensed under the Lambee Art Source-Available License 1.0 — output commercial use allowed; software resale prohibited.
//  Author fingerprint: LA-F61F-8FB5-A838  ·  CookuBlack  ·  Lambee Art
// ============================================================================
using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using SheepComfy.App.ViewModels;

namespace SheepComfy.App.Views;

public partial class GuideOverlay : UserControl
{
    private GuideViewModel? _guide;
    private int _stepAnimToken;
    private int _entranceToken;

    public GuideOverlay()
    {
        InitializeComponent();
        DataContextChanged += OnDataContextChanged;
        IsVisibleChanged += OnVisibleChanged;
    }

    private void OnDataContextChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (_guide is not null) _guide.PropertyChanged -= OnGuidePropertyChanged;
        _guide = DataContext as GuideViewModel;
        if (_guide is not null) _guide.PropertyChanged += OnGuidePropertyChanged;
    }

    private void OnGuidePropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(GuideViewModel.CurrentIndex) || !IsVisible) return;
        // 等新步骤内容完成绑定后再播入场过渡
        Dispatcher.BeginInvoke(new Action(AnimateStepChange), DispatcherPriority.Loaded);
    }

    /// <summary>指南打开时卡片轻微上浮放大淡入，遮罩同步淡入；系统关闭动画时直接显示。</summary>
    private void OnVisibleChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        var token = ++_entranceToken;
        if (!IsVisible) return;

        if (!SystemParameters.ClientAreaAnimation)
        {
            ResetEntrance();
            return;
        }

        ResetEntrance();
        Backdrop.Opacity = 0;
        // 指南卡片带大模糊 DropShadowEffect：不要对卡片整体做 Opacity 淡入，
        // 否则半透明合成层会把圆角卡片渲染成直角方块。卡片只做轻微的缩放 + 上浮落位，遮罩负责淡入。
        GuideCardScale.ScaleX = 0.965;
        GuideCardScale.ScaleY = 0.965;
        GuideCardTranslate.Y = 10;

        var easeOut = new QuinticEase { EasingMode = EasingMode.EaseOut };
        var fadeIn = new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(190))
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
        };
        var scale = new DoubleAnimation(0.965, 1, TimeSpan.FromMilliseconds(270)) { EasingFunction = easeOut };
        var lift = new DoubleAnimation(10, 0, TimeSpan.FromMilliseconds(270)) { EasingFunction = easeOut };
        lift.Completed += (_, _) =>
        {
            if (token != _entranceToken) return;
            ResetEntrance();
        };
        Backdrop.BeginAnimation(OpacityProperty, fadeIn);
        GuideCardScale.BeginAnimation(System.Windows.Media.ScaleTransform.ScaleXProperty, scale);
        GuideCardScale.BeginAnimation(System.Windows.Media.ScaleTransform.ScaleYProperty, scale);
        GuideCardTranslate.BeginAnimation(System.Windows.Media.TranslateTransform.YProperty, lift);
    }

    private void ResetEntrance()
    {
        Backdrop.BeginAnimation(OpacityProperty, null);
        Backdrop.Opacity = 1;
        GuideCard.BeginAnimation(OpacityProperty, null);
        GuideCard.Opacity = 1;
        GuideCardScale.BeginAnimation(System.Windows.Media.ScaleTransform.ScaleXProperty, null);
        GuideCardScale.BeginAnimation(System.Windows.Media.ScaleTransform.ScaleYProperty, null);
        GuideCardScale.ScaleX = 1;
        GuideCardScale.ScaleY = 1;
        GuideCardTranslate.BeginAnimation(System.Windows.Media.TranslateTransform.YProperty, null);
        GuideCardTranslate.Y = 0;
    }

    /// <summary>切换步骤时旧内容立即让位，新内容从右侧轻微滑入并淡入，避免标题与插图硬切跳动。</summary>
    private void AnimateStepChange()
    {
        StepScrollViewer?.ScrollToTop();
        AnimateProgressSegments();
        StepContentHost.BeginAnimation(OpacityProperty, null);
        StepContentTranslate.BeginAnimation(System.Windows.Media.TranslateTransform.XProperty, null);

        if (!SystemParameters.ClientAreaAnimation)
        {
            StepContentHost.Opacity = 1;
            StepContentTranslate.X = 0;
            return;
        }

        var token = ++_stepAnimToken;
        StepContentHost.Opacity = 0;
        StepContentTranslate.X = 12;

        var fade = new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(190))
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
        };
        var move = new DoubleAnimation(12, 0, TimeSpan.FromMilliseconds(240))
        {
            EasingFunction = new QuinticEase { EasingMode = EasingMode.EaseOut }
        };
        move.Completed += (_, _) =>
        {
            if (token != _stepAnimToken) return;
            StepContentHost.BeginAnimation(OpacityProperty, null);
            StepContentTranslate.BeginAnimation(System.Windows.Media.TranslateTransform.XProperty, null);
            StepContentHost.Opacity = 1;
            StepContentTranslate.X = 0;
        };
        StepContentHost.BeginAnimation(OpacityProperty, fade);
        StepContentTranslate.BeginAnimation(System.Windows.Media.TranslateTransform.XProperty, move);
    }

    /// <summary>步骤条：新当前段先压扁再弹性展开，刚完成的段轻微回弹，其余段保持稳定。</summary>
    private void AnimateProgressSegments()
    {
        if (GuideProgress is null) return;
        var current = _guide?.CurrentIndex ?? -1;
        var animated = SystemParameters.ClientAreaAnimation;

        for (var i = 0; i < GuideProgress.Items.Count; i++)
        {
            var container = GuideProgress.ItemContainerGenerator.ContainerFromIndex(i) as DependencyObject;
            var segment = FindVisualChild<Border>(container, b => Equals(b.Tag, "GuideProgressSegment"));
            if (segment is null) continue;

            // 模板中的缩放变换可能是冻结对象：动画前确保是可写实例
            if (segment.RenderTransform is not ScaleTransform scale || scale.IsFrozen)
            {
                scale = new ScaleTransform(1, 1);
                segment.RenderTransform = scale;
            }

            scale.BeginAnimation(ScaleTransform.ScaleXProperty, null);
            scale.BeginAnimation(ScaleTransform.ScaleYProperty, null);
            scale.ScaleX = 1;
            scale.ScaleY = 1;

            if (!animated) continue;

            if (i == current)
            {
                var spring = new BackEase { EasingMode = EasingMode.EaseOut, Amplitude = 0.55 };
                scale.BeginAnimation(ScaleTransform.ScaleXProperty,
                    new DoubleAnimation(0.46, 1, TimeSpan.FromMilliseconds(340)) { EasingFunction = spring });
                scale.BeginAnimation(ScaleTransform.ScaleYProperty,
                    new DoubleAnimation(0.68, 1, TimeSpan.FromMilliseconds(340)) { EasingFunction = spring });
            }
            else if (i == current - 1)
            {
                var settle = new BackEase { EasingMode = EasingMode.EaseOut, Amplitude = 0.36 };
                scale.BeginAnimation(ScaleTransform.ScaleXProperty,
                    new DoubleAnimation(0.8, 1, TimeSpan.FromMilliseconds(260)) { EasingFunction = settle });
                scale.BeginAnimation(ScaleTransform.ScaleYProperty,
                    new DoubleAnimation(0.8, 1, TimeSpan.FromMilliseconds(260)) { EasingFunction = settle });
            }
        }
    }

    private static T? FindVisualChild<T>(DependencyObject? root, Func<T, bool> predicate) where T : DependencyObject
    {
        if (root is null) return null;
        var count = System.Windows.Media.VisualTreeHelper.GetChildrenCount(root);
        for (var i = 0; i < count; i++)
        {
            var child = System.Windows.Media.VisualTreeHelper.GetChild(root, i);
            if (child is T typed && predicate(typed)) return typed;
            var nested = FindVisualChild(child, predicate);
            if (nested is not null) return nested;
        }
        return null;
    }

    private void Backdrop_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (DataContext is GuideViewModel guide) guide.Close();
    }

    private void Card_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        // 阻止点击卡片内容时事件冒泡到遮罩
        e.Handled = true;
    }
}