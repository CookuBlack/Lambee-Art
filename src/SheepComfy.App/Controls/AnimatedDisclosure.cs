// ============================================================================
//  Lambee Art · 羊仔本地 AI 创作台
//  Copyright (c) 2026 Cooku Black (https://github.com/CookuBlack). All rights reserved.
//  Licensed under the Lambee Art Source-Available License 1.0 — output commercial use allowed; software resale prohibited.
//  Author fingerprint: LA-E585-6A4B-2428  ·  CookuBlack  ·  Lambee Art
// ============================================================================
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media.Animation;

namespace SheepComfy.App.Controls;

/// <summary>
/// 实测内容高度的折叠展开容器（Animated Text Disclosure）。
/// 展开时从当前高度平滑过渡到真实内容高度，收起时回到 0；
/// 内部内容始终按完整高度排版，只裁切外层可视高度，因此不会在动画过程中反复换行或挤压。
/// </summary>
public sealed class AnimatedDisclosure : Border
{
    public static readonly DependencyProperty IsExpandedProperty =
        DependencyProperty.Register(
            nameof(IsExpanded),
            typeof(bool),
            typeof(AnimatedDisclosure),
            new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.BindsTwoWayByDefault, OnIsExpandedChanged));

    private static readonly DependencyProperty OpenHeightProperty =
        DependencyProperty.Register(
            "OpenHeight",
            typeof(double),
            typeof(AnimatedDisclosure),
            new FrameworkPropertyMetadata(double.NaN, FrameworkPropertyMetadataOptions.AffectsMeasure));

    private bool _loaded;
    private bool _animating;
    private double _naturalHeight;
    private int _animToken;

    public AnimatedDisclosure()
    {
        ClipToBounds = true;
        Loaded += OnLoaded;
        SizeChanged += OnSizeChanged;
    }

    public bool IsExpanded
    {
        get => (bool)GetValue(IsExpandedProperty);
        set => SetValue(IsExpandedProperty, value);
    }

    private double OpenHeight
    {
        get => (double)GetValue(OpenHeightProperty);
        set => SetValue(OpenHeightProperty, value);
    }

    private static void OnIsExpandedChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
        => ((AnimatedDisclosure)d).ApplyExpanded((bool)e.NewValue);

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        _loaded = true;
        if (double.IsNaN(OpenHeight))
        {
            // 首帧不播动画：直接按绑定状态与实测高度落位
            var natural = MeasureNatural(ActualWidth > 0 ? ActualWidth : double.PositiveInfinity);
            if (natural > 0) _naturalHeight = natural;
            OpenHeight = IsExpanded ? _naturalHeight : 0;
        }
    }

    private void OnSizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (!_loaded || _animating || !IsExpanded || e.WidthChanged == false) return;
        var natural = MeasureNatural(e.NewSize.Width);
        if (natural <= 0) return;
        _naturalHeight = natural;
        if (!double.IsNaN(OpenHeight) && Math.Abs(OpenHeight - natural) > 0.5)
            OpenHeight = natural;
    }

    private void ApplyExpanded(bool expanded)
    {
        var token = ++_animToken;
        if (!_loaded)
        {
            // 尚未加载：只记录展开意图，首帧由 MeasureOverride / Loaded 落位
            if (!double.IsNaN(OpenHeight) && !expanded) OpenHeight = 0;
            InvalidateMeasure();
            return;
        }

        var natural = MeasureNatural(ActualWidth > 0 ? ActualWidth : double.PositiveInfinity);
        if (natural > 0) _naturalHeight = natural;
        var target = expanded ? _naturalHeight : 0;

        if (!SystemParameters.ClientAreaAnimation)
        {
            _animating = false;
            BeginAnimation(OpenHeightProperty, null);
            OpenHeight = target;
            return;
        }

        var from = ActualHeight;
        if (double.IsNaN(OpenHeight)) from = expanded ? 0 : _naturalHeight;
        var duration = TimeSpan.FromMilliseconds(expanded ? 240 : 190);
        IEasingFunction ease = expanded
            ? new QuinticEase { EasingMode = EasingMode.EaseOut }
            : new CubicEase { EasingMode = EasingMode.EaseInOut };

        _animating = true;
        OpenHeight = target;
        var animation = new DoubleAnimation(from, target, duration) { EasingFunction = ease };
        animation.Completed += (_, _) =>
        {
            if (token != _animToken || IsExpanded != expanded) return;
            _animating = false;
            BeginAnimation(OpenHeightProperty, null);
            OpenHeight = target;
        };
        BeginAnimation(OpenHeightProperty, animation);
    }

    private double MeasureNatural(double availableWidth)
    {
        if (Child is null) return 0;
        var innerWidth = double.IsInfinity(availableWidth) || availableWidth <= 0
            ? double.PositiveInfinity
            : Math.Max(0, availableWidth - Padding.Left - Padding.Right - BorderThickness.Left - BorderThickness.Right);
        Child.Measure(new Size(innerWidth, double.PositiveInfinity));
        return Child.DesiredSize.Height + Padding.Top + Padding.Bottom + BorderThickness.Top + BorderThickness.Bottom;
    }

    protected override Size MeasureOverride(Size constraint)
    {
        if (Child is null)
            return new Size(0, double.IsNaN(OpenHeight) ? 0 : Math.Max(0, OpenHeight));

        var natural = MeasureNatural(constraint.Width);
        _naturalHeight = natural;
        var width = Child.DesiredSize.Width + Padding.Left + Padding.Right + BorderThickness.Left + BorderThickness.Right;
        if (!double.IsInfinity(constraint.Width)) width = Math.Min(width, constraint.Width);

        var height = double.IsNaN(OpenHeight)
            ? (IsExpanded ? natural : 0)
            : Math.Max(0, OpenHeight);
        return new Size(width, height);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        if (Child is not null)
        {
            var width = Math.Max(0, finalSize.Width - Padding.Left - Padding.Right - BorderThickness.Left - BorderThickness.Right);
            var height = Math.Max(0, _naturalHeight - Padding.Top - Padding.Bottom - BorderThickness.Top - BorderThickness.Bottom);
            Child.Arrange(new Rect(
                Padding.Left + BorderThickness.Left,
                Padding.Top + BorderThickness.Top,
                width,
                height));
        }
        return finalSize;
    }
}