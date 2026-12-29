// ============================================================================
//  Lambee Art · 羊仔本地 AI 创作台
//  Copyright (c) 2026 Cooku Black (https://github.com/CookuBlack). All rights reserved.
//  Licensed under the Lambee Art Source-Available License 1.0 — output commercial use allowed; software resale prohibited.
//  Author fingerprint: LA-6425-15A7-8D56  ·  CookuBlack  ·  Lambee Art
// ============================================================================
using System.Windows;
using System.Windows.Media;

namespace SheepComfy.Core.Wpf;

/// <summary>
/// 给任意 FrameworkElement 附加圆角裁剪。
/// WPF 的 Border.CornerRadius 只让背景变圆，不会裁剪子元素（例如标题栏、导航背景会溢出圆角）。
/// 这里在尺寸变化时动态生成矩形圆角裁剪区域，供主窗口与插件共用。
/// </summary>
public static class RoundedClip
{
    public static readonly DependencyProperty CornerRadiusProperty =
        DependencyProperty.RegisterAttached(
            "CornerRadius",
            typeof(CornerRadius),
            typeof(RoundedClip),
            new PropertyMetadata(default(CornerRadius), OnCornerRadiusChanged));

    public static CornerRadius GetCornerRadius(DependencyObject obj) =>
        (CornerRadius)obj.GetValue(CornerRadiusProperty);

    public static void SetCornerRadius(DependencyObject obj, CornerRadius value) =>
        obj.SetValue(CornerRadiusProperty, value);

    private static void OnCornerRadiusChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not FrameworkElement element) return;
        element.SizeChanged -= OnSizeChanged;
        element.SizeChanged += OnSizeChanged;
        element.Loaded -= OnLoaded;
        element.Loaded += OnLoaded;
        Apply(element);
    }

    private static void OnLoaded(object sender, RoutedEventArgs e) => Apply((FrameworkElement)sender);

    private static void OnSizeChanged(object sender, SizeChangedEventArgs e) => Apply((FrameworkElement)sender);

    private static void Apply(FrameworkElement element)
    {
        if (element.ActualWidth <= 0 || element.ActualHeight <= 0)
        {
            element.Clip = null;
            return;
        }

        var radius = GetCornerRadius(element);
        // RectangleGeometry 只能表达统一圆角，取四角最小值保证不超出
        var r = Math.Min(
            Math.Min(radius.TopLeft, radius.TopRight),
            Math.Min(radius.BottomLeft, radius.BottomRight));

        element.Clip = r > 0
            ? new RectangleGeometry(new Rect(0, 0, element.ActualWidth, element.ActualHeight), r, r)
            : null;
    }
}
