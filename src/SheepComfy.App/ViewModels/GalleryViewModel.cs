// ============================================================================
//  Lambee Art · 羊仔本地 AI 创作台
//  Copyright (c) 2026 Cooku Black (https://github.com/CookuBlack). All rights reserved.
//  Licensed under the Lambee Art Source-Available License 1.0 — output commercial use allowed; software resale prohibited.
//  Author fingerprint: LA-0A6B-23FE-9C3E  ·  CookuBlack  ·  Lambee Art
// ============================================================================
using System.Collections.Concurrent;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Microsoft.Win32;
using SheepComfy.App.Services;
using SheepComfy.Core.Models;
using SheepComfy.Core.Services;

namespace SheepComfy.App.ViewModels;

/// <summary>
/// 图库页视图模型：浏览本地持久化的生成图片与外部文件夹来源。
/// 支持多个图片来源切换、子文件夹卡片 / 完全展开两种模式、瀑布流 / 网格 / 流式布局，
/// 最新 / 最早 / 随机排序，关键词与插件 / 模式筛选，以及导入、删除、查看大图与送入对比。
/// </summary>
public sealed class GalleryViewModel : ViewModelBase
{
    private const string AllPlugins = "全部插件";
    private const string AllModes = "全部模式";
    private const int ThumbDecodeWidth = 420;
    private const int ThumbCacheLimit = 240;
    private const int ThumbDecodeWorkers = 3;
    private const int PreviewDecodeWidth = 800;
    private const int FolderCoverDecodeWidth = 320;
    private const int PreviewCacheLimit = 10;
    private const double MinImageSizeValue = 10;
    private const double MaxImageSizeValue = 120;
    private const double DefaultImageSizeValue = 55;

    private readonly AppServices _services;
    private readonly Action<string> _navigate;
    private readonly Action<string> _toast;
    private readonly ImageCompareViewModel _compare;
    private readonly GalleryFolderScanner _scanner = new();

    private readonly ConcurrentQueue<ThumbJob> _decodeQueue = new();
    private readonly ConcurrentQueue<GalleryFolderViewModel> _coverQueue = new();
    private readonly Dictionary<string, GalleryPosterViewModel> _posters = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, GalleryFolderViewModel> _folderCache = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, BitmapImage> _previewCache = new(StringComparer.OrdinalIgnoreCase);
    private readonly Queue<string> _previewCacheOrder = new();
    private readonly Dictionary<string, BitmapImage> _thumbCache = new(StringComparer.OrdinalIgnoreCase);
    private readonly Queue<string> _thumbCacheOrder = new();
    private readonly ColorFeatureIndex _colorIndex;
    private readonly ConcurrentDictionary<string, ImageColorFeature> _colorFeatureByKey = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, byte> _colorFailedKeys = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, List<string>> _tagsByKey = new(StringComparer.OrdinalIgnoreCase);
    private bool _tagsLoaded;
    private int _colorMatchCount;
    private int _decodeWorkerRunning;
    private int _thumbEpoch;
    private int _coverWorkerRunning;
    private CancellationTokenSource? _colorCts;
    private int _colorVersion;
    private readonly record struct ThumbJob(GalleryPosterViewModel Poster, int Epoch);

    // 当前文件夹快照
    private List<GalleryItem> _all = new();
    private List<GallerySubfolderInfo> _folders = new();
    private bool _snapshotValid;
    private bool _snapshotExists;
    private bool _snapshotRecursive;
    private string _snapshotFolder = string.Empty;
    private string _snapshotSourcePath = string.Empty;
    private CancellationTokenSource? _scanCts;
    private int _scanVersion;
    private int _filterOptionsVersion = 1;
    private int _syncedFilterOptionsVersion = -1;
    private bool _isScanning;

    private Dictionary<string, int> _randomRank = new(StringComparer.OrdinalIgnoreCase);
    private int _previewToken;
    private CancellationTokenSource? _previewCts;
    private int _reloadQueued;
    private bool _active;
    private bool _dirty = true;
    private bool _suppressReload;
    /// <summary>当前正在做本地增量删除时，抑制 Gallery / Recycle 的全局重载通知，由删除流程自己精准更新列表。</summary>
    private bool _suppressLocalChangeEvents;
    private readonly DispatcherTimer _searchTimer;
    private readonly DispatcherTimer _settingsSaveTimer;
    private readonly DispatcherTimer _copyTimer;
    private readonly HashSet<string> _batchSelectedKeys = new(StringComparer.OrdinalIgnoreCase);
    private bool _isBatchMode;
    private string? _preBatchSelectedKey;

    public GalleryTileCollection Items { get; } = new();
    public ObservableCollection<string> PluginFilters { get; } = new();
    public ObservableCollection<string> ModeFilters { get; } = new();
    public ObservableCollection<ColorSwatchViewModel> PresetSwatches { get; } = new();

    // ===== 图片来源（内置图库 + 多个外部文件夹） =====

    public ObservableCollection<GallerySourceItem> Sources { get; } = new();
    public ObservableCollection<GalleryBreadcrumbItem> Breadcrumbs { get; } = new();

