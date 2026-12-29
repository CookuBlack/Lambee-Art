// ============================================================================
//  Lambee Art · 羊仔本地 AI 创作台
//  Copyright (c) 2026 Cooku Black (https://github.com/CookuBlack). All rights reserved.
//  Licensed under the Lambee Art Source-Available License 1.0 — output commercial use allowed; software resale prohibited.
//  Author fingerprint: LA-D6DB-236A-E02E  ·  CookuBlack  ·  Lambee Art
// ============================================================================
using System.Collections.ObjectModel;
using System.Text.Json;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using SheepComfy.App.Services;
using SheepComfy.Core.Models;

namespace SheepComfy.App.ViewModels;

/// <summary>历史记录中的单条参数（键名中文化 + 值格式化）。</summary>
public sealed class HistoryParameterViewModel
{
    public string Label { get; }
    public string Value { get; }

    /// <summary>过长的值在列表里截断显示，完整内容放 ToolTip。</summary>
    public string DisplayValue => Value.Length > 160 ? Value[..160] + "…" : Value;

    public HistoryParameterViewModel(string label, string value)
    {
        Label = label;
        Value = value;
    }
}

public sealed class HistoryThumbViewModel : ViewModelBase
{
    private static readonly Dictionary<string, string> ParameterLabels = new(StringComparer.OrdinalIgnoreCase)
    {
        ["negative"] = "负面提示词",
        ["aspect_ratio"] = "宽高比",
        ["megapixels"] = "百万像素",
        ["steps"] = "采样步数",
        ["cfg"] = "CFG",
        ["sampler"] = "采样器",
        ["scheduler"] = "调度器",
        ["seed"] = "种子",
        ["denoise"] = "重绘幅度",
        ["unet"] = "UNet 模型",
        ["weight_dtype"] = "权重精度",
        ["clip"] = "CLIP 模型",
        ["vae"] = "VAE 模型",
        ["batch_size"] = "批量",
        ["skip_single_layers"] = "跳过单层",
        ["skip_start"] = "跳过起始",
        ["skip_end"] = "跳过结束",
        ["expand_prompt"] = "提示词扩写",
        ["skip_guidance"] = "跳过引导",
        ["llm_temperature"] = "LLM 温度",
        ["llm_thinking"] = "LLM 思考",
        ["system_prompt"] = "系统提示词",
        ["filename_prefix"] = "文件名前缀",
        ["loras"] = "LoRA",
        ["hires_fix"] = "二次采样",
        ["input_scale"] = "输入缩放",
        ["output_size"] = "输出尺寸",
        ["tiled_upscale"] = "分块放大",
        ["lora_strength"] = "LoRA 强度",
        ["control_type"] = "控制方式",
        ["control_strength"] = "控制强度",
        ["mode"] = "模式",
        ["source"] = "输入图片"
    };

    public HistoryEntry Entry { get; }
    public BitmapImage? Thumbnail { get; }
    public bool HasThumbnail => Thumbnail is not null;
    public int PixelWidth { get; }
    public int PixelHeight { get; }

    public string TimeText => Entry.CreatedAt.ToString("MM-dd HH:mm");
    public string CreatedAtText => Entry.CreatedAt.ToString("yyyy-MM-dd HH:mm:ss");
    public string DurationText => Entry.Duration.TotalSeconds > 0
        ? $"{Entry.Duration.TotalSeconds:F1} 秒"
        : "—";
    public string SizeText => PixelWidth > 0 && PixelHeight > 0
        ? $"{PixelWidth} × {PixelHeight} px"
        : "—";
    public string PromptText => string.IsNullOrWhiteSpace(Entry.Prompt) ? "无提示词" : Entry.Prompt.Trim();
    public string PluginName => string.IsNullOrWhiteSpace(Entry.PluginName) ? Entry.PluginId : Entry.PluginName;

    /// <summary>列表里展示的一行摘要：提示词压缩换行并截断。</summary>
    public string PreviewText
    {
        get
        {
            var text = PromptText.Replace("\r", " ").Replace("\n", " ").Trim();
            return text.Length > 42 ? text[..42] + "…" : text;
        }
    }

    public IReadOnlyList<HistoryParameterViewModel> Parameters { get; }

    public HistoryThumbViewModel(HistoryEntry entry, BitmapImage? thumbnail, int pixelWidth, int pixelHeight)
    {
        Entry = entry;
        Thumbnail = thumbnail;
        PixelWidth = pixelWidth;
        PixelHeight = pixelHeight;

        var list = new List<HistoryParameterViewModel>();
        foreach (var pair in entry.Parameters)
        {
            // 提示词单独展示，不在参数列表里重复
            if (string.Equals(pair.Key, "prompt", StringComparison.OrdinalIgnoreCase)) continue;
            var value = FormatValue(pair.Value);
            if (string.IsNullOrWhiteSpace(value)) continue;
            var label = ParameterLabels.TryGetValue(pair.Key, out var zh) ? zh : pair.Key;
            list.Add(new HistoryParameterViewModel(label, value));
        }
        Parameters = list;
    }

