// ============================================================================
//  Lambee Art · 羊仔本地 AI 创作台
//  Copyright (c) 2026 Cooku Black (https://github.com/CookuBlack). All rights reserved.
//  Licensed under the Lambee Art Source-Available License 1.0 — output commercial use allowed; software resale prohibited.
//  Author fingerprint: LA-5E80-72C0-B102  ·  CookuBlack  ·  Lambee Art
// ============================================================================
using System.Collections.ObjectModel;
using System.Text;
using System.Windows.Media.Imaging;
using SheepComfy.App.Services;
using SheepComfy.Core.Models;
using SheepComfy.Core.Services;

namespace SheepComfy.App.ViewModels;

/// <summary>图库列表中的一张图片：暴露界面模板所需的派生信息与异步加载的缩略图。</summary>
public sealed class GalleryPosterViewModel : GalleryTileViewModel
{
    public const int MaxTagCount = 16;
    public const int MaxTagLength = 20;

    private GalleryItem _item;
    private BitmapImage? _thumbnail;
    private bool _isThumbQueued;
    private bool _isBatchSelected;

    public GalleryPosterViewModel(GalleryItem item)
    {
        _item = item;
        item.Tags ??= new List<string>();
        SyncTags(item.Tags);
    }

    public GalleryItem Item => _item;

    /// <summary>当前图片的标签集合，供右侧详情栏直接绑定；新增 / 删除后立即同步到条目与标签索引。</summary>
    public ObservableCollection<string> Tags { get; } = new();
    public bool HasTags => Tags.Count > 0;

    /// <summary>缩略图解码完成后由视图模型在 UI 线程回填。</summary>
    public BitmapImage? Thumbnail
    {
        get => _thumbnail;
        set
        {
            if (SetProperty(ref _thumbnail, value))
                OnPropertyChanged(nameof(HasThumbnail));
        }
    }

    public bool HasThumbnail => _thumbnail is not null;

    /// <summary>批量管理模式下该图片是否被勾选。</summary>
    public bool IsBatchSelected
    {
        get => _isBatchSelected;
        set => SetProperty(ref _isBatchSelected, value);
    }

    /// <summary>是否已排入缩略图解码队列（避免重复入队）。</summary>
    internal bool IsThumbQueued
    {
        get => _isThumbQueued;
        set => _isThumbQueued = value;
    }

    /// <summary>最近一次入队所属的扫描纪元；切换来源 / 文件夹后旧任务会被快速跳过。</summary>
    internal int ThumbEpoch { get; set; } = -1;

    /// <summary>图库重新加载后同步最新元信息，并刷新所有派生字段绑定。</summary>
    internal void UpdateItem(GalleryItem item)
    {
        item.Tags ??= new List<string>();
        if (ReferenceEquals(_item, item))
        {
            SyncTags(item.Tags);
            return;
        }
        _item = item;
        SyncTags(item.Tags);
        OnPropertyChanged(string.Empty);
    }

    /// <summary>添加一个标签；重复、空标签或达到上限时返回 false。</summary>
    public bool AddTag(string tag)
    {
        var clean = NormalizeTag(tag);
        if (clean.Length == 0 || Tags.Count >= MaxTagCount) return false;
        if (Tags.Any(t => string.Equals(t, clean, StringComparison.OrdinalIgnoreCase))) return false;
        Tags.Add(clean);
        if (!_item.Tags.Any(t => string.Equals(t, clean, StringComparison.OrdinalIgnoreCase)))
            _item.Tags.Add(clean);
        OnPropertyChanged(nameof(HasTags));
        return true;
    }

    public bool RemoveTag(string tag)
    {
        var index = -1;
        for (var i = 0; i < Tags.Count; i++)
        {
            if (!string.Equals(Tags[i], tag, StringComparison.OrdinalIgnoreCase)) continue;
            index = i;
            break;
        }
        if (index < 0) return false;
        var removed = Tags[index];
        Tags.RemoveAt(index);
        _item.Tags.RemoveAll(t => string.Equals(t, removed, StringComparison.OrdinalIgnoreCase));
        OnPropertyChanged(nameof(HasTags));
        return true;
    }

