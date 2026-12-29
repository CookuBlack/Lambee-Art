// ============================================================================
//  Lambee Art · 羊仔本地 AI 创作台
//  Copyright (c) 2026 Cooku Black (https://github.com/CookuBlack). All rights reserved.
//  Licensed under the Lambee Art Source-Available License 1.0 — output commercial use allowed; software resale prohibited.
//  Author fingerprint: LA-0AC0-A43A-2A87  ·  CookuBlack  ·  Lambee Art
// ============================================================================
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using SheepComfy.App.Services;
using SheepComfy.Core.Models;
using SheepComfy.Core.Services;

namespace SheepComfy.App.ViewModels;

/// <summary>首页常用链接项。</summary>
public sealed class HomeLink
{
    public string Name { get; init; } = string.Empty;
    public string Url { get; init; } = string.Empty;
    public string ToolTip => Url;
}

/// <summary>首页「最近作品」条目：图库最新图片与异步加载的缩略图。</summary>
public sealed class HomeRecentWork : ViewModelBase
{
    /// <summary>电影带卡片的默认高度（首页空间富余时会按可用高度自适应放大）。</summary>
    public const double DefaultTileHeight = 152.0;
    private const double MinTileWidth = 86.0;
    private const double MaxTileWidth = 260.0;

    public HomeRecentWork(GalleryItem item, int frameNumber = 1, double tileHeight = DefaultTileHeight)
    {
        Item = item;
        FrameNumber = frameNumber;
        TileHeight = Math.Clamp(tileHeight, 120.0, 320.0);
    }

    public GalleryItem Item { get; }

    /// <summary>当前电影带卡片高度；窗口变高时首页会同步放大卡片，充分利用空间。</summary>
    public double TileHeight { get; private set; }

    internal void SetTileHeight(double height)
    {
        var next = Math.Clamp(Math.Round(height), 120.0, 320.0);
        if (Math.Abs(next - TileHeight) < 0.5) return;
        TileHeight = next;
        OnPropertyChanged(nameof(TileHeight));
        OnPropertyChanged(nameof(TileWidth));
    }

    /// <summary>在当前循环组中的帧序号（从 1 开始），用于胶片帧号角标。</summary>
    public int FrameNumber { get; }

    public string FrameCode => FrameNumber.ToString("00");

    /// <summary>
    /// 卡片宽度跟随原图宽高比：满幅展示、几乎不裁切；极端长图/宽图收敛到上下限内。
    /// 电影带自动循环按该宽度累加计算无缝循环长度，修改此处需同步 HomeView 的循环逻辑。
    /// </summary>
    public double TileWidth
    {
        get
        {
            var ratio = Item.Width > 0 && Item.Height > 0
                ? (double)Item.Width / Item.Height
                : 0.75;
            return Math.Clamp(Math.Round(TileHeight * ratio), MinTileWidth, MaxTileWidth);
        }
    }

    private BitmapImage? _thumbnail;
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

    public string Caption
    {
        get
        {
            var prompt = Item.Prompt;
            if (string.IsNullOrWhiteSpace(prompt)) return Item.FileName;
            var line = string.Join(" ", prompt.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
            return line.Length > 60 ? line[..60] + "…" : line;
        }
    }

    public string MetaText => $"{Item.Width} × {Item.Height} · {Item.CreatedAt:MM-dd HH:mm}";
}

/// <summary>首页「创作足迹」中的单个工作流占比条目。</summary>
public sealed class HomePluginShare
{
    public string Name { get; init; } = string.Empty;
    public string CountText { get; init; } = string.Empty;
    public string ShareText { get; init; } = string.Empty;
    /// <summary>进度条宽度（像素），在固定 96px 轨道内按占比换算。</summary>
    public double BarWidth { get; init; }
}

/// <summary>首页「快速开始」工作流入口。</summary>
public sealed class HomeWorkflow
{
    public string Id { get; init; } = string.Empty;
    public string DisplayName { get; init; } = string.Empty;
    public string Group { get; init; } = string.Empty;
    public Geometry? IconGeometry { get; init; }
    public string Subtitle => string.IsNullOrWhiteSpace(Group) ? Loc.T("创作工作流") : Loc.T(Group);
}

/// <summary>首页视图模型：累计使用时长、作品/工作流统计、最近作品、快速开始与目录快捷入口。</summary>
public sealed class HomeViewModel : ViewModelBase
{
    private const int RecentWorkLimit = 40;
    private const int RecentThumbWidth = 300;
    private const int RecentReelMinCycleItems = 12;

