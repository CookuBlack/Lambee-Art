// ============================================================================
//  Lambee Art · 羊仔本地 AI 创作台
//  Copyright (c) 2026 Cooku Black (https://github.com/CookuBlack). All rights reserved.
//  Licensed under the Lambee Art Source-Available License 1.0 — output commercial use allowed; software resale prohibited.
//  Author fingerprint: LA-6FF1-4379-118A  ·  CookuBlack  ·  Lambee Art
// ============================================================================
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Reflection;
using System.Windows.Input;
using SheepComfy.App.Services;
using SheepComfy.Core;
using SheepComfy.Core.ComfyUI;
using SheepComfy.Core.Models;
using SheepComfy.Core.Plugins;
using SheepComfy.Core.Services;

namespace SheepComfy.App.ViewModels;

public sealed class SettingsViewModel : ViewModelBase
{
    private readonly AppServices _services;
    private readonly Action _onPluginsChanged;
    private readonly ResourceMonitorViewModel _resourceMonitor;

    // ===== 关于（作者署名、GitHub 仓库链接与版权指纹） =====

    /// <summary>当前应用版本号（如 1.0.0）。</summary>
    public string AppDisplayVersion { get; } = ResolveAppVersion();

    /// <summary>GitHub 官方仓库地址。</summary>
    public string GitHubRepositoryUrl => WorkFingerprint.RepositoryUrl;

    /// <summary>界面展示用的仓库短地址。</summary>
    public string GitHubRepositoryDisplay => WorkFingerprint.RepositoryUrl.Replace("https://", string.Empty).TrimEnd('/');

    /// <summary>作者署名。</summary>
    public string AuthorDisplay => $"{WorkFingerprint.AuthorName} (@{WorkFingerprint.AuthorHandle})";

    /// <summary>版权声明原文。</summary>
    public string CopyrightDisplay => WorkFingerprint.CopyrightNotice;

    /// <summary>许可名称（产出可商用，禁止倒卖软件本体）。</summary>
    public string LicenseDisplay => WorkFingerprint.LicenseName;

    /// <summary>项目主指纹，用于追溯原作者。</summary>
    public string CopyrightFingerprint => WorkFingerprint.MasterFingerprint;

    /// <summary>打开 GitHub 官方仓库（点 Star 支持作者）。</summary>
    public ICommand OpenRepositoryCommand { get; }

    private static string ResolveAppVersion()
    {
        var assembly = typeof(SettingsViewModel).Assembly;
        try
        {
            var info = assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
            if (!string.IsNullOrWhiteSpace(info))
            {
                var plus = info.IndexOf('+');
                return plus > 0 ? info[..plus] : info;
            }
        }
        catch
        {
            // 读取版本元数据失败时退回程序集版本号
        }
        return assembly.GetName().Version?.ToString(3) ?? "1.0.0";
    }

    /// <summary>是否显示右下角资源监视悬浮球：立即生效并持久化到设置。</summary>
    public bool ShowResourceMonitor
    {
        get => _resourceMonitor.IsMonitorVisible;
        set
        {
            if (_resourceMonitor.IsMonitorVisible == value) return;
            _resourceMonitor.IsMonitorVisible = value;
            OnPropertyChanged();
        }
    }

    public ObservableCollection<PluginSettingViewModel> Plugins { get; } = new();

    /// <summary>支持恢复默认值的工作流参数分组。</summary>
    public ObservableCollection<WorkflowParameterItemViewModel> WorkflowParameters { get; } = new();

    private string _workflowParameterMessage = string.Empty;
    public string WorkflowParameterMessage
    {
        get => _workflowParameterMessage;
        private set => SetProperty(ref _workflowParameterMessage, value);
    }

    private bool _useMockBackend;
    public bool UseMockBackend
    {
        get => _useMockBackend;
        set
        {
            if (!SetProperty(ref _useMockBackend, value) || _loading) return;
            PersistSettings();
            ScheduleBackendApply(80);
        }
    }

    private string _backendStartMode = "Auto";

    /// <summary>自动启动模式：应用打开时自动拉起 ComfyUI。</summary>
    public bool IsAutoStartMode
    {
        get => _backendStartMode == "Auto";
        set { if (value) SetBackendStartMode("Auto"); }
    }

    /// <summary>手动启动模式：用户自己打开 ComfyUI，应用只负责连接。</summary>
    public bool IsManualStartMode
    {
        get => _backendStartMode == "Manual";
        set { if (value) SetBackendStartMode("Manual"); }
    }

    public string BackendStartModeHint => Loc.T(_backendStartMode == "Auto"
        ? "应用启动时会自动在后台拉起 ComfyUI（已关闭控制台进度条输出，避免 Windows 下日志刷新导致的崩溃）。"
        : "应用不会自动启动后端，只探测并连接你手动打开的 ComfyUI（例如通过秋叶启动器或命令行启动）。");

    /// <summary>点选即生效并持久化启动方式，下次打开应用仍保持上次选择的模式。</summary>
    private void SetBackendStartMode(string mode)
    {
        if (_backendStartMode == mode) return;
        _backendStartMode = mode;
        OnPropertyChanged(nameof(IsAutoStartMode));
        OnPropertyChanged(nameof(IsManualStartMode));
        OnPropertyChanged(nameof(BackendStartModeHint));
        if (_loading) return;

        var s = _services.Settings.Current;
        var auto = mode == "Auto";
        if (string.Equals(s.BackendStartMode, mode, StringComparison.OrdinalIgnoreCase) && s.AutoStartBackend == auto)
            return;
        s.BackendStartMode = mode;
        s.AutoStartBackend = auto;
        // 先静默落盘，再延迟应用：切到手动模式时立即停止由本软件自动拉起的后端，切回自动模式时按需拉起后端。
        _services.Settings.SaveQuiet();
        ScheduleBackendApply(80);
    }

    private bool _loading;
    private bool _isSystemTheme;
    public bool IsSystemTheme
    {
        get => _isSystemTheme;
        set
        {
            if (!SetProperty(ref _isSystemTheme, value)) return;
            if (value)
            {
                IsDarkTheme = false;
                IsLightTheme = false;
                ApplyTheme("System");
            }
        }
    }

