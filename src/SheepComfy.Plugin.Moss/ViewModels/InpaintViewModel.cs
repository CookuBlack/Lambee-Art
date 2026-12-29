// ============================================================================
//  Lambee Art · 羊仔本地 AI 创作台
//  Copyright (c) 2026 Cooku Black (https://github.com/CookuBlack). All rights reserved.
//  Licensed under the Lambee Art Source-Available License 1.0 — output commercial use allowed; software resale prohibited.
//  Author fingerprint: LA-2593-46DB-C73B  ·  CookuBlack  ·  Lambee Art
// ============================================================================
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Net.Http;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using SheepComfy.Core.ComfyUI;
using SheepComfy.Core.Models;
using SheepComfy.Core.Plugins;
using SheepComfy.Core.Services;
using SheepComfy.Plugin.Moss.Services;

namespace SheepComfy.Plugin.Moss;

/// <summary>
/// 独立「面部修复」插件：涂抹面部区域后仅重绘该区域（支持任意扩散模型，默认推荐 Z-Image Turbo）。
/// 支持任意扩散模型（UNet + CLIP + VAE），默认推荐 Z-Image Turbo。
/// </summary>
public sealed class InpaintViewModel : ViewModelBase, IResultPreviewViewModel, IResultThumbActions, ISeedViewModel, IDisposable
{
    private readonly IPluginContext _context;

    /// <summary>生成图像保存到图库时的文件名前缀（与主外壳设置共享，修改后立即静默保存）。</summary>
    public string ImagePrefix
    {
        get => _context.Settings.Current.ImageNamePrefix ?? string.Empty;
        set
        {
            var v = value ?? string.Empty;
            if (string.Equals(_context.Settings.Current.ImageNamePrefix, v, StringComparison.Ordinal)) return;
            _context.Settings.Current.ImageNamePrefix = v;
            _context.Settings.SaveQuiet();
            OnPropertyChanged(nameof(ImagePrefix));
        }
    }

    /// <summary>生成图像的保存文件夹（与主外壳设置共享；空值表示内置图库）。</summary>
    public string ImageSaveFolder
    {
        get => ImageSaveSettings.GetFolder(_context);
        set
        {
            ImageSaveSettings.SetFolder(_context, value);
            OnPropertyChanged(nameof(ImageSaveFolder));
            OnPropertyChanged(nameof(ResolvedSaveFolder));
        }
    }
    public string ResolvedSaveFolder => ImageSaveSettings.ResolveFolder(_context);
    public IReadOnlyList<string> ReusableGalleryFolders => ImageSaveSettings.GetReusableGalleryFolders(_context);
    private readonly WorkflowTemplate _unetTemplate;
    private readonly string _clientId = Guid.NewGuid().ToString("N");
    private volatile string _currentPromptId = string.Empty;
    private ObjectInfoResponse? _objectInfo;

    // 当前修复任务：提交后暂存裁剪信息与遮罩，完成后把修复图贴回原图
    private InpaintCropJob? _pendingJob;
    private BitmapImage? _pendingOriginal;

    // 生成队列：任务按提交顺序排队，逐个执行；参数以入队时的快照为准
    private readonly QueuedJobRunner _jobRunner;
    private byte[]? _inpaintSourceBytes;
    private string _inpaintSourceFileName = string.Empty;
    private bool _lastRunSucceeded;
    private bool _cancelRequested;
    private BitmapImage? _lastJobThumb;
    private string? _lastJobFileName;

    // 参数持久化
    private readonly string _parametersPath;
    private readonly DispatcherTimer _saveTimer;
    private bool _suppressSave;
    private bool _suppressPreset;

    private const string SamplerNodeId = "18:7";
    private const string DefaultFilenamePrefix = "moss_inpaint";

    // 扩散模型工作流（image_inpaint_unet.json）参数槽位
    private static readonly IReadOnlyList<ParameterDefinition> UnetDefinitions = new[]
    {
        Def("repair_prompt", "positive", "text"),
        Def("seed", "18:7", "seed"),
        Def("steps", "18:7", "steps"),
        Def("cfg", "18:7", "cfg"),
        Def("sampler", "18:7", "sampler_name"),
        Def("scheduler", "18:7", "scheduler"),
        Def("denoise", "18:7", "denoise"),
        Def("unet", "unet_loader", "unet_name"),
        Def("weight_dtype", "unet_loader", "weight_dtype"),
        Def("clip", "clip_loader", "clip_name"),
        Def("clip_type", "clip_loader", "type"),
        Def("vae", "vae_loader", "vae_name"),
        Def("filename_prefix", "save", "filename_prefix")
    };

    private static ParameterDefinition Def(string key, string nodeId, string inputKey) => new()
    {
        Key = key,
        Bindings = new[] { new ParameterBinding { NodeId = nodeId, InputKey = inputKey } }
    };

    // ===== 下拉选项 =====
    public ObservableCollection<string> SamplerOptions { get; } = new();
    public ObservableCollection<string> SchedulerOptions { get; } = new();
    public ObservableCollection<string> WeightDtypeOptions { get; } = new();
    public ObservableCollection<string> ClipTypeOptions { get; } = new();
    public ObservableCollection<string> UnetOptions { get; } = new();
    public ObservableCollection<string> ClipOptions { get; } = new();
    public ObservableCollection<string> VaeOptions { get; } = new();
    public ObservableCollection<MossThumbViewModel> RecentImages { get; } = new();
    public bool HasRecentImages => RecentImages.Count > 0;
    public string FirstPassLabel => "原图";
    public string SecondPassLabel => "修复结果";
    public string ProgressTitle => "正在修复面部";
    public string EmptyStateTitle => "小羊正在等待你涂抹需要修复的面部区域";
    public string EmptyStateHint => "选择图片并涂抹面部区域，点击「生成」只重绘涂抹区域";

    private string _unetModel = string.Empty;
    public string UnetModel
    {
        get => _unetModel;
        set
        {
            if (value is null) return;
            if (!SetProperty(ref _unetModel, value)) return;
            OnPropertyChanged(nameof(ModelSummary));
            OnPropertyChanged(nameof(HasUnetModel));
            if (!_suppressPreset) ApplyModelPreset(value);
        }
    }

    public string ModelSummary => string.IsNullOrWhiteSpace(UnetModel)
        ? "未选择模型"
        : Path.GetFileNameWithoutExtension(UnetModel);
    public bool HasUnetModel => !string.IsNullOrWhiteSpace(UnetModel);
    public string ModelDirectoryHint => "支持任意扩散模型，默认推荐 Z-Image Turbo";

    private bool _isModelsExpanded = true;
    /// <summary>模型选择区是否展开（折叠后仅显示当前模型摘要）。</summary>
    public bool IsModelsExpanded
    {
        get => _isModelsExpanded;
        set => SetProperty(ref _isModelsExpanded, value);
    }

    private string _weightDtype = "default";
    public string WeightDtype
    {
        get => _weightDtype;
        set { if (value is not null) SetProperty(ref _weightDtype, value); }
    }

    private string _clipModel = string.Empty;
    public string ClipModel
    {
        get => _clipModel;
        set { if (value is not null) SetProperty(ref _clipModel, value); }
    }

    private string _clipType = "lumina2";
    public string ClipType
    {
        get => _clipType;
        set { if (value is not null) SetProperty(ref _clipType, value); }
    }

    private string _vaeModel = string.Empty;
    public string VaeModel
    {
        get => _vaeModel;
        set { if (value is not null) SetProperty(ref _vaeModel, value); }
    }

    // ===== 原图与遮罩 =====
    private BitmapImage? _inpaintSourceImage;
    public BitmapImage? InpaintSourceImage
    {
        get => _inpaintSourceImage;
        private set
        {
            if (!SetProperty(ref _inpaintSourceImage, value)) return;
            OnPropertyChanged(nameof(HasInpaintImage));
            OnPropertyChanged(nameof(InpaintImageInfo));
        }
    }

