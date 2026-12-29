// ============================================================================
//  Lambee Art · 羊仔本地 AI 创作台
//  Copyright (c) 2026 Cooku Black (https://github.com/CookuBlack). All rights reserved.
//  Licensed under the Lambee Art Source-Available License 1.0 — output commercial use allowed; software resale prohibited.
//  Author fingerprint: LA-39FA-81B3-75DB  ·  CookuBlack  ·  Lambee Art
// ============================================================================
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using SheepComfy.App.Services;
using SheepComfy.App.Views;
using SheepComfy.Core;
using SheepComfy.Core.ComfyUI;
using SheepComfy.Core.Models;
using SheepComfy.Core.Plugins;

namespace SheepComfy.App.ViewModels;

public sealed class MainViewModel : ViewModelBase
{
    private readonly AppServices _services;
    /// <summary>共享服务入口（供对比页等视图读取本次会话的生成历史等）。</summary>
    public AppServices Services => _services;
    private readonly HistoryViewModel _historyVm;
    private readonly QueueViewModel _queueVm;
    private readonly GalleryViewModel _galleryVm;
    private readonly ImageCompareViewModel _compareVm;
    private SettingsViewModel? _settingsVm;
    private readonly HomeViewModel _homeVm;
    private readonly ResourceMonitorViewModel _resourceVm;
    private readonly GuideViewModel _guideVm;

    /// <summary>标题栏「历史」浮层的数据源（本次会话记录）。</summary>
    public HistoryViewModel History => _historyVm;
    /// <summary>标题栏「队列」浮层的数据源（全局生成队列）。</summary>
    public QueueViewModel Queue => _queueVm;
    /// <summary>图库页面（导航项「图库」）的数据源。</summary>
    public GalleryViewModel Gallery => _galleryVm;
    /// <summary>右下角资源监视悬浮窗的数据源。</summary>
    public ResourceMonitorViewModel Resources => _resourceVm;
    /// <summary>标题栏「指南」与首次启动教学引导的数据源。</summary>
    public GuideViewModel Guide => _guideVm;

    /// <summary>页面实例缓存：切换导航时复用已建好的视图，避免每次点击都重建整页造成卡顿。</summary>
    private readonly Dictionary<string, FrameworkElement> _viewCache = new();

    public ObservableCollection<NavItemViewModel> NavItems { get; } = new();

    /// <summary>按分组组织的导航磁贴（分组标题独占一行，磁贴在组内纵向排列）。</summary>
    public ObservableCollection<NavGroupViewModel> NavGroups { get; } = new();

    /// <summary>固定在导航栏底部磁贴（设置）。</summary>
    public ObservableCollection<NavItemViewModel> BottomNavItems { get; } = new();

    private NavItemViewModel? _homeNavItem;
    /// <summary>置顶显示的主页磁贴（不再混在分组列表里，也不重复显示“主页”分组标题）。</summary>
    public NavItemViewModel? HomeNavItem
    {
        get => _homeNavItem;
        private set => SetProperty(ref _homeNavItem, value);
    }

    private FrameworkElement? _currentView;
    public FrameworkElement? CurrentView
    {
        get => _currentView;
        private set => SetProperty(ref _currentView, value);
    }

    private string _currentTitle = "Lambee Art";
    public string CurrentTitle
    {
        get => _currentTitle;
        private set => SetProperty(ref _currentTitle, value);
    }

    private string _statusText = "已就绪";
    public string StatusText
    {
        get => _statusText;
        private set => SetProperty(ref _statusText, value);
    }

    private bool _statusIsOk = true;
    public bool StatusIsOk
    {
        get => _statusIsOk;
        private set => SetProperty(ref _statusIsOk, value);
    }

    private string _toastMessage = string.Empty;
    /// <summary>全局临时提示文案（错误/提醒），不覆盖标题栏的后端连接状态。</summary>
    public string ToastMessage
    {
        get => _toastMessage;
        private set => SetProperty(ref _toastMessage, value);
    }

    private bool _isToastVisible;
    public bool IsToastVisible
    {
        get => _isToastVisible;
        private set => SetProperty(ref _isToastVisible, value);
    }

    private readonly DispatcherTimer _toastTimer;
    private readonly DispatcherTimer _statusTimer;
    private int _statusProbeBusy;
    private string _activeNavId = string.Empty;
    private int _navVersion;
    private bool _shutdown;

    public ICommand NavigateCommand { get; }
    public ICommand ToggleThemeCommand { get; }