    public string ThemeHint => Loc.T(_services.Theme.ThemeMode switch
    {
        "System" => "当前跟随 Windows 系统的浅色 / 深色设置，系统切换外观时应用会自动同步。",
        "Dark" => "固定使用深色主题（纯灰质感）。",
        _ => "固定使用浅色主题（奶白暖调）。"
    });

    /// <summary>界面语言：简体中文。</summary>
    public bool IsChineseLanguage
    {
        get => !_services.Language.IsEnglish;
        set { if (value) ApplyLanguage(LanguageService.Chinese); }
    }

    /// <summary>界面语言：English。</summary>
    public bool IsEnglishLanguage
    {
        get => _services.Language.IsEnglish;
        set { if (value) ApplyLanguage(LanguageService.English); }
    }

    public string LanguageHint => Loc.T("界面语言切换后立即生效，并会记住你的选择；模型名称与提示词保持原文。");

    private void ApplyLanguage(string language)
    {
        if (_loading || string.Equals(_services.Language.Language, language, StringComparison.OrdinalIgnoreCase)) return;
        _services.Language.SetLanguage(language);
    }

    private void SyncLanguageSelection()
    {
        void Sync()
        {
            OnPropertyChanged(nameof(IsChineseLanguage));
            OnPropertyChanged(nameof(IsEnglishLanguage));
            OnPropertyChanged(nameof(LanguageHint));
            OnPropertyChanged(nameof(ThemeHint));
            OnPropertyChanged(nameof(BackendStartModeHint));
            OnPropertyChanged(nameof(ModelDownloadSummary));
            foreach (var plugin in Plugins) plugin.RefreshLocalization();
            RefreshModelDownloads();
            RecycleMessage = string.Empty;
            OnPropertyChanged(nameof(RecycleSummary));
            foreach (var item in RecycleItems) item.RefreshLocalization();
        }

        var dispatcher = System.Windows.Application.Current?.Dispatcher;
        if (dispatcher is null || dispatcher.CheckAccess()) Sync();
        else dispatcher.Invoke(Sync);
    }

    private bool _isDarkTheme;
    public bool IsDarkTheme
    {
        get => _isDarkTheme;
        set
        {
            if (!SetProperty(ref _isDarkTheme, value)) return;
            if (value)
            {
                IsSystemTheme = false;
                IsLightTheme = false;
                ApplyTheme("Dark");
            }
        }
    }

    private bool _isLightTheme;
    public bool IsLightTheme
    {
        get => _isLightTheme;
        set
        {
            if (!SetProperty(ref _isLightTheme, value)) return;
            if (value)
            {
                IsSystemTheme = false;
                IsDarkTheme = false;
                ApplyTheme("Light");
            }
        }
    }

    /// <summary>标题栏快捷切换主题后，设置页的主题选项与说明文字保持同步（不重复应用主题）。</summary>
    private void SyncThemeSelection()
    {
        void Sync()
        {
            var mode = _services.Theme.ThemeMode;
            _isSystemTheme = mode == "System";
            _isDarkTheme = mode == "Dark";
            _isLightTheme = mode == "Light";
            OnPropertyChanged(nameof(IsSystemTheme));
            OnPropertyChanged(nameof(IsDarkTheme));
            OnPropertyChanged(nameof(IsLightTheme));
            OnPropertyChanged(nameof(ThemeHint));
        }

        var dispatcher = System.Windows.Application.Current?.Dispatcher;
        if (dispatcher is null || dispatcher.CheckAccess()) Sync();
        else dispatcher.Invoke(Sync);
    }

    /// <summary>供外部（设置页主题选项）在圆形揭示过渡开始后选择主题模式。</summary>
    public void SelectTheme(string mode)
    {
        if (_loading || _services.Theme.ThemeMode == mode) return;
        switch (mode)
        {
            case "System": IsSystemTheme = true; break;
            case "Dark": IsDarkTheme = true; break;
            case "Light": IsLightTheme = true; break;
        }
    }

    /// <summary>点选即切换并持久化主题。</summary>
    private void ApplyTheme(string theme)
    {
        if (_loading || _services.Theme.ThemeMode == theme) return;
        _services.Theme.Set(theme);
        OnPropertyChanged(nameof(ThemeHint));
    }

    private bool _galleryIncludeSubfolders;
    /// <summary>图库是否完全展开子文件夹（原图库工具栏「全部展开」入口，现统一放到设置中）。</summary>
    public bool GalleryIncludeSubfolders
    {
        get => _galleryIncludeSubfolders;
        set
        {
            if (!SetProperty(ref _galleryIncludeSubfolders, value) || _loading) return;
            PersistSettings();
        }
    }

    private string _comfyUIPath = string.Empty;
    public string ComfyUIPath
    {
        get => _comfyUIPath;
        set
        {
            if (!SetProperty(ref _comfyUIPath, value) || _loading) return;
            ScheduleSettingsSave();
        }
    }

    private string _comfyUIPython = "python";
    public string ComfyUIPython
    {
        get => _comfyUIPython;
        set
        {
            if (!SetProperty(ref _comfyUIPython, value) || _loading) return;
            ScheduleSettingsSave();
        }
    }

    private string _comfyUIArgs = "--listen 127.0.0.1 --preview-method auto";
    public string ComfyUIArgs
    {
        get => _comfyUIArgs;
        set
        {
            if (!SetProperty(ref _comfyUIArgs, value) || _loading) return;
            ScheduleSettingsSave();
        }
    }

    private int _comfyUIPort = 8188;
    public int ComfyUIPort
    {
        get => _comfyUIPort;
        set
        {
            if (!SetProperty(ref _comfyUIPort, value)) return;
            var text = value.ToString();
            if (!string.Equals(_comfyUIPortText, text, StringComparison.Ordinal))
            {
                _comfyUIPortText = text;
                OnPropertyChanged(nameof(ComfyUIPortText));
            }
            OnPropertyChanged(nameof(IsPortValid));
        }
    }