    private readonly AppServices _services;
    private readonly Action<string> _navigate;
    private readonly Action<string> _toast;
    private readonly Dictionary<string, BitmapImage> _thumbCache = new(StringComparer.OrdinalIgnoreCase);
    private int _recentToken;

    /// <summary>常用链接（社区资源与官方仓库）。</summary>
    public ObservableCollection<HomeLink> Links { get; } = new()
    {
        new HomeLink { Name = "ComfyUI", Url = "https://github.com/comfyanonymous/ComfyUI" },
        new HomeLink { Name = "Civitai", Url = "https://civitai.com/" },
        new HomeLink { Name = "Hugging Face", Url = "https://huggingface.co/" },
        new HomeLink { Name = "LiblibAI", Url = "https://www.liblib.art/" }
    };

    /// <summary>最近作品（图库中最新保存的图片）。</summary>
    public ObservableCollection<HomeRecentWork> RecentWorks { get; } = new();

    /// <summary>快速开始：已启用的创作工作流（双列展示，最多 8 个）。</summary>
    public ObservableCollection<HomeWorkflow> Workflows { get; } = new();

    /// <summary>创作足迹：图库中最常用的工作流占比（最多 3 项）。</summary>
    public ObservableCollection<HomePluginShare> TopPlugins { get; } = new();

    public bool HasRecentWorks => RecentWorks.Count > 0;
    public bool HasNoRecentWorks => RecentWorks.Count == 0;
    public bool HasWorkflows => Workflows.Count > 0;
    public bool HasNoWorkflows => Workflows.Count == 0;
    public bool HasTopPlugins => TopPlugins.Count > 0;
    public bool HasNoTopPlugins => TopPlugins.Count == 0;

    private string _footprintWeekText = string.Empty;
    public string FootprintWeekText
    {
        get => _footprintWeekText;
        private set => SetProperty(ref _footprintWeekText, value);
    }

    private string _footprintTotalText = string.Empty;
    public string FootprintTotalText
    {
        get => _footprintTotalText;
        private set => SetProperty(ref _footprintTotalText, value);
    }

    private double _recentTileHeight = HomeRecentWork.DefaultTileHeight;
    private const int MaxWorkflowEntries = 8;
    private const int MaxPluginShares = 3;

    /// <summary>由首页视图按窗口高度调整电影带卡片高度，让最近作品随可用空间一起放大。</summary>
    public void SetRecentTileHeight(double height)
    {
        var next = Math.Clamp(Math.Round(height), 120.0, 320.0);
        if (Math.Abs(next - _recentTileHeight) < 0.5) return;
        _recentTileHeight = next;
        var seen = new HashSet<HomeRecentWork>();
        foreach (var work in RecentWorks)
        {
            if (seen.Add(work)) work.SetTileHeight(next);
        }
    }

    private string _usageText = Loc.T("不足 1 分钟");
    public string UsageText
    {
        get => _usageText;
        private set => SetProperty(ref _usageText, value);
    }

    private int _workCount;
    public int WorkCount
    {
        get => _workCount;
        private set => SetProperty(ref _workCount, value);
    }

    private int _pluginCount;
    public int PluginCount
    {
        get => _pluginCount;
        private set => SetProperty(ref _pluginCount, value);
    }

    /// <summary>当前生成图片的保存目录（内置图库或用户自选文件夹）。</summary>
    public string GalleryFolderPath => _services.Gallery.SaveDirectory;

    /// <summary>设置中配置的本地 ComfyUI 目录。</summary>
    public string ComfyUIFolderPath => _services.Settings.Current.ComfyUIPath;

    public ICommand OpenLinkCommand { get; }
    public ICommand OpenGalleryFolderCommand { get; }
    public ICommand OpenComfyUIFolderCommand { get; }
    public ICommand OpenSettingsCommand { get; }
    public ICommand OpenGalleryCommand { get; }
    public ICommand OpenRecentWorkCommand { get; }
    public ICommand OpenWorkflowCommand { get; }