    private static string FormatValue(object? value)
    {
        switch (value)
        {
            case null:
                return string.Empty;
            case JsonElement je:
                return je.ValueKind switch
                {
                    JsonValueKind.String => je.GetString() ?? string.Empty,
                    JsonValueKind.Number => je.ToString(),
                    JsonValueKind.True => "是",
                    JsonValueKind.False => "否",
                    JsonValueKind.Array => string.Join("，", je.EnumerateArray().Select(x => x.ToString())),
                    JsonValueKind.Null => string.Empty,
                    _ => je.GetRawText()
                };
            case bool b:
                return b ? "是" : "否";
            default:
                return value.ToString() ?? string.Empty;
        }
    }
}

/// <summary>
/// 本次会话的生成历史（标题栏时钟按钮展开的面板）。
/// 仅记录本次运行期间生成的作品；清空或退出应用后记录消失，但图库中的本地文件始终保留。
/// </summary>
public sealed class HistoryViewModel : ViewModelBase
{
    private readonly AppServices _services;
    private readonly Action<string> _navigate;
    private readonly DispatcherTimer _copyTimer;
    private readonly Dictionary<string, HistoryThumbViewModel> _thumbCache = new(StringComparer.Ordinal);
    private bool _panelOpen;
    private bool _dirty = true;
    private bool _refreshing;
    private bool _refreshPending;

    public ObservableCollection<HistoryThumbViewModel> Items { get; } = new();

    private HistoryThumbViewModel? _selected;
    public HistoryThumbViewModel? Selected
    {
        get => _selected;
        set
        {
            if (!SetProperty(ref _selected, value)) return;
            FullImage = null;
            CopyFeedback = string.Empty;
            (OpenViewerCommand as RelayCommand)?.RaiseCanExecuteChanged();
            OnPropertyChanged(nameof(HasSelection));
        }
    }

    public bool HasSelection => _selected is not null;

    private BitmapImage? _preview;
    /// <summary>详情区展示的图片（完整图加载完成前先用缩略图占位）。</summary>
    public BitmapImage? Preview
    {
        get => _preview;
        private set => SetProperty(ref _preview, value);
    }

    private BitmapImage? _fullImage;
    /// <summary>当前选中记录的高分辨率图像，供全屏查看使用。</summary>
    public BitmapImage? FullImage
    {
        get => _fullImage;
        private set => SetProperty(ref _fullImage, value);
    }

    private bool _hasEntries;
    public bool HasEntries
    {
        get => _hasEntries;
        private set
        {
            if (!SetProperty(ref _hasEntries, value)) return;
            OnPropertyChanged(nameof(IsEmpty));
        }
    }

    public bool IsEmpty => !_hasEntries;
    public string CountText => $"{Items.Count} 条";

    private string _copyFeedback = string.Empty;
    public string CopyFeedback
    {
        get => _copyFeedback;
        private set => SetProperty(ref _copyFeedback, value);
    }

    public ICommand ClearCommand { get; }
    public ICommand CopyPromptCommand { get; }
    public ICommand DeleteItemCommand { get; }
    public ICommand OpenViewerCommand { get; }
    public ICommand OpenGalleryCommand { get; }

    public HistoryViewModel(AppServices services, Action<string> navigate)
    {
        _services = services;
        _navigate = navigate;
        _copyTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
        _copyTimer.Tick += (_, _) =>
        {
            _copyTimer.Stop();
            CopyFeedback = string.Empty;
        };

        ClearCommand = new RelayCommand(_ =>
        {
            if (!Confirm($"确定清空本次会话的 {Items.Count} 条历史记录吗？\n图库中的本地图片会保留，不受影响。", "清空历史")) return;
            _services.History.Clear();
        }, _ => Items.Count > 0);
        CopyPromptCommand = new RelayCommand(_ => CopyPrompt(), _ => Selected is not null);
        DeleteItemCommand = new RelayCommand(param => DeleteItem(param as HistoryThumbViewModel));
        OpenViewerCommand = new RelayCommand(o => OpenViewer(o as HistoryThumbViewModel ?? Selected), _ => Selected is not null);
        OpenGalleryCommand = new RelayCommand(_ => _navigate("__gallery"));

        _services.History.EntriesChanged += (_, _) => OnEntriesChanged();
    }

    /// <summary>标题栏历史浮层展开/收起时调用：只在可见时刷新，收起期间仅标记脏状态。</summary>
    public void SetPanelOpen(bool open)
    {
        if (_panelOpen == open)
        {
            if (open && _dirty) ScheduleRefresh();
            return;
        }
        _panelOpen = open;
        if (open)
        {
            _dirty = true;
            ScheduleRefresh();
        }
    }

    private void OnEntriesChanged()
    {
        _dirty = true;
        if (!_panelOpen) return;
        var dispatcher = Application.Current?.Dispatcher;
        if (dispatcher is null || dispatcher.HasShutdownStarted || dispatcher.HasShutdownFinished) return;
        if (dispatcher.CheckAccess()) ScheduleRefresh();
        else dispatcher.BeginInvoke(new Action(ScheduleRefresh));
    }