    public bool HasInpaintImage => InpaintSourceImage is not null;

    private string _inpaintImageName = string.Empty;
    public string InpaintImageInfo
    {
        get
        {
            if (InpaintSourceImage is null) return string.Empty;
            var name = string.IsNullOrWhiteSpace(_inpaintImageName) ? "原图" : _inpaintImageName;
            return $"{InpaintSourceImage.PixelWidth} × {InpaintSourceImage.PixelHeight} px · {name}";
        }
    }

    private byte[]? _inpaintMask;
    private int _inpaintMaskWidth;
    private int _inpaintMaskHeight;
    private bool _hasInpaintMask;

    /// <summary>遮罩内容变化（绘制窗口应用 / 清除遮罩 / 更换图片）时触发，供界面刷新预览。</summary>
    public event EventHandler? InpaintMaskChanged;

    public bool HasInpaintMask => _hasInpaintMask;

    public string InpaintMaskHint => _hasInpaintMask
        ? "面部区域已涂抹 · 点击下方按钮可重新编辑"
        : "尚未涂抹面部区域 · 点击下方按钮打开涂抹窗口";

    public byte[]? GetInpaintMask() => _inpaintMask is null ? null : (byte[])_inpaintMask.Clone();

    public IHistoryService History => _context.HistoryService;

    public void LoadInpaintImage(byte[] bytes, string fileName)
    {
        var image = ImageLoader.FromBytes(bytes);
        if (image is null)
        {
            _context.Notify("图片读取失败，请更换一张图片");
            return;
        }
        _inpaintSourceBytes = bytes;
        _inpaintSourceFileName = fileName;
        _inpaintImageName = fileName;
        _inpaintMask = null;
        _hasInpaintMask = false;
        _inpaintMaskWidth = image.PixelWidth;
        _inpaintMaskHeight = image.PixelHeight;
        InpaintSourceImage = image;
        ClearDisplayedOutput();
        OnPropertyChanged(nameof(InpaintImageInfo));
        OnPropertyChanged(nameof(HasInpaintMask));
        OnPropertyChanged(nameof(InpaintMaskHint));
        InpaintMaskChanged?.Invoke(this, EventArgs.Empty);
        StatusMessage = "已加载图片，请涂抹需要修复的面部区域";
    }

    /// <summary>
    /// 切换原图时清空上一张图的结果、对比状态与实时预览，
    /// 避免左侧已经是新原图、右侧却仍停留在上一次任务画面的串图问题。
    /// </summary>
    private void ClearDisplayedOutput()
    {
        Interlocked.Increment(ref _previewEpoch);
        Interlocked.Exchange(ref _pendingPreview, null);
        LivePreviewImage = null;
        SelectedRecent = null;
        ResultImage = null;
        FirstPassImage = null;
        IsCompareMode = false;
        IsShowingFirstPass = false;
    }

    /// <summary>删除原图并清空遮罩，恢复空态导入。</summary>
    public void ClearInpaintImage()
    {
        if (InpaintSourceImage is null && _inpaintMask is null) return;
        InpaintSourceImage = null;
        _inpaintSourceBytes = null;
        _inpaintSourceFileName = string.Empty;
        _inpaintMask = null;
        _hasInpaintMask = false;
        _inpaintMaskWidth = 0;
        _inpaintMaskHeight = 0;
        _inpaintImageName = string.Empty;
        ClearDisplayedOutput();
        OnPropertyChanged(nameof(HasInpaintImage));
        OnPropertyChanged(nameof(InpaintImageInfo));
        OnPropertyChanged(nameof(HasInpaintMask));
        OnPropertyChanged(nameof(InpaintMaskHint));
        InpaintMaskChanged?.Invoke(this, EventArgs.Empty);
        StatusMessage = "已删除图片，可重新选择";
    }