    private string _comfyUIPortText = "8188";
    /// <summary>端口输入框文本：允许输入过程中暂时为空/不完整，仅在合法时写入设置并重建连接。</summary>
    public string ComfyUIPortText
    {
        get => _comfyUIPortText;
        set
        {
            if (!SetProperty(ref _comfyUIPortText, value)) return;
            var valid = int.TryParse(value.Trim(), out var parsed) && parsed is > 0 and <= 65535;
            if (valid && parsed != _comfyUIPort)
            {
                _comfyUIPort = parsed;
                OnPropertyChanged(nameof(ComfyUIPort));
            }
            OnPropertyChanged(nameof(IsPortValid));
            if (!valid || _loading) return;
            ScheduleSettingsSave();
            ScheduleBackendApply(600);
        }
    }

    public bool IsPortValid => int.TryParse(_comfyUIPortText.Trim(), out var port) && port is > 0 and <= 65535;

    private string _modelsDirectory = string.Empty;
    public string ModelsDirectory
    {
        get => _modelsDirectory;
        set
        {
            if (!SetProperty(ref _modelsDirectory, value) || _loading) return;
            ScheduleSettingsSave(refreshModels: true);
        }
    }

    private bool _exportFirstPassImage = true;
    /// <summary>二次采样时同时保留一次采样图，用于单独查看与滑动对比。</summary>
    public bool ExportFirstPassImage
    {
        get => _exportFirstPassImage;
        set
        {
            if (!SetProperty(ref _exportFirstPassImage, value) || _loading) return;
            PersistSettings();
        }
    }

    private string _connectionStatus = string.Empty;
    public string ConnectionStatus
    {
        get => _connectionStatus;
        private set => SetProperty(ref _connectionStatus, value);
    }

    public ICommand BrowsePathCommand { get; }
    public ICommand BrowseModelsDirectoryCommand { get; }
    public ICommand TestConnectionCommand { get; }

    // ===== 本地工作流基本模型下载 =====
    public ObservableCollection<ModelDownloadGroupViewModel> ModelDownloadGroups { get; } = new();

    private string _modelDownloadSummary = string.Empty;
    public string ModelDownloadSummary
    {
        get => _modelDownloadSummary;
        private set => SetProperty(ref _modelDownloadSummary, value);
    }

    private string _modelDownloadMessage = string.Empty;
    public string ModelDownloadMessage
    {
        get => _modelDownloadMessage;
        private set => SetProperty(ref _modelDownloadMessage, value);
    }

    public ICommand OpenModelLinkCommand { get; }
    public ICommand CopyModelGroupLinksCommand { get; }
    public ICommand RefreshModelDownloadsCommand { get; }

    // ===== 回收站（最长保留 30 天） =====
    /// <summary>回收站条目（按删除时间倒序，缩略图异步加载）。</summary>
    public ObservableCollection<RecycleBinItemViewModel> RecycleItems { get; } = new();

    public ICommand RestoreRecycleCommand { get; }
    public ICommand DeleteRecyclePermanentlyCommand { get; }
    public ICommand EmptyRecycleCommand { get; }
    public ICommand ViewRecycleCommand { get; }

    private bool _openingRecycleViewer;
    private int _recycleCount;
    private long _recycleBytes;
    private int _recycleRefreshVersion;
    private bool _suppressRecycleRefresh;
    private bool _recycleTabActive;

    public string RecycleSummary
    {
        get
        {
            var size = FormatRecycleSize(_recycleBytes);
            if (_services.Language.IsEnglish)
                return _recycleCount == 1 ? $"1 image · {size}" : $"{_recycleCount} images · {size}";
            return Loc.F("{0} 张图片 · {1}", _recycleCount, size);
        }
    }
    public bool HasRecycleItems => _recycleCount > 0;
    public bool IsRecycleEmpty => _recycleCount == 0;

    private string _recycleMessage = string.Empty;
    public string RecycleMessage
    {
        get => _recycleMessage;
        private set
        {
            if (!SetProperty(ref _recycleMessage, value)) return;
            OnPropertyChanged(nameof(HasRecycleMessage));
        }
    }

    public bool HasRecycleMessage => !string.IsNullOrWhiteSpace(_recycleMessage);

    /// <summary>刷新回收站列表：先清理过期（超过 30 天）条目，再重建列表并异步解码小缩略图。</summary>
    public void RefreshRecycle(bool loadThumbnails = false)
    {
        if (_suppressRecycleRefresh) return;
        var version = ++_recycleRefreshVersion;
        _services.Recycle.PurgeExpired(notify: false);
        var entries = _services.Recycle.Entries;

        RecycleItems.Clear();
        long totalBytes = 0;
        foreach (var entry in entries)
        {
            RecycleItems.Add(new RecycleBinItemViewModel(entry));
            try
            {
                if (File.Exists(entry.StoredPath)) totalBytes += new FileInfo(entry.StoredPath).Length;
            }
            catch
            {
                // 统计大小失败不影响列表显示
            }
        }

        _recycleCount = entries.Count;
        _recycleBytes = totalBytes;
        OnPropertyChanged(nameof(RecycleSummary));
        OnPropertyChanged(nameof(HasRecycleItems));
        OnPropertyChanged(nameof(IsRecycleEmpty));

        // 缩略图只在回收站标签页真正打开时解码，避免启动阶段无谓的磁盘 I/O 拖慢首页。
        if (loadThumbnails && _recycleTabActive)
            _ = LoadRecycleThumbnailsAsync(version);
    }

    private async Task LoadRecycleThumbnailsAsync(int version)
    {
        foreach (var item in RecycleItems.ToList())
        {
            if (version != _recycleRefreshVersion) return;
            var path = item.Entry.StoredPath;
            var thumb = await Task.Run(() =>
            {
                try
                {
                    return ImageLoader.FromFile(path, 160, 120);
                }
                catch
                {
                    return null;
                }
            });
            if (version != _recycleRefreshVersion) return;
            item.Thumbnail = thumb;
        }
    }

    private void RunRecycleAction(Action action)
    {
        _suppressRecycleRefresh = true;
        try
        {
            action();
        }
        finally
        {
            _suppressRecycleRefresh = false;
        }
        RecycleMessage = string.Empty;
        RefreshRecycle(loadThumbnails: _recycleTabActive);
    }

