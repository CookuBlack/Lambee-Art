// ============================================================================
//  Lambee Art · 羊仔本地 AI 创作台
//  Copyright (c) 2026 Cooku Black (https://github.com/CookuBlack). All rights reserved.
//  Licensed under the Lambee Art Source-Available License 1.0 — output commercial use allowed; software resale prohibited.
//  Author fingerprint: LA-3D50-C641-9DD8  ·  CookuBlack  ·  Lambee Art
// ============================================================================
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace SheepComfy.Core.Wpf;

/// <summary>
/// 禁用鼠标滚轮切换下拉框选中项：只允许点击展开后选择。
/// 未展开时把滚轮事件上交父级，使鼠标悬停在下拉框上滚动仍能滚动页面。
/// 用法：&lt;ComboBox core:ComboBoxWheelGuard.Enabled="True"&gt;
/// </summary>
public static class ComboBoxWheelGuard
{
    public static readonly DependencyProperty EnabledProperty =
        DependencyProperty.RegisterAttached(
            "Enabled",
            typeof(bool),
            typeof(ComboBoxWheelGuard),
            new PropertyMetadata(false, OnEnabledChanged));

    public static void SetEnabled(DependencyObject element, bool value) =>
        element.SetValue(EnabledProperty, value);

    public static bool GetEnabled(DependencyObject element) =>
        (bool)element.GetValue(EnabledProperty);

    private static void OnEnabledChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not ComboBox comboBox) return;

        comboBox.PreviewMouseWheel -= OnPreviewMouseWheel;
        if (e.NewValue is true)
            comboBox.PreviewMouseWheel += OnPreviewMouseWheel;
    }

    private static void OnPreviewMouseWheel(object sender, MouseWheelEventArgs e)
    {
        if (sender is not ComboBox comboBox) return;

        // 下拉列表已展开时不拦截：让用户能用滚轮滚动候选项
        if (comboBox.IsDropDownOpen) return;

        e.Handled = true;

        // 将滚轮事件交给最近的父级，页面/外层 ScrollViewer 继续正常滚动
        DependencyObject? current = VisualTreeHelper.GetParent(comboBox);
        while (current is not null)
        {
            if (current is UIElement parent)
            {
                parent.RaiseEvent(new MouseWheelEventArgs(e.MouseDevice, e.Timestamp, e.Delta)
                {
                    RoutedEvent = Mouse.MouseWheelEvent,
                    Source = parent
                });
                break;
            }
            current = VisualTreeHelper.GetParent(current);
        }
    }
}