    /// <summary>主窗口显示后启动后台资源采样（只启动一次）。</summary>
    public void StartResourceMonitor() => _resourceVm.Start();

    /// <summary>设置页首次打开时才构建，避免模型目录检测与回收站扫描拖慢启动。</summary>
    private SettingsViewModel SettingsVm => _settingsVm ??= new SettingsViewModel(_services, RebuildNavigation, _resourceVm);

    private bool _isNavPinned = true;
    /// <summary>导航栏是否被固定（默认展开固定，用户可点图钉收起）。</summary>
    public bool IsNavPinned
    {
        get => _isNavPinned;
        set => SetProperty(ref _isNavPinned, value);
    }

    private bool _isNavExpanded;
    /// <summary>导航栏当前是否展开（固定或鼠标悬停时展开）。</summary>
    public bool IsNavExpanded
    {
        get => _isNavExpanded;
        set => SetProperty(ref _isNavExpanded, value);
    }

    private bool _isDarkTheme = true;
    /// <summary>当前是否为深色主题（用于标题栏切换按钮的图标）。</summary>
    public bool IsDarkTheme
    {
        get => _isDarkTheme;
        set => SetProperty(ref _isDarkTheme, value);
    }

    // ===== 标题栏浮层（历史 / 队列） =====

    private bool _isHistoryPanelOpen;
    public bool IsHistoryPanelOpen
    {
        get => _isHistoryPanelOpen;
        private set
        {
            if (!SetProperty(ref _isHistoryPanelOpen, value)) return;
            OnPropertyChanged(nameof(IsAnyPanelOpen));
            _historyVm.SetPanelOpen(value);
        }
    }

    private bool _isQueuePanelOpen;
    public bool IsQueuePanelOpen
    {
        get => _isQueuePanelOpen;
        private set
        {
            if (SetProperty(ref _isQueuePanelOpen, value))
                OnPropertyChanged(nameof(IsAnyPanelOpen));
        }
    }

    public bool IsAnyPanelOpen => _isHistoryPanelOpen || _isQueuePanelOpen;

    /// <summary>标题栏历史角标：本次会话记录条数。</summary>
    public int SessionHistoryCount => _services.History.Count;
    public bool HasSessionHistory => SessionHistoryCount > 0;
    public string SessionHistoryBadgeText => SessionHistoryCount > 99 ? "99+" : SessionHistoryCount.ToString();

    public ICommand ToggleHistoryPanelCommand { get; }
    public ICommand ToggleQueuePanelCommand { get; }
    public ICommand OpenGuideCommand { get; }
    public ICommand OpenBackendSettingsCommand { get; }
    /// <summary>打开 GitHub 官方仓库（作者：Cooku Black），用户可在仓库页点 Star 支持作者。</summary>
    public ICommand OpenRepositoryCommand { get; }