    private void RestoreRecycleItem(RecycleBinItemViewModel? item)
    {
        if (item is null) return;
        var ok = false;
        RunRecycleAction(() => ok = _services.Gallery.RestoreFromRecycle(item.Entry));
        RecycleMessage = ok
            ? Loc.F("已恢复「{0}」到原位置", item.FileName)
            : Loc.F("恢复失败：「{0}」可能正被占用或原位置不可写", item.FileName);
    }

    private void DeleteRecycleItemPermanently(RecycleBinItemViewModel? item)
    {
        if (item is null) return;
        if (!Views.ConfirmDialog.Show(
                Loc.T("彻底删除"),
                Loc.F("彻底删除后无法恢复，确定删除「{0}」吗？", item.FileName),
                Loc.IsEnglish ? "Delete" : "彻底删除",
                Loc.T("取消")))
            return;

        var ok = false;
        RunRecycleAction(() => ok = _services.Recycle.DeletePermanently(item.Entry));
        RecycleMessage = ok
            ? Loc.F("已彻底删除「{0}」", item.FileName)
            : Loc.F("彻底删除失败：「{0}」可能正被占用", item.FileName);
    }

    private void EmptyRecycle()
    {
        var count = RecycleItems.Count;
        if (count == 0) return;
        if (!Views.ConfirmDialog.Show(
                Loc.T("清空回收站"),
                Loc.F("确定要彻底删除回收站中的 {0} 张图片吗？此操作无法撤销。", count),
                Loc.IsEnglish ? "Empty" : "清空",
                Loc.T("取消")))
            return;

        var removed = 0;
        RunRecycleAction(() => removed = _services.Recycle.Empty());
        RecycleMessage = removed > 0
            ? Loc.T("已清空回收站")
            : Loc.T("清空回收站失败：部分图片可能正被占用");
    }

    /// <summary>点开回收站图片：后台解码原图后复用全屏大图查看器（滚轮缩放 / 拖拽平移）。</summary>
    private void ViewRecycleItem(RecycleBinItemViewModel? item)
    {
        if (item is null || _openingRecycleViewer) return;
        _ = ViewRecycleItemAsync(item);
    }

    private async Task ViewRecycleItemAsync(RecycleBinItemViewModel item)
    {
        _openingRecycleViewer = true;
        try
        {
            var path = item.Entry.StoredPath;
            if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
            {
                RecycleMessage = Loc.F("图片文件已不存在：「{0}」", item.FileName);
                return;
            }
            System.Windows.Input.Mouse.OverrideCursor = System.Windows.Input.Cursors.Wait;
            var image = await Task.Run(() => ImageLoader.FromFile(path));
            System.Windows.Input.Mouse.OverrideCursor = null;
            if (image is null)
            {
                RecycleMessage = Loc.F("无法读取图片：「{0}」", item.FileName);
                return;
            }
            Views.ImageViewerWindow.Show(System.Windows.Application.Current?.MainWindow, image, item.FileName);
        }
        catch (Exception ex)
        {
            RecycleMessage = Loc.F("打开大图失败：{0}", ex.Message);
        }
        finally
        {
            System.Windows.Input.Mouse.OverrideCursor = null;
            _openingRecycleViewer = false;
        }
    }

    private static string FormatRecycleSize(long bytes)
    {
        if (bytes >= 1024L * 1024 * 1024) return $"{bytes / 1024d / 1024 / 1024:0.##} GB";
        if (bytes >= 1024L * 1024) return $"{bytes / 1024d / 1024:0.##} MB";
        if (bytes >= 1024) return $"{bytes / 1024d:0.#} KB";
        return $"{bytes} B";
    }

    private readonly SemaphoreSlim _backendApplyLock = new(1, 1);
    private int _settingsSaveVersion;
    private int _backendApplyVersion;
    private bool _pendingModelRefresh;

    public SettingsViewModel(AppServices services, Action onPluginsChanged, ResourceMonitorViewModel resourceMonitor)
    {
        _services = services;
        _onPluginsChanged = onPluginsChanged;
        _resourceMonitor = resourceMonitor;
        BrowsePathCommand = new RelayCommand(_ => BrowsePath());
        BrowseModelsDirectoryCommand = new RelayCommand(_ => BrowseModelsDirectory());
        OpenRepositoryCommand = new RelayCommand(_ =>
        {
            try { Process.Start(new ProcessStartInfo(WorkFingerprint.RepositoryUrl) { UseShellExecute = true }); }
            catch { /* 浏览器启动失败不影响应用 */ }
        });
        TestConnectionCommand = new RelayCommand(_ => _ = TestConnectionAsync());
        OpenModelLinkCommand = new RelayCommand(o =>
        {
            if (o is not ModelDownloadLink link) return;
            try
            {
                Process.Start(new ProcessStartInfo(link.Url) { UseShellExecute = true });
                ModelDownloadMessage = Loc.F("已在浏览器打开：{0}", link.Label);
            }
            catch (Exception ex)
            {
                ModelDownloadMessage = Loc.F("无法打开链接：{0}", ex.Message);
            }
        });
        CopyModelGroupLinksCommand = new RelayCommand(o =>
        {
            if (o is not ModelDownloadGroupViewModel group) return;
            var urls = group.Slots.SelectMany(s => s.Options).SelectMany(i => i.Links).Select(l => l.Url).Distinct().ToList();
            if (urls.Count == 0) return;
            try
            {
                System.Windows.Clipboard.SetText(string.Join(Environment.NewLine, urls));
                ModelDownloadMessage = Loc.F("已复制「{0}」的 {1} 条下载链接", group.Name, urls.Count);
            }
            catch
            {
                ModelDownloadMessage = Loc.T("复制失败，请检查剪贴板是否被其它程序占用");
            }
        });
        RefreshModelDownloadsCommand = new RelayCommand(_ =>
        {
            RefreshModelDownloads();
            ModelDownloadMessage = Loc.T("已按当前模型目录重新检测安装状态。");
        });
        RestoreRecycleCommand = new RelayCommand(o => RestoreRecycleItem(o as RecycleBinItemViewModel));
        DeleteRecyclePermanentlyCommand = new RelayCommand(o => DeleteRecycleItemPermanently(o as RecycleBinItemViewModel));
        EmptyRecycleCommand = new RelayCommand(_ => EmptyRecycle());
        ViewRecycleCommand = new RelayCommand(o => ViewRecycleItem(o as RecycleBinItemViewModel));
        Load();
        RefreshWorkflowParameters();
        RefreshModelDownloads();
        _services.Plugins.PluginsChanged += (_, _) => SyncPlugins();
        _services.Theme.ThemeChanged += (_, _) => SyncThemeSelection();
        _services.Language.LanguageChanged += (_, _) => SyncLanguageSelection();
        _services.WorkflowParameters.GroupsChanged += (_, _) =>
            System.Windows.Application.Current?.Dispatcher.Invoke(RefreshWorkflowParameters);
        _services.Recycle.Changed += (_, _) =>
        {
            var dispatcher = System.Windows.Application.Current?.Dispatcher;
            if (dispatcher is null || dispatcher.HasShutdownStarted || dispatcher.HasShutdownFinished) return;
            void Apply()
            {
                // 外部变更（例如在图库中删除 / 恢复）后清除旧的操作提示，避免残留过期文案
                RecycleMessage = string.Empty;
                RefreshRecycle(loadThumbnails: _recycleTabActive);
            }
            if (dispatcher.CheckAccess()) Apply();
            else dispatcher.BeginInvoke(new Action(Apply));
        };
        RefreshRecycle(loadThumbnails: false);
    }

