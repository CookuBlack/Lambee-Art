// ============================================================================
//  Lambee Art · 羊仔本地 AI 创作台
//  Copyright (c) 2026 Cooku Black (https://github.com/CookuBlack). All rights reserved.
//  Licensed under the Lambee Art Source-Available License 1.0 — output commercial use allowed; software resale prohibited.
//  Author fingerprint: LA-790F-16F0-E32B  ·  CookuBlack  ·  Lambee Art
// ============================================================================
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace SheepComfy.Plugin.Moss;

/// <summary>遮罩绘制卡片：展示原图与遮罩预览，并提供绘制 / 编辑 / 清除入口。</summary>
public partial class MaskDrawCard : UserControl
{
    public MaskDrawCard()
    {
        InitializeComponent();
    }

    public static readonly DependencyProperty HasSourceProperty = DependencyProperty.Register(
        nameof(HasSource), typeof(bool), typeof(MaskDrawCard), new PropertyMetadata(false));
    public bool HasSource
    {
        get => (bool)GetValue(HasSourceProperty);
        set => SetValue(HasSourceProperty, value);
    }

    public static readonly DependencyProperty HasMaskProperty = DependencyProperty.Register(
        nameof(HasMask), typeof(bool), typeof(MaskDrawCard), new PropertyMetadata(false));
    public bool HasMask
    {
        get => (bool)GetValue(HasMaskProperty);
        set => SetValue(HasMaskProperty, value);
    }

    public static readonly DependencyProperty SourceImageProperty = DependencyProperty.Register(
        nameof(SourceImage), typeof(ImageSource), typeof(MaskDrawCard), new PropertyMetadata(null));
    public ImageSource? SourceImage
    {
        get => (ImageSource?)GetValue(SourceImageProperty);
        set => SetValue(SourceImageProperty, value);
    }

    public static readonly DependencyProperty MaskImageProperty = DependencyProperty.Register(
        nameof(MaskImage), typeof(ImageSource), typeof(MaskDrawCard), new PropertyMetadata(null));
    public ImageSource? MaskImage
    {
        get => (ImageSource?)GetValue(MaskImageProperty);
        set => SetValue(MaskImageProperty, value);
    }

    public static readonly DependencyProperty MaskPreviewImageProperty = DependencyProperty.Register(
        nameof(MaskPreviewImage), typeof(ImageSource), typeof(MaskDrawCard), new PropertyMetadata(null));
    public ImageSource? MaskPreviewImage
    {
        get => (ImageSource?)GetValue(MaskPreviewImageProperty);
        set => SetValue(MaskPreviewImageProperty, value);
    }

    public static readonly DependencyProperty HintProperty = DependencyProperty.Register(
        nameof(Hint), typeof(string), typeof(MaskDrawCard), new PropertyMetadata(string.Empty));
    public string Hint
    {
        get => (string)GetValue(HintProperty);
        set => SetValue(HintProperty, value);
    }

    public static readonly RoutedEvent DrawMaskEvent = EventManager.RegisterRoutedEvent(
        nameof(DrawMask), RoutingStrategy.Bubble, typeof(RoutedEventHandler), typeof(MaskDrawCard));
    public event RoutedEventHandler DrawMask
    {
        add => AddHandler(DrawMaskEvent, value);
        remove => RemoveHandler(DrawMaskEvent, value);
    }

    public static readonly RoutedEvent ClearMaskEvent = EventManager.RegisterRoutedEvent(
        nameof(ClearMask), RoutingStrategy.Bubble, typeof(RoutedEventHandler), typeof(MaskDrawCard));
    public event RoutedEventHandler ClearMask
    {
        add => AddHandler(ClearMaskEvent, value);
        remove => RemoveHandler(ClearMaskEvent, value);
    }

    private void DrawButton_Click(object sender, RoutedEventArgs e) =>
        RaiseEvent(new RoutedEventArgs(DrawMaskEvent, this));

    private void ClearButton_Click(object sender, RoutedEventArgs e) =>
        RaiseEvent(new RoutedEventArgs(ClearMaskEvent, this));
}