    public MainViewModel(AppServices services)
    {
        _services = services;
        _compareVm = new ImageCompareViewModel();
        _historyVm = new HistoryViewModel(services, id => _ = NavigateByIdAsync(id));
        _queueVm = new QueueViewModel(services);
        _galleryVm = new GalleryViewModel(services, id => _ = NavigateByIdAsync(id), ShowToast, _compareVm);
        _resourceVm = new ResourceMonitorViewModel(services, ShowToast);
        _homeVm = new HomeViewModel(services, id => _ = NavigateByIdAsync(id), ShowToast);
        _guideVm = new GuideViewModel(services);
        _guideVm.SettingsTabRequested += tab => _ = OpenSettingsTabAsync(tab);

        _toastTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(4) };
        _toastTimer.Tick += (_, _) =>
        {
            _toastTimer.Stop();
            IsToastVisible = false;
        };
        _statusTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(8) };
        _statusTimer.Tick += (_, _) =>
        {
            // 定时刷新后端连接状态：后端晚启动或中途崩溃时，标题栏胶囊不会一直停在旧状态
            if (_services.ProcessManager.State != ComfyProcessState.Starting)
                UpdateStatus(silent: true);
        };
        _statusTimer.Start();

        NavigateCommand = new RelayCommand(o =>
        {
            if (o is NavItemViewModel item && !item.IsSeparator) _ = NavigateAsync(item);
        });
        ToggleThemeCommand = new RelayCommand(_ => _services.Theme.Toggle());
        ToggleHistoryPanelCommand = new RelayCommand(_ =>
        {
            var open = !IsHistoryPanelOpen;
            IsQueuePanelOpen = false;
            IsHistoryPanelOpen = open;
        });
        ToggleQueuePanelCommand = new RelayCommand(_ =>
        {
            var open = !IsQueuePanelOpen;
            IsHistoryPanelOpen = false;
            IsQueuePanelOpen = open;
        });
        OpenGuideCommand = new RelayCommand(_ =>
        {
            ClosePanels();
            _guideVm.Open(firstRun: false);
        });
        OpenBackendSettingsCommand = new RelayCommand(_ => _ = OpenBackendSettingsAsync());
        OpenRepositoryCommand = new RelayCommand(_ =>
        {
            try { Process.Start(new ProcessStartInfo(WorkFingerprint.RepositoryUrl) { UseShellExecute = true }); }
            catch { /* 无法拉起浏览器时不影响应用使用 */ }
        });

        _services.History.EntriesChanged += (_, _) => OnUi(RaiseHistoryBadgeChanged);
        _services.Theme.ThemeChanged += (_, name) => OnUi(() => IsDarkTheme = name != "Light");
        IsDarkTheme = _services.Theme.CurrentTheme != "Light";
        _services.Language.LanguageChanged += (_, _) => OnUi(OnLanguageChanged);

        _services.Plugins.PluginsChanged += (_, _) => OnUi(RebuildNavigation);
        _services.Settings.SettingsChanged += (_, _) => UpdateStatus();
        _services.BackendChanged += (_, _) => OnUi(() =>
        {
            // 后端客户端重建时会卸载全部插件，旧插件视图绑定的是已释放的 ViewModel，必须丢弃缓存。
            foreach (var key in _viewCache.Keys.Where(k => k.StartsWith("__plugin:", StringComparison.Ordinal)).ToList())
                _viewCache.Remove(key);
            RebuildNavigation();
            UpdateStatus();
        });
        _services.ProcessManager.StateChanged += (_, state) => OnUi(() =>
        {
            var isMock = _services.Settings.Current.UseMockBackend;
            StatusText = Loc.T(state switch
            {
                ComfyProcessState.Starting => "正在启动后端…",
                ComfyProcessState.Running => "后端已就绪",
                ComfyProcessState.Unhealthy => "后端响应超时",
                ComfyProcessState.Error => "后端启动失败",
                _ => isMock ? "演示模式 · 已就绪" : "后端未连接"
            });
            // 演示模式不依赖本地后端进程，状态胶囊应始终为正常色
            StatusIsOk = state is ComfyProcessState.Running || (isMock && state is ComfyProcessState.Stopped);
        });
        _services.ProcessManager.ErrorOccurred += (_, message) => OnUi(() =>
        {
            ShowToast(message);
            UpdateStatus(silent: true);
        });

        RebuildNavigation();
        UpdateStatus();

        var first = NavItems.FirstOrDefault(n => !n.IsSeparator);
        if (first is not null) _ = NavigateAsync(first);
    }

    private void RebuildNavigation()
    {
        NavItems.Clear();
        NavGroups.Clear();
        BottomNavItems.Clear();
        HomeNavItem = null;
        var targets = _services.Navigation.Build();

        NavGroupViewModel? group = null;
        string? lastGroup = null;
        foreach (var target in targets.OrderBy(t => t.Order))
        {
            var item = new NavItemViewModel
            {
                Id = target.Id,
                DisplayName = Loc.T(target.DisplayName),
                IconGeometry = NavIcons.Get(target.IconKey),
                Kind = target.Kind
            };

            NavItems.Add(item);

            // 主页单独置顶显示在导航栏最上方，不参与分组与组内拖动
            if (target.Kind == NavigationKind.Home)
            {
                HomeNavItem = item;
                continue;
            }

            // 设置固定放在导航栏底部，不参与上方分组滚动
            if (target.Kind == NavigationKind.Settings)
            {
                BottomNavItems.Add(item);
                continue;
            }

            if (target.Group != lastGroup)
            {
                group = new NavGroupViewModel
                {
                    Title = Loc.T(target.Group),
                    ShowDivider = NavGroups.Count > 0
                };
                NavGroups.Add(group);
                lastGroup = target.Group;
            }

            group?.Items.Add(item);
        }

        // 应用用户自定义的组内顺序（仅在同一分组内部生效，不跨组移动）
        foreach (var g in NavGroups) ApplySavedOrder(g);
    }

    private static int IndexOfId(IReadOnlyList<string> order, string id)
    {
        for (var i = 0; i < order.Count; i++)
            if (string.Equals(order[i], id, StringComparison.OrdinalIgnoreCase)) return i;
        return -1;
    }

    /// <summary>按设置里保存的 Id 顺序重排同一分组内的导航项；未记录的项保持原有相对顺序排在后面。</summary>
    private void ApplySavedOrder(NavGroupViewModel group)
    {
        var order = _services.Settings.Current.NavItemOrder;
        if (order.Count == 0 || group.Items.Count < 2) return;

        var sorted = group.Items
            .Select((item, index) => (item, index, rank: IndexOfId(order, item.Id)))
            .OrderBy(x => x.rank < 0 ? int.MaxValue : x.rank)
            .ThenBy(x => x.index)
            .Select(x => x.item)
            .ToList();

        for (var i = 0; i < sorted.Count; i++)
        {
            var current = group.Items.IndexOf(sorted[i]);
            if (current != i) group.Items.Move(current, i);
        }
    }

    /// <summary>把当前各分组内的导航顺序写入设置（仅写文件，不触发全局设置刷新）。</summary>
    public void SaveNavOrder()
    {
        var order = new List<string>();
        foreach (var group in NavGroups)
            foreach (var item in group.Items)
                order.Add(item.Id);

        _services.Settings.Current.NavItemOrder = order;
        _services.Settings.SaveQuiet();
    }

    private void UpdateStatus(bool silent = false)
    {
        if (_services.Settings.Current.UseMockBackend)
        {
            StatusText = Loc.T("演示模式 · 已就绪");
            StatusIsOk = true;
            return;
        }

        // 上一次探测还没返回时跳过，避免定时刷新叠加请求
        if (Interlocked.Exchange(ref _statusProbeBusy, 1) == 1) return;

        if (!silent)
        {
            StatusText = Loc.T("正在检测后端…");
            StatusIsOk = false;
        }

        _ = Task.Run(async () =>
        {
            try
            {
                var status = await _services.ComfyClient.GetStatusAsync();
                OnUi(() =>
                {
                    StatusText = Loc.T(status.IsAvailable ? "已就绪" : "后端未连接");
                    StatusIsOk = status.IsAvailable;
                });
            }
            finally
            {
                Interlocked.Exchange(ref _statusProbeBusy, 0);
            }
        });
    }

    /// <summary>把回调安全切回 UI 线程；应用已开始关闭时静默跳过，避免退出期触发 Dispatcher 异常。</summary>
    private static void OnUi(Action action)
    {
        var dispatcher = Application.Current?.Dispatcher;
        if (dispatcher is null || dispatcher.HasShutdownStarted || dispatcher.HasShutdownFinished) return;
        if (dispatcher.CheckAccess()) action();
        else dispatcher.BeginInvoke(action);
    }

    /// <summary>显示全局临时提示（几秒后自动消失），不占用后端状态胶囊。</summary>
    public void ShowToast(string message) => OnUi(() =>
    {
        ToastMessage = message;
        IsToastVisible = true;
        _toastTimer.Stop();
        _toastTimer.Start();
    });

    private async Task NavigateByIdAsync(string id)
    {
        var item = NavItems.FirstOrDefault(n => !n.IsSeparator && n.Id == id);
        if (item is not null) await NavigateAsync(item);
    }

    /// <summary>标题栏状态胶囊：跳转到设置页并直接打开「后端」标签。</summary>
    private Task OpenBackendSettingsAsync() => OpenSettingsTabAsync("backend");

    /// <summary>跳转到设置页并打开指定二级标签（指南内快捷入口同样复用）。</summary>
    private async Task OpenSettingsTabAsync(string tab)
    {
        await NavigateByIdAsync("__settings");
        if (CurrentView is SettingsView settingsView) settingsView.ShowTab(tab);
    }

    private async Task NavigateAsync(NavItemViewModel item)
    {
        ClosePanels();
        var version = ++_navVersion;
        _activeNavId = item.Id;
        foreach (var nav in NavItems) nav.IsActive = ReferenceEquals(nav, item);

        switch (item.Kind)
        {
            case NavigationKind.Home:
                CurrentTitle = Loc.T("首页");
                CurrentView = GetCachedView("__home", () => new HomeView { DataContext = _homeVm });
                break;

            case NavigationKind.Gallery:
                CurrentTitle = Loc.T("图库");
                try
                {
                    CurrentView = GetCachedView("__gallery", () => new GalleryView { DataContext = _galleryVm });
                }
                catch (Exception ex)
                {
                    AppLog.Write("图库页面加载失败", ex);
                    ShowToast($"图库页面加载失败：{ex.Message}");
                }
                break;

            case NavigationKind.ImageCompare:
                CurrentTitle = Loc.T("图像对比");
                try
                {
                    CurrentView = GetCachedView("__compare", () => new ImageCompareView { DataContext = _compareVm });
                }
                catch (Exception ex)
                {
                    AppLog.Write("图像对比页面加载失败", ex);
                    ShowToast($"图像对比页面加载失败：{ex.Message}");
                }
                break;

            case NavigationKind.Settings:
                CurrentTitle = Loc.T("设置");
                SettingsVm.SyncPlugins();
                SettingsVm.RefreshWorkflowParameters();
                CurrentView = GetCachedView("__settings", () => new SettingsView { DataContext = SettingsVm });
                break;

            case NavigationKind.Plugin:
                await NavigateToPluginAsync(item.Id, version);
                break;
        }
    }

    private void OnLanguageChanged()
    {
        RebuildNavigation();
        var active = NavItems.FirstOrDefault(n => !n.IsSeparator && n.Id == _activeNavId);
        if (active is not null)
        {
            foreach (var nav in NavItems) nav.IsActive = ReferenceEquals(nav, active);
            CurrentTitle = active.Kind switch
            {
                NavigationKind.Home => Loc.T("首页"),
                NavigationKind.Gallery => Loc.T("图库"),
                NavigationKind.ImageCompare => Loc.T("图像对比"),
                NavigationKind.Settings => Loc.T("设置"),
                NavigationKind.Plugin => Loc.T(active.DisplayName),
                _ => CurrentTitle
            };
        }
        UpdateStatus();
    }

    /// <summary>收起标题栏的所有浮层（历史 / 队列）。</summary>
    public void ClosePanels()
    {
        IsHistoryPanelOpen = false;
        IsQueuePanelOpen = false;
    }

    private void RaiseHistoryBadgeChanged()
    {
        OnPropertyChanged(nameof(SessionHistoryCount));
        OnPropertyChanged(nameof(HasSessionHistory));
        OnPropertyChanged(nameof(SessionHistoryBadgeText));
    }

    private FrameworkElement GetCachedView(string key, Func<FrameworkElement> factory)
    {
        if (_viewCache.TryGetValue(key, out var cached)) return cached;
        var view = factory();
        _viewCache[key] = view;
        return view;
    }

    private async Task NavigateToPluginAsync(string pluginId, int version)
    {
        var metadata = _services.Plugins.All.FirstOrDefault(p => p.Id == pluginId);
        if (metadata is null)
        {
            if (version != _navVersion || _activeNavId != pluginId) return;
            CurrentTitle = Loc.T("插件不可用");
            CurrentView = new TextBlock { Text = Loc.T("插件清单已丢失，请检查 plugins 目录。"), Margin = new Thickness(24) };
            return;
        }

        try
        {
            var context = new PluginContext(
                metadata.Id,
                metadata.DisplayName,
                _services.Settings.DataRoot,
                metadata.PluginDirectory,
                _services.ComfyClient,
                _services.History,
                _services.Queue,
                _services.Settings,
                _services.WorkflowParameters,
                ShowToast);

            var plugin = await _services.Plugins.LoadAsync(metadata, context);
            // 加载期间用户已切到别的页面时丢弃本次导航结果，避免晚到的插件页覆盖当前页。
            if (version != _navVersion || _activeNavId != pluginId) return;
            CurrentTitle = Loc.T(metadata.DisplayName);
            CurrentView = GetCachedView("__plugin:" + pluginId, () => plugin.CreateView());
        }
        catch (Exception ex)
        {
            AppLog.Write($"插件加载失败：{metadata.DisplayName}", ex);
            if (version != _navVersion || _activeNavId != pluginId) return;
            CurrentTitle = Loc.T("插件加载失败");
            CurrentView = new TextBlock
            {
                Text = Loc.F("{0} 加载失败：{1}", metadata.DisplayName, ex.Message),
                Foreground = Application.Current?.Resources["Error"] as System.Windows.Media.Brush,
                Margin = new Thickness(24),
                TextWrapping = TextWrapping.Wrap
            };
        }
    }

    /// <summary>主窗口关闭时停止后台定时器与资源采样，避免退出期间继续触发界面回调。</summary>
    public void Shutdown()
    {
        if (_shutdown) return;
        _shutdown = true;
        _statusTimer.Stop();
        _toastTimer.Stop();
        _resourceVm.Dispose();
        _viewCache.Clear();
    }
}
