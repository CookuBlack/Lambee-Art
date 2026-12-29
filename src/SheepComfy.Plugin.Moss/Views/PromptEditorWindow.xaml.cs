// ============================================================================
//  Lambee Art · 羊仔本地 AI 创作台
//  Copyright (c) 2026 Cooku Black (https://github.com/CookuBlack). All rights reserved.
//  Licensed under the Lambee Art Source-Available License 1.0 — output commercial use allowed; software resale prohibited.
//  Author fingerprint: LA-CAE0-6FE0-FB34  ·  CookuBlack  ·  Lambee Art
// ============================================================================
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;

namespace SheepComfy.Plugin.Moss.Views;

/// <summary>大窗口提示词编辑器：确认后返回新文本，取消则返回 null；Anima 模式下附带可点击的标签库。</summary>
public partial class PromptEditorWindow : Window
{
    private const int DwmwaWindowCornerPreference = 33;

    private readonly ScaleTransform _scale = new(1, 1);
    private readonly TranslateTransform _translate = new(0, 0);

    private bool _confirmed;
    private bool _closeRequested;
    private bool _closeReady;

    // ===== 标签库（仅 Anima 提示词编辑启用） =====
    private bool _tagPickerEnabled;
    private bool _negativeTags;
    private IReadOnlyList<PromptTagCategory> _categories = Array.Empty<PromptTagCategory>();
    private readonly List<ToggleButton> _categoryButtons = new();
    private readonly Dictionary<string, ToggleButton> _categoryButtonMap = new(StringComparer.Ordinal);
    private readonly List<ToggleButton> _tagButtons = new();
    private string _activeCategoryKey = PromptTagLibrary.DefaultCategoryKey;
    private bool _suppressSearch;
    private DispatcherTimer? _searchDebounce;