    public void SetInpaintMask(byte[] mask, int width, int height)
    {
        if (InpaintSourceImage is null) return;
        if (width != InpaintSourceImage.PixelWidth || height != InpaintSourceImage.PixelHeight) return;
        _inpaintMask = mask;
        _inpaintMaskWidth = width;
        _inpaintMaskHeight = height;

        bool any = false;
        for (int i = 0; i < mask.Length; i++)
        {
            if (mask[i] <= 8) continue;
            any = true;
            break;
        }
        _hasInpaintMask = any;
        OnPropertyChanged(nameof(HasInpaintMask));
        OnPropertyChanged(nameof(InpaintMaskHint));
        InpaintMaskChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>只清除遮罩、保留原图（队列恢复任务参数时使用）。</summary>
    public void ClearInpaintMask()
    {
        if (_inpaintMask is null && !_hasInpaintMask) return;
        _inpaintMask = null;
        _hasInpaintMask = false;
        OnPropertyChanged(nameof(HasInpaintMask));
        OnPropertyChanged(nameof(InpaintMaskHint));
        InpaintMaskChanged?.Invoke(this, EventArgs.Empty);
    }

    // ===== 修复参数 =====
    private string _repairPrompt = string.Empty;
    public string RepairPrompt
    {
        get => _repairPrompt;
        set
        {
            if (SetProperty(ref _repairPrompt, value ?? string.Empty))
                OnPropertyChanged(nameof(RepairPromptCount));
        }
    }
    public string RepairPromptCount => $"{_repairPrompt.Length}/4000";

    private double _denoise = 0.7;
    public double Denoise
    {
        get => _denoise;
        set => SetProperty(ref _denoise, value);
    }

    private double _steps = 8;
    public double Steps
    {
        get => _steps;
        set => SetProperty(ref _steps, value);
    }

    private double _cfg = 1.0;
    public double Cfg
    {
        get => _cfg;
        set => SetProperty(ref _cfg, value);
    }

    private double _expand = 1.5;
    public double Expand
    {
        get => _expand;
        set => SetProperty(ref _expand, value);
    }

    /// <summary>所有生成模式共用的种子状态、历史随机数与种子模式。</summary>
    public SeedOptions SeedOptions { get; }

    public long Seed
    {
        get => SeedOptions.Seed;
        set => SeedOptions.Seed = value;
    }

    public string SeedText
    {
        get => SeedOptions.SeedText;
        set => SeedOptions.SeedText = value;
    }

    private string _sampler = "euler";
    public string Sampler
    {
        get => _sampler;
        set { if (value is not null) SetProperty(ref _sampler, value); }
    }

    private string _scheduler = "simple";
    public string Scheduler
    {
        get => _scheduler;
        set { if (value is not null) SetProperty(ref _scheduler, value); }
    }

    private bool _tiledVae;
    public bool TiledVae
    {
        get => _tiledVae;
        set => SetProperty(ref _tiledVae, value);
    }

    // ===== 进度 / 状态 =====
    private bool _isGenerating;
    public bool IsGenerating
    {
        get => _isGenerating;
        private set
        {
            if (!SetProperty(ref _isGenerating, value)) return;
            if (!value)
            {
                // 生成结束（完成 / 终止 / 失败）后收起实时预览，避免残留预览盖住结果图导致缩略图无法切换
                LivePreviewImage = null;
                _jobRunner.NotifyFinished(_lastRunSucceeded, _cancelRequested);
            }
            OnPropertyChanged(nameof(IsResultVisible));
            OnPropertyChanged(nameof(IsStageEmpty));
            OnPropertyChanged(nameof(CanGenerate));
            RaiseCommandStates();
        }
    }

    private void RaiseCommandStates()
    {
        (GenerateCommand as RelayCommand)?.RaiseCanExecuteChanged();
        (CancelGenerateCommand as RelayCommand)?.RaiseCanExecuteChanged();
        (SelectRecentCommand as RelayCommand)?.RaiseCanExecuteChanged();
        (OpenImageViewerCommand as RelayCommand)?.RaiseCanExecuteChanged();
        (CompareCommand as RelayCommand)?.RaiseCanExecuteChanged();
    }

    public bool CanGenerate => !IsGenerating;

    private double _progress;
    public double Progress
    {
        get => _progress;
        private set
        {
            if (SetProperty(ref _progress, value)) OnPropertyChanged(nameof(DisplayProgress));
        }
    }

    public int DisplayProgress => (int)Math.Round(Progress);

    private int _currentStep;
    public int CurrentStep
    {
        get => _currentStep;
        private set
        {
            if (SetProperty(ref _currentStep, value)) OnPropertyChanged(nameof(StepText));
        }
    }

    private int _totalSteps;
    public int TotalSteps
    {
        get => _totalSteps;
        private set
        {
            if (SetProperty(ref _totalSteps, value)) OnPropertyChanged(nameof(StepText));
        }
    }

    public string StepText => CurrentStep > 0 && TotalSteps > 0
        ? $"采样 {CurrentStep} / {TotalSteps} 步"
        : "准备采样…";

    private string _statusMessage = "就绪";
    public string StatusMessage
    {
        get => _statusMessage;
        set => SetProperty(ref _statusMessage, value);
    }

    // ===== 结果 / 对比 =====
    private BitmapImage? _resultImage;
    public BitmapImage? ResultImage
    {
        get => _resultImage;
        private set
        {
            if (!SetProperty(ref _resultImage, value)) return;
            OnPropertyChanged(nameof(DisplayImage));
            OnPropertyChanged(nameof(IsResultVisible));
            OnPropertyChanged(nameof(IsStageEmpty));
            OnPropertyChanged(nameof(CanCompare));
            OnPropertyChanged(nameof(ResultImageSizeText));
            RaiseCommandStates();
        }
    }

    private BitmapImage? _firstPassImage;
    public BitmapImage? FirstPassImage
    {
        get => _firstPassImage;
        private set
        {
            if (!SetProperty(ref _firstPassImage, value)) return;
            OnPropertyChanged(nameof(CanCompare));
            OnPropertyChanged(nameof(ResultImageSizeText));
            RaiseCommandStates();
        }
    }

    private BitmapImage? _livePreviewImage;
    public BitmapImage? LivePreviewImage
    {
        get => _livePreviewImage;
        private set
        {
            if (!SetProperty(ref _livePreviewImage, value)) return;
            OnPropertyChanged(nameof(HasLivePreview));
            OnPropertyChanged(nameof(IsStageEmpty));
        }
    }

    public bool HasLivePreview => LivePreviewImage is not null;

    private PreviewFrame? _pendingPreview;
    private int _previewWorkerBusy;
    private int _previewEpoch;

    private bool _isCompareMode;
    public bool IsCompareMode
    {
        get => _isCompareMode;
        set
        {
            if (!SetProperty(ref _isCompareMode, value)) return;
            OnPropertyChanged(nameof(ResultImageSizeText));
        }
    }

    private bool _isShowingFirstPass;
    public bool IsShowingFirstPass
    {
        get => _isShowingFirstPass;
        set
        {
            if (!SetProperty(ref _isShowingFirstPass, value)) return;
            OnPropertyChanged(nameof(DisplayImage));
            OnPropertyChanged(nameof(ResultImageSizeText));
        }
    }

    public bool CanCompare => FirstPassImage is not null && ResultImage is not null;

    public BitmapImage? DisplayImage => IsShowingFirstPass && FirstPassImage is not null
        ? FirstPassImage
        : ResultImage;

    public bool IsResultVisible => ResultImage is not null && !IsGenerating;

    public bool IsStageEmpty => !IsGenerating && ResultImage is null && LivePreviewImage is null;

    public string ResultImageSizeText
    {
        get
        {
            if (IsShowingFirstPass && FirstPassImage is not null)
                return $"原图 {FirstPassImage.PixelWidth} × {FirstPassImage.PixelHeight} px";
            if (ResultImage is null) return string.Empty;
            var result = $"{ResultImage.PixelWidth} × {ResultImage.PixelHeight} px";
            if (IsCompareMode && FirstPassImage is not null)
                return $"原图 {FirstPassImage.PixelWidth}×{FirstPassImage.PixelHeight} · 修复 {result}";
            return FirstPassImage is not null ? $"修复 {result}" : result;
        }
    }

    private MossThumbViewModel? _selectedRecent;
    public MossThumbViewModel? SelectedRecent
    {
        get => _selectedRecent;
        set
        {
            if (!SetProperty(ref _selectedRecent, value)) return;
            foreach (var t in RecentImages) t.IsSelected = ReferenceEquals(t, value);
            if (value is null) return;

            ResultImage = value.Image;
            FirstPassImage = value.FirstPassImage;
            IsShowingFirstPass = false;
            IsCompareMode = false;
            OnPropertyChanged(nameof(ResultImageSizeText));
        }
    }

    public void ShowFirstPass(MossThumbViewModel thumb)
    {
        if (thumb.FirstPassImage is null || IsGenerating) return;
        if (!ReferenceEquals(SelectedRecent, thumb)) SelectedRecent = thumb;
        IsShowingFirstPass = true;
        IsCompareMode = false;
    }

    public void ShowSecondPass(MossThumbViewModel thumb)
    {
        if (IsGenerating) return;
        if (!ReferenceEquals(SelectedRecent, thumb)) SelectedRecent = thumb;
        IsShowingFirstPass = false;
        IsCompareMode = false;
    }

    // ===== 命令 =====
    public ICommand GenerateCommand { get; }
    public ICommand CancelGenerateCommand { get; }
    public ICommand SelectRecentCommand { get; }
    public ICommand OpenImageViewerCommand { get; }
    public ICommand CompareCommand { get; }
    public ICommand OpenPromptEditorCommand { get; }
    public string GenerateButtonText => "生成";

    public InpaintViewModel(IPluginContext context, WorkflowTemplate unetTemplate)
    {
        _context = context;
        _unetTemplate = unetTemplate;
        _parametersPath = Path.Combine(context.PluginDataDirectory, "parameters.json");
        SeedOptions = new SeedOptions(context.PluginDataDirectory);
        SeedOptions.PropertyChanged += (_, e) => OnPropertyChanged(e.PropertyName);
        _saveTimer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(350) };
        _saveTimer.Tick += (_, _) =>
        {
            _saveTimer.Stop();
            SaveParameters();
        };

        LoadDefaultsFromWorkflow();
        LoadParameters();

        _jobRunner = new QueuedJobRunner(context.Queue, context.PluginId, "\uE70F", () => IsGenerating, CancelGenerateAsync);
        GenerateCommand = new RelayCommand(_ => _ = EnqueueGenerateAsync(), _ => true);
        CancelGenerateCommand = new RelayCommand(_ => _ = CancelGenerateAsync(), _ => IsGenerating);
        SelectRecentCommand = new RelayCommand(o =>
        {
            if (o is not MossThumbViewModel thumb) return;
            if (IsGenerating)
            {
                Views.ImageViewerWindow.Show(Application.Current?.MainWindow, thumb.Image);
                return;
            }
            SelectedRecent = thumb;
        });
        OpenImageViewerCommand = new RelayCommand(_ => OpenImageViewer(), _ => ResultImage is not null && !IsGenerating);
        CompareCommand = new RelayCommand(_ => ToggleCompare(), _ => CanCompare && !IsGenerating);
        OpenPromptEditorCommand = new RelayCommand(_ => OpenRepairPromptEditor());

        PropertyChanged += OnViewModelPropertyChanged;

        context.WorkflowParameters.RegisterResetHandler(context.PluginId, ResetToDefaults);

        context.ComfyClient.ProgressChanged += OnProgress;
        context.ComfyClient.GenerationCompleted += OnCompleted;
        context.ComfyClient.ErrorOccurred += OnError;
        context.ComfyClient.PreviewFrameReceived += OnPreviewFrame;
        context.Settings.SettingsChanged += OnSettingsChanged;
    }