    /// <summary>切换到回收站二级页时调用：清除旧提示、清理过期条目并刷新列表与缩略图。</summary>
    public void EnterRecycleTab()
    {
        _recycleTabActive = true;
        RecycleMessage = string.Empty;
        RefreshRecycle(loadThumbnails: true);
    }

    /// <summary>离开回收站二级页时停止后续缩略图解码。</summary>
    public void LeaveRecycleTab()
    {
        if (!_recycleTabActive) return;
        _recycleTabActive = false;
        _recycleRefreshVersion++;
    }

    /// <summary>按当前填写的 models 目录重新检测每个基础模型是否已安装。</summary>
    public void RefreshModelDownloads()
    {
        var root = ModelsDirectory;
        var expanded = ModelDownloadGroups.ToDictionary(g => g.Id, g => g.IsExpanded, StringComparer.OrdinalIgnoreCase);
        ModelDownloadGroups.Clear();

        var total = 0;
        var installed = 0;
        var index = 0;
        foreach (var group in ModelDownloadCatalog.All)
        {
            var isExpanded = expanded.TryGetValue(group.Id, out var was) ? was : index == 0;
            var vm = new ModelDownloadGroupViewModel(group, root, isExpanded);
            ModelDownloadGroups.Add(vm);
            total += vm.TotalCount;
            installed += vm.InstalledCount;
            index++;
        }
        ModelDownloadSummary = total == 0
            ? Loc.T("暂无模型条目")
            : string.IsNullOrWhiteSpace(root) || !Directory.Exists(root)
                ? Loc.T("未设置有效的模型目录，点击下方链接可手动下载")
                : Loc.F("核心组件已就绪 {0}/{1} · 主模型、编码器任选 1 个版本 · SeedVR2 / Ideogram 4.6 等分组位于列表下方", installed, total);
    }

    /// <summary>刷新可重置的工作流参数分组（插件加载后注册）。</summary>
    public void RefreshWorkflowParameters()
    {
        WorkflowParameters.Clear();
        foreach (var group in _services.WorkflowParameters.Groups)
            WorkflowParameters.Add(new WorkflowParameterItemViewModel(group, ResetWorkflowParameters));
    }

    private void ResetWorkflowParameters(string id)
    {
        var group = _services.WorkflowParameters.Groups
            .FirstOrDefault(g => string.Equals(g.Id, id, StringComparison.OrdinalIgnoreCase));
        var name = group?.DisplayName ?? id;
        var ok = _services.WorkflowParameters.Reset(id);
        WorkflowParameterMessage = ok
            ? $"已将「{name}」的全部参数（提示词、模型、LoRA 等）恢复为工作流默认值。"
            : $"「{name}」当前已是默认参数，无需恢复。";
    }

    private void Load()
    {
        _loading = true;
        try
        {
            var s = _services.Settings.Current;
            UseMockBackend = s.UseMockBackend;
            // 兼容旧配置：AutoStartBackend=false 视为手动启动
            _backendStartMode = !s.AutoStartBackend || string.Equals(s.BackendStartMode, "Manual", StringComparison.OrdinalIgnoreCase)
                ? "Manual" : "Auto";
            OnPropertyChanged(nameof(IsAutoStartMode));
            OnPropertyChanged(nameof(IsManualStartMode));
            OnPropertyChanged(nameof(BackendStartModeHint));
            ComfyUIPath = s.ComfyUIPath;
            ComfyUIPython = s.ComfyUIPython;
            ComfyUIArgs = s.ComfyUIArgs;
            ComfyUIPort = s.ComfyUIPort;
            ModelsDirectory = s.ModelsDirectory;
            ExportFirstPassImage = s.ExportFirstPassImage;
            GalleryIncludeSubfolders = s.GalleryIncludeSubfolders;
            var mode = _services.Theme.ThemeMode;
            _isSystemTheme = mode == "System";
            _isDarkTheme = mode == "Dark";
            _isLightTheme = mode == "Light";
            OnPropertyChanged(nameof(IsSystemTheme));
            OnPropertyChanged(nameof(IsDarkTheme));
            OnPropertyChanged(nameof(IsLightTheme));
            OnPropertyChanged(nameof(ThemeHint));
        }
        finally
        {
            _loading = false;
        }
        LoadPlugins();
    }

    private void LoadPlugins()
    {
        Plugins.Clear();
        foreach (var p in GetOrderedPlugins())
            Plugins.Add(new PluginSettingViewModel(_services.Plugins, p, MovePlugin));
    }