    public PromptEditorWindow()
    {
        InitializeComponent();

        var group = new TransformGroup();
        group.Children.Add(_scale);
        group.Children.Add(_translate);
        RootBorder.RenderTransformOrigin = new Point(0.5, 0.5);
        RootBorder.RenderTransform = group;

        Loaded += (_, _) =>
        {
            PlayOpenAnimation();
            PromptBox.Focus();
        };
        PromptBox.TextChanged += (_, _) => OnPromptTextChanged();
        KeyDown += OnKeyDown;
        OnPromptTextChanged();
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        var hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd == IntPtr.Zero) return;
        var corner = 2; // DWMWCP_ROUND：Win11 原生圆角
        try { DwmSetWindowAttribute(hwnd, DwmwaWindowCornerPreference, ref corner, sizeof(int)); } catch { }
    }

    protected override void OnClosed(EventArgs e)
    {
        _searchDebounce?.Stop();
        base.OnClosed(e);
    }

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);

    /// <summary>打开编辑器；返回编辑后的文本，取消时返回 null。enableTagPicker 为 true 时显示标签选择面板。</summary>
    public static string? Show(Window? owner, string initialText,
        string title = "编辑提示词", string confirmText = "应用提示词",
        bool enableTagPicker = false, bool negativeTags = false)
    {
        var window = new PromptEditorWindow { Owner = owner, Title = title };
        window.HeaderText.Text = title;
        window.ConfirmButton.Content = confirmText;
        window.PromptBox.Text = initialText ?? string.Empty;
        if (enableTagPicker) window.EnableTagPicker(negativeTags);
        window.OnPromptTextChanged();
        return window.ShowDialog() == true ? window.PromptBox.Text : null;
    }

    // ==================== 标签库 ====================

    private void EnableTagPicker(bool negative)
    {
        _tagPickerEnabled = true;
        _negativeTags = negative;
        _categories = PromptTagLibrary.GetCategories(negative);
        _activeCategoryKey = _categories.Count > 0 ? _categories[0].Key : PromptTagLibrary.DefaultCategoryKey;

        // 启用标签库时放大编辑窗口，左侧标签库 + 右侧提示词并排；普通调用方保持原来的 760×600
        Width = Math.Min(1080, Math.Max(880, SystemParameters.WorkArea.Width - 80));
        Height = Math.Min(700, Math.Max(560, SystemParameters.WorkArea.Height - 80));
        MinWidth = 880;
        MinHeight = 560;
        TagPane.Visibility = Visibility.Visible;
        TagColumn.Width = new GridLength(0.95, GridUnitType.Star);
        PromptHeader.Visibility = Visibility.Visible;
        PromptBox.MaxLength = 4000;
        TagSearchPlaceholder.Text = PromptTagLibrary.DefaultSearchPlaceholder;

        BuildCategoryButtons();
        RefreshCategoryButtonStates();
        BuildTagButtons();
        OnPromptTextChanged();
    }

    private void BuildCategoryButtons()
    {
        CategoryPanel.Children.Clear();
        _categoryButtons.Clear();
        _categoryButtonMap.Clear();

        var style = (Style)FindResource("TagCategoryToggle");
        foreach (var category in _categories)
        {
            var button = new ToggleButton
            {
                Content = category.Title,
                Style = style,
                Tag = category.Key,
                IsChecked = string.Equals(category.Key, _activeCategoryKey, StringComparison.Ordinal)
            };
            button.Click += CategoryButton_Click;
            _categoryButtons.Add(button);
            _categoryButtonMap[category.Key] = button;
            CategoryPanel.Children.Add(button);
        }
    }

    private void RefreshCategoryButtonStates()
    {
        var searching = !string.IsNullOrWhiteSpace(TagSearchBox.Text);
        foreach (var pair in _categoryButtonMap)
        {
            var active = !searching && string.Equals(pair.Key, _activeCategoryKey, StringComparison.Ordinal);
            if (pair.Value.IsChecked != active) pair.Value.IsChecked = active;
        }
    }

    private void CategoryButton_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not ToggleButton button || button.Tag is not string key) return;
        _activeCategoryKey = key;

        // 点击分类时退出搜索状态，直接展示该分类的全部标签
        if (!string.IsNullOrEmpty(TagSearchBox.Text))
        {
            _suppressSearch = true;
            TagSearchBox.Text = string.Empty;
            _suppressSearch = false;
        }
        TagSearchPlaceholder.Visibility = Visibility.Visible;
        _searchDebounce?.Stop();
        RefreshCategoryButtonStates();
        BuildTagButtons();
    }

    private void TagSearchBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (!_tagPickerEnabled || TagSearchPlaceholder is null) return;
        var text = TagSearchBox.Text ?? string.Empty;
        TagSearchPlaceholder.Visibility = text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        if (_suppressSearch) return;

        if (_searchDebounce is null)
        {
            _searchDebounce = new DispatcherTimer(DispatcherPriority.Background, Dispatcher)
            {
                Interval = TimeSpan.FromMilliseconds(130)
            };
            _searchDebounce.Tick += (_, _) =>
            {
                _searchDebounce?.Stop();
                RefreshCategoryButtonStates();
                BuildTagButtons();
            };
        }
        _searchDebounce.Stop();
        _searchDebounce.Start();
    }

    private void BuildTagButtons()
    {
        TagPanel.Children.Clear();
        _tagButtons.Clear();

        var search = (TagSearchBox.Text ?? string.Empty).Trim();
        var tags = new List<PromptTag>();
        if (search.Length > 0)
        {
            // 搜索时跨全部分类检索，按英文标签去重
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var category in _categories)
            {
                foreach (var tag in category.Tags)
                {
                    if (!tag.SearchKey.Contains(search, StringComparison.OrdinalIgnoreCase)) continue;
                    if (seen.Add(tag.English)) tags.Add(tag);
                }
            }
        }
        else
        {
            var category = _categories.FirstOrDefault(c => string.Equals(c.Key, _activeCategoryKey, StringComparison.Ordinal))
                           ?? _categories.FirstOrDefault();
            if (category is not null) tags.AddRange(category.Tags);
        }

        if (tags.Count == 0)
        {
            var empty = new TextBlock
            {
                Text = "没有匹配的标签，试试其它关键词",
                FontSize = 12,
                Margin = new Thickness(4, 18, 0, 0)
            };
            empty.SetResourceReference(TextBlock.ForegroundProperty, "TextTertiary");
            TagPanel.Children.Add(empty);
            TagScroll.ScrollToTop();
            return;
        }

        var activeTokens = CollectActiveTokens(PromptBox.Text);
        var style = (Style)FindResource("PromptTagToggle");
        foreach (var tag in tags)
        {
            var button = new ToggleButton
            {
                Style = style,
                Tag = tag,
                ToolTip = $"{tag.Chinese} · {tag.English}",
                IsChecked = activeTokens.Contains(tag.Normalized)
            };
            button.Content = BuildTagContent(tag);
            button.Click += TagButton_Click;
            _tagButtons.Add(button);
            TagPanel.Children.Add(button);
        }
        TagScroll.ScrollToTop();
    }

    private static FrameworkElement BuildTagContent(PromptTag tag)
    {
        var stack = new StackPanel { Orientation = Orientation.Vertical };
        var zh = new TextBlock
        {
            Text = tag.Chinese,
            FontSize = 11.5,
            FontWeight = FontWeights.SemiBold
        };
        zh.SetBinding(TextBlock.ForegroundProperty, new Binding(nameof(Control.Foreground))
        {
            RelativeSource = new RelativeSource(RelativeSourceMode.FindAncestor, typeof(ToggleButton), 1)
        });
        var en = new TextBlock
        {
            Text = tag.English,
            FontSize = 9.5,
            Margin = new Thickness(0, 1, 0, 0)
        };
        en.SetResourceReference(TextBlock.ForegroundProperty, "TextTertiary");
        stack.Children.Add(zh);
        stack.Children.Add(en);
        return stack;
    }

    private void TagButton_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not ToggleButton button || button.Tag is not PromptTag tag) return;
        if (button.IsChecked == true) AddTag(tag);
        else RemoveTag(tag);
    }

    private void AddTag(PromptTag tag)
    {
        var activeTokens = CollectActiveTokens(PromptBox.Text);
        if (activeTokens.Contains(tag.Normalized))
        {
            SyncTagButtons();
            return;
        }

        var current = PromptBox.Text ?? string.Empty;
        var trimmed = current.TrimEnd();
        var next = string.IsNullOrEmpty(trimmed)
            ? tag.English
            : trimmed.EndsWith(',')
                ? $"{trimmed} {tag.English}"
                : $"{trimmed}, {tag.English}";

        if (PromptBox.MaxLength > 0 && next.Length > PromptBox.MaxLength)
        {
            // 已达 4000 字上限：不追加并恢复芯片状态
            SyncTagButtons();
            return;
        }

        PromptBox.Text = next;
        PromptBox.CaretIndex = next.Length;
    }

    private void RemoveTag(PromptTag tag)
    {
        var text = PromptBox.Text ?? string.Empty;
        var tokens = ParseTokens(text);
        var matchIndex = -1;
        for (var i = tokens.Count - 1; i >= 0; i--)
        {
            if (string.Equals(PromptTag.Normalize(tokens[i].Raw), tag.Normalized, StringComparison.Ordinal))
            {
                matchIndex = i;
                break;
            }
        }
        if (matchIndex < 0)
        {
            SyncTagButtons();
            return;
        }

        var token = tokens[matchIndex];
        var start = token.Start;
        var end = token.End;
        var length = text.Length;

        // 优先连同后方分隔符一起移除；若已是最后一项，则回收前方的分隔符，确保不留多余逗号
        var scan = end;
        while (scan < length && (text[scan] == ' ' || text[scan] == '\t')) scan++;
        if (scan < length && (text[scan] == ',' || text[scan] == '\r' || text[scan] == '\n'))
        {
            scan++;
            while (scan < length && (text[scan] == ' ' || text[scan] == '\t' || text[scan] == '\r' || text[scan] == '\n')) scan++;
            end = scan;
        }
        else
        {
            var before = start;
            while (before > 0 && (text[before - 1] == ' ' || text[before - 1] == '\t')) before--;
            if (before > 0 && (text[before - 1] == ',' || text[before - 1] == '\r' || text[before - 1] == '\n'))
            {
                before--;
                while (before > 0 && (text[before - 1] == ' ' || text[before - 1] == '\t')) before--;
                start = before;
            }
        }

        var next = (text[..start] + text[end..]).Trim();
        PromptBox.Text = next;
        PromptBox.CaretIndex = next.Length;
    }

    private void OnPromptTextChanged()
    {
        var text = PromptBox.Text ?? string.Empty;
        Counter.Text = $"{text.Length} 字";
        if (!_tagPickerEnabled) return;

        var tokens = ParseTokens(text);
        SelectedCountText.Text = tokens.Count == 0 ? "尚未添加标签" : $"已选 {tokens.Count} 个标签";
        SyncTagButtons();
    }

    private void SyncTagButtons()
    {
        if (!_tagPickerEnabled || _tagButtons.Count == 0) return;
        var activeTokens = CollectActiveTokens(PromptBox.Text);
        foreach (var button in _tagButtons)
        {
            if (button.Tag is not PromptTag tag) continue;
            var active = activeTokens.Contains(tag.Normalized);
            if (button.IsChecked != active) button.IsChecked = active;
        }
    }

    private static HashSet<string> CollectActiveTokens(string? text)
    {
        var active = new HashSet<string>(StringComparer.Ordinal);
        if (string.IsNullOrWhiteSpace(text)) return active;
        foreach (var token in ParseTokens(text))
        {
            var normalized = PromptTag.Normalize(token.Raw);
            if (normalized.Length > 0) active.Add(normalized);
        }
        return active;
    }

    /// <summary>按逗号 / 换行拆分提示词，返回每个标签在原文中的精确范围（去除首尾空白）。</summary>
    private static List<(int Start, int End, string Raw)> ParseTokens(string? text)
    {
        var result = new List<(int Start, int End, string Raw)>();
        if (string.IsNullOrEmpty(text)) return result;

        var index = 0;
        var length = text.Length;
        while (index < length)
        {
            while (index < length && (text[index] == ',' || text[index] == '\r' || text[index] == '\n')) index++;
            var tokenStart = index;
            while (index < length && text[index] != ',' && text[index] != '\r' && text[index] != '\n') index++;
            var tokenEnd = index;
            while (tokenStart < tokenEnd && char.IsWhiteSpace(text[tokenStart])) tokenStart++;
            while (tokenEnd > tokenStart && char.IsWhiteSpace(text[tokenEnd - 1])) tokenEnd--;
            if (tokenEnd > tokenStart) result.Add((tokenStart, tokenEnd, text[tokenStart..tokenEnd]));
        }
        return result;
    }

    // ==================== 打开 / 关闭动画 ====================

    private void PlayOpenAnimation()
    {
        if (!SystemParameters.ClientAreaAnimation)
        {
            RootBorder.Opacity = 1;
            return;
        }

        RootBorder.Opacity = 0;
        _scale.ScaleX = 0.96;
        _scale.ScaleY = 0.96;
        _translate.Y = 14;

        var ease = new QuinticEase { EasingMode = EasingMode.EaseOut };
        var duration = TimeSpan.FromMilliseconds(280);

        RootBorder.BeginAnimation(OpacityProperty, new DoubleAnimation(1, TimeSpan.FromMilliseconds(180)));
        _scale.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(1, duration) { EasingFunction = ease });
        _scale.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(1, duration) { EasingFunction = ease });
        _translate.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(0, duration) { EasingFunction = ease });
    }

    private void RequestClose(bool confirmed)
    {
        _confirmed = confirmed;
        if (_closeRequested) return;
        _closeRequested = true;

        if (!SystemParameters.ClientAreaAnimation)
        {
            FinishClose();
            return;
        }

        var ease = new CubicEase { EasingMode = EasingMode.EaseIn };
        var duration = TimeSpan.FromMilliseconds(160);

        var fade = new DoubleAnimation(0, TimeSpan.FromMilliseconds(140));
        fade.Completed += (_, _) => FinishClose();
        RootBorder.BeginAnimation(OpacityProperty, fade);
        _scale.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(0.97, duration) { EasingFunction = ease });
        _scale.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(0.97, duration) { EasingFunction = ease });
        _translate.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(8, duration) { EasingFunction = ease });
    }

    private void FinishClose()
    {
        if (_closeReady) return;
        _closeReady = true;
        DialogResult = _confirmed;
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        if (!_closeReady)
        {
            e.Cancel = true;
            RequestClose(_confirmed);
            return;
        }
        base.OnClosing(e);
    }

    private void OnKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            Cancel_Click(sender, e);
        }
        else if (e.Key == Key.Enter && (Keyboard.Modifiers & ModifierKeys.Control) == ModifierKeys.Control)
        {
            Confirm_Click(sender, e);
        }
    }

    private void TitleBar_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ButtonState != MouseButtonState.Pressed) return;
        if (e.ClickCount == 2) return;
        DragMove();
    }

    private void Confirm_Click(object sender, RoutedEventArgs e) => RequestClose(true);

    private void Cancel_Click(object sender, RoutedEventArgs e) => RequestClose(false);
}