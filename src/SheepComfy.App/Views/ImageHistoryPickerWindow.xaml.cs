// ============================================================================
//  Lambee Art · 羊仔本地 AI 创作台
//  Copyright (c) 2026 Cooku Black (https://github.com/CookuBlack). All rights reserved.
//  Licensed under the Lambee Art Source-Available License 1.0 — output commercial use allowed; software resale prohibited.
//  Author fingerprint: LA-EE87-A4F2-6137  ·  CookuBlack  ·  Lambee Art
// ============================================================================
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using SheepComfy.Core.Models;
using SheepComfy.Core.Services;

namespace SheepComfy.App.Views;

/// <summary>从本次会话生成历史中选择一张图片用于图像对比。</summary>
public partial class ImageHistoryPickerWindow : Window
{
    private const int DwmwaWindowCornerPreference = 33;

    private readonly IHistoryService _history;
    private readonly ObservableCollection<HistoryPickItem> _items = new();
    private readonly ScaleTransform _scale = new(1, 1);
    private readonly TranslateTransform _translate = new(0, 0);
    private HistoryPickItem? _selected;
    private bool _loading;

    /// <summary>确认后返回的图片字节与文件名。</summary>
    public byte[]? SelectedImageBytes { get; private set; }
    public string SelectedFileName { get; private set; } = "history.png";

    public ImageHistoryPickerWindow(IHistoryService history)
    {
        InitializeComponent();
        _history = history;
        ItemsList.ItemsSource = _items;

        var group = new TransformGroup();
        group.Children.Add(_scale);
        group.Children.Add(_translate);
        RootBorder.RenderTransformOrigin = new Point(0.5, 0.5);
        RootBorder.RenderTransform = group;

        Loaded += OnLoaded;
        Closed += (_, _) => _loading = false;
        KeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape) Cancel_Click(this, new RoutedEventArgs());
        };
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        var hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd == IntPtr.Zero) return;
        var corner = 2;
        try { DwmSetWindowAttribute(hwnd, DwmwaWindowCornerPreference, ref corner, sizeof(int)); } catch { }
    }

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);

    private void TitleBar_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ButtonState != MouseButtonState.Pressed) return;
        if (e.ClickCount == 2) return;
        DragMove();
    }

    private void PlayOpenAnimation()
    {
        if (!SystemParameters.ClientAreaAnimation)
        {
            RootBorder.Opacity = 1;
            return;
        }

        RootBorder.Opacity = 0;
        _scale.ScaleX = 0.97;
        _scale.ScaleY = 0.97;
        _translate.Y = 12;

        var ease = new QuinticEase { EasingMode = EasingMode.EaseOut };
        var duration = TimeSpan.FromMilliseconds(240);
        RootBorder.BeginAnimation(OpacityProperty, new DoubleAnimation(1, TimeSpan.FromMilliseconds(160)));
        _scale.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(1, duration) { EasingFunction = ease });
        _scale.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(1, duration) { EasingFunction = ease });
        _translate.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(0, duration) { EasingFunction = ease });
    }

    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        PlayOpenAnimation();
        _loading = true;
        var entries = _history.Entries
            .Where(entry => !string.IsNullOrEmpty(entry.ImageFileName))
            .Take(80)
            .ToList();

        foreach (var entry in entries)
            _items.Add(new HistoryPickItem(entry));

        CountText.Text = _items.Count > 0 ? $"共 {_items.Count} 条记录" : string.Empty;
        EmptyHint.Visibility = _items.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

        foreach (var item in _items)
        {
            if (!_loading) return;
            try
            {
                var bytes = await _history.GetImageAsync(item.Entry);
                if (bytes is null) continue;
                var thumb = await Task.Run(() => ImageLoader.FromBytes(bytes, 260));
                if (thumb is not null) item.Thumbnail = thumb;
            }
            catch
            {
                // 单张历史图读取失败不影响其它条目
            }
        }
    }

    private void SelectItem(HistoryPickItem item)
    {
        foreach (var it in _items)
            it.IsSelected = ReferenceEquals(it, item);
        _selected = item;
        ConfirmButton.IsEnabled = true;
        var prompt = string.IsNullOrWhiteSpace(item.FullPrompt) ? "（无提示词）" : item.PromptText;
        SelectedInfoText.Text = $"已选择：{item.TimeText} · {prompt}";
    }

    private void Item_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: HistoryPickItem item })
            SelectItem(item);
    }

    private async void Item_DoubleClick(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: HistoryPickItem item })
        {
            SelectItem(item);
            await ConfirmSelectionAsync();
            e.Handled = true;
        }
    }

    private async void Confirm_Click(object sender, RoutedEventArgs e) => await ConfirmSelectionAsync();

    private async Task ConfirmSelectionAsync()
    {
        if (_selected is null) return;
        try
        {
            ConfirmButton.IsEnabled = false;
            var bytes = await _history.GetImageAsync(_selected.Entry);
            if (bytes is null)
            {
                SelectedInfoText.Text = "该历史图片文件已不存在，请选择其它记录";
                ConfirmButton.IsEnabled = true;
                return;
            }
            SelectedImageBytes = bytes;
            SelectedFileName = $"历史_{_selected.Entry.CreatedAt:yyyyMMdd_HHmmss}.png";
            DialogResult = true;
        }
        catch (Exception ex)
        {
            SelectedInfoText.Text = $"读取失败：{ex.Message}";
            ConfirmButton.IsEnabled = true;
        }
    }

    private void Cancel_Click(object sender, RoutedEventArgs e) => DialogResult = false;
}

/// <summary>历史选择窗口中的单个条目。</summary>
public sealed class HistoryPickItem : INotifyPropertyChanged
{
    public HistoryEntry Entry { get; }
    public string FullPrompt { get; }
    public string PromptText { get; }
    public string TimeText { get; }

    private BitmapImage? _thumbnail;
    public BitmapImage? Thumbnail
    {
        get => _thumbnail;
        set
        {
            if (ReferenceEquals(_thumbnail, value)) return;
            _thumbnail = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Thumbnail)));
        }
    }

    private bool _isSelected;
    public bool IsSelected
    {
        get => _isSelected;
        set
        {
            if (_isSelected == value) return;
            _isSelected = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsSelected)));
        }
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public HistoryPickItem(HistoryEntry entry)
    {
        Entry = entry;
        FullPrompt = (entry.Prompt ?? string.Empty).Replace("\r", " ").Replace("\n", " ").Trim();
        PromptText = FullPrompt.Length > 36 ? FullPrompt[..36] + "…" : FullPrompt;
        TimeText = entry.CreatedAt.ToString("MM-dd HH:mm");
    }
}