    /// <summary>插件列表显示顺序：优先遵循导航拖动排序记录，其余按插件 Order 排列。</summary>
    private List<PluginMetadata> GetOrderedPlugins()
    {
        var navOrder = _services.Settings.Current.NavItemOrder;
        return _services.Plugins.All
            .Select((p, i) => (Plugin: p, Index: i, Rank: IndexOfId(navOrder, p.Id)))
            .OrderBy(x => x.Rank < 0 ? int.MaxValue : x.Rank)
            .ThenBy(x => x.Index)
            .Select(x => x.Plugin)
            .ToList();
    }

    private static int IndexOfId(IReadOnlyList<string> order, string id)
    {
        for (var i = 0; i < order.Count; i++)
            if (string.Equals(order[i], id, StringComparison.OrdinalIgnoreCase)) return i;
        return -1;
    }

    /// <summary>
    /// 插件集合或顺序变化时同步列表：只有插件增删才重建，
    /// 其余情况就地移动行，避免整表清空重建导致页面滚动位置与其它行跟着跳动。
    /// </summary>
    public void SyncPlugins()
    {
        var ordered = GetOrderedPlugins();
        var sameSet = ordered.Count == Plugins.Count &&
                      ordered.All(p => Plugins.Any(x => string.Equals(x.Id, p.Id, StringComparison.OrdinalIgnoreCase)));
        if (!sameSet)
        {
            LoadPlugins();
            return;
        }

        for (var i = 0; i < ordered.Count; i++)
        {
            var current = -1;
            for (var j = 0; j < Plugins.Count; j++)
            {
                if (!string.Equals(Plugins[j].Id, ordered[i].Id, StringComparison.OrdinalIgnoreCase)) continue;
                current = j;
                break;
            }
            if (current >= 0 && current != i) Plugins.Move(current, i);
        }
    }

    /// <summary>
    /// 设置页上移/下移：只与相邻的一行交换，并把新顺序写回插件 Order；
    /// 同时清空导航拖动排序记录，避免两套顺序互相覆盖造成多项一起跳。
    /// </summary>
    private void MovePlugin(PluginSettingViewModel item, int delta)
    {
        var index = Plugins.IndexOf(item);
        var target = index + delta;
        if (index < 0 || target < 0 || target >= Plugins.Count) return;

        Plugins.Move(index, target);

        for (var i = 0; i < Plugins.Count; i++)
            _services.Plugins.SetOrder(Plugins[i].Id, i);

        _services.Settings.Current.NavItemOrder.Clear();
        _services.Settings.SaveQuiet();
        _services.Plugins.NotifyChanged();
    }

    private void BrowsePath()
    {
        // 用 WPF 自带的 OpenFileDialog 选 main.py，取其所在目录作为 ComfyUI 根目录
        var dialog = new Microsoft.Win32.OpenFileDialog
        {
            Title = "选择 ComfyUI 的 main.py",
            Filter = "main.py|main.py|所有文件|*.*",
            InitialDirectory = string.IsNullOrEmpty(ComfyUIPath) ? Environment.GetFolderPath(Environment.SpecialFolder.Desktop) : ComfyUIPath
        };
        if (dialog.ShowDialog() == true)
        {
            ComfyUIPath = Path.GetDirectoryName(dialog.FileName) ?? ComfyUIPath;
            ScheduleSettingsSave(delayMs: 0);
        }
    }

    private void BrowseModelsDirectory()
    {
        var initial = !string.IsNullOrWhiteSpace(ModelsDirectory) && Directory.Exists(ModelsDirectory)
            ? ModelsDirectory
            : !string.IsNullOrWhiteSpace(ComfyUIPath) && Directory.Exists(Path.Combine(ComfyUIPath, "models"))
                ? Path.Combine(ComfyUIPath, "models")
                : Environment.GetFolderPath(Environment.SpecialFolder.Desktop);

        var dialog = new Microsoft.Win32.OpenFolderDialog
        {
            Title = "选择 ComfyUI 的 models 目录",
            InitialDirectory = initial
        };
        if (dialog.ShowDialog() == true)
        {
            ModelsDirectory = dialog.FolderName;
            ScheduleSettingsSave(refreshModels: true, delayMs: 0);
        }
    }

    // ==================== 自动生效 / 自动保存 ====================

    /// <summary>延迟合并保存文本类设置，避免逐字符写盘；输入停顿或选择目录后自动落盘。</summary>
    private void ScheduleSettingsSave(bool refreshModels = false, int delayMs = 450)
    {
        if (_loading) return;
        _pendingModelRefresh |= refreshModels;
        var version = ++_settingsSaveVersion;
        _ = SaveSettingsDebouncedAsync(version, delayMs);
    }

    private async Task SaveSettingsDebouncedAsync(int version, int delayMs)
    {
        if (delayMs > 0) await Task.Delay(delayMs);
        RunOnUi(() =>
        {
            if (version != _settingsSaveVersion) return;
            PersistSettings();
            if (!_pendingModelRefresh) return;
            _pendingModelRefresh = false;
            RefreshModelDownloads();
        });
    }

    /// <summary>把开关/端口等连接类改动合并后重建客户端，避免连续点击或逐位输入端口时反复卸载插件。</summary>
    private void ScheduleBackendApply(int delayMs)
    {
        var version = ++_backendApplyVersion;
        _ = ApplyBackendDebouncedAsync(version, delayMs);
    }

    private async Task ApplyBackendDebouncedAsync(int version, int delayMs)
    {
        if (delayMs > 0) await Task.Delay(delayMs);
        if (version != _backendApplyVersion) return;

        RunOnUi(() => PersistSettings());
        await _backendApplyLock.WaitAsync();
        try
        {
            if (version != _backendApplyVersion) return;
            await _services.ApplyBackendAsync();
            if (version == _backendApplyVersion) RunOnUi(_onPluginsChanged);
        }
        catch
        {
            // 后端重建/拉起失败不阻塞设置页，详细错误由服务层记录到 backend.log
        }
        finally
        {
            _backendApplyLock.Release();
        }
    }