    public HomeViewModel(AppServices services, Action<string> navigate, Action<string> toast)
    {
        _services = services;
        _navigate = navigate;
        _toast = toast;

        OpenLinkCommand = new RelayCommand(o =>
        {
            if (o is HomeLink link) OpenLink(link.Url);
        });
        OpenGalleryFolderCommand = new RelayCommand(_ => RevealFolder(GalleryFolderPath, "图库目录"));
        OpenComfyUIFolderCommand = new RelayCommand(_ => RevealFolder(ComfyUIFolderPath, "ComfyUI 目录"));
        OpenSettingsCommand = new RelayCommand(_ => _navigate("__settings"));
        OpenGalleryCommand = new RelayCommand(_ => _navigate("__gallery"));
        OpenRecentWorkCommand = new RelayCommand(_ => _navigate("__gallery"));
        OpenWorkflowCommand = new RelayCommand(o =>
        {
            if (o is HomeWorkflow workflow && !string.IsNullOrEmpty(workflow.Id)) _navigate(workflow.Id);
        });

        _services.Gallery.Changed += (_, _) => OnUi(Refresh);
        _services.Plugins.PluginsChanged += (_, _) => OnUi(RefreshWorkflows);
        _services.Usage.Changed += (_, _) => OnUi(RefreshUsage);
        _services.Settings.SettingsChanged += (_, _) => OnUi(() => OnPropertyChanged(nameof(ComfyUIFolderPath)));
        _services.Language.LanguageChanged += (_, _) => OnUi(() =>
        {
            UsageText = FormatUsage(_services.Usage.Total);
            Workflows.Clear();
            RefreshWorkflows();
            RefreshWorkCount();
        });

        RefreshWorkCount();
        RefreshUsage();
        RefreshWorkflows();
        RefreshRecentWorks();
    }

    /// <summary>页面显示时刷新最近作品与工作流（图库可能在后台发生变化）。</summary>
    public void Refresh()
    {
        RefreshWorkCount();
        RefreshWorkflows();
        RefreshRecentWorks();
    }

    private static void OnUi(Action action)
    {
        var dispatcher = Application.Current?.Dispatcher;
        if (dispatcher is null || dispatcher.HasShutdownStarted || dispatcher.HasShutdownFinished) return;
        if (dispatcher.CheckAccess()) action();
        else dispatcher.BeginInvoke(action);
    }

    private void RefreshWorkCount()
    {
        WorkCount = _services.Gallery.Items.Count;
        PluginCount = _services.Navigation.Build().Count(t => t.Kind == NavigationKind.Plugin);
        RefreshFootprint();
    }

    /// <summary>刷新「创作足迹」：近 7 天新增数量与最常用的工作流占比。</summary>
    private void RefreshFootprint()
    {
        var items = _services.Gallery.Items;
        var total = items.Count;
        var since = DateTime.Now.AddDays(-7);
        var weekCount = items.Count(i => i.CreatedAt >= since && i.CreatedAt.Year > 2000);
        FootprintWeekText = Loc.F("近 7 天新增 {0} 张", weekCount);
        FootprintTotalText = Loc.F("累计 {0} 张作品", total);

        TopPlugins.Clear();
        if (total > 0)
        {
            var groups = items
                .GroupBy(i =>
                {
                    if (!string.IsNullOrWhiteSpace(i.PluginName)) return i.PluginName.Trim();
                    if (!string.IsNullOrWhiteSpace(i.PluginId)) return i.PluginId.Trim();
                    return Loc.T("其他");
                })
                .Select(g => new { Name = g.Key, Count = g.Count() })
                .OrderByDescending(g => g.Count)
                .ThenBy(g => g.Name, StringComparer.OrdinalIgnoreCase)
                .Take(MaxPluginShares);

            foreach (var group in groups)
            {
                var ratio = (double)group.Count / total;
                TopPlugins.Add(new HomePluginShare
                {
                    Name = group.Name,
                    CountText = $"{group.Count}{Loc.T(" 张")}",
                    ShareText = $"{ratio * 100:0}%",
                    BarWidth = Math.Max(6.0, Math.Min(96.0, 96.0 * ratio))
                });
            }
        }
        OnPropertyChanged(nameof(HasTopPlugins));
        OnPropertyChanged(nameof(HasNoTopPlugins));
    }