    public static string NormalizeTag(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return string.Empty;
        var clean = raw.Trim();
        // 去掉标签里会干扰展示的换行与连续空格
        clean = string.Join(" ", clean.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        return clean.Length > MaxTagLength ? clean[..MaxTagLength] : clean;
    }

    private void SyncTags(IEnumerable<string>? source)
    {
        var desired = (source ?? Enumerable.Empty<string>())
            .Select(NormalizeTag)
            .Where(t => t.Length > 0)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Take(MaxTagCount)
            .ToList();
        if (desired.Count == Tags.Count && desired.SequenceEqual(Tags, StringComparer.OrdinalIgnoreCase)) return;
        Tags.Clear();
        foreach (var tag in desired) Tags.Add(tag);
        OnPropertyChanged(nameof(HasTags));
    }

    public string Key => _item.Key;
    public string FileName => _item.FileName;
    public string PromptText => string.IsNullOrWhiteSpace(_item.Prompt) ? Loc.T("无提示词") : _item.Prompt.Trim();

    /// <summary>悬停遮罩用的极简提示：把换行与连续空白压成一行，并截短到约 26 个字。</summary>
    public string PromptPreviewText
    {
        get
        {
            var raw = _item.Prompt;
            if (string.IsNullOrWhiteSpace(raw)) return Loc.T("无提示词");
            var sb = new StringBuilder(36);
            var pendingSpace = false;
            const int limit = 26;
            foreach (var ch in raw.Trim())
            {
                if (char.IsWhiteSpace(ch))
                {
                    pendingSpace = sb.Length > 0;
                    continue;
                }
                if (pendingSpace)
                {
                    if (sb.Length >= limit) break;
                    sb.Append(' ');
                    pendingSpace = false;
                }
                if (sb.Length >= limit)
                {
                    sb.Append('…');
                    break;
                }
                sb.Append(ch);
            }
            return sb.Length == 0 ? Loc.T("无提示词") : sb.ToString();
        }
    }
    public string PluginName => string.IsNullOrWhiteSpace(_item.DisplayPlugin) ? Loc.T("本地图片") : _item.DisplayPlugin;
    public string ModeText => Loc.T(string.IsNullOrWhiteSpace(_item.Mode) ? "生成作品" : _item.Mode);
    public string CreatedAtText => _item.CreatedAt.ToString("yyyy-MM-dd HH:mm");
    public string TimeText => _item.CreatedAt.ToString("yyyy-MM-dd HH:mm");

    public string ResolutionText => _item.Width > 0 && _item.Height > 0
        ? $"{_item.Width} × {_item.Height} px"
        : "—";

    public string DurationText => _item.DurationSeconds > 0
        ? Loc.F("{0:F1} 秒", _item.DurationSeconds)
        : "—";

    public void RefreshLocalizedText()
    {
        OnPropertyChanged(nameof(PromptText));
        OnPropertyChanged(nameof(PluginName));
        OnPropertyChanged(nameof(ModeText));
        OnPropertyChanged(nameof(DurationText));
    }

    public string FileSizeText => _item.SizeBytes switch
    {
        <= 0 => "—",
        < 1024 => $"{_item.SizeBytes} B",
        < 1024 * 1024 => $"{_item.SizeBytes / 1024.0:0} KB",
        _ => $"{_item.SizeBytes / 1024.0 / 1024.0:0.0} MB"
    };

    /// <summary>宽高比（限制在合理范围，避免极端长图撑坏瀑布流列高）。</summary>
    public double AspectRatio => _item.Width > 0 && _item.Height > 0
        ? Math.Clamp((double)_item.Width / _item.Height, 0.28, 4.0)
        : 1.0;

    /// <summary>详情预览实际宽高比（限制极端值，避免容器过高或过扁）。</summary>
    public double PreviewAspectRatio => _item.Width > 0 && _item.Height > 0
        ? Math.Clamp((double)_item.Width / _item.Height, 0.38, 3.2)
        : 1.33;

    /// <summary>搜索匹配：提示词 / 标签 / 文件名 / 插件名 / 模式 / 分辨率。</summary>
    public bool Matches(string keyword) =>
        Contains(_item.Prompt, keyword)
        || Contains(_item.FileName, keyword)
        || Contains(_item.PluginName, keyword)
        || Contains(_item.PluginId, keyword)
        || Contains(_item.Mode, keyword)
        || _item.Tags.Any(t => Contains(t, keyword))
        || Contains(ResolutionText, keyword);

    private static bool Contains(string? source, string keyword) =>
        !string.IsNullOrEmpty(source) && source.Contains(keyword, StringComparison.OrdinalIgnoreCase);
}