    /// <summary>将设置页当前值写入 Settings.Current，有变化时立即落盘；返回是否有变化。</summary>
    private bool PersistSettings()
    {
        var s = _services.Settings.Current;
        var changed = false;
        if (s.UseMockBackend != UseMockBackend) { s.UseMockBackend = UseMockBackend; changed = true; }
        if (!string.Equals(s.BackendStartMode, _backendStartMode, StringComparison.OrdinalIgnoreCase))
        {
            s.BackendStartMode = _backendStartMode;
            changed = true;
        }
        var autoStart = _backendStartMode == "Auto";
        if (s.AutoStartBackend != autoStart) { s.AutoStartBackend = autoStart; changed = true; }
        if (!string.Equals(s.ComfyUIPath, ComfyUIPath, StringComparison.Ordinal)) { s.ComfyUIPath = ComfyUIPath; changed = true; }
        if (!string.Equals(s.ComfyUIPython, ComfyUIPython, StringComparison.Ordinal)) { s.ComfyUIPython = ComfyUIPython; changed = true; }
        if (!string.Equals(s.ComfyUIArgs, ComfyUIArgs, StringComparison.Ordinal)) { s.ComfyUIArgs = ComfyUIArgs; changed = true; }
        if (s.ComfyUIPort != ComfyUIPort) { s.ComfyUIPort = ComfyUIPort; changed = true; }
        if (!string.Equals(s.ModelsDirectory, ModelsDirectory, StringComparison.Ordinal)) { s.ModelsDirectory = ModelsDirectory; changed = true; }
        if (s.ExportFirstPassImage != ExportFirstPassImage) { s.ExportFirstPassImage = ExportFirstPassImage; changed = true; }
        if (s.GalleryIncludeSubfolders != GalleryIncludeSubfolders) { s.GalleryIncludeSubfolders = GalleryIncludeSubfolders; changed = true; }
        if (changed) _services.Settings.Save();
        return changed;
    }

    private static void RunOnUi(Action action)
    {
        var dispatcher = System.Windows.Application.Current?.Dispatcher;
        if (dispatcher is null || dispatcher.CheckAccess()) action();
        else dispatcher.BeginInvoke(action);
    }

    /// <summary>用当前填写的端口（无需先保存）检测 ComfyUI 是否可连接。</summary>
    private async Task TestConnectionAsync()
    {
        if (UseMockBackend)
        {
            ConnectionStatus = "当前使用演示后端，无需连接。";
            return;
        }
        if (ComfyUIPort is <= 0 or > 65535)
        {
            ConnectionStatus = "端口无效，请填写 1-65535 之间的端口。";
            return;
        }

        ConnectionStatus = "正在检测…";
        try
        {
            using var client = new ComfyApiClient("127.0.0.1", ComfyUIPort);
            var status = await client.GetStatusAsync();
            ConnectionStatus = status.IsAvailable
                ? $"连接成功 · ComfyUI {status.Version ?? "未知版本"}"
                : $"连接失败：{status.Message}";
        }
        catch (Exception ex)
        {
            ConnectionStatus = $"连接失败：{ex.Message}";
        }
    }
}

public sealed class PluginSettingViewModel : ViewModelBase
{
    private readonly PluginManager _manager;

    public string Id { get; }
    private readonly string _displayNameRaw;
    private readonly string _descriptionRaw;
    public string DisplayName => Loc.T(_displayNameRaw);
    public string Description => Loc.T(_descriptionRaw);
    public string EnableLabel => Loc.T("启用");
    public string Group { get; }
    public void RefreshLocalization()
    {
        OnPropertyChanged(nameof(DisplayName));
        OnPropertyChanged(nameof(Description));
        OnPropertyChanged(nameof(EnableLabel));
    }

    private bool _enabled;
    public bool Enabled
    {
        get => _enabled;
        set
        {
            if (!SetProperty(ref _enabled, value)) return;
            _manager.SetEnabled(Id, value);
        }
    }

    public ICommand MoveUpCommand { get; }
    public ICommand MoveDownCommand { get; }

    public PluginSettingViewModel(PluginManager manager, PluginMetadata metadata, Action<PluginSettingViewModel, int> move)
    {
        _manager = manager;
        Id = metadata.Id;
        _displayNameRaw = metadata.DisplayName;
        _descriptionRaw = metadata.Description;
        Group = manager.GetGroup(metadata);
        _enabled = manager.GetState(metadata.Id).Enabled;
        MoveUpCommand = new RelayCommand(_ => move(this, -1));
        MoveDownCommand = new RelayCommand(_ => move(this, 1));
    }
}

/// <summary>设置 › 回收站中的单条图片记录：展示缩略图、文件名 / 提示词、删除时间与剩余保留天数。</summary>
public sealed class RecycleBinItemViewModel : ViewModelBase
{
    public RecycleBinEntry Entry { get; }
    public string FileName => Entry.FileName;
    public string Prompt { get; }
    public bool HasPrompt => !string.IsNullOrWhiteSpace(Prompt);
    public string OriginalPath => Entry.OriginalPath;
    public string OriginalPathTip => $"{Loc.T("原位置")}：{Entry.OriginalPath}";
    public string RestoreLabel => Loc.T("恢复");
    public string DeleteLabel => Loc.T("彻底删除");
    public string RestoreTip => Loc.T("恢复到删除前的位置");
    public string DeleteTip => Loc.T("永久删除这张图片，无法恢复");
    public string ViewTip => Loc.T("点击查看大图");

    /// <summary>例如「12-27 20:15 删除 · 剩余 30 天」，随时间推进与语言切换刷新。</summary>
    public string MetaText
    {
        get
        {
            var days = Math.Max(0, (int)Math.Ceiling((Entry.ExpiresAt - DateTime.Now).TotalDays));
            return Loc.F("{0} 删除 · 剩余 {1} 天", Entry.DeletedAt.ToString("MM-dd HH:mm"), days);
        }
    }

    private System.Windows.Media.ImageSource? _thumbnail;
    public System.Windows.Media.ImageSource? Thumbnail
    {
        get => _thumbnail;
        set
        {
            if (!SetProperty(ref _thumbnail, value)) return;
            OnPropertyChanged(nameof(HasThumbnail));
        }
    }

    public bool HasThumbnail => _thumbnail is not null;