    private void RefreshUsage()
    {
        UsageText = FormatUsage(_services.Usage.Total);
    }

    private void RefreshWorkflows()
    {
        var desired = _services.Navigation.Build()
            .Where(t => t.Kind == NavigationKind.Plugin)
            .Take(MaxWorkflowEntries)
            .Select(t => new HomeWorkflow
            {
                Id = t.Id,
                DisplayName = t.DisplayName,
                Group = t.Group,
                IconGeometry = NavIcons.Get(t.IconKey)
            })
            .ToList();

        if (Workflows.Count == desired.Count && Workflows.Zip(desired).All(p => p.First.Id == p.Second.Id))
            return;

        Workflows.Clear();
        foreach (var item in desired) Workflows.Add(item);
        OnPropertyChanged(nameof(HasWorkflows));
        OnPropertyChanged(nameof(HasNoWorkflows));
    }

    private void RefreshRecentWorks() => _ = RefreshRecentWorksAsync();

    private async Task RefreshRecentWorksAsync()
    {
        var token = ++_recentToken;
        var items = _services.Gallery.Items.Take(RecentWorkLimit).ToList();
        var desired = new List<HomeRecentWork>(items.Count);
        for (var index = 0; index < items.Count; index++)
        {
            var item = items[index];
            var work = new HomeRecentWork(item, index + 1, _recentTileHeight);
            if (_thumbCache.TryGetValue(item.Key, out var cached)) work.Thumbnail = cached;
            desired.Add(work);
        }

        // 集合只在 UI 线程替换；缩略图随后逐张在后台解码并回填。
        // 电影带自动循环需要两份首尾相同的数据：先组成至少 12 张的循环组（图少时循环复用），再整体复制一份。
        // 重复项共享同一个 HomeRecentWork 与 BitmapImage，不会重复解码或额外占用图片内存。
        RecentWorks.Clear();
        if (desired.Count > 0)
        {
            var cycleCount = Math.Max(desired.Count, RecentReelMinCycleItems);
            var cycle = new List<HomeRecentWork>(cycleCount);
            for (var i = 0; i < cycleCount; i++) cycle.Add(desired[i % desired.Count]);
            foreach (var work in cycle) RecentWorks.Add(work);
            foreach (var work in cycle) RecentWorks.Add(work);
        }
        OnPropertyChanged(nameof(HasRecentWorks));
        OnPropertyChanged(nameof(HasNoRecentWorks));

        foreach (var work in desired)
        {
            if (work.Thumbnail is not null) continue;
            var path = _services.Gallery.GetPath(work.Item);
            var bitmap = await Task.Run(() => ImageLoader.FromFile(path, RecentThumbWidth));
            if (token != _recentToken) return;
            if (bitmap is null) continue;
            _thumbCache[work.Item.Key] = bitmap;
            if (_thumbCache.Count > 80) _thumbCache.Clear();
            work.Thumbnail = bitmap;
        }
    }

    private static string FormatUsage(TimeSpan total)
    {
        if (total.TotalMinutes < 1) return Loc.T("不足 1 分钟");
        if (total.TotalHours < 1) return Loc.F("{0} 分钟", (int)total.TotalMinutes);
        if (total.TotalDays < 1) return Loc.F("{0} 小时 {1} 分", (int)total.TotalHours, total.Minutes);
        return Loc.F("{0} 天 {1} 小时", (int)total.TotalDays, total.Hours);
    }

    private void RevealFolder(string? path, string label)
    {
        if (string.IsNullOrWhiteSpace(path) || !Directory.Exists(path))
        {
            _toast($"{label}不存在或尚未配置，可在设置中指定");
            return;
        }
        try
        {
            Process.Start(new ProcessStartInfo("explorer.exe", $"\"{path}\"") { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            _toast($"打开{label}失败：{ex.Message}");
        }
    }

    private void OpenLink(string url)
    {
        try
        {
            Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[Home] 打开链接失败：{url} {ex.Message}");
            _toast("打开链接失败");
        }
    }
}