    private GallerySourceItem? _selectedSource;
    public GallerySourceItem? SelectedSource
    {
        get => _selectedSource;
        set
        {
            if (value is null || ReferenceEquals(_selectedSource, value)) return;
            _selectedSource = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(CanRemoveSource));
            OnPropertyChanged(nameof(DirectoryPath));
            (RemoveFolderCommand as RelayCommand)?.RaiseCanExecuteChanged();

            // 切换来源时清空搜索与筛选，直接展示新来源
            ResetFiltersSilently();
            _currentFolder = value.Path;
            BuildBreadcrumbs();
            QueueSettingsSave();

            _snapshotValid = false;
            _dirty = true;
            if (_active) ReloadScope(force: true);
        }
    }

    public bool CanRemoveSource => _selectedSource is { IsExternal: true, IsPinned: false };

    private bool _includeSubfolders;
    /// <summary>是否完全展开子文件夹：开启后平铺显示当前文件夹及全部子文件夹中的图片；关闭时子文件夹显示为文件夹卡片。</summary>
    public bool IncludeSubfolders
    {
        get => _includeSubfolders;
        set
        {
            if (!SetProperty(ref _includeSubfolders, value)) return;
            OnPropertyChanged(nameof(SubfolderModeText));
            OnPropertyChanged(nameof(SubfolderToggleTooltip));
            QueueSettingsSave();
            _snapshotValid = false;
            _dirty = true;
            if (_active) ReloadScope(force: true);
        }
    }

    public string SubfolderModeText => Loc.T(_includeSubfolders ? "全部展开" : "仅当前文件夹");

    public string SubfolderToggleTooltip => Loc.T(_includeSubfolders
        ? "当前已完全展开子文件夹中的全部图片 · 点击切换为只看当前文件夹（子文件夹显示为卡片）"
        : "当前只展示当前文件夹的图片，子文件夹以一沓图片的卡片呈现 · 点击完全展开全部子文件夹");

    private string _currentFolder = string.Empty;
    public string DirectoryPath => string.IsNullOrEmpty(_currentFolder)
        ? _services.Gallery.Directory
        : _currentFolder;

    public bool CanGoUp => _selectedSource is not null
        && !string.Equals(Path.TrimEndingDirectorySeparator(_currentFolder),
            Path.TrimEndingDirectorySeparator(_selectedSource.Path), StringComparison.OrdinalIgnoreCase);

    public bool ShowBreadcrumb => Breadcrumbs.Count > 1;

    // ===== 搜索与筛选 =====

    private string _searchText = string.Empty;
    public string SearchText
    {
        get => _searchText;
        set
        {
            if (!SetProperty(ref _searchText, value ?? string.Empty)) return;
            OnPropertyChanged(nameof(IsSearchEmpty));
            // 输入时防抖：避免每敲一个字就重建/重扫
            _searchTimer.Stop();
            _searchTimer.Start();
        }
    }

    public bool IsSearchEmpty => string.IsNullOrEmpty(_searchText);

    private string _selectedPluginFilter = AllPlugins;
    public string SelectedPluginFilter
    {
        get => _selectedPluginFilter;
        set
        {
            var target = string.IsNullOrEmpty(value) ? AllPlugins : value;
            if (!SetProperty(ref _selectedPluginFilter, target)) return;
            RaiseExtraFilterChanged();
            OnPropertyChanged(nameof(HasActiveFilter));
            (ClearFiltersCommand as RelayCommand)?.RaiseCanExecuteChanged();
            OnViewInputsChanged();
        }
    }

    private string _selectedModeFilter = AllModes;
    public string SelectedModeFilter
    {
        get => _selectedModeFilter;
        set
        {
            var target = string.IsNullOrEmpty(value) ? AllModes : value;
            if (!SetProperty(ref _selectedModeFilter, target)) return;
            RaiseExtraFilterChanged();
            OnPropertyChanged(nameof(HasActiveFilter));
            (ClearFiltersCommand as RelayCommand)?.RaiseCanExecuteChanged();
            OnViewInputsChanged();
        }
    }

    public bool HasActiveFilter =>
        IsSearchEmpty == false
        || SelectedPluginFilter != AllPlugins
        || SelectedModeFilter != AllModes
        || FileNameFilter.Trim().Length > 0
        || HasDateFilter
        || HasColorFilter;

    // ===== 筛选面板：文件名 / 日期范围 / 色块 =====

    private string _fileNameFilter = string.Empty;
    /// <summary>按文件名筛选（不区分大小写，包含匹配）。</summary>
    public string FileNameFilter
    {
        get => _fileNameFilter;
        set
        {
            if (!SetProperty(ref _fileNameFilter, value ?? string.Empty)) return;
            OnPropertyChanged(nameof(HasFileNameFilter));
            RaiseExtraFilterChanged();
            _searchTimer.Stop();
            _searchTimer.Start();
        }
    }

    private string _dateFromText = string.Empty;
    public string DateFromText
    {
        get => _dateFromText;
        set
        {
            if (!SetProperty(ref _dateFromText, value ?? string.Empty)) return;
            if (_batchingDateFilter) { OnPropertyChanged(nameof(HasDateFilter)); OnPropertyChanged(nameof(DateFilterInvalid)); OnPropertyChanged(nameof(DateFilterError)); }
            else OnDateFilterTextChanged();
        }
    }

    private string _dateToText = string.Empty;
    public string DateToText
    {
        get => _dateToText;
        set
        {
            if (!SetProperty(ref _dateToText, value ?? string.Empty)) return;
            if (_batchingDateFilter) { OnPropertyChanged(nameof(HasDateFilter)); OnPropertyChanged(nameof(DateFilterInvalid)); OnPropertyChanged(nameof(DateFilterError)); }
            else OnDateFilterTextChanged();
        }
    }

    static readonly string[] DateFormats =
    {
        "yyyy-MM-dd", "yyyy-M-d", "yyyy/MM/dd", "yyyy/M/d", "yyyy.MM.dd", "yyyy.M.d", "yyyyMMdd"
    };

    private static bool TryParseFilterDate(string? text, out DateTime? date)
    {
        date = null;
        if (string.IsNullOrWhiteSpace(text)) return true;
        if (DateTime.TryParseExact(text.Trim(), DateFormats, CultureInfo.InvariantCulture,
                DateTimeStyles.None, out var parsed))
        {
            date = parsed.Date;
            return true;
        }
        return false;
    }

    public bool HasDateFilter
    {
        get
        {
            TryParseFilterDate(_dateFromText, out var from);
            TryParseFilterDate(_dateToText, out var to);
            return from.HasValue || to.HasValue;
        }
    }

    public bool DateFilterInvalid =>
        (!string.IsNullOrWhiteSpace(_dateFromText) && !TryParseFilterDate(_dateFromText, out _))
        || (!string.IsNullOrWhiteSpace(_dateToText) && !TryParseFilterDate(_dateToText, out _));

    public string DateFilterError => DateFilterInvalid ? Loc.T("日期格式请用 yyyy-MM-dd，例如 2026-12-25") : string.Empty;

    private void OnDateFilterTextChanged()
    {
        OnPropertyChanged(nameof(HasDateFilter));
        OnPropertyChanged(nameof(DateFilterInvalid));
        OnPropertyChanged(nameof(DateFilterError));
        RaiseExtraFilterChanged();
        OnPropertyChanged(nameof(HasActiveFilter));
        (ClearFiltersCommand as RelayCommand)?.RaiseCanExecuteChanged();
        OnViewInputsChanged();
    }

    private (DateTime? From, DateTime? To) GetDateRange()
    {
        TryParseFilterDate(_dateFromText, out var from);
        TryParseFilterDate(_dateToText, out var to);
        return (from, to);
    }

    // ===== 色块筛选（独立色彩特征算法） =====

    private ColorSwatchViewModel? _selectedSwatch;
    public ColorSwatchViewModel? SelectedSwatch => _selectedSwatch;

    private string _selectedColorHex = string.Empty;
    public string SelectedColorHex => _selectedColorHex;

    private Brush _selectedColorBrush = Brushes.Transparent;
    public Brush SelectedColorBrush => _selectedColorBrush;

    private (double L, double A, double B)? _activeColorLab;
    public bool HasColorFilter => _activeColorLab.HasValue;

    private string _customColorHex = string.Empty;
    public string CustomColorHex
    {
        get => _customColorHex;
        set => SetProperty(ref _customColorHex, value ?? string.Empty);
    }

    private double _colorTolerance = 26;
    private bool _batchingDateFilter;
    /// <summary>色块相近阈值（CIE76 ΔE）：只用于统计并标识“相近”数量；列表始终按颜色相似度从高到低排序，不会筛成空结果。</summary>
    public double ColorTolerance
    {
        get => _colorTolerance;
        set
        {
            var clamped = Math.Clamp(double.IsNaN(value) ? 26 : value, 8, 45);
            if (Math.Abs(clamped - _colorTolerance) < 0.01) return;
            _colorTolerance = clamped;
            OnPropertyChanged();
            OnPropertyChanged(nameof(ColorToleranceText));
            RecalculateColorMatches();
        }
    }

    public string ColorToleranceText => $"{_colorTolerance:0} ΔE";

    private bool _isColorAnalyzing;
    public bool IsColorAnalyzing
    {
        get => _isColorAnalyzing;
        private set
        {
            if (!SetProperty(ref _isColorAnalyzing, value)) return;
            OnPropertyChanged(nameof(CountText));
        }
    }

    private string _colorAnalysisText = string.Empty;
    public string ColorAnalysisText
    {
        get => _colorAnalysisText;
        private set => SetProperty(ref _colorAnalysisText, value);
    }

    public bool HasFileNameFilter => !string.IsNullOrWhiteSpace(_fileNameFilter);
    public int ExtraFilterCount =>
        (SelectedPluginFilter != AllPlugins ? 1 : 0)
        + (SelectedModeFilter != AllModes ? 1 : 0)
        + (FileNameFilter.Trim().Length > 0 ? 1 : 0)
        + (HasDateFilter ? 1 : 0)
        + (HasColorFilter ? 1 : 0);

    public bool HasExtraFilters => ExtraFilterCount > 0;
    public string FilterBadgeText => ExtraFilterCount > 99 ? "99+" : ExtraFilterCount.ToString();

    private void RaiseExtraFilterChanged()
    {
        OnPropertyChanged(nameof(ExtraFilterCount));
        OnPropertyChanged(nameof(HasExtraFilters));
        OnPropertyChanged(nameof(FilterBadgeText));
    }

    // ===== 布局与排序 =====

    private string _layoutMode = "Masonry";
    /// <summary>布局模式：Masonry（瀑布流）/ Grid（网格）/ Flow（流式）/ Canvas（无限画布）。</summary>
    public string LayoutMode
    {
        get => _layoutMode;
        set
        {
            if (!SetProperty(ref _layoutMode, value)) return;
            OnPropertyChanged(nameof(IsMasonry));
            OnPropertyChanged(nameof(IsGrid));
            OnPropertyChanged(nameof(IsFlow));
            OnPropertyChanged(nameof(IsCanvas));
            OnPropertyChanged(nameof(CardImageStretch));
            OnPropertyChanged(nameof(CardMinHeight));
            OnPropertyChanged(nameof(CardMaxHeight));
            if (IsCanvas && _isBatchMode) ExitBatchMode(restoreSelection: false);
            // 画布模式不显示文件夹卡片，切换时重新构建当前列表
            RebuildView();
            OnPropertyChanged(nameof(ShowListBox));
            OnPropertyChanged(nameof(ShowCanvas));
        }
    }

    /// <summary>三种布局共用同一张卡片模板，只通过这几个属性调整显示方式与高度范围，避免切换布局时重建容器。</summary>
    public Stretch CardImageStretch => _layoutMode == "Flow" ? Stretch.Uniform : Stretch.UniformToFill;
    public double CardMinHeight => _layoutMode switch { "Flow" => 200, "Grid" => 0, _ => 120 };
    public double CardMaxHeight => _layoutMode switch { "Flow" => 960, "Grid" => 100000, _ => 460 };

    public bool IsMasonry
    {
        get => _layoutMode == "Masonry";
        set { if (value) LayoutMode = "Masonry"; }
    }

    public bool IsGrid
    {
        get => _layoutMode == "Grid";
        set { if (value) LayoutMode = "Grid"; }
    }

    public bool IsFlow
    {
        get => _layoutMode == "Flow";
        set { if (value) LayoutMode = "Flow"; }
    }

    /// <summary>无限画布模式：图片按瀑布流周期平铺，可 360° 拖动平移、滚轮缩放。</summary>
    public bool IsCanvas
    {
        get => _layoutMode == "Canvas";
        set { if (value) LayoutMode = "Canvas"; }
    }

    /// <summary>常规列表（瀑布流 / 网格 / 流式）是否可见。</summary>
    public bool ShowListBox => HasItems && !IsCanvas;
    /// <summary>无限画布是否可见。</summary>
    public bool ShowCanvas => HasItems && IsCanvas;

    private string _sortMode = "Newest";
    /// <summary>排序模式：Newest / Oldest / Random。</summary>
    public string SortMode
    {
        get => _sortMode;
        set
        {
            if (!SetProperty(ref _sortMode, value)) return;
            OnPropertyChanged(nameof(IsSortNewest));
            OnPropertyChanged(nameof(IsSortOldest));
            OnPropertyChanged(nameof(IsSortRandom));
            if (value == "Random") Reshuffle();
            RebuildView();
        }
    }

    public bool IsSortNewest
    {
        get => _sortMode == "Newest";
        set { if (value) SortMode = "Newest"; }
    }

    public bool IsSortOldest
    {
        get => _sortMode == "Oldest";
        set { if (value) SortMode = "Oldest"; }
    }

    public bool IsSortRandom
    {
        get => _sortMode == "Random";
        set { if (value) SortMode = "Random"; }
    }

    // ===== 图像大小（越小图片越小、排列越密） =====

    public double MinImageSize => MinImageSizeValue;
    public double MaxImageSize => MaxImageSizeValue;

    private double _imageSize = DefaultImageSizeValue;
    /// <summary>图像大小（30–100）：数值越小图片越小、同屏排列越密；数值越大图片越大、排列越稀疏。</summary>
    public double ImageSize
    {
        get => _imageSize;
        set
        {
            var clamped = Math.Clamp(double.IsNaN(value) ? DefaultImageSizeValue : value, MinImageSizeValue, MaxImageSizeValue);
            if (Math.Abs(clamped - _imageSize) < 0.01) return;
            _imageSize = clamped;
            OnPropertyChanged();
            OnPropertyChanged(nameof(ImageSizeText));
            OnPropertyChanged(nameof(ImageSizeTooltip));
            OnPropertyChanged(nameof(GridMinItemWidth));
            OnPropertyChanged(nameof(MasonryColumnWidth));
            OnPropertyChanged(nameof(FlowMaxWidth));
            QueueSettingsSave();
        }
    }

    public string ImageSizeText => $"{Math.Round(_imageSize):0}%";
    public string ImageSizeTooltip =>
        Loc.F("图像大小 {0}：越小图片越小、排列越密；越大图片越大、排列越疏。\n拖动滑块或 Ctrl + 滚轮调整（{1}%–{2}%）",
            ImageSizeText, Math.Round(MinImageSizeValue), Math.Round(MaxImageSizeValue));

    private double SizeRatio => (_imageSize - MinImageSizeValue) / (MaxImageSizeValue - MinImageSizeValue);

    /// <summary>网格布局的最小卡片宽度：图像大小越大，卡片越宽。</summary>
    public double GridMinItemWidth => 112 + SizeRatio * 198;
    /// <summary>瀑布流布局的期望列宽：图像大小越大，列越宽。</summary>
    public double MasonryColumnWidth => 150 + SizeRatio * 250;
    /// <summary>流式布局的大图最大宽度：图像大小越大，图片越宽。</summary>
    public double FlowMaxWidth => 380 + SizeRatio * 560;

    /// <summary>通过 Ctrl + 滚轮或滑块调整图像大小，自动限制在最小/最大值之间；数值越大图片越大，越小越密。</summary>
    public void AdjustImageSize(double delta)
    {
        if (Math.Abs(delta) < 0.01) return;
        ImageSize = Math.Clamp(_imageSize + delta, MinImageSizeValue, MaxImageSizeValue);
    }

    private bool _isDetailCollapsed;
    /// <summary>右侧详情栏是否收起；收起后列表区自动铺满整个宽度。</summary>
    public bool IsDetailCollapsed
    {
        get => _isDetailCollapsed;
        set
        {
            if (!SetProperty(ref _isDetailCollapsed, value)) return;
            OnPropertyChanged(nameof(IsDetailVisible));
            OnPropertyChanged(nameof(ShowDetailExpandTab));
            QueueSettingsSave();
        }
    }

    public bool IsDetailVisible => HasSelection && !_isDetailCollapsed;
    public bool ShowDetailExpandTab => HasSelection && _isDetailCollapsed;

    // ===== 选中与预览 =====

    private GalleryPosterViewModel? _selected;
    public GalleryPosterViewModel? Selected
    {
        get => _selected;
        set
        {
            if (!SetProperty(ref _selected, value)) return;
            CopyFeedback = string.Empty;
            NewTagText = string.Empty;
            (DeleteCommand as RelayCommand)?.RaiseCanExecuteChanged();
            (OpenViewerCommand as RelayCommand)?.RaiseCanExecuteChanged();
            (CopyPromptCommand as RelayCommand)?.RaiseCanExecuteChanged();
            (CopyPathCommand as RelayCommand)?.RaiseCanExecuteChanged();
            (SendToCompareCommand as RelayCommand)?.RaiseCanExecuteChanged();
            (OpenItemFolderCommand as RelayCommand)?.RaiseCanExecuteChanged();
            OnPropertyChanged(nameof(HasSelection));
            OnPropertyChanged(nameof(IsDetailVisible));
            OnPropertyChanged(nameof(ShowDetailExpandTab));
            _ = LoadPreviewAsync(value);
        }
    }

    public bool HasSelection => _selected is not null;

    // ===== 批量管理 =====

    public bool IsBatchMode => _isBatchMode;
    public int BatchSelectedCount => _batchSelectedKeys.Count;
    public bool HasBatchSelection => _batchSelectedKeys.Count > 0;
    public bool CanBatchDelete => _isBatchMode && _batchSelectedKeys.Count > 0;
    public string BatchSelectionText => Loc.F("已选择 {0} 张", _batchSelectedKeys.Count);
    public string BatchDeleteText => Loc.F("删除所选（{0}）", _batchSelectedKeys.Count);
    public string BatchSelectAllText => Loc.T(BatchAllVisibleSelected ? "取消全选" : "全选当前");
    public string BatchModeButtonText => Loc.T(_isBatchMode ? "完成" : "批量管理");

    private bool BatchAllVisibleSelected
    {
        get
        {
            var visible = Items.OfType<GalleryPosterViewModel>().ToList();
            return visible.Count > 0 && visible.All(p => _batchSelectedKeys.Contains(p.Key));
        }
    }

    private void ToggleBatchMode()
    {
        if (_isBatchMode) ExitBatchMode(restoreSelection: true);
        else EnterBatchMode();
    }

    private void EnterBatchMode()
    {
        if (_isBatchMode) return;
        _isBatchMode = true;
        _preBatchSelectedKey = Selected?.Key;
        _batchSelectedKeys.Clear();
        foreach (var poster in _posters.Values) poster.IsBatchSelected = false;
        Selected = null;
        RaiseBatchStateChanged();
    }

    private void ExitBatchMode(bool restoreSelection)
    {
        if (!_isBatchMode) return;
        _isBatchMode = false;
        _batchSelectedKeys.Clear();
        foreach (var poster in _posters.Values)
            if (poster.IsBatchSelected) poster.IsBatchSelected = false;
        if (restoreSelection && Selected is null)
        {
            var images = Items.OfType<GalleryPosterViewModel>().ToList();
            Selected = _preBatchSelectedKey is not null
                ? images.FirstOrDefault(p => string.Equals(p.Key, _preBatchSelectedKey, StringComparison.OrdinalIgnoreCase)) ?? images.FirstOrDefault()
                : images.FirstOrDefault();
        }
        _preBatchSelectedKey = null;
        RaiseBatchStateChanged();
    }

    /// <summary>批量管理模式下点击卡片：切换勾选状态（由卡片点击事件调用）。</summary>
    public void ToggleBatchSelection(GalleryPosterViewModel? poster)
    {
        if (!_isBatchMode || poster is null) return;
        if (!_batchSelectedKeys.Remove(poster.Key)) _batchSelectedKeys.Add(poster.Key);
        poster.IsBatchSelected = _batchSelectedKeys.Contains(poster.Key);
        RaiseBatchStateChanged();
    }

    private void ToggleBatchSelectAll()
    {
        if (!_isBatchMode) return;
        var visible = Items.OfType<GalleryPosterViewModel>().ToList();
        if (visible.Count == 0) return;
        var selectAll = !visible.All(p => _batchSelectedKeys.Contains(p.Key));
        _batchSelectedKeys.Clear();
        foreach (var poster in _posters.Values) poster.IsBatchSelected = false;
        if (selectAll)
        {
            foreach (var poster in visible)
            {
                _batchSelectedKeys.Add(poster.Key);
                poster.IsBatchSelected = true;
            }
        }
        RaiseBatchStateChanged();
    }

    private void RaiseBatchStateChanged()
    {
        OnPropertyChanged(nameof(IsBatchMode));
        OnPropertyChanged(nameof(BatchSelectedCount));
        OnPropertyChanged(nameof(HasBatchSelection));
        OnPropertyChanged(nameof(CanBatchDelete));
        OnPropertyChanged(nameof(BatchSelectionText));
        OnPropertyChanged(nameof(BatchDeleteText));
        OnPropertyChanged(nameof(BatchSelectAllText));
        OnPropertyChanged(nameof(BatchModeButtonText));
        (ToggleBatchModeCommand as RelayCommand)?.RaiseCanExecuteChanged();
        (BatchSelectAllCommand as RelayCommand)?.RaiseCanExecuteChanged();
        (BatchDeleteCommand as RelayCommand)?.RaiseCanExecuteChanged();
        (ExitBatchModeCommand as RelayCommand)?.RaiseCanExecuteChanged();
    }

    private bool ConfirmBatchDelete(IReadOnlyList<GalleryPosterViewModel> targets)
    {
        var external = targets.Count(p => !p.Item.IsAppGallery);
        var message = external > 0
            ? Loc.F("将选中的 {0} 张图片移入回收站，其中 {1} 张位于外部文件夹（会从原目录移走）。\n可在「设置 › 回收站」中恢复，最长保留 30 天。", targets.Count, external)
            : Loc.F("将选中的 {0} 张图片移入回收站。\n可在「设置 › 回收站」中恢复，最长保留 30 天。", targets.Count);
        return Views.ConfirmDialog.Show(Loc.T("移入回收站"), message, Loc.T("移入回收站"), Loc.T("取消"));
    }

    private void BatchDelete()
    {
        if (!_isBatchMode || _batchSelectedKeys.Count == 0) return;
        var targets = Items.OfType<GalleryPosterViewModel>()
            .Where(p => _batchSelectedKeys.Contains(p.Key))
            .ToList();
        if (targets.Count == 0) return;
        if (!ConfirmBatchDelete(targets)) return;

        var removedKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var failed = 0;
        _suppressLocalChangeEvents = true;
        try
        {
            foreach (var poster in targets)
            {
                bool ok;
                try { ok = _services.Gallery.Remove(poster.Item); }
                catch { ok = false; }
                if (ok)
                {
                    removedKeys.Add(poster.Key);
                    _all.RemoveAll(i => string.Equals(i.Key, poster.Key, StringComparison.OrdinalIgnoreCase));
                    _posters.Remove(poster.Key);
                }
                else
                {
                    failed++;
                }
            }
        }
        finally
        {
            _suppressLocalChangeEvents = false;
        }

        _batchSelectedKeys.Clear();
        foreach (var poster in targets) poster.IsBatchSelected = false;
        if (removedKeys.Count > 0)
        {
            CleanupCaches();
            _dirty = false;
            _isBatchMode = false;
            RaiseBatchStateChanged();
            RebuildView();
            var toast = failed > 0
                ? Loc.F("已将 {0} 张移入回收站，{1} 张失败（文件可能正被占用）", removedKeys.Count, failed)
                : Loc.F("已将 {0} 张图片移入回收站，可在设置中恢复", removedKeys.Count);
            _toast(toast);
        }
        else
        {
            RaiseBatchStateChanged();
            _toast(Loc.T("移入回收站失败：图片文件可能正被占用，请关闭占用程序后重试"));
        }
    }

    private BitmapImage? _preview;
    public BitmapImage? Preview
    {
        get => _preview;
        private set => SetProperty(ref _preview, value);
    }

    private BitmapImage? _fullImage;
    public BitmapImage? FullImage
    {
        get => _fullImage;
        private set => SetProperty(ref _fullImage, value);
    }

    private string _copyFeedback = string.Empty;
    public string CopyFeedback
    {
        get => _copyFeedback;
        private set => SetProperty(ref _copyFeedback, value);
    }

    // ===== 标签编辑 =====

    private string _newTagText = string.Empty;
    public string NewTagText
    {
        get => _newTagText;
        set
        {
            if (!SetProperty(ref _newTagText, value ?? string.Empty)) return;
            OnPropertyChanged(nameof(TagInputHintVisible));
        }
    }

    public bool TagInputHintVisible => string.IsNullOrEmpty(_newTagText);

    // ===== 扫描状态与统计 =====

    public bool IsScanning
    {
        get => _isScanning;
        private set
        {
            if (!SetProperty(ref _isScanning, value)) return;
            OnPropertyChanged(nameof(CountText));
            OnPropertyChanged(nameof(ShowEmptyState));
        }
    }

    public int TotalCount => _all.Count;
    public int ShownCount => Items.OfType<GalleryPosterViewModel>().Count();
    public int ShownFolderCount => Items.OfType<GalleryFolderViewModel>().Count();

    public string CountText
    {
        get
        {
            if (IsScanning && Items.Count == 0) return Loc.T("读取中…");
            string text;
            if (HasColorFilter)
            {
                text = IsColorAnalyzing
                    ? Loc.F("按颜色相似度排序中 · {0} 张", ShownCount)
                    : Loc.F("按颜色相似度排序 · {0} 张（{1} 张相近）", ShownCount, _colorMatchCount);
            }
            else
            {
                text = HasActiveFilter
                    ? Loc.F("{0} / {1} 张", ShownCount, TotalCount)
                    : Loc.F("共 {0} 张", TotalCount);
                if (IsColorAnalyzing) text += " · " + Loc.T("色彩分析中");
            }
            if (ShownFolderCount > 0) text += " · " + Loc.F("{0} 文件夹", ShownFolderCount);
            return text;
        }
    }

    public bool HasItems => Items.Count > 0;
    public bool ShowEmptyState => !HasItems && !IsScanning;
    public bool IsGalleryEmpty => _all.Count == 0 && _folders.Count == 0;
    public bool IsNoMatch => !IsGalleryEmpty && Items.Count == 0;

    public string EmptyTitle => Loc.T(IsGalleryEmpty ? "这里还没有图片" : "没有找到匹配的图片");

    public string EmptyHint
    {
        get
        {
            if (_selectedSource is { Exists: false })
                return Loc.T("文件夹不存在或无法访问，请切换来源或移除该文件夹。");
            if (IsGalleryEmpty)
            {
                if (!_snapshotExists && _snapshotValid)
                    return Loc.T("当前文件夹已不存在，请点击上一级返回。");
                return Loc.T(_includeSubfolders
                    ? "当前文件夹及其子文件夹中没有图片，可以切换来源或导入图片。"
                    : "当前文件夹没有图片，可以展开子文件夹、切换来源或导入图片。");
            }
            return Loc.T("换个关键词，或清除搜索与筛选条件再试试。");
        }
    }

    // ===== 命令 =====

    public ICommand ImportCommand { get; }
    public ICommand SlideshowCommand { get; }
    public ICommand RefreshCommand { get; }
    public ICommand OpenFolderCommand { get; }
    public ICommand AddFolderCommand { get; }
    public ICommand RemoveFolderCommand { get; }
    /// <summary>打开独立的“管理图库文件夹”窗口（添加 / 移除文件夹集中管理）。</summary>
    public ICommand OpenFolderManagerCommand { get; }
    public ICommand ToggleSubfoldersCommand { get; }
    public ICommand DeleteCommand { get; }
    public ICommand OpenViewerCommand { get; }
    public ICommand OpenMiniWindowCommand { get; }
    public ICommand CopyPromptCommand { get; }
    public ICommand CopyPathCommand { get; }
    public ICommand SendToCompareCommand { get; }
    public ICommand OpenItemFolderCommand { get; }
    public ICommand ClearSearchCommand { get; }
    public ICommand ClearFiltersCommand { get; }
    public ICommand ShuffleCommand { get; }
    public ICommand ToggleDetailCommand { get; }
    public ICommand GoUpCommand { get; }
    public ICommand NavigateBreadcrumbCommand { get; }
    public ICommand EnterFolderCommand { get; }
    public ICommand SelectColorCommand { get; }
    public ICommand ClearColorCommand { get; }
    public ICommand ApplyCustomColorCommand { get; }
    public ICommand SetDateRangeCommand { get; }
    public ICommand ClearFileNameFilterCommand { get; }
    public ICommand AddTagCommand { get; }
    public ICommand RemoveTagCommand { get; }
    public ICommand ToggleBatchModeCommand { get; }
    public ICommand BatchSelectAllCommand { get; }
    public ICommand BatchDeleteCommand { get; }
    public ICommand ExitBatchModeCommand { get; }

    public GalleryViewModel(AppServices services, Action<string> navigate, Action<string> toast, ImageCompareViewModel compare)
    {
        _services = services;
        _navigate = navigate;
        _toast = toast;
        _compare = compare;

        var settings = _services.Settings.Current;
        _imageSize = Math.Clamp(settings.GalleryImageSize, MinImageSizeValue, MaxImageSizeValue);
        _isDetailCollapsed = settings.GalleryDetailCollapsed;
        _includeSubfolders = settings.GalleryIncludeSubfolders;

        _settingsSaveTimer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(350) };
        _settingsSaveTimer.Tick += (_, _) => FlushSettings();

        _copyTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
        _copyTimer.Tick += (_, _) =>
        {
            _copyTimer.Stop();
            CopyFeedback = string.Empty;
        };

        _searchTimer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(180) };
        _searchTimer.Tick += (_, _) =>
        {
            _searchTimer.Stop();
            OnViewInputsChanged();
        };

        PluginFilters.Add(AllPlugins);
        ModeFilters.Add(AllModes);
        _colorIndex = new ColorFeatureIndex(_services.Settings.DataRoot);
        BuildPresetSwatches();
        LoadTagStore();

        ImportCommand = new RelayCommand(_ => _ = ImportAsync());
        SlideshowCommand = new RelayCommand(_ => StartSlideshow());
        RefreshCommand = new RelayCommand(_ => RefreshCurrentScope());
        OpenFolderCommand = new RelayCommand(_ => OpenFolder());
        AddFolderCommand = new RelayCommand(_ => AddFolderInteractive());
        RemoveFolderCommand = new RelayCommand(_ => RemoveCurrentFolder(), _ => CanRemoveSource);
        OpenFolderManagerCommand = new RelayCommand(_ => OpenFolderManager());
        ToggleSubfoldersCommand = new RelayCommand(_ => IncludeSubfolders = !IncludeSubfolders);
        DeleteCommand = new RelayCommand(o => Delete(o as GalleryPosterViewModel ?? Selected),
            _ => Selected is not null);
        OpenViewerCommand = new RelayCommand(o => OpenViewer(o as GalleryPosterViewModel ?? Selected),
            _ => Selected is not null);
        OpenMiniWindowCommand = new RelayCommand(o => OpenMiniWindow(o as GalleryPosterViewModel ?? Selected));
        CopyPromptCommand = new RelayCommand(_ => CopyPrompt(), _ => Selected is not null);
        CopyPathCommand = new RelayCommand(_ => CopyPath(), _ => Selected is not null);
        SendToCompareCommand = new RelayCommand(o => SendToCompare(o as GalleryPosterViewModel ?? Selected),
            _ => Selected is not null);
        OpenItemFolderCommand = new RelayCommand(o => OpenItemFolder(o as GalleryPosterViewModel ?? Selected),
            _ => Selected is not null);
        ClearSearchCommand = new RelayCommand(_ => SearchText = string.Empty);
        ClearFiltersCommand = new RelayCommand(_ => ClearFilters(), _ => HasActiveFilter);
        ShuffleCommand = new RelayCommand(_ =>
        {
            if (SortMode != "Random") SortMode = "Random";
            else
            {
                Reshuffle();
                RebuildView();
            }
        });
        ToggleDetailCommand = new RelayCommand(_ => IsDetailCollapsed = !IsDetailCollapsed);
        GoUpCommand = new RelayCommand(_ => GoUp());
        NavigateBreadcrumbCommand = new RelayCommand(o => NavigateBreadcrumb(o as string));
        EnterFolderCommand = new RelayCommand(o => EnterFolder(o as GalleryFolderViewModel));
        SelectColorCommand = new RelayCommand(o => SelectSwatch(o as ColorSwatchViewModel));
        ClearColorCommand = new RelayCommand(_ => ClearColorFilter());
        ApplyCustomColorCommand = new RelayCommand(_ => ApplyCustomColor());
        SetDateRangeCommand = new RelayCommand(o => ApplyDatePreset(o as string));
        ClearFileNameFilterCommand = new RelayCommand(_ => FileNameFilter = string.Empty);
        AddTagCommand = new RelayCommand(_ => AddTagFromInput());
        RemoveTagCommand = new RelayCommand(o => RemoveTag(o as string));
        ToggleBatchModeCommand = new RelayCommand(_ => ToggleBatchMode(), _ => ShowListBox || _isBatchMode);
        BatchSelectAllCommand = new RelayCommand(_ => ToggleBatchSelectAll(), _ => _isBatchMode && HasItems);
        BatchDeleteCommand = new RelayCommand(_ => BatchDelete(), _ => CanBatchDelete);
        ExitBatchModeCommand = new RelayCommand(_ => ExitBatchMode(restoreSelection: true), _ => _isBatchMode);

        InitializeSources();
        _services.Gallery.Changed += (_, _) =>
        {
            if (_suppressLocalChangeEvents) return;
            ScheduleReload();
        };
        // 回收站发生变化（恢复 / 彻底删除）后需要重新扫描：外部文件夹来源不会自动重载，这里统一标记为脏，
        // 下次回到图库时强制刷新；同时 Recycle 在恢复外部文件夹图片后文件已回到原路径。
        _services.Recycle.Changed += (_, _) =>
        {
            if (_suppressLocalChangeEvents) return;
            _dirty = true;
            _snapshotValid = false;
        };
        _services.Language.LanguageChanged += (_, _) =>
        {
            var dispatcher = System.Windows.Application.Current?.Dispatcher;
            if (dispatcher is null || dispatcher.HasShutdownStarted || dispatcher.HasShutdownFinished) return;
            void Refresh()
            {
                OnPropertyChanged(nameof(CountText));
                OnPropertyChanged(nameof(EmptyTitle));
                OnPropertyChanged(nameof(EmptyHint));
                OnPropertyChanged(nameof(SubfolderModeText));
                OnPropertyChanged(nameof(SubfolderToggleTooltip));
                OnPropertyChanged(nameof(ImageSizeTooltip));
                OnPropertyChanged(nameof(DateFilterError));
                OnPropertyChanged(nameof(ColorAnalysisText));
                foreach (var source in Sources)
                {
                    if (source.IsAppGallery) source.DisplayName = Loc.T("应用图库");
                    else if (source.IsPinned) source.DisplayName = Loc.T("保存目录");
                }
                OnPropertyChanged(nameof(SelectedSource));
                foreach (var poster in Items.OfType<GalleryPosterViewModel>()) poster.RefreshLocalizedText();
                BuildBreadcrumbs();
            }
            if (dispatcher.CheckAccess()) Refresh();
            else dispatcher.BeginInvoke(Refresh);
        };
        // 设置页中的「全部展开子文件夹」等图库选项修改后，即时同步回图库
        _services.Settings.SettingsChanged += (_, _) =>
        {
            var dispatcher = System.Windows.Application.Current?.Dispatcher;
            if (dispatcher is null || dispatcher.HasShutdownStarted || dispatcher.HasShutdownFinished) return;
            if (!dispatcher.CheckAccess())
            {
                dispatcher.BeginInvoke(new Action(() => SyncExternalSettings()));
                return;
            }
            SyncExternalSettings();
        };
    }

    private void SyncExternalSettings()
    {
        var target = _services.Settings.Current.GalleryIncludeSubfolders;
        if (_includeSubfolders != target) IncludeSubfolders = target;
        SyncPinnedSaveFolder();
    }

    private void InitializeSources()
    {
        var settings = _services.Settings.Current;
        string appDir;
        try { appDir = Path.TrimEndingDirectorySeparator(Path.GetFullPath(_services.Gallery.Directory)); }
        catch { appDir = _services.Gallery.Directory; }

        var appSource = new GallerySourceItem
        {
            DisplayName = Loc.T("应用图库"),
            Path = appDir,
            IsAppGallery = true
        };
        Sources.Add(appSource);
        SyncPinnedSaveFolder();

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { appDir };
        foreach (var pinned in Sources) seen.Add(pinned.Path);
        foreach (var raw in settings.GalleryFolders ?? new List<string>())
        {
            if (string.IsNullOrWhiteSpace(raw)) continue;
            string full;
            try { full = Path.TrimEndingDirectorySeparator(Path.GetFullPath(raw)); }
            catch { continue; }
            if (!seen.Add(full)) continue;
            Sources.Add(new GallerySourceItem
            {
                DisplayName = GetFolderDisplayName(full),
                Path = full,
                IsAppGallery = false
            });
        }

        var savedPath = settings.GallerySourcePath ?? string.Empty;
        GallerySourceItem selected = appSource;
        if (!string.IsNullOrWhiteSpace(savedPath))
        {
            string savedFull;
            try { savedFull = Path.TrimEndingDirectorySeparator(Path.GetFullPath(savedPath)); }
            catch { savedFull = savedPath; }
            var match = Sources.FirstOrDefault(s => string.Equals(s.Path, savedFull, StringComparison.OrdinalIgnoreCase));
            if (match is not null) selected = match;
        }

        _selectedSource = selected;
        _currentFolder = selected.Path;
        BuildBreadcrumbs();
    }

    /// <summary>同步「保存目录」固定来源：与内置图库不同才展示，切换保存目录后自动更新。</summary>
    private void SyncPinnedSaveFolder()
    {
        var existing = Sources.FirstOrDefault(s => s.IsPinned);
        string? saveDir = null;
        try
        {
            var raw = _services.Gallery.SaveDirectory;
            var full = Path.TrimEndingDirectorySeparator(Path.GetFullPath(raw));
            var app = Path.TrimEndingDirectorySeparator(Path.GetFullPath(_services.Gallery.Directory));
            if (!string.Equals(full, app, StringComparison.OrdinalIgnoreCase)) saveDir = full;
        }
        catch
        {
            // 目录不可访问时不添加固定来源
        }

        if (saveDir is null)
        {
            if (existing is null) return;
            var index = Sources.IndexOf(existing);
            Sources.RemoveAt(index);
            if (ReferenceEquals(_selectedSource, existing))
            {
                _selectedSource = Sources.FirstOrDefault(s => s.IsAppGallery) ?? Sources.FirstOrDefault();
                OnPropertyChanged(nameof(SelectedSource));
                OnPropertyChanged(nameof(CanRemoveSource));
                OnPropertyChanged(nameof(DirectoryPath));
                _currentFolder = _selectedSource?.Path ?? string.Empty;
                BuildBreadcrumbs();
                QueueSettingsSave();
            }
            return;
        }

        if (existing is null)
        {
            Sources.Insert(1, new GallerySourceItem
            {
                DisplayName = Loc.T("保存目录"),
                Path = saveDir,
                IsPinned = true
            });
            return;
        }

        if (string.Equals(existing.Path, saveDir, StringComparison.OrdinalIgnoreCase)) return;
        var replaceIndex = Sources.IndexOf(existing);
        var wasSelected = ReferenceEquals(_selectedSource, existing);
        Sources[replaceIndex] = new GallerySourceItem
        {
            DisplayName = Loc.T("保存目录"),
            Path = saveDir,
            IsPinned = true
        };
        if (wasSelected)
        {
            _selectedSource = Sources[replaceIndex];
            OnPropertyChanged(nameof(SelectedSource));
            OnPropertyChanged(nameof(DirectoryPath));
            _currentFolder = saveDir;
            BuildBreadcrumbs();
            QueueSettingsSave();
        }
    }

    private void QueueSettingsSave()
    {
        _settingsSaveTimer.Stop();
        _settingsSaveTimer.Start();
    }

    private void FlushSettings()
    {
        _settingsSaveTimer.Stop();
        var settings = _services.Settings.Current;
        var sourcePath = _selectedSource is { IsExternal: true } ? _selectedSource.Path : string.Empty;
        var folders = Sources.Where(s => s.IsExternal && !s.IsPinned).Select(s => s.Path).ToList();
        var foldersChanged = !(settings.GalleryFolders ?? new List<string>())
            .SequenceEqual(folders, StringComparer.OrdinalIgnoreCase);
        var changed =
            Math.Abs(settings.GalleryImageSize - _imageSize) > 0.01
            || settings.GalleryDetailCollapsed != _isDetailCollapsed
            || settings.GalleryIncludeSubfolders != _includeSubfolders
            || !string.Equals(settings.GallerySourcePath, sourcePath, StringComparison.OrdinalIgnoreCase)
            || foldersChanged;
        if (!changed) return;

        settings.GalleryImageSize = _imageSize;
        settings.GalleryDetailCollapsed = _isDetailCollapsed;
        settings.GalleryIncludeSubfolders = _includeSubfolders;
        settings.GallerySourcePath = sourcePath;
        if (foldersChanged) settings.GalleryFolders = folders;
        _services.Settings.SaveQuiet();
    }

    // ===== 页面生命周期 =====

    /// <summary>页面显示时调用：首次进入或离开期间有变化时加载当前文件夹。</summary>
    public void Activate()
    {
        if (_active) return;
        _active = true;
        SyncPinnedSaveFolder();
        if (!_dirty && _snapshotValid)
        {
            EnsureThumbnails();
            EnsureFolderCovers();
            return;
        }
        _dirty = false;
        ReloadScope(force: true);
    }

    /// <summary>页面离开可视区域时调用：暂停后台解码与扫描，变化只记录脏标记，下次进入再刷新。</summary>
    public void Deactivate()
    {
        _active = false;
        if (_settingsSaveTimer.IsEnabled) FlushSettings();
        try { _scanCts?.Cancel(); } catch { }
    }

    // ===== 来源与文件夹操作 =====

    /// <summary>打开独立的图库文件夹管理窗口。</summary>
    private void OpenFolderManager()
    {
        var owner = Application.Current?.MainWindow;
        var window = new Views.GalleryFolderManagerWindow(this) { Owner = owner };
        window.Show();
    }

    /// <summary>弹出系统文件夹选择框并添加来源；供工具栏/独立管理窗口共用。返回是否新增了来源。</summary>
    public bool AddFolderInteractive(Window? dialogOwner = null)
    {
        var dialog = new OpenFolderDialog
        {
            Title = "选择要添加到图库的文件夹",
            Multiselect = false
        };
        if (dialog.ShowDialog(dialogOwner ?? Application.Current?.MainWindow) != true) return false;

        string full;
        try { full = Path.TrimEndingDirectorySeparator(Path.GetFullPath(dialog.FolderName)); }
        catch { _toast("无法读取所选文件夹路径"); return false; }

        var existing = Sources.FirstOrDefault(s => string.Equals(s.Path, full, StringComparison.OrdinalIgnoreCase));
        if (existing is not null)
        {
            SelectedSource = existing;
            _toast($"已切换到「{existing.DisplayName}」");
            return false;
        }

        var source = new GallerySourceItem
        {
            DisplayName = GetFolderDisplayName(full),
            Path = full,
            IsAppGallery = false
        };
        Sources.Add(source);
        PersistFolders();
        SelectedSource = source;
        _toast($"已添加图库文件夹：{source.DisplayName}");
        return true;
    }

    /// <summary>移除指定的外部文件夹来源（独立管理窗口调用）；只移出来源，不删除磁盘文件。</summary>
    public bool RemoveFolderSource(GallerySourceItem source, Window? dialogOwner = null)
    {
        if (source is not { IsExternal: true }) return false;
        if (!Sources.Contains(source)) return false;
        if (!Views.ConfirmDialog.Show("移除图库文件夹",
                $"从图库列表中移除「{source.DisplayName}」？\n只移除来源，不会删除文件夹里的任何图片。",
                "移除", "取消")) return false;

        var wasSelected = ReferenceEquals(_selectedSource, source);
        Sources.Remove(source);
        PersistFolders();
        if (wasSelected)
        {
            var appSource = Sources.FirstOrDefault(s => s.IsAppGallery) ?? Sources.FirstOrDefault();
            if (appSource is not null) SelectedSource = appSource;
        }
        _toast("已移除该文件夹来源，本地文件保持不变");
        return true;
    }

    private void RemoveCurrentFolder()
    {
        if (_selectedSource is not { IsExternal: true } source) return;
        RemoveFolderSource(source);
    }

    private void PersistFolders()
    {
        _services.Settings.Current.GalleryFolders = Sources.Where(s => s.IsExternal).Select(s => s.Path).ToList();
        _services.Settings.SaveQuiet();
    }

    private static string GetFolderDisplayName(string path)
    {
        try
        {
            var trimmed = Path.TrimEndingDirectorySeparator(path);
            var name = Path.GetFileName(trimmed);
            return string.IsNullOrWhiteSpace(name) ? trimmed : name;
        }
        catch
        {
            return path;
        }
    }

    private void BuildBreadcrumbs()
    {
        Breadcrumbs.Clear();
        if (_selectedSource is null || string.IsNullOrEmpty(_currentFolder)) return;

        string rootFull;
        string currentFull;
        try
        {
            rootFull = Path.TrimEndingDirectorySeparator(Path.GetFullPath(_selectedSource.Path));
            currentFull = Path.TrimEndingDirectorySeparator(Path.GetFullPath(_currentFolder));
        }
        catch
        {
            OnPropertyChanged(nameof(CanGoUp));
            OnPropertyChanged(nameof(ShowBreadcrumb));
            return;
        }

        var crumbs = new List<GalleryBreadcrumbItem>
        {
            new() { Name = _selectedSource.DisplayName, Path = rootFull }
        };

        try
        {
            var relative = Path.GetRelativePath(rootFull, currentFull);
            if (!string.IsNullOrEmpty(relative) && relative != "." && !relative.StartsWith("..", StringComparison.Ordinal))
            {
                var acc = rootFull;
                foreach (var segment in relative.Split(new[] { Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar },
                             StringSplitOptions.RemoveEmptyEntries))
                {
                    acc = Path.Combine(acc, segment);
                    crumbs.Add(new GalleryBreadcrumbItem { Name = segment, Path = acc });
                }
            }
        }
        catch
        {
            // 路径无法比较时只保留根节点
        }

        for (var i = 0; i < crumbs.Count; i++)
        {
            var c = crumbs[i];
            Breadcrumbs.Add(new GalleryBreadcrumbItem { Name = c.Name, Path = c.Path, IsLast = i == crumbs.Count - 1 });
        }

        OnPropertyChanged(nameof(CanGoUp));
        OnPropertyChanged(nameof(ShowBreadcrumb));
        (GoUpCommand as RelayCommand)?.RaiseCanExecuteChanged();
    }

    private void GoUp()
    {
        if (!CanGoUp || _selectedSource is null) return;
        try
        {
            var parent = Directory.GetParent(_currentFolder)?.FullName;
            if (string.IsNullOrEmpty(parent)) return;
            NavigateToFolder(parent);
        }
        catch
        {
            // 忽略无效路径
        }
    }

    private void EnterFolder(GalleryFolderViewModel? folder)
    {
        if (folder is null) return;
        NavigateToFolder(folder.FolderPath);
    }

    private void NavigateBreadcrumb(string? path)
    {
        if (string.IsNullOrWhiteSpace(path)) return;
        NavigateToFolder(path);
    }

    private void NavigateToFolder(string folderPath)
    {
        if (string.IsNullOrWhiteSpace(folderPath)) return;
        _currentFolder = folderPath;
        BuildBreadcrumbs();
        OnPropertyChanged(nameof(DirectoryPath));
        _snapshotValid = false;
        _dirty = true;
        if (_active) ReloadScope(force: true);
    }

    // ===== 数据加载 =====

    private void OnViewInputsChanged()
    {
        if (!_active)
        {
            _dirty = true;
            return;
        }
        // 作用域只由“全部展开”决定：不展开时始终只扫描当前文件夹的直接图片（同时扫描下一层子文件夹用于文件夹卡片），
        // 搜索 / 筛选只作用于当前文件夹内容，不会偷偷变成递归扫描。
        var recursive = _includeSubfolders;
        if (!_snapshotValid
            || _snapshotRecursive != recursive
            || !string.Equals(_snapshotFolder, _currentFolder, StringComparison.OrdinalIgnoreCase))
        {
            ReloadScope(force: false);
        }
        else
        {
            RebuildView();
        }
    }

    private void ReloadScope(bool force)
    {
        if (_selectedSource is null) return;
        if (!_active)
        {
            _dirty = true;
            return;
        }

        var recursive = _includeSubfolders;
        var folder = _currentFolder;
        var source = _selectedSource;

        if (!force && _snapshotValid
            && _snapshotRecursive == recursive
            && string.Equals(_snapshotFolder, folder, StringComparison.OrdinalIgnoreCase)
            && string.Equals(_snapshotSourcePath, source.Path, StringComparison.OrdinalIgnoreCase))
        {
            RebuildView();
            return;
        }

        _ = LoadScopeAsync(source, folder, recursive);
    }

    private async Task LoadScopeAsync(GallerySourceItem source, string folder, bool recursive)
    {
        // 只取消不立即 Dispose：旧扫描任务仍持有其 Token，提前释放会引发 ObjectDisposedException
        _scanCts?.Cancel();
        var cts = new CancellationTokenSource();
        _scanCts = cts;
        var ct = cts.Token;
        var version = Interlocked.Increment(ref _scanVersion);
        IsScanning = true;

        try
        {
            var metadata = BuildMetadataLookup();
            var appDir = _services.Gallery.Directory;
            var result = await Task.Run(() => _scanner.Scan(folder, recursive, metadata, appDir, ct), ct);
            if (ct.IsCancellationRequested || version != _scanVersion) return;

            // 扫描换代：旧作用域尚未解码的缩略图任务会被快速跳过，新的颜色分析重新开始
            Interlocked.Increment(ref _thumbEpoch);
            CancelColorAnalysis();
            _all = result.Images.ToList();
            ApplyStoredTags(_all);
            _folders = result.Subfolders.ToList();
            _filterOptionsVersion++;
            _snapshotExists = result.Exists;
            _snapshotRecursive = recursive;
            _snapshotFolder = folder;
            _snapshotSourcePath = source.Path;
            _snapshotValid = true;
            _dirty = false;

            // 新快照到来时重排随机次序；筛选 / 搜索期间保持当前随机次序，避免图片位置乱跳
            if (_sortMode == "Random") Reshuffle();
            CleanupCaches();
            RebuildView();
        }
        catch (OperationCanceledException)
        {
            // 新的扫描已接管
        }
        catch (Exception ex)
        {
            AppLog.Write("扫描图库文件夹失败", ex);
            _toast($"读取文件夹失败：{ex.Message}");
        }
        finally
        {
            if (version == _scanVersion) IsScanning = false;
        }
    }

    private Dictionary<string, GalleryItem> BuildMetadataLookup()
    {
        var map = new Dictionary<string, GalleryItem>(StringComparer.OrdinalIgnoreCase);
        try
        {
            foreach (var item in _services.Gallery.Items)
            {
                var path = _services.Gallery.GetPath(item);
                var full = Path.GetFullPath(path);
                map[full] = item;
            }
        }
        catch
        {
            // 元信息读取失败时按普通本地文件展示
        }
        return map;
    }

    private void CleanupCaches()
    {
        if (_posters.Count == 0 && _previewCache.Count == 0 && _colorFeatureByKey.IsEmpty) return;
        var alive = new HashSet<string>(_all.Select(i => i.Key), StringComparer.OrdinalIgnoreCase);
        var alivePaths = new HashSet<string>(_all.Select(i => _services.Gallery.GetPath(i)), StringComparer.OrdinalIgnoreCase);
        foreach (var key in _posters.Keys.Where(k => !alive.Contains(k)).ToList())
            _posters.Remove(key);
        foreach (var key in _previewCache.Keys.Where(k => !alive.Contains(k)).ToList())
            _previewCache.Remove(key);
        // 同步重建预览缓存队列，避免已移除的键残留在队列里导致后续误淘汰新预览
        _previewCacheOrder.Clear();
        foreach (var key in _previewCache.Keys) _previewCacheOrder.Enqueue(key);
        // 缩略图缓存键格式为「路径|字节数」，与当前作用域一起淘汰，避免切换来源后长期占用内存
        lock (_thumbCache)
        {
            foreach (var key in _thumbCache.Keys.ToList())
            {
                var sep = key.LastIndexOf('|');
                if (sep > 0 && alivePaths.Contains(key[..sep])) continue;
                _thumbCache.Remove(key);
            }
            // 同步修正队列顺序，避免以后淘汰时误删仍存在的键
            _thumbCacheOrder.Clear();
            foreach (var key in _thumbCache.Keys) _thumbCacheOrder.Enqueue(key);
        }

        // 保留 _folderCache：返回上级文件夹时封面无需重新解码
        foreach (var key in _colorFeatureByKey.Keys.Where(k => !alive.Contains(k)).ToList())
            _colorFeatureByKey.TryRemove(key, out _);
    }

    /// <summary>图库变化可能来自后台线程：合并通知并切回 UI 线程刷新当前文件夹。</summary>
    private void ScheduleReload()
    {
        if (_selectedSource is { IsAppGallery: false, IsPinned: false }) return;
        if (_suppressReload)
        {
            _dirty = true;
            return;
        }
        if (Interlocked.Exchange(ref _reloadQueued, 1) == 1) return;
        var dispatcher = Application.Current?.Dispatcher;
        if (dispatcher is null)
        {
            Interlocked.Exchange(ref _reloadQueued, 0);
            return;
        }
        dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() =>
        {
            Interlocked.Exchange(ref _reloadQueued, 0);
            SyncPinnedSaveFolder();
            if (!_active)
            {
                _dirty = true;
                return;
            }
            _snapshotValid = false;
            ReloadScope(force: true);
        }));
    }

    private void RefreshCurrentScope()
    {
        if (_selectedSource is { Exists: false })
        {
            _toast("当前文件夹不存在或无法访问");
            return;
        }
        if (_selectedSource is { IsAppGallery: true })
        {
            _suppressReload = true;
            try { _services.Gallery.Refresh(); }
            finally { _suppressReload = false; }
        }
        _colorFailedKeys.Clear();
        _scanner.InvalidateFolderSummaries();
        _snapshotValid = false;
        _dirty = true;
        if (_active) ReloadScope(force: true);
        _toast("已刷新当前文件夹");
    }

    private void RebuildView()
    {
        if (!_snapshotValid) return;

        var previousKey = Selected?.Key;

        // 同步筛选下拉选项（仅快照变化时执行，筛选输入变化不再重复遍历整组数据）
        SyncFilterOptionsIfNeeded();

        var tiles = new List<GalleryTileViewModel>();
        // 完全展开（递归）或无限画布模式下不显示文件夹卡片；否则始终显示可直接点进去的子文件夹卡片（筛选时也保留，便于进入子文件夹继续找）
        var showFolders = !_includeSubfolders && !IsCanvas;
        if (showFolders)
        {
            foreach (var folderInfo in _folders)
                tiles.Add(GetOrCreateFolder(folderInfo));
        }

        IEnumerable<GalleryPosterViewModel> query = _all.Select(GetOrCreatePoster);
        if (_selectedPluginFilter != AllPlugins)
        {
            query = query.Where(p =>
                string.Equals(string.IsNullOrWhiteSpace(p.Item.DisplayPlugin) ? "本地图片" : p.Item.DisplayPlugin,
                    _selectedPluginFilter, StringComparison.OrdinalIgnoreCase));
        }
        if (_selectedModeFilter != AllModes)
        {
            query = query.Where(p =>
                string.Equals(string.IsNullOrWhiteSpace(p.Item.Mode) ? "生成作品" : p.Item.Mode,
                    _selectedModeFilter, StringComparison.OrdinalIgnoreCase));
        }
        var fileNameKeyword = _fileNameFilter.Trim();
        if (fileNameKeyword.Length > 0)
            query = query.Where(p => p.FileName.Contains(fileNameKeyword, StringComparison.OrdinalIgnoreCase));

        var (dateFrom, dateTo) = GetDateRange();
        if (dateFrom.HasValue || dateTo.HasValue)
        {
            query = query.Where(p =>
            {
                var day = p.Item.CreatedAt.Date;
                if (dateFrom.HasValue && day < dateFrom.Value) return false;
                if (dateTo.HasValue && day > dateTo.Value) return false;
                return true;
            });
        }

        var keyword = _searchText.Trim();
        if (keyword.Length > 0)
            query = query.Where(p => p.Matches(keyword));

        var imageList = _sortMode switch
        {
            "Oldest" => query.OrderBy(p => p.Item.CreatedAt).ToList(),
            "Random" => query.OrderBy(p => _randomRank.TryGetValue(p.Key, out var rank) ? rank : int.MaxValue).ToList(),
            _ => query.OrderByDescending(p => p.Item.CreatedAt).ToList()
        };

        // 色块搜索：不再用阈值筛掉图片，而是始终保留全部结果并按颜色相似度从高到低排序；
        // 尚未完成分析的图片暂时排在末尾，分析完成后自动重排一次，因此任何色块都不会出现“没有找到匹配的图片”。
        _colorMatchCount = 0;
        if (HasColorFilter && _activeColorLab.HasValue)
        {
            var target = _activeColorLab.Value;
            var known = new List<(GalleryPosterViewModel Poster, double Distance)>();
            var unknown = new List<GalleryPosterViewModel>();
            foreach (var poster in imageList)
            {
                if (TryGetColorDistance(poster, target, out var distance))
                {
                    known.Add((poster, distance));
                    if (distance <= _colorTolerance) _colorMatchCount++;
                }
                else
                {
                    unknown.Add(poster);
                }
            }
            known.Sort((a, b) => a.Distance.CompareTo(b.Distance));
            imageList = new List<GalleryPosterViewModel>(imageList.Count);
            foreach (var entry in known) imageList.Add(entry.Poster);
            imageList.AddRange(unknown);
        }

        tiles.AddRange(imageList);

        if (_isBatchMode)
        {
            // 搜索 / 筛选 / 排序变化后只保留当前可见图片的勾选，避免误删被筛掉的图片
            var visibleKeys = imageList.Select(p => p.Key).ToHashSet(StringComparer.OrdinalIgnoreCase);
            _batchSelectedKeys.RemoveWhere(k => !visibleKeys.Contains(k));
            foreach (var poster in imageList)
            {
                var selected = _batchSelectedKeys.Contains(poster.Key);
                if (poster.IsBatchSelected != selected) poster.IsBatchSelected = selected;
            }
        }

        SyncItemCollection(tiles);

        // 恢复选中项：优先保持原选中，否则选中当前第一张图片（批量管理时保持无详情选中）
        var restore = previousKey is not null
            ? imageList.FirstOrDefault(p => string.Equals(p.Key, previousKey, StringComparison.OrdinalIgnoreCase))
            : null;
        Selected = _isBatchMode ? null : restore ?? imageList.FirstOrDefault();
        if (_isBatchMode) RaiseBatchStateChanged();

        NotifyListStateChanged();

        if (_active)
        {
            EnsureThumbnails();
            EnsureFolderCovers();
            if (HasColorFilter) StartColorAnalysisIfNeeded();
        }
    }

    private void SyncFilterOptionsIfNeeded()
    {
        if (_syncedFilterOptionsVersion == _filterOptionsVersion) return;
        _syncedFilterOptionsVersion = _filterOptionsVersion;
        var savedPlugin = _selectedPluginFilter;
        var savedMode = _selectedModeFilter;
        SyncFilterOptions(PluginFilters, AllPlugins,
            _all.Select(i => string.IsNullOrWhiteSpace(i.DisplayPlugin) ? "本地图片" : i.DisplayPlugin));
        SyncFilterOptions(ModeFilters, AllModes,
            _all.Select(i => string.IsNullOrWhiteSpace(i.Mode) ? "生成作品" : i.Mode));
        _selectedPluginFilter = PluginFilters.Contains(savedPlugin) ? savedPlugin : AllPlugins;
        _selectedModeFilter = ModeFilters.Contains(savedMode) ? savedMode : AllModes;
        OnPropertyChanged(nameof(SelectedPluginFilter));
        OnPropertyChanged(nameof(SelectedModeFilter));
    }

    /// <summary>增量同步下拉选项：不整体 Clear，避免 ComboBox 的 SelectedItem 被临时清空后回填丢失。</summary>
    private static void SyncFilterOptions(ObservableCollection<string> target, string allLabel, IEnumerable<string> values)
    {
        var desired = new List<string> { allLabel };
        foreach (var value in values.Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(v => v, StringComparer.CurrentCulture))
            desired.Add(value);

        if (target.SequenceEqual(desired)) return;

        for (var i = target.Count - 1; i >= 0; i--)
        {
            if (!desired.Contains(target[i], StringComparer.OrdinalIgnoreCase))
                target.RemoveAt(i);
        }

        for (var i = 0; i < desired.Count; i++)
        {
            if (i < target.Count && string.Equals(target[i], desired[i], StringComparison.OrdinalIgnoreCase)) continue;
            var existing = -1;
            for (var j = i + 1; j < target.Count; j++)
            {
                if (!string.Equals(target[j], desired[i], StringComparison.OrdinalIgnoreCase)) continue;
                existing = j;
                break;
            }
            if (existing >= 0) target.Move(existing, i);
            else target.Insert(i, desired[i]);
        }
    }

    private void Reshuffle()
    {
        _randomRank = _all
            .OrderBy(_ => Random.Shared.Next())
            .Select((item, index) => (item.Key, index))
            .GroupBy(x => x.Key, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.First().index, StringComparer.OrdinalIgnoreCase);
    }

    private GalleryPosterViewModel GetOrCreatePoster(GalleryItem item)
    {
        var key = item.Key;
        if (_posters.TryGetValue(key, out var poster))
        {
            poster.UpdateItem(item);
            return poster;
        }
        poster = new GalleryPosterViewModel(item);
        _posters[key] = poster;
        // 缩略图缓存命中的条目直接同步回填，切换来源 / 文件夹时无需重新解码
        if (TryGetCachedThumbnail(ThumbCacheKey(item), out var cached))
            poster.Thumbnail = cached;
        return poster;
    }

    private string ThumbCacheKey(GalleryItem item)
    {
        var path = _services.Gallery.GetPath(item);
        return $"{path}|{item.SizeBytes}";
    }

    private bool TryGetCachedThumbnail(string key, out BitmapImage image)
    {
        lock (_thumbCache)
        {
            if (_thumbCache.TryGetValue(key, out var cached))
            {
                image = cached;
                return true;
            }
        }
        image = null!;
        return false;
    }

    private void RememberThumbnail(string key, BitmapImage image)
    {
        lock (_thumbCache)
        {
            if (_thumbCache.ContainsKey(key)) return;
            _thumbCache[key] = image;
            _thumbCacheOrder.Enqueue(key);
            while (_thumbCacheOrder.Count > ThumbCacheLimit && _thumbCacheOrder.TryDequeue(out var old))
                _thumbCache.Remove(old);
        }
    }

    private GalleryFolderViewModel GetOrCreateFolder(GallerySubfolderInfo info)
    {
        if (_folderCache.TryGetValue(info.FolderPath, out var existing)
            && existing.ImageCount == info.ImageCount
            && existing.PreviewPaths.SequenceEqual(info.PreviewPaths, StringComparer.OrdinalIgnoreCase))
            return existing;

        var folder = new GalleryFolderViewModel(info);
        _folderCache[info.FolderPath] = folder;
        return folder;
    }

    /// <summary>把新列表与现有集合同步：完全相同直接跳过；有变化时用一次 Reset 整体替换，避免逐项 Move 引发的大量布局与容器重排。</summary>
    private void SyncItemCollection(List<GalleryTileViewModel> desired)
    {
        Items.ReplaceAll(desired);
    }

    // ===== 缩略图与文件夹预览解码 =====

    /// <summary>
    /// 把当前列表中尚未解码的图片排入后台缩略图队列。
    /// 优化：① 命中内存 LRU 缩略图缓存时直接同步回填，切换来源 / 文件夹无需重新解码；
    /// ② 最多 3 个并发解码工人，首屏出图明显更快；③ 旧扫描纪元遗留任务快速跳过，不浪费 CPU。
    /// </summary>
    private void EnsureThumbnails()
    {
        var epoch = Volatile.Read(ref _thumbEpoch);
        var added = false;
        foreach (var poster in Items.OfType<GalleryPosterViewModel>())
        {
            if (poster.Thumbnail is not null) continue;
            if (TryGetCachedThumbnail(ThumbCacheKey(poster.Item), out var cached))
            {
                poster.Thumbnail = cached;
                if (ReferenceEquals(poster, Selected) && Preview is null) Preview = cached;
                continue;
            }
            if (poster.IsThumbQueued && poster.ThumbEpoch == epoch) continue;
            poster.IsThumbQueued = true;
            poster.ThumbEpoch = epoch;
            _decodeQueue.Enqueue(new ThumbJob(poster, epoch));
            added = true;
        }
        if (added) StartDecodeWorkers();
    }

    private void StartDecodeWorkers()
    {
        while (!_decodeQueue.IsEmpty)
        {
            if (Interlocked.Increment(ref _decodeWorkerRunning) > ThumbDecodeWorkers)
            {
                Interlocked.Decrement(ref _decodeWorkerRunning);
                return;
            }
            _ = Task.Run(DecodeLoopAsync);
        }
    }

    private async Task DecodeLoopAsync()
    {
        try
        {
            while (_decodeQueue.TryDequeue(out var job))
            {
                var poster = job.Poster;
                if (job.Epoch != Volatile.Read(ref _thumbEpoch))
                {
                    // 扫描已换代：快速跳过旧任务
                    if (poster.ThumbEpoch == job.Epoch) poster.IsThumbQueued = false;
                    continue;
                }

                BitmapImage? bitmap = null;
                try
                {
                    var path = _services.Gallery.GetPath(poster.Item);
                    bitmap = await Task.Run(() => ImageLoader.FromFile(path, ThumbDecodeWidth)).ConfigureAwait(false);
                }
                catch
                {
                    // 单张解码失败仅显示占位，不影响其余图片
                }

                if (bitmap is null)
                {
                    if (poster.ThumbEpoch == job.Epoch) poster.IsThumbQueued = false;
                    continue;
                }

                RememberThumbnail(ThumbCacheKey(poster.Item), bitmap);
                PostToUi(() =>
                {
                    if (job.Epoch != Volatile.Read(ref _thumbEpoch)) return;
                    poster.Thumbnail = bitmap;
                    poster.IsThumbQueued = false;
                    if (ReferenceEquals(poster, Selected) && Preview is null) Preview = bitmap;
                });
            }
        }
        finally
        {
            Interlocked.Decrement(ref _decodeWorkerRunning);
            if (!_decodeQueue.IsEmpty && Volatile.Read(ref _decodeWorkerRunning) == 0)
                StartDecodeWorkers();
        }
    }

    private void EnsureFolderCovers()
    {
        var added = false;
        foreach (var folder in Items.OfType<GalleryFolderViewModel>())
        {
            if (folder.Cover is not null || folder.PreviewPaths.Count == 0) continue;
            if (!folder.PreviewPaths.Any(File.Exists)) continue;
            _coverQueue.Enqueue(folder);
            added = true;
        }
        if (added && Interlocked.Exchange(ref _coverWorkerRunning, 1) == 0)
            _ = Task.Run(DecodeFolderCoversAsync);
    }

    private async Task DecodeFolderCoversAsync()
    {
        try
        {
            while (_coverQueue.TryDequeue(out var folder))
            {
                if (folder.Cover is not null) continue;
                for (var i = 0; i < Math.Min(3, folder.PreviewPaths.Count); i++)
                {
                    var path = folder.PreviewPaths[i];
                    BitmapImage? image = null;
                    try
                    {
                        image = await Task.Run(() => ImageLoader.FromFile(path, FolderCoverDecodeWidth)).ConfigureAwait(false);
                    }
                    catch
                    {
                        // 单个预览解码失败不影响卡片
                    }
                    if (image is null) continue;

                    var index = i;
                    PostToUi(() => folder.SetCover(index, image));
                }
            }
        }
        finally
        {
            Interlocked.Exchange(ref _coverWorkerRunning, 0);
            if (!_coverQueue.IsEmpty && Interlocked.Exchange(ref _coverWorkerRunning, 1) == 0)
                _ = Task.Run(DecodeFolderCoversAsync);
        }
    }

    private static void PostToUi(Action action)
    {
        var dispatcher = Application.Current?.Dispatcher;
        if (dispatcher is null || dispatcher.HasShutdownStarted || dispatcher.HasShutdownFinished) return;
        if (dispatcher.CheckAccess()) action();
        else dispatcher.BeginInvoke(DispatcherPriority.Background, action);
    }

    private void RememberPreview(string key, BitmapImage image)
    {
        if (_previewCache.ContainsKey(key)) return;
        _previewCache[key] = image;
        _previewCacheOrder.Enqueue(key);
        while (_previewCacheOrder.Count > PreviewCacheLimit && _previewCacheOrder.TryDequeue(out var old))
            _previewCache.Remove(old);
    }

    private async Task LoadPreviewAsync(GalleryPosterViewModel? poster)
    {
        var token = Interlocked.Increment(ref _previewToken);
        var previous = _previewCts;
        var cts = new CancellationTokenSource();
        _previewCts = cts;
        previous?.Cancel();
        var ct = cts.Token;

        FullImage = null;
        if (poster is null)
        {
            Preview = null;
            return;
        }

        if (_previewCache.TryGetValue(poster.Key, out var cached))
        {
            Preview = cached;
            return;
        }
        Preview = poster.Thumbnail;

        try
        {
            await Task.Delay(60, ct);
            if (ct.IsCancellationRequested) return;

            var path = _services.Gallery.GetPath(poster.Item);
            var image = await Task.Run(() => ImageLoader.FromFile(path, PreviewDecodeWidth), ct);
            if (image is null) return;
            RememberPreview(poster.Key, image);

            if (token != _previewToken || !ReferenceEquals(Selected, poster)) return;
            Preview = image;
        }
        catch (OperationCanceledException)
        {
            // 被更新的选中项取消：保留缩略图占位即可
        }
        catch
        {
            // 预览加载失败时保留缩略图占位
        }
    }

    // ===== 操作 =====

    private async Task ImportAsync()
    {
        var dialog = new OpenFileDialog
        {
            Title = "导入图片到图库",
            Multiselect = true,
            Filter = "图片文件 (*.png;*.jpg;*.jpeg;*.webp;*.bmp)|*.png;*.jpg;*.jpeg;*.webp;*.bmp"
        };
        if (dialog.ShowDialog(Application.Current?.MainWindow) != true) return;

        var imported = 0;
        var failed = 0;
        _suppressReload = true;
        try
        {
            foreach (var file in dialog.FileNames)
            {
                try
                {
                    var item = await _services.Gallery.ImportAsync(file);
                    if (item is null) failed++;
                    else imported++;
                }
                catch
                {
                    failed++;
                }
            }
        }
        finally
        {
            _suppressReload = false;
        }

        _toast(failed == 0
            ? $"已导入 {imported} 张图片"
            : $"已导入 {imported} 张，{failed} 张无法读取或不支持");
        if (imported == 0) return;

        // 导入的图片保存在内置应用图库中：自动切回应用图库并清空筛选，确保立刻可见
        var appSource = Sources.FirstOrDefault(s => s.IsAppGallery);
        if (appSource is not null && !ReferenceEquals(_selectedSource, appSource))
        {
            SelectedSource = appSource;
        }
        else
        {
            _snapshotValid = false;
            _dirty = true;
            if (_active) ReloadScope(force: true);
        }
    }

    /// <summary>弹出删除确认；确认移入回收站返回 true，取消返回 false。弹窗只做确认，不触发任何动画。</summary>
    public bool ConfirmDelete(GalleryPosterViewModel? poster)
    {
        if (poster is null) return false;
        var path = _services.Gallery.GetPath(poster.Item);
        var isExternal = !poster.Item.IsAppGallery;
        var message = isExternal
            ? Loc.F("位于外部文件夹的图片：\n「{0}」\n{1}\n移入回收站后可在「设置 › 回收站」中恢复，最长保留 30 天。", poster.FileName, path)
            : Loc.F("「{0}」\n将移入回收站。\n可在「设置 › 回收站」中恢复，最长保留 30 天。", poster.FileName);
        return Views.ConfirmDialog.Show(Loc.T("移入回收站"), message, Loc.T("移入回收站"), Loc.T("取消"));
    }

    /// <summary>
    /// 确认删除后先移动文件并同步后台元数据，界面列表暂不动，返回过渡对象供界面播放退场动画；
    /// 文件移动失败时返回 null 并提示，卡片保持原样，不会出现“动画播完了却没删掉”的割裂感。
    /// </summary>
    public GalleryDeleteTransition? BeginDelete(GalleryPosterViewModel? poster)
    {
        if (poster is null) return null;
        var isExternal = !poster.Item.IsAppGallery;
        var inCurrent = _snapshotValid
            && Items.Contains(poster)
            && _all.Any(i => string.Equals(i.Key, poster.Key, StringComparison.OrdinalIgnoreCase));

        GalleryPosterViewModel? neighbor = null;
        if (inCurrent)
        {
            var imageItems = Items.OfType<GalleryPosterViewModel>().ToList();
            var imageIndex = imageItems.IndexOf(poster);
            if (imageIndex >= 0 && imageItems.Count > 1)
                neighbor = imageIndex + 1 < imageItems.Count ? imageItems[imageIndex + 1] : imageItems[imageIndex - 1];
        }

        bool ok;
        _suppressLocalChangeEvents = true;
        try
        {
            ok = _services.Gallery.Remove(poster.Item);
        }
        finally
        {
            _suppressLocalChangeEvents = false;
        }

        if (!ok)
        {
            _toast(Loc.T("移入回收站失败：图片文件可能正被占用，请关闭占用程序后重试"));
            return null;
        }

        if (inCurrent)
        {
            // 快照同步扣除该条目，保持 _snapshotValid，避免删除后触发整表重扫与列表闪烁
            _all.RemoveAll(i => string.Equals(i.Key, poster.Key, StringComparison.OrdinalIgnoreCase));
            _posters.Remove(poster.Key);
            CleanupCaches();
            _dirty = false;
        }
        else
        {
            _dirty = true;
            _snapshotValid = false;
        }

        return new GalleryDeleteTransition(poster, neighbor, inCurrent, isExternal);
    }

    /// <summary>
    /// 退场动画结束后真正从当前列表移除该卡片：只发一次 Remove 通知，
    /// 其他卡片容器不重建、不闪烁，再由布局面板把后续卡片平滑归位。
    /// </summary>
    public void CompleteDelete(GalleryDeleteTransition? transition)
    {
        if (transition is null) return;
        var poster = transition.Poster;
        var toast = Loc.T("已移入回收站，可在设置中恢复");

        if (!transition.InCurrentSnapshot)
        {
            if (_active) ReloadScope(force: true);
            _toast(toast);
            return;
        }

        if (!_snapshotValid || !Items.Contains(poster))
        {
            // 退场期间视图已切换或后台扫描已接管，当前列表已是新状态，只需刷新统计
            NotifyListStateChanged();
            _toast(toast);
            return;
        }

        // 当前有颜色筛选，或删除的是所选插件/模式下唯一剩下的图片时，退回到完整重算，保证筛选语义与列表一致
        var filterInvalidated =
            (_selectedPluginFilter != AllPlugins && !_all.Any(i =>
                string.Equals(string.IsNullOrWhiteSpace(i.DisplayPlugin) ? "本地图片" : i.DisplayPlugin,
                    _selectedPluginFilter, StringComparison.OrdinalIgnoreCase)))
            || (_selectedModeFilter != AllModes && !_all.Any(i =>
                string.Equals(string.IsNullOrWhiteSpace(i.Mode) ? "生成作品" : i.Mode,
                    _selectedModeFilter, StringComparison.OrdinalIgnoreCase)));
        if (HasColorFilter || filterInvalidated)
        {
            _filterOptionsVersion++;
            RebuildView();
            _toast(toast);
            return;
        }

        var neighbor = transition.Neighbor is not null
                       && !ReferenceEquals(transition.Neighbor, poster)
                       && Items.Contains(transition.Neighbor)
            ? transition.Neighbor
            : FindNeighborImage(poster);
        // 先切换到相邻图片，再移除旧卡片，避免列表因 SelectedItem 失效而先清空详情再回填
        Selected = neighbor;
        Items.Remove(poster);
        _filterOptionsVersion++;
        SyncFilterOptionsIfNeeded();
        NotifyListStateChanged();
        _toast(toast);
    }

    private GalleryPosterViewModel? FindNeighborImage(GalleryPosterViewModel poster)
    {
        var imageItems = Items.OfType<GalleryPosterViewModel>().ToList();
        var index = imageItems.IndexOf(poster);
        if (index < 0 || imageItems.Count <= 1) return null;
        return index + 1 < imageItems.Count ? imageItems[index + 1] : imageItems[index - 1];
    }

    private void Delete(GalleryPosterViewModel? poster)
    {
        if (poster is null || !ConfirmDelete(poster)) return;
        var transition = BeginDelete(poster);
        if (transition is not null) CompleteDelete(transition);
    }

    private void NotifyListStateChanged()
    {
        OnPropertyChanged(nameof(TotalCount));
        OnPropertyChanged(nameof(ShownCount));
        OnPropertyChanged(nameof(ShownFolderCount));
        OnPropertyChanged(nameof(CountText));
        OnPropertyChanged(nameof(HasItems));
        OnPropertyChanged(nameof(ShowListBox));
        OnPropertyChanged(nameof(ShowCanvas));
        OnPropertyChanged(nameof(ShowEmptyState));
        OnPropertyChanged(nameof(IsGalleryEmpty));
        OnPropertyChanged(nameof(IsNoMatch));
        OnPropertyChanged(nameof(EmptyTitle));
        OnPropertyChanged(nameof(EmptyHint));
        OnPropertyChanged(nameof(HasActiveFilter));
        OnPropertyChanged(nameof(BatchSelectAllText));
        (ClearFiltersCommand as RelayCommand)?.RaiseCanExecuteChanged();
        (ToggleBatchModeCommand as RelayCommand)?.RaiseCanExecuteChanged();
        (BatchSelectAllCommand as RelayCommand)?.RaiseCanExecuteChanged();
        (BatchDeleteCommand as RelayCommand)?.RaiseCanExecuteChanged();
        (ExitBatchModeCommand as RelayCommand)?.RaiseCanExecuteChanged();
    }

    private void RefreshCurrentScopeSilently()
    {
        _snapshotValid = false;
        _dirty = true;
        if (_active) ReloadScope(force: true);
    }

    // ===== 幻灯片播放 =====

    private void StartSlideshow()
    {
        var posters = Items.OfType<GalleryPosterViewModel>().ToList();
        if (posters.Count == 0)
        {
            _toast("当前没有可播放的图片");
            return;
        }

        var startIndex = 0;
        var slides = new List<Views.SlideshowEntry>(posters.Count);
        foreach (var poster in posters)
        {
            string path;
            try { path = _services.Gallery.GetPath(poster.Item); }
            catch { continue; }
            if (!File.Exists(path)) continue;

            if (ReferenceEquals(poster, Selected)) startIndex = slides.Count;
            var caption = string.IsNullOrWhiteSpace(poster.Item.Prompt)
                ? poster.FileName
                : poster.Item.Prompt.Trim();
            slides.Add(new Views.SlideshowEntry(path, poster.FileName, caption));
        }

        if (slides.Count == 0)
        {
            _toast("当前没有可播放的图片");
            return;
        }
        startIndex = Math.Clamp(startIndex, 0, slides.Count - 1);

        var owner = Application.Current?.MainWindow;
        var window = new Views.SlideshowWindow(slides, startIndex);
        if (owner is not null && !ReferenceEquals(owner, window) && owner.IsLoaded)
            window.Owner = owner;
        window.ShowDialog();
    }

    // ===== 图片标签 =====

    private string TagStorePath => Path.Combine(_services.Gallery.Directory, "gallery-tags.json");

    private void LoadTagStore()
    {
        if (_tagsLoaded) return;
        _tagsLoaded = true;
        try
        {
            if (!File.Exists(TagStorePath)) return;
            var map = JsonSerializer.Deserialize<Dictionary<string, List<string>>>(File.ReadAllText(TagStorePath));
            if (map is null) return;
            foreach (var pair in map)
            {
                if (string.IsNullOrWhiteSpace(pair.Key) || pair.Value is null) continue;
                var clean = pair.Value
                    .Select(GalleryPosterViewModel.NormalizeTag)
                    .Where(t => t.Length > 0)
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .Take(GalleryPosterViewModel.MaxTagCount)
                    .ToList();
                if (clean.Count > 0) _tagsByKey[pair.Key] = clean;
            }
        }
        catch
        {
            // 标签文件损坏时当作空标签，不阻断图库浏览
        }
    }

    private void ApplyStoredTags(IEnumerable<GalleryItem> items)
    {
        foreach (var item in items)
        {
            item.Tags ??= new List<string>();
            if (!_tagsByKey.TryGetValue(item.Key, out var stored) || stored.Count == 0) continue;
            item.Tags = stored.ToList();
        }
    }

    private void SaveTagStore()
    {
        try
        {
            var dir = Path.GetDirectoryName(TagStorePath);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            var tempPath = TagStorePath + ".tmp";
            File.WriteAllText(tempPath, JsonSerializer.Serialize(_tagsByKey));
            File.Move(tempPath, TagStorePath, overwrite: true);
        }
        catch
        {
            // 标签写入失败不影响当前会话中的展示
        }
    }

    private void SaveSelectedTags()
    {
        if (Selected is null) return;
        var key = Selected.Key;
        if (Selected.Tags.Count == 0) _tagsByKey.Remove(key);
        else _tagsByKey[key] = Selected.Tags.ToList();
        SaveTagStore();
    }

    private void AddTagFromInput()
    {
        var selected = Selected;
        if (selected is null) return;

        var raw = NewTagText;
        if (string.IsNullOrWhiteSpace(raw))
        {
            NewTagText = string.Empty;
            return;
        }

        var parts = raw.Split(new[] { ',', '，', ';', '；', '\n', '\r' }, StringSplitOptions.RemoveEmptyEntries);
        var added = 0;
        var duplicate = false;
        var limitReached = false;
        foreach (var part in parts)
        {
            var tag = GalleryPosterViewModel.NormalizeTag(part);
            if (tag.Length == 0) continue;
            if (selected.Tags.Count >= GalleryPosterViewModel.MaxTagCount)
            {
                limitReached = true;
                break;
            }
            if (selected.Tags.Any(t => string.Equals(t, tag, StringComparison.OrdinalIgnoreCase)))
            {
                duplicate = true;
                continue;
            }
            if (selected.AddTag(tag)) added++;
        }

        NewTagText = string.Empty;
        if (added > 0)
        {
            SaveSelectedTags();
            return;
        }
        if (limitReached) _toast($"每张图片最多添加 {GalleryPosterViewModel.MaxTagCount} 个标签");
        else if (duplicate) _toast("这个标签已经存在");
    }

    private void RemoveTag(string? tag)
    {
        if (string.IsNullOrWhiteSpace(tag) || Selected is null) return;
        if (!Selected.RemoveTag(tag)) return;
        SaveSelectedTags();
    }

    private void OpenViewer(GalleryPosterViewModel? poster)
    {
        if (poster is null) return;
        _ = OpenViewerAsync(poster);
    }

    private async Task OpenViewerAsync(GalleryPosterViewModel poster)
    {
        try
        {
            BitmapImage? image = null;
            if (ReferenceEquals(poster, Selected) && FullImage is not null) image = FullImage;
            if (image is null)
            {
                var path = _services.Gallery.GetPath(poster.Item);
                image = await Task.Run(() => ImageLoader.FromFile(path));
                if (ReferenceEquals(poster, Selected) && image is not null) FullImage = image;
            }
            if (image is null) return;
            Application.Current?.Dispatcher.Invoke(() =>
                Views.ImageViewerWindow.Show(Application.Current?.MainWindow, image, poster.FileName));
        }
        catch (Exception ex)
        {
            _toast($"打开大图失败：{ex.Message}");
        }
    }

    private void OpenMiniWindow(GalleryPosterViewModel? poster)
    {
        if (poster is null) return;
        _ = OpenMiniWindowAsync(poster);
    }

    private async Task OpenMiniWindowAsync(GalleryPosterViewModel poster)
    {
        try
        {
            BitmapImage? image = null;
            if (ReferenceEquals(poster, Selected) && FullImage is not null) image = FullImage;
            if (image is null)
            {
                var path = _services.Gallery.GetPath(poster.Item);
                image = await Task.Run(() => ImageLoader.FromFile(path));
                if (ReferenceEquals(poster, Selected) && image is not null) FullImage = image;
            }
            if (image is null) return;
            Application.Current?.Dispatcher.Invoke(() =>
                Views.FloatingImageWindow.Show(Application.Current?.MainWindow, image, poster.FileName));
        }
        catch (Exception ex)
        {
            _toast($"打开小窗失败：{ex.Message}");
        }
    }

    private void CopyPrompt()
    {
        var prompt = Selected?.Item.Prompt;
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

    private void CopyPath()
    {
        if (Selected is null) return;
        try
        {
            Clipboard.SetText(_services.Gallery.GetPath(Selected.Item));
            ShowCopyFeedback("已复制文件路径");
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

    private void SendToCompare(GalleryPosterViewModel? poster)
    {
        if (poster is null) return;
        var path = _services.Gallery.GetPath(poster.Item);
        if (!File.Exists(path))
        {
            _toast("文件已不存在，请刷新图库");
            return;
        }
        // 优先填入空槽位；两个槽位都已满时替换图 A
        var toA = !_compare.HasA || (_compare.HasA && _compare.HasB);
        _compare.LoadImage(toA, path);
        _toast(toA ? $"已载入图像对比 · 图 A：{poster.FileName}" : $"已载入图像对比 · 图 B：{poster.FileName}");
        _navigate("__compare");
    }

    private void OpenFolder() => RevealInExplorer(DirectoryPath, selectFile: false);

    private void OpenItemFolder(GalleryPosterViewModel? poster)
    {
        if (poster is null) return;
        RevealInExplorer(_services.Gallery.GetPath(poster.Item), selectFile: true);
    }

    private void RevealInExplorer(string path, bool selectFile)
    {
        try
        {
            if (selectFile && File.Exists(path))
            {
                Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{path}\"") { UseShellExecute = true });
            }
            else
            {
                var folder = File.Exists(path) ? Path.GetDirectoryName(path) : path;
                if (!string.IsNullOrEmpty(folder) && Directory.Exists(folder))
                    Process.Start(new ProcessStartInfo("explorer.exe", $"\"{folder}\"") { UseShellExecute = true });
                else
                    _toast("图库目录不存在");
            }
        }
        catch (Exception ex)
        {
            _toast($"打开目录失败：{ex.Message}");
        }
    }

    // ===== 预设色块与色块筛选逻辑 =====

    private void BuildPresetSwatches()
    {
        (string Name, string Hex)[] presets =
        {
            ("正红", "#E14B45"), ("珊瑚", "#F08A6C"), ("橙", "#F2994A"), ("琥珀", "#E8B04B"),
            ("金黄", "#F2D24B"), ("柠檬", "#D7E36B"), ("黄绿", "#A8CC5C"), ("草绿", "#6DB36B"),
            ("翠绿", "#3FA37A"), ("青绿", "#3FB6A0"), ("青", "#4EC3D9"), ("天蓝", "#5AA7E8"),
            ("湖蓝", "#3E7FD1"), ("深蓝", "#33559B"), ("靛蓝", "#4B4FA8"), ("紫罗兰", "#7B5BC9"),
            ("紫", "#A064C7"), ("品红", "#C75BA8"), ("玫红", "#DE5C8A"), ("粉", "#F2A7BD"),
            ("浅粉", "#F7D3DB"), ("棕", "#8B5E3C"), ("卡其", "#C8AE86"), ("米白", "#EFE6D2"),
            ("浅灰", "#C9C9C9"), ("中灰", "#8C8C8C"), ("深灰", "#4A4A4A"), ("黑", "#1E1E1E")
        };
        foreach (var (name, hex) in presets)
            PresetSwatches.Add(new ColorSwatchViewModel(name, hex));
    }

    private void SelectSwatch(ColorSwatchViewModel? swatch)
    {
        if (swatch is null) return;
        if (swatch.IsSelected && HasColorFilter)
        {
            ClearColorFilter();
            return;
        }
        SetActiveColor(swatch.Hex, swatch);
    }

    private void ApplyCustomColor()
    {
        var text = (_customColorHex ?? string.Empty).Trim();
        if (!ColorLab.TryParseHex(text, out var r, out var g, out var b))
        {
            _toast("请输入有效的色值，例如 #E14B45 或 #FFF");
            return;
        }
        var hex = $"#{r:X2}{g:X2}{b:X2}";
        SetActiveColor(hex, null);
    }

    private void SetActiveColor(string hex, ColorSwatchViewModel? swatch)
    {
        if (!ColorLab.TryParseHex(hex, out var r, out var g, out var b)) return;
        foreach (var item in PresetSwatches) item.IsSelected = ReferenceEquals(item, swatch);

        _selectedSwatch = swatch;
        _selectedColorHex = hex;
        var brush = new SolidColorBrush(Color.FromRgb(r, g, b));
        brush.Freeze();
        _selectedColorBrush = brush;
        _activeColorLab = ColorLab.FromRgb(r, g, b);
        CustomColorHex = hex;

        OnPropertyChanged(nameof(SelectedSwatch));
        OnPropertyChanged(nameof(SelectedColorHex));
        OnPropertyChanged(nameof(SelectedColorBrush));
        OnPropertyChanged(nameof(HasColorFilter));
        RaiseExtraFilterChanged();
        OnPropertyChanged(nameof(HasActiveFilter));
        (ClearFiltersCommand as RelayCommand)?.RaiseCanExecuteChanged();
        OnViewInputsChanged();
    }

    private void ClearColorFilter()
    {
        if (!HasColorFilter && _selectedSwatch is null) return;
        foreach (var item in PresetSwatches) item.IsSelected = false;
        _selectedSwatch = null;
        _selectedColorHex = string.Empty;
        _selectedColorBrush = Brushes.Transparent;
        _activeColorLab = null;
        CustomColorHex = string.Empty;
        CancelColorAnalysis();

        OnPropertyChanged(nameof(SelectedSwatch));
        OnPropertyChanged(nameof(SelectedColorHex));
        OnPropertyChanged(nameof(SelectedColorBrush));
        OnPropertyChanged(nameof(HasColorFilter));
        RaiseExtraFilterChanged();
        OnPropertyChanged(nameof(HasActiveFilter));
        (ClearFiltersCommand as RelayCommand)?.RaiseCanExecuteChanged();
        OnViewInputsChanged();
    }

    private void ApplyDatePreset(string? preset)
    {
        var today = DateTime.Today;
        string from, to;
        switch (preset)
        {
            case "Today":
                from = today.ToString("yyyy-MM-dd");
                to = today.ToString("yyyy-MM-dd");
                break;
            case "7":
                from = today.AddDays(-6).ToString("yyyy-MM-dd");
                to = today.ToString("yyyy-MM-dd");
                break;
            case "30":
                from = today.AddDays(-29).ToString("yyyy-MM-dd");
                to = today.ToString("yyyy-MM-dd");
                break;
            case "Year":
                from = new DateTime(today.Year, 1, 1).ToString("yyyy-MM-dd");
                to = today.ToString("yyyy-MM-dd");
                break;
            default:
                from = string.Empty;
                to = string.Empty;
                break;
        }
        // 起止日期作为一个原子变更，只触发一次筛选刷新
        _batchingDateFilter = true;
        try
        {
            DateFromText = from;
            DateToText = to;
        }
        finally
        {
            _batchingDateFilter = false;
        }
        OnDateFilterTextChanged();
    }

    /// <summary>计算图片主色与目标色块的最小 CIE76 色差 ΔE：越小越相似；缺少特征时返回 false。</summary>
    private bool TryGetColorDistance(GalleryPosterViewModel poster, (double L, double A, double B) target, out double distance)
    {
        distance = double.MaxValue;
        if (!_colorFeatureByKey.TryGetValue(poster.Key, out var feature) || feature.Colors.Count == 0) return false;
        var best = double.MaxValue;
        foreach (var c in feature.Colors)
        {
            if (c.Weight < 0.02) continue;
            var d = ColorLab.DeltaE(c.L, c.A, c.Bb, target.L, target.A, target.B);
            // 主色覆盖面积越大的色块在视觉上越突出，给一点很小的加权优惠（最多约 2.5 ΔE），不改变主排序
            var weighted = d - Math.Min(0.14, c.Weight) * 18.0;
            if (weighted < best) best = weighted;
        }
        if (best == double.MaxValue) return false;
        distance = Math.Max(0, best);
        return true;
    }

    /// <summary>仅更新“相近数量”文案，不重建 / 不重排图库列表（拖动阈值滑块时零列表开销）。</summary>
    private void RecalculateColorMatches()
    {
        if (!HasColorFilter || !_activeColorLab.HasValue) return;
        var target = _activeColorLab.Value;
        var count = 0;
        foreach (var poster in Items.OfType<GalleryPosterViewModel>())
        {
            if (TryGetColorDistance(poster, target, out var d) && d <= _colorTolerance) count++;
        }
        _colorMatchCount = count;
        OnPropertyChanged(nameof(CountText));
    }

    private void CancelColorAnalysis()
    {
        Interlocked.Increment(ref _colorVersion);
        try { _colorCts?.Cancel(); } catch { }
        _colorCts = null;
        if (IsColorAnalyzing) IsColorAnalyzing = false;
        ColorAnalysisText = string.Empty;
    }

    /// <summary>按需在后台计算当前快照中缺失 / 过期的图片主色特征；完成后回到 UI 线程刷新筛选结果。</summary>
    private void StartColorAnalysisIfNeeded()
    {
        if (!HasColorFilter) return;
        var missing = _all
            .Where(i => !_colorFeatureByKey.ContainsKey(i.Key) && !_colorFailedKeys.ContainsKey(i.Key))
            .ToList();
        if (missing.Count == 0)
        {
            if (IsColorAnalyzing)
            {
                IsColorAnalyzing = false;
                ColorAnalysisText = string.Empty;
            }
            return;
        }
        if (IsColorAnalyzing) return;

        var version = Interlocked.Increment(ref _colorVersion);
        _colorCts?.Cancel();
        var cts = new CancellationTokenSource();
        _colorCts = cts;
        IsColorAnalyzing = true;
        ColorAnalysisText = Loc.F("正在分析色彩 {0} / {1}", 0, missing.Count);

        var total = missing.Count;
        var done = 0;
        _ = Task.Run(async () =>
        {
            var ct = cts.Token;
            var failures = 0;
            var workers = Math.Clamp(Environment.ProcessorCount / 2, 2, 4);

            // 用固定并行度的 ForEachAsync 代替给每张图各建一个 Task，图库很大时显著减少任务与内存开销。
            var options = new ParallelOptions { MaxDegreeOfParallelism = workers, CancellationToken = ct };
            try
            {
                await Parallel.ForEachAsync(missing, options, (item, token) =>
                {
                    try
                    {
                        token.ThrowIfCancellationRequested();
                        var path = _services.Gallery.GetPath(item);
                        FileInfo info;
                        try
                        {
                            info = new FileInfo(path);
                            if (!info.Exists) { Interlocked.Increment(ref failures); return ValueTask.CompletedTask; }
                        }
                        catch
                        {
                            Interlocked.Increment(ref failures);
                            return ValueTask.CompletedTask;
                        }

                        if (_colorIndex.TryGet(path, info.Length, info.LastWriteTimeUtc.Ticks, out var cached))
                        {
                            _colorFeatureByKey[item.Key] = cached;
                        }
                        else
                        {
                            var feature = ImageColorAnalyzer.Analyze(path, token);
                            if (feature is not null && feature.Colors.Count > 0)
                            {
                                _colorFeatureByKey[item.Key] = feature;
                                _colorIndex.Set(feature);
                            }
                            else
                            {
                                _colorFailedKeys[item.Key] = 0;
                                Interlocked.Increment(ref failures);
                            }
                        }
                    }
                    catch (OperationCanceledException)
                    {
                        // 取消后直接结束
                    }
                    catch
                    {
                        _colorFailedKeys[item.Key] = 0;
                        Interlocked.Increment(ref failures);
                    }
                    finally
                    {
                        var finished = Interlocked.Increment(ref done);
                        if (finished == total || finished % 5 == 0)
                        {
                            var finishedSnapshot = finished;
                            PostToUi(() =>
                            {
                                if (version == _colorVersion && IsColorAnalyzing)
                                    ColorAnalysisText = Loc.F("正在分析色彩 {0} / {1}", finishedSnapshot, total);
                            });
                        }
                    }
                    return ValueTask.CompletedTask;
                }).ConfigureAwait(false);
            }
            catch (OperationCanceledException) { }
            catch (Exception ex) { AppLog.Write("分析图片色彩特征失败", ex); }

            if (version != _colorVersion) return;
            try { await Task.Run(() => _colorIndex.Save(), CancellationToken.None).ConfigureAwait(false); }
            catch { }

            PostToUi(() =>
            {
                if (version != _colorVersion) return;
                IsColorAnalyzing = false;
                ColorAnalysisText = string.Empty;
                if (failures > 0) AppLog.Write($"图片色彩分析：{failures} / {total} 张无法解析，已跳过（其余仍可正常按相似度排序）");
                if (_active && HasColorFilter) RebuildView();
            });
        });
    }

    private void ResetFiltersSilently()
    {
        _searchTimer.Stop();
        if (_searchText.Length > 0)
        {
            _searchText = string.Empty;
            OnPropertyChanged(nameof(SearchText));
            OnPropertyChanged(nameof(IsSearchEmpty));
        }
        if (_fileNameFilter.Length > 0)
        {
            _fileNameFilter = string.Empty;
            OnPropertyChanged(nameof(FileNameFilter));
            OnPropertyChanged(nameof(HasFileNameFilter));
        }
        if (_dateFromText.Length > 0)
        {
            _dateFromText = string.Empty;
            OnPropertyChanged(nameof(DateFromText));
        }
        if (_dateToText.Length > 0)
        {
            _dateToText = string.Empty;
            OnPropertyChanged(nameof(DateToText));
        }
        OnPropertyChanged(nameof(HasDateFilter));
        OnPropertyChanged(nameof(DateFilterInvalid));
        OnPropertyChanged(nameof(DateFilterError));
        if (_selectedPluginFilter != AllPlugins)
        {
            _selectedPluginFilter = AllPlugins;
            OnPropertyChanged(nameof(SelectedPluginFilter));
        }
        if (_selectedModeFilter != AllModes)
        {
            _selectedModeFilter = AllModes;
            OnPropertyChanged(nameof(SelectedModeFilter));
        }
        if (HasColorFilter || _selectedSwatch is not null)
        {
            foreach (var item in PresetSwatches) item.IsSelected = false;
            _selectedSwatch = null;
            _selectedColorHex = string.Empty;
            _selectedColorBrush = Brushes.Transparent;
            _activeColorLab = null;
            CustomColorHex = string.Empty;
            CancelColorAnalysis();
            OnPropertyChanged(nameof(SelectedSwatch));
            OnPropertyChanged(nameof(SelectedColorHex));
            OnPropertyChanged(nameof(SelectedColorBrush));
            OnPropertyChanged(nameof(HasColorFilter));
        }
        RaiseExtraFilterChanged();
    }

    private void ClearFilters()
    {
        ResetFiltersSilently();
        OnViewInputsChanged();
    }
}

/// <summary>一次已确认的删除过渡：界面可先播放退场动画，再调用 CompleteDelete 从列表移除。</summary>
public sealed record GalleryDeleteTransition(
    GalleryPosterViewModel Poster,
    GalleryPosterViewModel? Neighbor,
    bool InCurrentSnapshot,
    bool IsExternal);

/// <summary>图库条目集合：支持一次性整体替换并只发一次 Reset 通知，避免逐项 Move 造成的卡顿。</summary>
public sealed class GalleryTileCollection : ObservableCollection<GalleryTileViewModel>
{
    public void ReplaceAll(IList<GalleryTileViewModel> desired)
    {
        if (desired.Count == Count)
        {
            var same = true;
            for (var i = 0; i < desired.Count; i++)
            {
                if (ReferenceEquals(Items[i], desired[i])) continue;
                same = false;
                break;
            }
            if (same) return;
        }

        Items.Clear();
        for (var i = 0; i < desired.Count; i++) Items.Add(desired[i]);
        OnCollectionChanged(new NotifyCollectionChangedEventArgs(NotifyCollectionChangedAction.Reset));
    }
}