    public RecycleBinItemViewModel(RecycleBinEntry entry)
    {
        Entry = entry;
        var raw = entry.Metadata?.Prompt?.Trim() ?? string.Empty;
        Prompt = raw.Length > 120 ? raw[..120] + "…" : raw;
    }

    public void RefreshLocalization()
    {
        OnPropertyChanged(nameof(Prompt));
        OnPropertyChanged(nameof(MetaText));
        OnPropertyChanged(nameof(OriginalPathTip));
        OnPropertyChanged(nameof(RestoreLabel));
        OnPropertyChanged(nameof(DeleteLabel));
        OnPropertyChanged(nameof(RestoreTip));
        OnPropertyChanged(nameof(DeleteTip));
        OnPropertyChanged(nameof(ViewTip));
    }
}

/// <summary>设置页中的单个工作流参数分组，提供「恢复默认」按钮。</summary>
public sealed class WorkflowParameterItemViewModel : ViewModelBase
{
    public string DisplayName { get; }
    public string Description { get; }
    public ICommand ResetCommand { get; }

    public WorkflowParameterItemViewModel(WorkflowParameterGroup group, Action<string> onReset)
    {
        DisplayName = group.DisplayName;
        Description = group.Description;
        ResetCommand = new RelayCommand(_ => onReset(group.Id));
    }
}

/// <summary>按工作流分组的基础模型下载清单（可折叠）。计数按「组件」统计，同一组件的多个版本任选其一即可。</summary>
public sealed class ModelDownloadGroupViewModel : ViewModelBase
{
    public string Id { get; }
    private readonly string _nameRaw;
    private readonly string _noteRaw;
    public string Name => Loc.T(_nameRaw);
    public string Note => Loc.T(_noteRaw);
    public IReadOnlyList<ModelDownloadSlotViewModel> Slots { get; }
    public int TotalCount => Slots.Count;
    public int InstalledCount { get; }
    public bool IsAllReady => TotalCount > 0 && InstalledCount == TotalCount;
    public string SummaryText => Loc.F("{0}/{1} 已就绪", InstalledCount, TotalCount);

    private bool _isExpanded;
    public bool IsExpanded
    {
        get => _isExpanded;
        set => SetProperty(ref _isExpanded, value);
    }

    public ModelDownloadGroupViewModel(ModelDownloadGroup group, string? modelsRoot, bool isExpanded)
    {
        Id = group.Id;
        _nameRaw = group.Name;
        _noteRaw = group.Note;
        _isExpanded = isExpanded;
        Slots = group.Slots
            .Select(slot => new ModelDownloadSlotViewModel(slot, modelsRoot))
            .ToList();
        InstalledCount = Slots.Count(s => s.IsInstalled);
    }
}

/// <summary>一个必需组件（主模型 / 文本编码器 / VAE）；内部多个版本任选其一安装即可。</summary>
public sealed class ModelDownloadSlotViewModel
{
    private readonly string _nameRaw;
    private readonly string _hintRaw;
    public string Name => Loc.T(_nameRaw);
    public string Hint => Loc.T(_hintRaw);
    public bool IsChoice => Options.Count > 1;
    public string KindText => Loc.T(IsChoice ? "任选 1 个" : "必需");
    public string KindTip => Loc.T(IsChoice
        ? "下面的多个版本只需要下载其中一个，不要全部下载"
        : "该组件必须安装，点击下方链接下载");
    public IReadOnlyList<ModelDownloadItemViewModel> Options { get; }
    public bool IsInstalled { get; }
    public string StatusText => Loc.T(IsInstalled ? "已就绪" : "未安装");
    public string InstalledOptionText { get; }
    public string StatusTip => IsInstalled
        ? Loc.F("已检测到：{0}", InstalledOptionText)
        : Loc.T("该组件尚未安装，任选下面一个版本下载到对应子目录即可");

    public ModelDownloadSlotViewModel(ModelDownloadSlot slot, string? modelsRoot)
    {
        _nameRaw = slot.Name;
        _hintRaw = slot.Hint;
        Options = slot.Options
            .Select(item => new ModelDownloadItemViewModel(item, ModelDownloadCatalog.IsInstalled(modelsRoot, item)))
            .ToList();
        IsInstalled = Options.Any(o => o.IsInstalled);
        var installed = Options.Where(o => o.IsInstalled).Select(o => o.Name).ToList();
        InstalledOptionText = installed.Count > 0
            ? string.Join(" / ", installed)
            : string.Empty;
    }
}

/// <summary>设置页中的单个可选模型版本（文件名、大小、安装状态与下载链接）。</summary>
public sealed class ModelDownloadItemViewModel
{
    private readonly string _nameRaw;
    private readonly string _roleRaw;
    private readonly string _tagRaw;
    public string Name => Loc.T(_nameRaw);
    public string Role => Loc.T(_roleRaw);
    public string Tag => Loc.T(_tagRaw);
    public bool HasTag => !string.IsNullOrWhiteSpace(_tagRaw);
    public bool IsRecommended => _tagRaw == "推荐";
    public string FileName { get; }
    public string SizeText { get; }
    public string TargetFolder { get; }
    public string FileInfoText => $"{TargetFolder} / {FileName} · {SizeText}";
    public bool IsInstalled { get; }
    public string StatusText => Loc.T(IsInstalled ? "已安装" : "未下载");
    public string StatusTip => Loc.T(IsInstalled
        ? "在当前设置的 models 目录中检测到该模型文件"
        : "当前设置的 models 目录中未检测到该版本，可点击下方按钮打开下载页");
    public IReadOnlyList<ModelDownloadLink> Links { get; }

    public ModelDownloadItemViewModel(ModelDownloadItem item, bool isInstalled)
    {
        _nameRaw = item.Name;
        _roleRaw = item.Role;
        _tagRaw = item.Tag;
        FileName = item.FileName;
        SizeText = item.SizeText;
        TargetFolder = item.TargetFolder;
        IsInstalled = isInstalled;
        Links = item.Links.Select(l => new ModelDownloadLink(Loc.T(l.Label), l.Url, l.Kind)).ToList();
    }
}