    private void ScheduleRefresh()
    {
        if (!_panelOpen) return;
        var dispatcher = Application.Current?.Dispatcher;
        if (dispatcher is null || dispatcher.HasShutdownStarted || dispatcher.HasShutdownFinished) return;
        if (!dispatcher.CheckAccess())
        {
            dispatcher.BeginInvoke(new Action(ScheduleRefresh));
            return;
        }
        if (_refreshing)
        {
            _refreshPending = true;
            return;
        }
        _ = RefreshAsync();
    }

    private static bool Confirm(string message, string title) =>
        Views.ConfirmDialog.Show(title, message, "清空", "取消");

    private void DeleteItem(HistoryThumbViewModel? item)
    {
        if (item is null) return;
        if (!Views.ConfirmDialog.Show("移除记录",
                "仅从本次会话历史中移除这条记录，\n图库中的本地图片文件会保留。", "移除", "取消")) return;
        _services.History.Remove(item.Entry.Id);
    }

    private async Task RefreshAsync()
    {
        _refreshing = true;
        try
        {
            do
            {
                _refreshPending = false;
                var entries = _services.History.Entries;

                // 只解码本次会话新增的条目；缩略图按条目 Id 缓存，避免每次生成都重新读取并解码全部历史图。
                var missing = entries.Where(e => !_thumbCache.ContainsKey(e.Id)).ToList();
                if (missing.Count > 0)
                {
                    var decoded = await Task.Run(async () =>
                    {
                        var list = new List<HistoryThumbViewModel>(missing.Count);
                        foreach (var entry in missing)
                        {
                            var bytes = await _services.History.GetImageAsync(entry).ConfigureAwait(false);
                            var size = ImageLoader.GetPixelSize(bytes);
                            list.Add(new HistoryThumbViewModel(entry, ImageLoader.FromBytes(bytes, 320), size.Width, size.Height));
                        }
                        return list;
                    });

                    foreach (var thumb in decoded)
                        _thumbCache[thumb.Entry.Id] = thumb;
                }

                var dispatcher = Application.Current?.Dispatcher;
                if (dispatcher is null || dispatcher.HasShutdownStarted || dispatcher.HasShutdownFinished) return;

                // 清掉已被移除记录的缓存，控制长时间运行时的内存占用。
                if (_thumbCache.Count > entries.Count)
                {
                    var alive = new HashSet<string>(entries.Select(e => e.Id), StringComparer.Ordinal);
                    foreach (var id in _thumbCache.Keys.Where(id => !alive.Contains(id)).ToList())
                        _thumbCache.Remove(id);
                }

                var previousId = Selected?.Entry.Id;
                Items.Clear();
                foreach (var entry in entries)
                {
                    if (_thumbCache.TryGetValue(entry.Id, out var thumb)) Items.Add(thumb);
                }
                HasEntries = Items.Count > 0;
                OnPropertyChanged(nameof(CountText));
                Selected = Items.FirstOrDefault(t => t.Entry.Id == previousId) ?? Items.FirstOrDefault();
                (ClearCommand as RelayCommand)?.RaiseCanExecuteChanged();
            }
            while (_refreshPending && _panelOpen);
        }
        finally
        {
            _refreshing = false;
            if (_refreshPending && _panelOpen) ScheduleRefresh();
        }
    }

    private void CopyPrompt()
    {
        var prompt = Selected?.Entry.Prompt;
        if (string.IsNullOrWhiteSpace(prompt))
        {
            ShowCopyFeedback("没有提示词可复制");
            return;
        }
        try
        {
            Clipboard.SetText(prompt);
            ShowCopyFeedback("已复制提示词");
        }
        catch
        {
            ShowCopyFeedback("复制失败，剪贴板被占用");
        }
    }

    private void ShowCopyFeedback(string message)
    {
        CopyFeedback = message;
        _copyTimer.Stop();
        _copyTimer.Start();
    }

    /// <summary>打开全屏大图查看器；不传 item 时打开当前选中记录。</summary>
    public void OpenViewer(HistoryThumbViewModel? item = null)
    {
        var target = item ?? Selected;
        if (target is null) return;
        _ = OpenViewerAsync(target);
    }

    private async Task OpenViewerAsync(HistoryThumbViewModel target)
    {
        var image = ReferenceEquals(target, Selected) && FullImage is not null
            ? FullImage
            : await LoadFullAsync(target);
        if (image is null) return;
        Application.Current?.Dispatcher.Invoke(() =>
        {
            Views.ImageViewerWindow.Show(Application.Current?.MainWindow, image, target.TimeText);
        });
    }

    private async Task<BitmapImage?> LoadFullAsync(HistoryThumbViewModel item)
    {
        try
        {
            var bytes = await _services.History.GetImageAsync(item.Entry).ConfigureAwait(false);
            if (bytes is null) return null;
            return await Task.Run(() => ImageLoader.FromBytes(bytes)).ConfigureAwait(false);
        }
        catch
        {
            return null;
        }
    }
}