    public async Task InitializeAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            _objectInfo = await _context.ComfyClient.GetObjectInfoAsync(cancellationToken);
        }
        catch (Exception ex)
        {
            _objectInfo = null;
            StatusMessage = $"后端选项加载失败：{ex.Message}";
        }

        RefreshStaticOptions();
        await RefreshModelsAsync();

        try
        {
            await _context.ComfyClient.ConnectProgressChannelAsync(_clientId, cancellationToken);
            if (_objectInfo is not null)
                StatusMessage = _context.ComfyClient.IsMock ? "演示后端已连接" : "后端已连接";
        }
        catch (Exception ex)
        {
            StatusMessage = $"进度通道连接失败：{ex.Message}";
        }
    }

    /// <summary>弹出大窗口编辑修复提示词。</summary>
    private void OpenRepairPromptEditor()
    {
        var owner = Application.Current?.MainWindow;
        var text = Views.PromptEditorWindow.Show(owner, RepairPrompt, "编辑修复提示词", "应用修复提示词");
        if (text is not null) RepairPrompt = text;
    }

    private void RefreshStaticOptions()
    {
        var samplers = _objectInfo?.GetComboOptions("KSampler", "sampler_name");
        ApplyOptions(SamplerOptions, samplers, FallbackSamplers, Sampler, v => Sampler = v);

        var schedulers = _objectInfo?.GetComboOptions("KSampler", "scheduler");
        ApplyOptions(SchedulerOptions, schedulers, FallbackSchedulers, Scheduler, v => Scheduler = v);

        var dtypes = _objectInfo?.GetComboOptions("UNETLoader", "weight_dtype");
        ApplyOptions(WeightDtypeOptions, dtypes, FallbackWeightDtypes, WeightDtype, v => WeightDtype = v);

        var clipTypes = _objectInfo?.GetComboOptions("CLIPLoader", "type");
        ApplyOptions(ClipTypeOptions, clipTypes, FallbackClipTypes, ClipType, v => ClipType = v);
    }

    private async Task RefreshModelsAsync()
    {
        var root = _context.Settings.Current.ModelsDirectory;
        var (unet, clip, vae) = await Task.Run(() =>
        {
            var u = ModelDirectoryScanner.Scan(root, "unet", "diffusion_models")
                .Where(x => !IsExcludedUnet(x))
                .ToList();
            var cl = ModelDirectoryScanner.Scan(root, "clip", "text_encoders");
            var v = ModelDirectoryScanner.Scan(root, "vae");
            return (u, cl, v);
        });

        OnUi(() =>
        {
            _suppressPreset = true;
            var oldUnet = UnetModel;
            try
            {
                var secondaryUnets = _objectInfo?.GetComboOptions("UNETLoader", "unet_name")?
                    .Where(x => !IsExcludedUnet(x))
                    .ToList();
                if (IsExcludedUnet(UnetModel) || string.IsNullOrWhiteSpace(UnetModel))
                    UnetModel = PickPreferredUnet(unet) ?? PickPreferredUnet(secondaryUnets) ?? string.Empty;

                ApplyOptions(UnetOptions, unet, secondaryUnets, UnetModel, v => UnetModel = v);
                ApplyOptions(ClipOptions, clip, _objectInfo?.GetComboOptions("CLIPLoader", "clip_name"),
                    ClipModel, v => ClipModel = v);
                ApplyOptions(VaeOptions, vae, _objectInfo?.GetComboOptions("VAELoader", "vae_name"),
                    VaeModel, v => VaeModel = v);
            }
            finally
            {
                _suppressPreset = false;
            }

            if (!string.Equals(oldUnet, UnetModel, StringComparison.OrdinalIgnoreCase)
                && !string.IsNullOrWhiteSpace(UnetModel))
                ApplyModelPreset(UnetModel);
            else if (!string.IsNullOrWhiteSpace(UnetModel) && string.IsNullOrWhiteSpace(ClipModel))
                ApplyModelPreset(UnetModel);
        });
    }

    /// <summary>面部修复不使用 Qwen Image 2.1 系列模型（默认推荐 Z-Image Turbo）。</summary>
    private static bool IsExcludedUnet(string? name)
    {
        if (string.IsNullOrWhiteSpace(name)) return false;
        var lower = name.ToLowerInvariant();
        return lower.Contains("qwen image") || lower.Contains("qwen_image");
    }

    private static string? PickPreferredUnet(IReadOnlyList<string>? models)
    {
        if (models is null || models.Count == 0) return null;
        return models.FirstOrDefault(x =>
                   x.Contains("z-image", StringComparison.OrdinalIgnoreCase)
                   || x.Contains("z_image", StringComparison.OrdinalIgnoreCase)
                   || x.Contains("zimage", StringComparison.OrdinalIgnoreCase))
               ?? models[0];
    }

    /// <summary>根据模型名称自动匹配推荐的 CLIP 类型 / CLIP / VAE 与采样参数，用户仍可手动修改。</summary>
    private void ApplyModelPreset(string model)
    {
        if (string.IsNullOrWhiteSpace(model)) return;
        var name = model.ToLowerInvariant();

        if (name.Contains("z-image") || name.Contains("z_image") || name.Contains("zimage"))
        {
            PickExact(ClipTypeOptions, "lumina2", v => ClipType = v);
            PickContains(ClipOptions, "qwen_3_4b", v => ClipModel = v);
            PickContains(VaeOptions, "ae.safetensors", v => VaeModel = v);
            ApplySamplingPreset(8, 1.0, 0.7, "euler", "simple");
        }
        else if (name.Contains("moss"))
        {
            PickExact(ClipTypeOptions, "moss_image", v => ClipType = v);
            PickContains(ClipOptions, "qwen3.5", v => ClipModel = v);
            PickContains(VaeOptions, "flux2-vae", v => VaeModel = v);
            ApplySamplingPreset(8, 2.5, 0.75, "euler", "simple");
        }
    }

    private void ApplySamplingPreset(int steps, double cfg, double denoise, string sampler, string scheduler)
    {
        Steps = steps;
        Cfg = cfg;
        Denoise = denoise;
        PickExact(SamplerOptions, sampler, v => Sampler = v);
        PickExact(SchedulerOptions, scheduler, v => Scheduler = v);
    }

    private static void PickExact(ObservableCollection<string> options, string value, Action<string> set)
    {
        var match = options.FirstOrDefault(o => string.Equals(o, value, StringComparison.OrdinalIgnoreCase));
        if (match is not null) set(match);
    }

    private static void PickContains(ObservableCollection<string> options, string keyword, Action<string> set)
    {
        var match = options.FirstOrDefault(o => o.Contains(keyword, StringComparison.OrdinalIgnoreCase));
        if (match is not null) set(match);
    }

    private void OnSettingsChanged(object? sender, EventArgs e) => _ = RefreshModelsAsync();

    private static void ApplyOptions(ObservableCollection<string> target, IReadOnlyList<string>? primary,
        IReadOnlyList<string>? secondary, string current, Action<string> setCurrent)
    {
        var merged = new List<string>();
        void AddRange(IReadOnlyList<string>? items)
        {
            if (items is null) return;
            foreach (var item in items)
            {
                if (string.IsNullOrWhiteSpace(item)) continue;
                if (!merged.Contains(item, StringComparer.OrdinalIgnoreCase)) merged.Add(item);
            }
        }

        if (primary is { Count: > 0 }) AddRange(primary);
        else AddRange(secondary);

        if (!string.IsNullOrWhiteSpace(current) && !merged.Contains(current, StringComparer.OrdinalIgnoreCase))
            merged.Add(current);

        target.Clear();
        foreach (var item in merged) target.Add(item);
        if (target.Count == 0) return;

        var match = target.FirstOrDefault(x => string.Equals(x, current, StringComparison.OrdinalIgnoreCase));
        setCurrent(match ?? target[0]);
    }

    // ===== 生成流程 =====
    /// <summary>点击修复：校验通过后把本次参数快照提交到全局队列（连续点击即连续排队）。</summary>
    private Task EnqueueGenerateAsync()
    {
        if (InpaintSourceImage is null)
        {
            StatusMessage = "请先选择一张需要修复面部的图片";
            _context.Notify("请先选择一张需要修复面部的图片");
            return Task.CompletedTask;
        }
        if (_inpaintMask is null || _inpaintMask.Length == 0)
        {
            StatusMessage = "请先涂抹需要修复的面部区域";
            _context.Notify("请先涂抹需要修复的面部区域");
            return Task.CompletedTask;
        }
        var modelError = ValidateModelSelection();
        if (modelError is not null)
        {
            StatusMessage = modelError;
            _context.Notify(modelError);
            return Task.CompletedTask;
        }

        if (SeedOptions.SeedMode == SeedMode.Increment) SeedOptions.Seed += 1;
        var snapshot = CaptureJobSnapshot();
        var title = $"面部修复 · {InpaintSourceImage.PixelWidth} × {InpaintSourceImage.PixelHeight}";
        var subtitle = string.IsNullOrWhiteSpace(RepairPrompt) ? "自然补全面部细节" : BuildJobSubtitle(RepairPrompt);
        _jobRunner.Enqueue(title, subtitle, () => RestoreJobSnapshot(snapshot), GenerateCoreAsync,
            () => (_lastJobThumb, _lastJobFileName));
        return Task.CompletedTask;
    }

    private static string BuildJobSubtitle(string? prompt)
    {
        var text = (prompt ?? string.Empty).Replace("\r", " ").Replace("\n", " ").Trim();
        if (text.Length == 0) return string.Empty;
        return text.Length > 46 ? text[..46] + "…" : text;
    }

    /// <summary>队列任务的实际执行入口：此时界面参数已恢复为入队时的快照。</summary>
    private async Task GenerateCoreAsync()
    {
        if (IsGenerating) return;
        _lastRunSucceeded = false;
        _cancelRequested = false;
        _lastJobThumb = null;
        _lastJobFileName = null;
        IsGenerating = true;

        if (!_context.ComfyClient.IsMock)
        {
            var status = await _context.ComfyClient.GetStatusAsync();
            if (!status.IsAvailable)
            {
                var message = DescribeBackendProblem(status.Message);
                OnUi(() =>
                {
                    StatusMessage = message;
                    IsGenerating = false;
                });
                _context.Notify(message);
                return;
            }
        }

        await SubmitAsync();
    }

    private string? ValidateModelSelection()
    {
        var missing = new List<string>();
        if (!IsModelChosen(UnetOptions, UnetModel)) missing.Add("扩散模型（UNet）");
        if (!IsModelChosen(ClipOptions, ClipModel)) missing.Add("文本编码器（CLIP）");
        if (!IsModelChosen(VaeOptions, VaeModel)) missing.Add("VAE 模型");
        if (missing.Count == 0) return null;

        var hasEmptyOptions = UnetOptions.Count == 0 || ClipOptions.Count == 0 || VaeOptions.Count == 0;
        return hasEmptyOptions
            ? $"请先选择{string.Join("、", missing)}：未检测到可用模型，请检查「设置」中的模型目录"
            : $"请先选择{string.Join("、", missing)}后再开始修复";
    }

    private static bool IsModelChosen(ObservableCollection<string> options, string? current) =>
        options.Count > 0 && !string.IsNullOrWhiteSpace(current) && options.Contains(current);

    private async Task SubmitAsync()
    {
        BitmapImage? source = null;
        byte[]? mask = null;
        int maskW = 0, maskH = 0;
        string repairPrompt = string.Empty;
        string unet = string.Empty, clip = string.Empty, clipType = "lumina2", vae = string.Empty;
        string weightDtype = "default", sampler = "euler", scheduler = "simple";
        double denoise = 0.7, steps = 8, cfg = 1.0, expand = 1.5;
        long seed = 0;

        OnUi(() =>
        {
            _currentPromptId = string.Empty;
            Progress = 0;
            StatusMessage = "正在处理图像…";
            source = InpaintSourceImage;
            mask = _inpaintMask;
            maskW = _inpaintMaskWidth;
            maskH = _inpaintMaskHeight;
            repairPrompt = RepairPrompt;
            denoise = Math.Clamp(Denoise, 0.05, 1.0);
            steps = Math.Max(1, Math.Round(Steps));
            cfg = Cfg;
            expand = Math.Clamp(Expand, 1.0, 3.0);
            SeedOptions.ApplySeedMode(_jobRunner.IsDriving);
            seed = Seed;
            SeedOptions.RememberSeed(Seed);
            sampler = Sampler;
            scheduler = Scheduler;
            unet = UnetModel;
            clip = ClipModel;
            clipType = ClipType;
            vae = VaeModel;
            weightDtype = WeightDtype;

            _pendingOriginal = source;
            CurrentStep = 0;
            TotalSteps = (int)steps;
            OnPropertyChanged(nameof(StepText));
            Interlocked.Increment(ref _previewEpoch);
            Interlocked.Exchange(ref _pendingPreview, null);
            LivePreviewImage = null;
            FirstPassImage = null;
            IsCompareMode = false;
            IsShowingFirstPass = false;
        });

        try
        {
            var job = await Task.Run(() => InpaintImageProcessor.Prepare(source!, mask, maskW, maskH, expand));
            _pendingJob = job;

            OnUi(() => StatusMessage = "正在上传修复区域…");
            var token = Guid.NewGuid().ToString("N")[..12];
            var imageName = await _context.ComfyClient.UploadImageAsync(
                job.ImagePng, $"inpaint_{token}_image.png", "inpaint");
            var maskName = await _context.ComfyClient.UploadImageAsync(
                job.MaskPng, $"inpaint_{token}_mask.png", "inpaint");

            var values = new Dictionary<string, object?>
            {
                ["repair_prompt"] = repairPrompt,
                ["seed"] = seed,
                ["steps"] = (int)steps,
                ["cfg"] = cfg,
                ["sampler"] = sampler,
                ["scheduler"] = scheduler,
                ["denoise"] = Math.Round(denoise, 2),
                ["filename_prefix"] = DefaultFilenamePrefix
            };

            values["unet"] = unet;
            values["weight_dtype"] = weightDtype;
            values["clip"] = clip;
            values["clip_type"] = clipType;
            values["vae"] = vae;
            var request = _unetTemplate.BuildRequest(values, UnetDefinitions, _clientId);
            request.Prompt["load_image"].Inputs["image"] = imageName;
            request.Prompt["load_mask"].Inputs["image"] = maskName;
            if (TiledVae) WorkflowSizePatcher.UseTiledVaeDecode(request);

            var response = await _context.ComfyClient.SubmitAsync(request);
            _currentPromptId = response.PromptId;
            OnUi(() => StatusMessage = "正在修复…");
        }
        catch (Exception ex)
        {
            _pendingJob = null;
            _pendingOriginal = null;
            var message = ex is InvalidOperationException
                          && ex.Message.Contains("涂抹", StringComparison.Ordinal)
                ? ex.Message
                : BuildSubmitErrorMessage(ex);
            OnUi(() =>
            {
                StatusMessage = message;
                IsGenerating = false;
            });
            _context.Notify(message);
        }
    }

    private async Task CancelGenerateAsync()
    {
        if (!IsGenerating) return;
        _cancelRequested = true;
        OnUi(() => StatusMessage = "正在终止…");
        try
        {
            await _context.ComfyClient.InterruptAsync();
            if (_context.ComfyClient.IsMock)
            {
                OnUi(() =>
                {
                    StatusMessage = "已终止生成";
                    Progress = 0;
                    IsGenerating = false;
                });
            }
        }
        catch (Exception ex)
        {
            OnUi(() => StatusMessage = $"终止失败：{Shorten(ex.Message)}");
        }
    }

    private void OpenImageViewer()
    {
        var owner = Application.Current?.MainWindow;
        if (IsShowingFirstPass && FirstPassImage is not null)
        {
            Views.ImageViewerWindow.Show(owner, FirstPassImage, "原图");
            return;
        }
        if (ResultImage is null) return;
        Views.ImageViewerWindow.Show(owner, ResultImage, "修复结果");
    }

    private void ToggleCompare()
    {
        if (!CanCompare || IsGenerating) return;
        if (IsShowingFirstPass)
        {
            IsShowingFirstPass = false;
            IsCompareMode = true;
            return;
        }
        IsCompareMode = !IsCompareMode;
    }

    private void OnProgress(object? sender, ProgressUpdate update)
    {
        if (!string.IsNullOrEmpty(update.PromptId) && update.PromptId != _currentPromptId) return;
        if (string.IsNullOrEmpty(update.PromptId) && !IsGenerating) return;

        int value;
        int max;
        if (update.NodeStates is not null)
        {
            if (!update.NodeStates.TryGetValue(SamplerNodeId, out var sampler)) return;
            value = sampler.Value;
            max = sampler.Max;
        }
        else if (update.NodeId == SamplerNodeId)
        {
            value = update.Value;
            max = update.Max;
        }
        else
        {
            return;
        }

        void Apply()
        {
            CurrentStep = value;
            if (max > 0) TotalSteps = max;
            Progress = max > 0 ? Math.Clamp(value * 100.0 / max, 0, 100) : 0;
        }

        var dispatcher = Application.Current?.Dispatcher;
        if (dispatcher is null || dispatcher.CheckAccess()) Apply();
        else dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(Apply));
    }

    private void OnPreviewFrame(object? sender, PreviewFrame frame)
    {
        // 只接收“当前正在运行的这一笔任务”的预览帧：
        // 任务尚未拿到 PromptId、已结束，或收到上一笔任务的迟到预览时一律丢弃，
        // 避免面部修复页先闪出其他插件/上一任务的旧画面。
        var activePromptId = _currentPromptId;
        if (!IsGenerating || string.IsNullOrEmpty(activePromptId)
            || string.IsNullOrEmpty(frame.PromptId) || frame.PromptId != activePromptId)
            return;

        Volatile.Write(ref _pendingPreview, frame);
        if (Interlocked.CompareExchange(ref _previewWorkerBusy, 1, 0) != 0) return;
        var epoch = Volatile.Read(ref _previewEpoch);
        _ = Task.Run(() => DecodePreviewLoop(epoch));
    }

    private void DecodePreviewLoop(int epoch)
    {
        try
        {
            while (true)
            {
                if (epoch != Volatile.Read(ref _previewEpoch)) return;
                var frame = Interlocked.Exchange(ref _pendingPreview, null);
                if (frame is null) return;

                var image = ImageLoader.FromBytes(frame.Bytes, 384);
                if (image is null) continue;

                var step = frame.Step;
                var dispatcher = Application.Current?.Dispatcher;
                if (dispatcher is null) return;
                dispatcher.BeginInvoke(new Action(() =>
                {
                    if (epoch != _previewEpoch || !IsGenerating) return;
                    LivePreviewImage = image;
                    if (step > 0) CurrentStep = step;
                }));
            }
        }
        finally
        {
            Volatile.Write(ref _previewWorkerBusy, 0);
            if (Volatile.Read(ref _pendingPreview) is not null
                && Interlocked.CompareExchange(ref _previewWorkerBusy, 1, 0) == 0)
            {
                var nextEpoch = Volatile.Read(ref _previewEpoch);
                _ = Task.Run(() => DecodePreviewLoop(nextEpoch));
            }
        }
    }

    private async void OnCompleted(object? sender, GenerationOutcome outcome)
    {
        if (outcome.PromptId != _currentPromptId) return;
        var pending = _pendingJob;
        var original = _pendingOriginal;

        ImageFileInfo? resultFile = null;
        if (outcome.Success && outcome.ImageFiles.Count > 0)
            resultFile = outcome.ImageFiles[0];

        byte[]? bytes = null;
        if (resultFile is not null)
        {
            try { bytes = await _context.ComfyClient.GetImageAsync(resultFile); }
            catch { /* 图片获取失败不影响流程 */ }
        }

        BitmapImage? decoded = bytes is not null
            ? await Task.Run(() => ImageLoader.FromBytes(bytes))
            : null;

        // 把后端返回的局部结果按羽化遮罩贴回原图，得到完整修复图
        string? compositeError = null;
        if (outcome.Success && decoded is not null && pending is not null)
        {
            try
            {
                var composite = await Task.Run(() => InpaintImageProcessor.Composite(decoded, pending));
                bytes = composite.PngBytes;
                decoded = composite.Image;
            }
            catch (Exception ex)
            {
                compositeError = Shorten(ex.Message);
            }
        }
        _pendingJob = null;
        _pendingOriginal = null;
        _lastRunSucceeded = outcome.Success;
        BitmapImage? jobThumb = bytes is not null ? await Task.Run(() => ImageLoader.FromBytes(bytes, 96)) : null;

        OnUi(() =>
        {
            _lastJobThumb = jobThumb;
            _lastJobFileName = resultFile?.Filename;
            if (decoded is not null)
            {
                var thumb = new MossThumbViewModel(
                    decoded, DateTime.Now, original, true, "包含原图与修复图，点击切换查看",
                    firstPassLabel: "原图", secondPassLabel: "修复结果",
                    firstPassTitle: "原图", secondPassTitle: "修复结果");
                RecentImages.Insert(0, thumb);
                while (RecentImages.Count > 6) RecentImages.RemoveAt(RecentImages.Count - 1);
                OnPropertyChanged(nameof(HasRecentImages));
                SelectedRecent = thumb;
            }

            Progress = outcome.Success ? 100 : 0;
            _currentPromptId = string.Empty;
            IsGenerating = false;
            if (!outcome.Success)
                StatusMessage = outcome.ErrorMessage?.Contains("中断", StringComparison.Ordinal) == true
                    ? "已终止生成"
                    : $"修复失败：{Shorten(outcome.ErrorMessage)}";
            else if (ResultImage is null)
                StatusMessage = "修复完成，但未获取到图片";
            else if (compositeError is not null)
                StatusMessage = $"修复完成，但贴回原图失败：{compositeError}";
            else
                StatusMessage = $"修复完成 · {outcome.Duration.TotalSeconds:F1}s";

            if (outcome.Success)
            {
                Interlocked.Increment(ref _previewEpoch);
                Interlocked.Exchange(ref _pendingPreview, null);
                LivePreviewImage = null;
            }
        });

        if (!outcome.Success) return;

        try
        {
            var parameters = new Dictionary<string, object?>
            {
                ["mode"] = "面部修复",
                ["prompt"] = RepairPrompt,
                ["steps"] = (int)Math.Max(1, Math.Round(Steps)),
                ["cfg"] = Cfg,
                ["sampler"] = Sampler,
                ["scheduler"] = Scheduler,
                ["denoise"] = Math.Round(Denoise, 2),
                ["tiled_vae"] = TiledVae ? "开启" : "关闭",
                ["expand"] = Math.Round(Expand, 2),
                ["seed"] = Seed,
                ["model_source"] = "扩散模型（UNet）",
                ["model"] = UnetModel,
                ["clip"] = ClipModel,
                ["clip_type"] = ClipType,
                ["vae"] = VaeModel
            };
            if (pending is not null)
            {
                parameters["crop"] = $"{pending.CropWidth}×{pending.CropHeight} @ ({pending.CropX},{pending.CropY})";
                parameters["target"] = $"{pending.TargetWidth}×{pending.TargetHeight}";
                parameters["source_size"] = $"{pending.OriginalWidth}×{pending.OriginalHeight}";
            }

            await _context.HistoryService.AddAsync(new HistoryEntry
            {
                PromptId = outcome.PromptId,
                PluginId = _context.PluginId,
                PluginName = _context.PluginDisplayName,
                Prompt = RepairPrompt,
                CreatedAt = DateTime.Now,
                Duration = outcome.Duration,
                Parameters = parameters
            }, bytes);
        }
        catch (Exception ex)
        {
            _context.Notify($"历史记录保存失败：{ex.Message}");
        }
    }

    // ===== 队列参数快照 =====

    private static readonly string[] QueueSnapshotProperties =
    {
        nameof(RepairPrompt), nameof(Denoise), nameof(Steps), nameof(Cfg), nameof(Expand),
        nameof(Sampler), nameof(Scheduler), nameof(TiledVae), nameof(UnetModel), nameof(WeightDtype),
        nameof(ClipModel), nameof(ClipType), nameof(VaeModel)
    };

    private Dictionary<string, object?> CaptureJobSnapshot()
    {
        var snapshot = ArgumentSnapshot.Capture(this, QueueSnapshotProperties);
        snapshot["@seedMode"] = SeedOptions.SeedMode;
        snapshot["@seed"] = SeedOptions.Seed;
        snapshot["@source"] = _inpaintSourceBytes;
        snapshot["@sourceName"] = _inpaintSourceFileName;
        snapshot["@mask"] = _inpaintMask is { Length: > 0 } ? _inpaintMask.ToArray() : null;
        snapshot["@maskW"] = _inpaintMaskWidth;
        snapshot["@maskH"] = _inpaintMaskHeight;
        return snapshot;
    }

    private void RestoreJobSnapshot(IReadOnlyDictionary<string, object?> snapshot)
    {
        var scalars = new Dictionary<string, object?>(StringComparer.Ordinal);
        foreach (var pair in snapshot)
            if (!pair.Key.StartsWith('@')) scalars[pair.Key] = pair.Value;

        // 恢复 UNet 模型会触发模型预设（改采样参数/CLIP/VAE），必须暂时关闭，
        // 否则队列里保存的步数、CFG、采样器等会被预设值覆盖。
        var previousSuppress = _suppressPreset;
        _suppressPreset = true;
        try
        {
            ArgumentSnapshot.Restore(this, scalars);
        }
        finally
        {
            _suppressPreset = previousSuppress;
        }

        if (snapshot.TryGetValue("@source", out var sourceObj) && sourceObj is byte[] sourceBytes)
            LoadInpaintImage(sourceBytes, snapshot.TryGetValue("@sourceName", out var sn) ? sn as string ?? "source.png" : "source.png");
        else
            ClearInpaintImage();

        if (snapshot.TryGetValue("@mask", out var maskObj) && maskObj is byte[] mask
            && snapshot.TryGetValue("@maskW", out var mw) && mw is int maskW
            && snapshot.TryGetValue("@maskH", out var mh) && mh is int maskH)
        {
            // SetInpaintMask 会校验尺寸与当前原图一致；未重新绘制过的遮罩直接按快照恢复
            if (maskW > 0 && maskH > 0 && mask.Length == maskW * maskH) SetInpaintMask(mask, maskW, maskH);
        }
        else
        {
            ClearInpaintMask();
        }

        if (snapshot.TryGetValue("@seedMode", out var seedMode) && seedMode is SeedMode mode)
            SeedOptions.SeedMode = mode;
        if (snapshot.TryGetValue("@seed", out var seed) && seed is long seedValue)
            SeedOptions.Seed = seedValue;
    }

    private void OnError(object? sender, string message) => OnUi(() => StatusMessage = message);

    // ===== 工具方法 =====
    private static void OnUi(Action action)
    {
        var dispatcher = Application.Current?.Dispatcher;
        if (dispatcher is null || dispatcher.CheckAccess()) action();
        else dispatcher.Invoke(action);
    }

    private static string Shorten(string? message)
    {
        var text = (message ?? "未知错误").Replace("\r", " ").Replace("\n", " ").Trim();
        return text.Length > 300 ? text[..300] + "…" : text;
    }

    private string DescribeBackendProblem(string? detail, bool serverError = false)
    {
        var port = _context.Settings.Current.ComfyUIPort;
        if (serverError || detail?.Contains("500", StringComparison.OrdinalIgnoreCase) == true
            || detail?.Contains("Internal Server Error", StringComparison.OrdinalIgnoreCase) == true
            || detail?.Contains("Server got itself in trouble", StringComparison.OrdinalIgnoreCase) == true)
            return $"ComfyUI 后端异常（可能已崩溃），请重启后端后重试（当前端口 {port}）";

        if (detail?.Contains("超时", StringComparison.Ordinal) == true
            || detail?.Contains("timeout", StringComparison.OrdinalIgnoreCase) == true
            || detail?.Contains("canceled", StringComparison.OrdinalIgnoreCase) == true)
            return $"连接 ComfyUI 后端超时（端口 {port}），请确认后端已启动且未卡死";

        return $"无法连接 ComfyUI 后端（端口 {port}），请先启动后端或检查设置中的后端目录/端口";
    }

    private static bool IsBackendConnectionFailure(Exception ex) =>
        ex is HttpRequestException or System.Net.Sockets.SocketException or TaskCanceledException;

    private string BuildSubmitErrorMessage(Exception ex)
    {
        if (IsBackendConnectionFailure(ex))
            return DescribeBackendProblem(ex.InnerException?.Message ?? ex.Message);

        var text = ex.Message;
        if (ex is InvalidOperationException
            && (text.Contains("500", StringComparison.Ordinal) || text.Contains("502", StringComparison.Ordinal)
                || text.Contains("503", StringComparison.Ordinal) || text.Contains("504", StringComparison.Ordinal)
                || text.Contains("Internal Server Error", StringComparison.OrdinalIgnoreCase)
                || text.Contains("Server got itself in trouble", StringComparison.OrdinalIgnoreCase)))
            return DescribeBackendProblem(text, serverError: true);

        return $"提交失败：{Shorten(text)}";
    }

    // ===== 参数持久化 =====
    private static readonly HashSet<string> PersistedProperties = new()
    {
        nameof(RepairPrompt), nameof(Denoise), nameof(Steps), nameof(Cfg), nameof(Expand),
        nameof(Seed), nameof(Sampler), nameof(Scheduler), nameof(TiledVae),
        nameof(UnetModel), nameof(WeightDtype),
        nameof(ClipModel), nameof(ClipType), nameof(VaeModel)
    };

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is not null && PersistedProperties.Contains(e.PropertyName))
            ScheduleSave();
    }

    private void ScheduleSave()
    {
        if (_suppressSave) return;
        var dispatcher = _saveTimer.Dispatcher;
        if (dispatcher is null || dispatcher.CheckAccess())
        {
            _saveTimer.Stop();
            _saveTimer.Start();
        }
        else
        {
            dispatcher.BeginInvoke(new Action(ScheduleSave));
        }
    }

    private void SaveParameters()
    {
        if (_suppressSave) return;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_parametersPath)!);
            var dto = new InpaintParameters
            {
                RepairPrompt = RepairPrompt,
                Denoise = Denoise,
                Steps = Steps,
                Cfg = Cfg,
                Expand = Expand,
                Seed = Seed,
                Sampler = Sampler,
                Scheduler = Scheduler,
                TiledVae = TiledVae,
                UnetModel = UnetModel,
                WeightDtype = WeightDtype,
                ClipModel = ClipModel,
                ClipType = ClipType,
                VaeModel = VaeModel
            };
            File.WriteAllText(_parametersPath, JsonSerializer.Serialize(dto,
                new JsonSerializerOptions { WriteIndented = true }));
        }
        catch
        {
            // 保存失败不影响生成流程
        }
    }

    private void LoadParameters()
    {
        try
        {
            if (!File.Exists(_parametersPath)) return;
            var dto = JsonSerializer.Deserialize<InpaintParameters>(File.ReadAllText(_parametersPath));
            if (dto is null) return;

            _suppressSave = true;
            _suppressPreset = true;
            try
            {
                if (dto.RepairPrompt is not null) RepairPrompt = dto.RepairPrompt;
                if (dto.Denoise is not null) Denoise = dto.Denoise.Value;
                if (dto.Steps is not null) Steps = dto.Steps.Value;
                if (dto.Cfg is not null) Cfg = dto.Cfg.Value;
                if (dto.Expand is not null) Expand = dto.Expand.Value;
                if (dto.Seed is not null) Seed = dto.Seed.Value;
                if (dto.Sampler is not null) Sampler = dto.Sampler;
                if (dto.Scheduler is not null) Scheduler = dto.Scheduler;
                if (dto.TiledVae is not null) TiledVae = dto.TiledVae.Value;
                if (dto.UnetModel is not null && !IsExcludedUnet(dto.UnetModel)) UnetModel = dto.UnetModel;
                if (dto.WeightDtype is not null) WeightDtype = dto.WeightDtype;
                if (dto.ClipModel is not null) ClipModel = dto.ClipModel;
                if (dto.ClipType is not null) ClipType = dto.ClipType;
                if (dto.VaeModel is not null) VaeModel = dto.VaeModel;
            }
            finally
            {
                _suppressSave = false;
                _suppressPreset = false;
            }
        }
        catch
        {
            // 参数文件损坏时忽略，使用工作流默认值
        }
    }

    private void LoadDefaultsFromWorkflow()
    {
        RepairPrompt = ReadString(_unetTemplate, "positive", "text", RepairPrompt);
        Steps = ReadDouble(_unetTemplate, "18:7", "steps", Steps);
        Cfg = ReadDouble(_unetTemplate, "18:7", "cfg", Cfg);
        Sampler = ReadString(_unetTemplate, "18:7", "sampler_name", Sampler);
        Scheduler = ReadString(_unetTemplate, "18:7", "scheduler", Scheduler);
        Denoise = ReadDouble(_unetTemplate, "18:7", "denoise", Denoise);
        UnetModel = ReadString(_unetTemplate, "unet_loader", "unet_name", UnetModel);
        WeightDtype = ReadString(_unetTemplate, "unet_loader", "weight_dtype", WeightDtype);
        ClipModel = ReadString(_unetTemplate, "clip_loader", "clip_name", ClipModel);
        ClipType = ReadString(_unetTemplate, "clip_loader", "type", ClipType);
        VaeModel = ReadString(_unetTemplate, "vae_loader", "vae_name", VaeModel);
        Seed = SeedOptions.NewRandomSeed();
    }

    public void ResetToDefaults()
    {
        void Apply()
        {
            _suppressSave = true;
            _suppressPreset = true;
            try
            {
                LoadDefaultsFromWorkflow();
                Expand = 1.5;
                TiledVae = false;
                InpaintSourceImage = null;
                _inpaintSourceBytes = null;
                _inpaintSourceFileName = string.Empty;
                _inpaintMask = null;
                _hasInpaintMask = false;
                _inpaintMaskWidth = 0;
                _inpaintMaskHeight = 0;
                _inpaintImageName = string.Empty;
                OnPropertyChanged(nameof(HasInpaintMask));
                OnPropertyChanged(nameof(InpaintMaskHint));
                OnPropertyChanged(nameof(HasInpaintImage));
                OnPropertyChanged(nameof(InpaintImageInfo));
                InpaintMaskChanged?.Invoke(this, EventArgs.Empty);
                try { if (File.Exists(_parametersPath)) File.Delete(_parametersPath); } catch { }
            }
            finally
            {
                _suppressSave = false;
                _suppressPreset = false;
            }
        }

        OnUi(Apply);
    }

    private static bool TryGetInput(WorkflowTemplate template, string nodeId, string inputKey, out object? raw)
    {
        raw = null;
        return template.Nodes.TryGetValue(nodeId, out var node)
               && node.Inputs.TryGetValue(inputKey, out raw) && raw is not null;
    }

    private static string ReadString(WorkflowTemplate template, string nodeId, string inputKey, string fallback)
    {
        if (!TryGetInput(template, nodeId, inputKey, out var raw)) return fallback;
        if (raw is System.Text.Json.JsonElement je)
            return je.ValueKind == System.Text.Json.JsonValueKind.String ? je.GetString() ?? fallback : je.ToString();
        return raw?.ToString() ?? fallback;
    }

    private static double ReadDouble(WorkflowTemplate template, string nodeId, string inputKey, double fallback)
    {
        if (!TryGetInput(template, nodeId, inputKey, out var raw)) return fallback;
        if (raw is System.Text.Json.JsonElement je
            && je.ValueKind == System.Text.Json.JsonValueKind.Number && je.TryGetDouble(out var d)) return d;
        return double.TryParse(raw?.ToString(), System.Globalization.NumberStyles.Float,
            System.Globalization.CultureInfo.InvariantCulture, out var parsed) ? parsed : fallback;
    }

    // ===== 兜底选项（后端未提供 object_info 选项时使用） =====
    private static readonly string[] FallbackSamplers =
    {
        "euler", "euler_ancestral", "dpmpp_2m", "dpmpp_2m_sde", "dpmpp_sde", "ddim", "uni_pc"
    };
    private static readonly string[] FallbackSchedulers =
    {
        "simple", "normal", "karras", "exponential", "sgm_uniform", "beta"
    };
    private static readonly string[] FallbackWeightDtypes =
    {
        "default", "fp8_e4m3fn", "fp8_e4m3fn_fast", "fp8_e5m2"
    };
    private static readonly string[] FallbackClipTypes =
    {
        "stable_diffusion", "sd3", "flux", "flux2", "lumina2", "qwen_image", "moss_image",
        "hidream", "chroma", "omnigen2", "hunyuan_image", "wan"
    };

    public void Dispose()
    {
        _jobRunner.Abort();
        _saveTimer.Stop();
        SaveParameters();
        _context.WorkflowParameters.UnregisterResetHandler(_context.PluginId);
        _context.ComfyClient.ProgressChanged -= OnProgress;
        _context.ComfyClient.GenerationCompleted -= OnCompleted;
        _context.ComfyClient.ErrorOccurred -= OnError;
        _context.ComfyClient.PreviewFrameReceived -= OnPreviewFrame;
        _context.Settings.SettingsChanged -= OnSettingsChanged;
    }
}

/// <summary>持久化到 parameters.json 的面部修复参数。</summary>
public sealed class InpaintParameters
{
    public string? RepairPrompt { get; set; }
    public double? Denoise { get; set; }
    public double? Steps { get; set; }
    public double? Cfg { get; set; }
    public double? Expand { get; set; }
    public long? Seed { get; set; }
    public string? Sampler { get; set; }
    public string? Scheduler { get; set; }
    public bool? TiledVae { get; set; }
    public string? UnetModel { get; set; }
    public string? WeightDtype { get; set; }
    public string? ClipModel { get; set; }
    public string? ClipType { get; set; }
    public string? VaeModel { get; set; }
}
