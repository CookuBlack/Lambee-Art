// ============================================================================
//  Lambee Art · 羊仔本地 AI 创作台
//  Copyright (c) 2026 Cooku Black (https://github.com/CookuBlack). All rights reserved.
//  Licensed under the Lambee Art Source-Available License 1.0 — output commercial use allowed; software resale prohibited.
//  Author fingerprint: LA-D30A-F120-A7EA  ·  CookuBlack  ·  Lambee Art
// ============================================================================
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace SheepComfy.Plugin.Moss;

/// <summary>Qwen 各模式统一使用的图片上传卡片：空态引导 + 已选预览 + 历史/磁盘入口。</summary>
public partial class ImageUploadCard : UserControl
{
    public ImageUploadCard()
    {
        InitializeComponent();
    }

    public static readonly DependencyProperty HasImageProperty = DependencyProperty.Register(
        nameof(HasImage), typeof(bool), typeof(ImageUploadCard), new PropertyMetadata(false));
    public bool HasImage
    {
        get => (bool)GetValue(HasImageProperty);
        set => SetValue(HasImageProperty, value);
    }

    public static readonly DependencyProperty ImageSourceProperty = DependencyProperty.Register(
        nameof(ImageSource), typeof(ImageSource), typeof(ImageUploadCard), new PropertyMetadata(null));
    public ImageSource? ImageSource
    {
        get => (ImageSource?)GetValue(ImageSourceProperty);
        set => SetValue(ImageSourceProperty, value);
    }

    public static readonly DependencyProperty OverlayImageSourceProperty = DependencyProperty.Register(
        nameof(OverlayImageSource), typeof(ImageSource), typeof(ImageUploadCard), new PropertyMetadata(null));
    public ImageSource? OverlayImageSource
    {
        get => (ImageSource?)GetValue(OverlayImageSourceProperty);
        set => SetValue(OverlayImageSourceProperty, value);
    }

    public static readonly DependencyProperty InfoTextProperty = DependencyProperty.Register(
        nameof(InfoText), typeof(string), typeof(ImageUploadCard), new PropertyMetadata(string.Empty));
    public string InfoText
    {
        get => (string)GetValue(InfoTextProperty);
        set => SetValue(InfoTextProperty, value);
    }

    public static readonly DependencyProperty PlaceholderIconProperty = DependencyProperty.Register(
        nameof(PlaceholderIcon), typeof(string), typeof(ImageUploadCard), new PropertyMetadata("\uE70F"));
    public string PlaceholderIcon
    {
        get => (string)GetValue(PlaceholderIconProperty);
        set => SetValue(PlaceholderIconProperty, value);
    }

    public static readonly DependencyProperty PlaceholderTitleProperty = DependencyProperty.Register(
        nameof(PlaceholderTitle), typeof(string), typeof(ImageUploadCard), new PropertyMetadata("选择一张图片"));
    public string PlaceholderTitle
    {
        get => (string)GetValue(PlaceholderTitleProperty);
        set => SetValue(PlaceholderTitleProperty, value);
    }

    public static readonly DependencyProperty PlaceholderHintProperty = DependencyProperty.Register(
        nameof(PlaceholderHint), typeof(string), typeof(ImageUploadCard),
        new PropertyMetadata("支持 PNG / JPG / JPEG / WEBP"));
    public string PlaceholderHint
    {
        get => (string)GetValue(PlaceholderHintProperty);
        set => SetValue(PlaceholderHintProperty, value);
    }

    public static readonly RoutedEvent PickHistoryEvent = EventManager.RegisterRoutedEvent(
        nameof(PickHistory), RoutingStrategy.Bubble, typeof(RoutedEventHandler), typeof(ImageUploadCard));
    public event RoutedEventHandler PickHistory
    {
        add => AddHandler(PickHistoryEvent, value);
        remove => RemoveHandler(PickHistoryEvent, value);
    }

    public static readonly RoutedEvent PickDiskEvent = EventManager.RegisterRoutedEvent(
        nameof(PickDisk), RoutingStrategy.Bubble, typeof(RoutedEventHandler), typeof(ImageUploadCard));
    public event RoutedEventHandler PickDisk
    {
        add => AddHandler(PickDiskEvent, value);
        remove => RemoveHandler(PickDiskEvent, value);
    }

    public static readonly RoutedEvent DeleteEvent = EventManager.RegisterRoutedEvent(
        nameof(Delete), RoutingStrategy.Bubble, typeof(RoutedEventHandler), typeof(ImageUploadCard));
    public event RoutedEventHandler Delete
    {
        add => AddHandler(DeleteEvent, value);
        remove => RemoveHandler(DeleteEvent, value);
    }

    private void HistoryButton_Click(object sender, RoutedEventArgs e) =>
        RaiseEvent(new RoutedEventArgs(PickHistoryEvent, this));

    private void DiskButton_Click(object sender, RoutedEventArgs e) =>
        RaiseEvent(new RoutedEventArgs(PickDiskEvent, this));

    private void DeleteButton_Click(object sender, RoutedEventArgs e) =>
        RaiseEvent(new RoutedEventArgs(DeleteEvent, this));

    private void Image_MouseLeftButtonDown(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        if (e.LeftButton != System.Windows.Input.MouseButtonState.Pressed || ImageSource is null) return;
        e.Handled = true;
        Views.ImageViewerWindow.Show(Window.GetWindow(this), ImageSource, "查看图片");
    }
}
