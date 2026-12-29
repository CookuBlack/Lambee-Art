// ============================================================================
//  Lambee Art · 羊仔本地 AI 创作台
//  Copyright (c) 2026 Cooku Black (https://github.com/CookuBlack). All rights reserved.
//  Licensed under the Lambee Art Source-Available License 1.0 — output commercial use allowed; software resale prohibited.
//  Author fingerprint: LA-CF33-BDDC-9F85  ·  CookuBlack  ·  Lambee Art
// ============================================================================
using System.Collections.ObjectModel;
using System.IO;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media.Imaging;
using SheepComfy.Core.ComfyUI;
using SheepComfy.Core.Models;
using SheepComfy.Core.Plugins;
using SheepComfy.Core.Services;
using SheepComfy.Plugin.Moss.Services;

namespace SheepComfy.Plugin.Moss;

/// <summary>Z-Image Turbo 插件视图模型：文生图 / 图生图 / 边缘控制生图（官方节点）。</summary>
public sealed class ZImageViewModel : ViewModelBase, IResultPreviewViewModel, IResultThumbActions, ISeedViewModel, IDisposable
{
    private const string SamplerNodeId = "18:7";
    private const string DecodeNodeId = "18:8";
    private const string DefaultUnet = "z-image-tubro-int8Convrot\\z_image_turbo_int8_convrot.safetensors";
    private const string DefaultClip = "qwen_3_4b_fp8_mixed_Zimage.safetensors";
    private const string DefaultVae = "ae.safetensors";
    private const string ControlPreviewPrefix = "zimage_control_preview";
    // 预填基础负面提示词，避免负面提示词框默认为空；Z-Image Turbo CFG 为 1.0 时负面条件不参与引导，用户可自行精简或清空
    private const string DefaultNegative = "低画质，模糊，畸变，文字水印，错误结构";

    private readonly IPluginContext _context;
    private readonly LivePreviewPump _previewPump;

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
    private readonly WorkflowTemplate _t2iTemplate;
    private readonly WorkflowTemplate _i2iTemplate;
    private readonly WorkflowTemplate _controlTemplate;
    private readonly string _clientId = Guid.NewGuid().ToString("N");
    private volatile string _currentPromptId = string.Empty;
    private int _activeOutputWidth = 1024;
    private int _activeOutputHeight = 1024;
    private double _activeInputScale = 1.0;
    private ObjectInfoResponse? _objectInfo;
    private bool _isGenerating;
    private double _progress;
    private string _statusMessage = "就绪";
    private BitmapImage? _resultImage;
    private BitmapImage? _livePreviewImage;
    private string _activeModeLabel = "文生图";
    private BitmapImage? _pendingCompareSource;
    private byte[]? _controlPreviewBytes;
    private BitmapImage? _controlPreviewImage;
    private byte[]? _sourceBytes;
    private string _sourceFileName = "source.png";

    // 生成队列：任务按提交顺序排队，逐个执行；参数以入队时的快照为准
    private readonly QueuedJobRunner _jobRunner;
    private bool _lastRunSucceeded;
    private bool _cancelRequested;
    private BitmapImage? _lastJobThumb;
    private string? _lastJobFileName;

    /// <summary>所有生成模式共用的种子状态、历史随机数与种子模式。</summary>
    public SeedOptions SeedOptions { get; }
    private int _currentStep;
    private int _totalSteps = 8;

    // ===== 工作模式 =====
    private string _workMode = "t2i";
    public string WorkMode
    {
        get => _workMode;
        set
        {
            value = value is "t2i" or "i2i" or "control" ? value : "t2i";
            if (!SetProperty(ref _workMode, value)) return;
            OnPropertyChanged(nameof(IsT2IMode));
            OnPropertyChanged(nameof(IsI2IMode));
            OnPropertyChanged(nameof(IsControlMode));
            OnPropertyChanged(nameof(GenerateButtonText));
            OnPropertyChanged(nameof(OutputSizeText));
            OnPropertyChanged(nameof(CurrentPrompt));
            OnPropertyChanged(nameof(CurrentPromptCount));
            Size?.ApplySourceContext(_workMode != "t2i");
            if (_workMode != "t2i" && HasSourceImage) Size?.PreferSourceAspectRatio(1.0);
        }
    }
    public bool IsT2IMode { get => _workMode == "t2i"; set { if (value) WorkMode = "t2i"; } }
    public bool IsI2IMode { get => _workMode == "i2i"; set { if (value) WorkMode = "i2i"; } }
    public bool IsControlMode { get => _workMode == "control"; set { if (value) WorkMode = "control"; } }

    public string GenerateButtonText => "生成";

    // ===== 提示词 =====
    private string _t2iPrompt = "一张高清写实摄影作品，主体清晰，光影自然，细节丰富";
    public string T2iPrompt
    {
        get => _t2iPrompt;
        set { if (SetProperty(ref _t2iPrompt, value ?? string.Empty)) NotifyCurrentPromptIf("t2i"); }
    }
    public string T2iPromptCount => $"{_t2iPrompt.Length}/4000";

    private string _i2iPrompt = "保持参考图构图与主体，按照提示词重绘画面";
    public string I2IPrompt
    {
        get => _i2iPrompt;
        set { if (SetProperty(ref _i2iPrompt, value ?? string.Empty)) NotifyCurrentPromptIf("i2i"); }
    }
    public string I2IPromptCount => $"{_i2iPrompt.Length}/4000";

    private string _controlPrompt = "写实摄影，自然光影，高质量细节";
    public string ControlPrompt
    {
        get => _controlPrompt;
        set { if (SetProperty(ref _controlPrompt, value ?? string.Empty)) NotifyCurrentPromptIf("control"); }
    }
    public string ControlPromptCount => $"{_controlPrompt.Length}/4000";

    private string _negativePrompt = DefaultNegative;
    public string NegativePrompt
    {
        get => _negativePrompt;
        set
        {
            if (SetProperty(ref _negativePrompt, value ?? string.Empty))
                OnPropertyChanged(nameof(NegativePromptCount));
        }
    }
    public string NegativePromptCount => $"{_negativePrompt.Length}/4000";

    public string CurrentPrompt
    {
        get => _workMode switch
        {
            "i2i" => I2IPrompt,
            "control" => ControlPrompt,
            _ => T2iPrompt
        };
        set
        {
            switch (_workMode)
            {
                case "i2i": I2IPrompt = value; break;
                case "control": ControlPrompt = value; break;
                default: T2iPrompt = value; break;
            }
            OnPropertyChanged();
            OnPropertyChanged(nameof(CurrentPromptCount));
        }
    }
    public string CurrentPromptCount => $"{CurrentPrompt.Length}/4000";

    private void NotifyCurrentPromptIf(string mode)
    {
        if (_workMode != mode) return;
        OnPropertyChanged(nameof(CurrentPrompt));
        OnPropertyChanged(nameof(CurrentPromptCount));
        OnPropertyChanged(mode switch
        {
            "i2i" => nameof(I2IPromptCount),
            "control" => nameof(ControlPromptCount),
            _ => nameof(T2iPromptCount)
        });
    }

    // ===== 输入缩放 + 输出尺寸 / 图生图参数 / 控制参数 =====
    /// <summary>输入缩放（0–1）与输出尺寸（按比例+分辨率，或指定宽高）；文生图模式不显示输入缩放。</summary>
    public ImageSizeOptions Size { get; }

    public string OutputSizeText
    {
        get
        {
            var (w, h) = Size.ResolveSize();
            return $"画面：{w} × {h} px · Z-Image Turbo 8 步";
        }
    }

    private double _i2iDenoise = 0.65;
    public double I2IDenoise
    {
        get => _i2iDenoise;
        set => SetProperty(ref _i2iDenoise, Math.Round(Math.Clamp(value, 0.05, 1.0), 2));
    }

    private double _cannyLow = 0.3;
    public double CannyLow
    {
        get => _cannyLow;
        set => SetProperty(ref _cannyLow, Math.Round(Math.Clamp(value, 0.01, 0.99), 2));
    }
    private double _cannyHigh = 0.4;
    public double CannyHigh
    {
        get => _cannyHigh;
        set => SetProperty(ref _cannyHigh, Math.Round(Math.Clamp(value, 0.01, 0.99), 2));
    }
    private double _controlStrength = 1.0;
    public double ControlStrength
    {
        get => _controlStrength;
        set => SetProperty(ref _controlStrength, Math.Round(Math.Clamp(value, 0.0, 2.0), 2));
    }

    private bool _tiledUpscale;
    public bool TiledUpscale
    {
        get => _tiledUpscale;
        set => SetProperty(ref _tiledUpscale, value);
    }

    // ===== 参考图 =====
    private BitmapImage? _sourceImage;
    public BitmapImage? SourceImage
    {
        get => _sourceImage;
        private set
        {
            if (!SetProperty(ref _sourceImage, value)) return;
            OnPropertyChanged(nameof(HasSourceImage));
        }
    }
    public bool HasSourceImage => _sourceImage is not null;
    private string _sourceInfo = string.Empty;
    public string SourceInfo { get => _sourceInfo; private set => SetProperty(ref _sourceInfo, value); }

    public void LoadSourceImage(byte[] bytes, string fileName)
    {
        var bitmap = ImageLoader.FromBytes(bytes);
        if (bitmap is null)
        {
            StatusMessage = "图片解码失败";
            return;
        }
        var (w, h) = ImageLoader.GetPixelSize(bytes);
        _sourceBytes = bytes;
        _sourceFileName = string.IsNullOrWhiteSpace(fileName) ? "source.png" : fileName;
        SourceImage = bitmap;
        SourceInfo = w > 0 && h > 0 ? $"{Path.GetFileName(_sourceFileName)} · {w} × {h}" : Path.GetFileName(_sourceFileName);
        if (w > 0 && h > 0)
        {
            Size.SetSourceSize(w, h);
            // 图生图 / 控制生图默认按参考图比例输出，避免沿用文生图竖屏比例把参考图拉伸
            if (_workMode != "t2i") Size.PreferSourceAspectRatio(1.0);
        }
        StatusMessage = "已加载参考图";
    }

    /// <summary>删除参考图，恢复空态导入。</summary>
    public void ClearSourceImage()
    {
        if (_sourceBytes is null && SourceImage is null && ControlPreviewImage is null) return;
        _sourceBytes = null;
        _sourceFileName = "source.png";
        SourceImage = null;
        SourceInfo = string.Empty;
        _controlPreviewBytes = null;
        ControlPreviewImage = null;
        StatusMessage = "已删除图片，可重新选择";
    }

    // ===== 模型 =====
    public ObservableCollection<string> UnetOptions { get; } = new();
    public ObservableCollection<string> ClipOptions { get; } = new();
    public ObservableCollection<string> VaeOptions { get; } = new();
    private string _unetModel = DefaultUnet;
    public string UnetModel
    {
        get => _unetModel;
        set
        {
            if (!SetProperty(ref _unetModel, value ?? string.Empty)) return;
            OnPropertyChanged(nameof(ModelSummary));
            OnPropertyChanged(nameof(HasUnetModel));
        }
    }
    private string _clipModel = DefaultClip;
    public string ClipModel { get => _clipModel; set => SetProperty(ref _clipModel, value ?? string.Empty); }
    private string _vaeModel = DefaultVae;
    public string VaeModel { get => _vaeModel; set => SetProperty(ref _vaeModel, value ?? string.Empty); }
    private string _modelHint = string.Empty;
    public string ModelHint { get => _modelHint; private set => SetProperty(ref _modelHint, value); }

    public string ModelSummary => string.IsNullOrWhiteSpace(UnetModel)
        ? "未选择模型"
        : Path.GetFileNameWithoutExtension(UnetModel);
    public bool HasUnetModel => !string.IsNullOrWhiteSpace(UnetModel);
    public string ModelDirectoryHint => "请选择 Z-Image Turbo 所需的 UNet / CLIP / VAE 模型";

    private bool _isModelsExpanded = true;
    /// <summary>模型选择区是否展开（折叠后仅显示当前模型摘要）。</summary>
    public bool IsModelsExpanded
    {
        get => _isModelsExpanded;
        set => SetProperty(ref _isModelsExpanded, value);
    }

    // ===== 运行状态 =====
    public bool IsGenerating
    {
        get => _isGenerating;
        private set
        {
            if (!SetProperty(ref _isGenerating, value)) return;
            if (value) IsCompareMode = false;
            else
            {
                // 生成结束（完成 / 终止 / 失败）后收起实时预览，避免残留预览盖住结果图导致缩略图无法切换
                LivePreviewImage = null;
                _jobRunner.NotifyFinished(_lastRunSucceeded, _cancelRequested);
            }
            OnPropertyChanged(nameof(IsResultVisible));
            OnPropertyChanged(nameof(IsStageEmpty));
            OnPropertyChanged(nameof(CanCompare));
            OnPropertyChanged(nameof(StepText));
            RaiseCommands();
        }
    }
    public double Progress
    {
        get => _progress;
        private set
        {
            if (SetProperty(ref _progress, value))
            {
                OnPropertyChanged(nameof(ProgressText));
                OnPropertyChanged(nameof(DisplayProgress));
            }
        }
    }
    public double DisplayProgress => Progress;
    public string ProgressText => $"{Math.Round(_progress)}%";
    public string ProgressTitle => "正在生成";
    public string EmptyStateTitle => "小羊正在等待你的灵感";
    public string EmptyStateHint => "输入提示词，点击生成";
    public string StatusMessage { get => _statusMessage; set => SetProperty(ref _statusMessage, value); }
    public string StepText => _isGenerating ? $"{_currentStep}/{_totalSteps}" : string.Empty;

    public BitmapImage? ResultImage
    {
        get => _resultImage;
        private set
        {
            if (!SetProperty(ref _resultImage, value)) return;
            OnPropertyChanged(nameof(DisplayImage));
            OnPropertyChanged(nameof(HasResultImage));
            OnPropertyChanged(nameof(IsResultVisible));
            OnPropertyChanged(nameof(IsStageEmpty));
            OnPropertyChanged(nameof(CanCompare));
            OnPropertyChanged(nameof(ResultImageSizeText));
            RaiseCommands();
        }
    }
    public BitmapImage? LivePreviewImage
    {
        get => _livePreviewImage;
        private set
        {
            if (!SetProperty(ref _livePreviewImage, value)) return;
            OnPropertyChanged(nameof(DisplayImage));
            OnPropertyChanged(nameof(HasResultImage));
            OnPropertyChanged(nameof(HasLivePreview));
            OnPropertyChanged(nameof(IsStageEmpty));
        }
    }
    public BitmapImage? DisplayImage => LivePreviewImage ?? ResultImage;
    public bool HasResultImage => DisplayImage is not null;
    public bool HasLivePreview => LivePreviewImage is not null;
    public bool IsResultVisible => ResultImage is not null && !IsGenerating;
    public bool IsStageEmpty => !IsGenerating && !HasResultImage;

    // ===== 最近作品 =====
    public ObservableCollection<MossThumbViewModel> RecentImages { get; } = new();
    public bool HasRecentImages => RecentImages.Count > 0;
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
            IsCompareMode = false;
            OnPropertyChanged(nameof(ResultImageSizeText));
        }
    }
    public void ShowFirstPass(MossThumbViewModel thumb)
    {
        if (thumb.FirstPassImage is null || IsGenerating) return;
        if (!ReferenceEquals(SelectedRecent, thumb)) SelectedRecent = thumb;
        IsCompareMode = false;
    }
    public void ShowSecondPass(MossThumbViewModel thumb)
    {
        if (IsGenerating) return;
        if (!ReferenceEquals(SelectedRecent, thumb)) SelectedRecent = thumb;
        IsCompareMode = false;
    }

    // ===== 结果对比（原图 / 结果图）=====
    private bool _isCompareMode;
    public bool IsCompareMode
    {
        get => _isCompareMode;
        set => SetProperty(ref _isCompareMode, value);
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
        }
    }
    public bool CanCompare => IsResultVisible && FirstPassImage is not null;
    public string FirstPassLabel => "原图";
    public string SecondPassLabel => "结果";
    public string ResultImageSizeText => ResultImage is null
        ? string.Empty
        : $"{ResultImage.PixelWidth} × {ResultImage.PixelHeight} px";

    // ===== 控制生图中间结果（Canny 边缘特征图） =====
    public BitmapImage? ControlPreviewImage
    {
        get => _controlPreviewImage;
        private set
        {
            if (!SetProperty(ref _controlPreviewImage, value)) return;
            OnPropertyChanged(nameof(HasControlPreviewImage));
            OnPropertyChanged(nameof(ControlPreviewInfo));
            OnPropertyChanged(nameof(ControlPreviewTitle));
            (OpenControlPreviewCommand as RelayCommand)?.RaiseCanExecuteChanged();
            (SaveControlPreviewCommand as RelayCommand)?.RaiseCanExecuteChanged();
        }
    }
    public bool HasControlPreviewImage => _controlPreviewImage is not null;
    public string ControlPreviewLabel => "边缘特征图";
    public string ControlPreviewTitle => $"中间结果 · {ControlPreviewLabel}";
    public string ControlPreviewInfo => _controlPreviewImage is null
        ? string.Empty
        : $"{_controlPreviewImage.PixelWidth} × {_controlPreviewImage.PixelHeight} px";

    public IHistoryService History => _context.HistoryService;

    // ===== 命令 =====
    public ICommand GenerateCommand { get; }
    public ICommand CancelGenerateCommand { get; }
    public ICommand OpenPromptEditorCommand { get; }
    public ICommand OpenNegativePromptEditorCommand { get; }
    public ICommand OpenImageViewerCommand { get; }
    public ICommand OpenControlPreviewCommand { get; }
    public ICommand SaveControlPreviewCommand { get; }
    public ICommand CompareCommand { get; }
    public ICommand SelectRecentCommand { get; }

    public ZImageViewModel(IPluginContext context, WorkflowTemplate t2iTemplate,
        WorkflowTemplate i2iTemplate, WorkflowTemplate controlTemplate)
    {
        _context = context;
        _previewPump = new LivePreviewPump((frame, bmp) => OnUi(() =>
        {
            if (frame.PromptId == _currentPromptId && IsGenerating) LivePreviewImage = bmp;
        }));        _t2iTemplate = t2iTemplate;
        _i2iTemplate = i2iTemplate;
        _controlTemplate = controlTemplate;

        SeedOptions = new SeedOptions(context.PluginDataDirectory);
        Size = new ImageSizeOptions(true, "1:1", 1.0, showInputScale: false);
        Size.ApplySourceContext(false);
        Size.PropertyChanged += (_, _) => OnPropertyChanged(nameof(OutputSizeText));

        _jobRunner = new QueuedJobRunner(context.Queue, context.PluginId, "\uE945", () => IsGenerating, CancelAsync);
        GenerateCommand = new RelayCommand(_ => _ = EnqueueGenerateAsync(), _ => true);
        CancelGenerateCommand = new RelayCommand(_ => _ = CancelAsync(), _ => IsGenerating);
        OpenPromptEditorCommand = new RelayCommand(_ => OpenPromptEditor());
        OpenNegativePromptEditorCommand = new RelayCommand(_ => OpenNegativePromptEditor());
        OpenImageViewerCommand = new RelayCommand(_ => OpenImageViewer(), _ => HasResultImage && !IsGenerating);
        OpenControlPreviewCommand = new RelayCommand(_ => OpenControlPreview(), _ => ControlPreviewImage is not null);
        SaveControlPreviewCommand = new RelayCommand(_ => SaveControlPreview(), _ => _controlPreviewBytes is not null);
        CompareCommand = new RelayCommand(_ => IsCompareMode = !IsCompareMode, _ => CanCompare);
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

        _context.ComfyClient.ProgressChanged += OnProgress;
        _context.ComfyClient.GenerationCompleted += OnCompleted;
        _context.ComfyClient.ErrorOccurred += OnError;
        _context.ComfyClient.PreviewFrameReceived += OnPreviewFrame;
        _context.Settings.SettingsChanged += OnSettingsChanged;
    }

    public async Task InitializeAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            _objectInfo = await _context.ComfyClient.GetObjectInfoAsync(cancellationToken);
        }
        catch
        {
            _objectInfo = null;
        }
        await RefreshModelsAsync();
        try
        {
            await _context.ComfyClient.ConnectProgressChannelAsync(_clientId, cancellationToken);
            StatusMessage = _context.ComfyClient.IsMock ? "演示后端已连接" : "后端已连接";
        }
        catch (Exception ex)
        {
            StatusMessage = $"进度通道连接失败：{ex.Message}";
        }
    }

    private async Task RefreshModelsAsync()
    {
        var root = _context.Settings.Current.ModelsDirectory;
        var (unet, clip, vae) = await Task.Run(() =>
        (
            ModelDirectoryScanner.Scan(root, "unet", "diffusion_models"),
            ModelDirectoryScanner.Scan(root, "clip", "text_encoders"),
            ModelDirectoryScanner.Scan(root, "vae")
        ));

        OnUi(() =>
        {
            ApplyOptions(UnetOptions, unet, _objectInfo?.GetComboOptions("UNETLoader", "unet_name"), DefaultUnet, "z_image", v => UnetModel = v);
            ApplyOptions(ClipOptions, clip, _objectInfo?.GetComboOptions("CLIPLoader", "clip_name"), DefaultClip, "zimage", v => ClipModel = v);
            ApplyOptions(VaeOptions, vae, _objectInfo?.GetComboOptions("VAELoader", "vae_name"), DefaultVae, "ae", v => VaeModel = v);
            var localCount = unet.Count + clip.Count + vae.Count;
            ModelHint = localCount > 0
                ? $"已读取 {localCount} 个本地模型"
                : string.IsNullOrWhiteSpace(root)
                    ? "未设置模型目录，使用默认 Z-Image Turbo 模型"
                    : "模型目录中未找到模型，使用默认 Z-Image Turbo 模型";
        });
    }

    private static void ApplyOptions(ObservableCollection<string> target, IReadOnlyList<string>? primary,
        IReadOnlyList<string>? secondary, string current, string keyword, Action<string> setCurrent)
    {
        var merged = new List<string>();
        void AddRange(IEnumerable<string>? items)
        {
            if (items is null) return;
            foreach (var item in items)
            {
                if (string.IsNullOrWhiteSpace(item)) continue;
                if (!merged.Contains(item, StringComparer.OrdinalIgnoreCase)) merged.Add(item);
            }
        }
        AddRange(primary);
        AddRange(secondary);
        AddRange(new[] { current, DefaultUnet, DefaultClip, DefaultVae });
        target.Clear();
        foreach (var item in merged) target.Add(item);

        var match = merged.FirstOrDefault(x => string.Equals(x, current, StringComparison.OrdinalIgnoreCase));
        if (match is null)
            match = merged.FirstOrDefault(x => x.Contains(keyword, StringComparison.OrdinalIgnoreCase)) ?? merged[0];
        if (!string.IsNullOrWhiteSpace(match)) setCurrent(match);
    }

    private void OnSettingsChanged(object? sender, EventArgs e) => _ = RefreshModelsAsync();

    // ===== 提示词编辑 =====
    private void OpenPromptEditor()
    {
        var title = _workMode switch
        {
            "i2i" => "编辑图生图提示词",
            "control" => "编辑控制生图提示词",
            _ => "编辑文生图提示词"
        };
        var text = Views.PromptEditorWindow.Show(Application.Current?.MainWindow, CurrentPrompt, title, "应用提示词");
        if (text is not null) CurrentPrompt = text;
    }

    private void OpenNegativePromptEditor()
    {
        var text = Views.PromptEditorWindow.Show(Application.Current?.MainWindow, NegativePrompt, "编辑负面提示词", "应用负面提示词");
        if (text is not null) NegativePrompt = text;
    }

    private void OpenImageViewer()
    {
        if (ResultImage is not null)
            Views.ImageViewerWindow.Show(Application.Current?.MainWindow, ResultImage, "Z-Image Turbo 生成结果");
    }

    private void OpenControlPreview()
    {
        if (ControlPreviewImage is null) return;
        Views.ImageViewerWindow.Show(Application.Current?.MainWindow, ControlPreviewImage, ControlPreviewTitle);
    }

    /// <summary>把控制生图的 Canny 中间图另存到磁盘。</summary>
    private void SaveControlPreview()
    {
        if (_controlPreviewBytes is null) return;
        var dialog = new Microsoft.Win32.SaveFileDialog
        {
            Title = "保存中间图",
            Filter = "PNG 图片|*.png|所有文件|*.*",
            FileName = $"{ControlPreviewPrefix}_{DateTime.Now:yyyyMMdd_HHmmss}.png"
        };
        var owner = Application.Current?.MainWindow;
        var ok = owner is null ? dialog.ShowDialog() : dialog.ShowDialog(owner);
        if (ok != true) return;
        try
        {
            File.WriteAllBytes(dialog.FileName, _controlPreviewBytes);
            StatusMessage = $"中间图已保存：{Path.GetFileName(dialog.FileName)}";
            _context.Notify(StatusMessage);
        }
        catch (Exception ex)
        {
            StatusMessage = $"保存失败：{ex.Message}";
            _context.Notify(StatusMessage);
        }
    }

    // ===== 生成 =====
    /// <summary>点击生成：校验通过后把本次参数快照提交到全局队列（连续点击即连续排队）。</summary>
    private Task EnqueueGenerateAsync()
    {
        if (_workMode is "i2i" or "control" && _sourceBytes is null)
        {
            Notify(_workMode == "control" ? "请先选择一张需要提取边缘的参考图" : "请先选择一张参考图");
            return Task.CompletedTask;
        }
        if (string.IsNullOrWhiteSpace(CurrentPrompt))
        {
            Notify("请先输入提示词");
            return Task.CompletedTask;
        }
        if (_workMode == "control" && CannyHigh <= CannyLow)
        {
            Notify("Canny 高阈值必须大于低阈值");
            return Task.CompletedTask;
        }
        var modelError = ValidateModels();
        if (modelError is not null)
        {
            Notify(modelError);
            return Task.CompletedTask;
        }

        // 自动 +1 模式：先推进一格再抓快照，保证连续排队的任务各自拿到不同递增种子
        if (SeedOptions.SeedMode == SeedMode.Increment) SeedOptions.Seed += 1;
        var snapshot = CaptureJobSnapshot();
        var (outputW, outputH) = Size.ResolveSize();
        var title = $"{ModeTitle(_workMode)} · {outputW} × {outputH}";
        _jobRunner.Enqueue(title, BuildJobSubtitle(CurrentPrompt), () => RestoreJobSnapshot(snapshot), GenerateCoreAsync,
            () => (_lastJobThumb, _lastJobFileName));
        return Task.CompletedTask;
    }

    private static string ModeTitle(string mode) => mode switch
    {
        "i2i" => "图生图",
        "control" => "边缘控制生图",
        _ => "文生图"
    };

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
        if (!_context.ComfyClient.IsMock)
        {
            var status = await _context.ComfyClient.GetStatusAsync();
            if (!status.IsAvailable)
            {
                Notify($"无法连接 ComfyUI 后端（端口 {_context.Settings.Current.ComfyUIPort}），请先启动后端");
                return;
            }
        }

        _lastRunSucceeded = false;
        _cancelRequested = false;
        _lastJobThumb = null;
        _lastJobFileName = null;
        _pendingCompareSource = _workMode != "t2i" ? SourceImage : null;
        FirstPassImage = null;
        _activeModeLabel = _workMode switch
        {
            "i2i" => "图生图",
            "control" => "边缘控制生图",
            _ => "文生图"
        };

        OnUi(() =>
        {
            IsGenerating = true;
            Progress = 0;
            _currentStep = 0;
            _totalSteps = 8;
            OnPropertyChanged(nameof(StepText));
            LivePreviewImage = null;
            StatusMessage = "正在提交任务…";
            if (_workMode == "control")
            {
                _controlPreviewBytes = null;
                ControlPreviewImage = null;
            }
        });

        try
        {
            var request = await BuildRequestAsync();
            // 控制生图两阶段提交：先把 Canny 边缘预处理单独跑完并展示中间图，再提交采样
            if (_workMode == "control" && !_context.ComfyClient.IsMock)
            {
                await RunControlPreprocessAsync(request);
                if (!IsGenerating || _cancelRequested)
                {
                    if (IsGenerating)
                    {
                        OnUi(() =>
                        {
                            IsGenerating = false;
                            Progress = 0;
                            LivePreviewImage = null;
                            StatusMessage = "已终止生成";
                            OnPropertyChanged(nameof(StepText));
                        });
                    }
                    return; // 用户在预处理阶段取消了生成
                }
                request.Prompt.Remove("control_preview_save");
            }
            var response = await _context.ComfyClient.SubmitAsync(request);
            _currentPromptId = response.PromptId;
            OnUi(() => StatusMessage = "正在生成…");
        }
        catch (Exception ex)
        {
            _currentPromptId = string.Empty;
            var message = $"提交失败：{Shorten(ex.Message)}";
            OnUi(() =>
            {
                IsGenerating = false;
                StatusMessage = message;
            });
            Notify(message);
        }
    }

    private async Task<PromptRequest> BuildRequestAsync()
    {
        var template = _workMode switch
        {
            "i2i" => _i2iTemplate,
            "control" => _controlTemplate,
            _ => _t2iTemplate
        };
        var request = template.BuildRequest(new Dictionary<string, object?>(), Array.Empty<ParameterDefinition>(), _clientId);

        request.Prompt["18:1"].Inputs["unet_name"] = UnetModel;
        request.Prompt["18:2"].Inputs["clip_name"] = ClipModel;
        request.Prompt["18:3"].Inputs["vae_name"] = VaeModel;
        request.Prompt["pos"].Inputs["text"] = CurrentPrompt;
        request.Prompt["neg"].Inputs["text"] = NegativePrompt;
        SeedOptions.ApplySeedMode(_jobRunner.IsDriving);
        SeedOptions.RememberSeed(SeedOptions.Seed);
        request.Prompt["18:7"].Inputs["seed"] = SeedOptions.Seed;
        request.Prompt["9"].Inputs["filename_prefix"] = _workMode switch
        {
            "i2i" => "zimage_turbo_i2i",
            "control" => "zimage_turbo_control",
            _ => "zimage_turbo_t2i"
        };

        var (outputWidth, outputHeight) = Size.ResolveSize();
        var inputScale = _workMode == "t2i" ? 1.0 : Size.InputScale;
        _activeOutputWidth = outputWidth;
        _activeOutputHeight = outputHeight;
        _activeInputScale = inputScale;

        if (_workMode is "i2i" or "control")
        {
            var uploadBytes = _sourceBytes!;
            var ext = Path.GetExtension(_sourceFileName);
            if (string.IsNullOrWhiteSpace(ext)) ext = ".png";
            if (Math.Abs(inputScale - 1.0) > 0.001 && SourceImage is not null)
            {
                try
                {
                    var scaled = await Task.Run(() => InpaintImageProcessor.Resize(SourceImage, inputScale));
                    uploadBytes = scaled.PngBytes;
                    ext = ".png";
                }
                catch { uploadBytes = _sourceBytes!; }
            }
            var token = Guid.NewGuid().ToString("N")[..12];
            var name = await _context.ComfyClient.UploadImageAsync(uploadBytes, $"zimage_{_workMode}_{token}{ext}", "zimage");
            request.Prompt["load_image"].Inputs["image"] = name;
            request.Prompt["image_scale"].Inputs["width"] = outputWidth;
            request.Prompt["image_scale"].Inputs["height"] = outputHeight;
            if (_workMode == "control")
            {
                // 额外保存 Canny 中间结果：真实后端会在预处理阶段单独输出并展示，演示后端随主流程一并返回
                request.Prompt["control_preview_save"] = new PromptNode
                {
                    ClassType = "SaveImage",
                    Inputs = new Dictionary<string, object?>
                    {
                        ["images"] = new object?[] { "canny", 0 },
                        ["filename_prefix"] = ControlPreviewPrefix
                    }
                };
            }
        }

        switch (_workMode)
        {
            case "t2i":
                request.Prompt["latent"].Inputs["width"] = outputWidth;
                request.Prompt["latent"].Inputs["height"] = outputHeight;
                break;
            case "i2i":
                request.Prompt["18:7"].Inputs["denoise"] = I2IDenoise;
                if (TiledUpscale)
                {
                    request.Prompt["vae_encode"] = new PromptNode
                    {
                        ClassType = "VAEEncodeTiled",
                        Inputs = new Dictionary<string, object?>
                        {
                            ["pixels"] = new object?[] { "image_scale", 0 },
                            ["vae"] = new object?[] { "18:3", 0 },
                            ["tile_size"] = 512,
                            ["overlap"] = 64,
                            ["temporal_size"] = 64,
                            ["temporal_overlap"] = 8
                        }
                    };
                }
                break;
            case "control":
                request.Prompt["canny"].Inputs["low_threshold"] = CannyLow;
                request.Prompt["canny"].Inputs["high_threshold"] = CannyHigh;
                request.Prompt["control"].Inputs["strength"] = ControlStrength;
                request.Prompt["latent"].Inputs["width"] = outputWidth;
                request.Prompt["latent"].Inputs["height"] = outputHeight;
                break;
        }

        if (TiledUpscale)
        {
            request.Prompt[DecodeNodeId] = new PromptNode
            {
                ClassType = "VAEDecodeTiled",
                Inputs = new Dictionary<string, object?>
                {
                    ["samples"] = new object?[] { SamplerNodeId, 0 },
                    ["vae"] = new object?[] { "18:3", 0 },
                    ["tile_size"] = 512,
                    ["overlap"] = 64,
                    ["temporal_size"] = 64,
                    ["temporal_overlap"] = 8
                }
            };
        }
        return request;
    }

    /// <summary>控制生图第一阶段：仅提交「加载参考图 → 缩放 → Canny 边缘 → 保存」，拿到中间图后立即展示再开始采样。</summary>
    private async Task RunControlPreprocessAsync(PromptRequest mainRequest)
    {
        var prep = new PromptRequest { ClientId = _clientId, Prompt = new Dictionary<string, PromptNode>() };
        foreach (var id in new[] { "load_image", "image_scale", "canny", "control_preview_save" })
        {
            if (mainRequest.Prompt.TryGetValue(id, out var node))
                prep.Prompt[id] = node;
        }
        if (prep.Prompt.Count == 0) return;

        OnUi(() => StatusMessage = "正在提取 Canny 边缘特征图…");
        var response = await _context.ComfyClient.SubmitAsync(prep);
        var deadline = DateTime.UtcNow.AddSeconds(120);
        byte[]? previewBytes = null;
        while (DateTime.UtcNow < deadline && IsGenerating && !_cancelRequested)
        {
            HistoryRecord? record = null;
            try { record = await _context.ComfyClient.GetHistoryAsync(response.PromptId); }
            catch { /* 历史尚未写入时重试 */ }
            if (record is not null)
            {
                var files = record.GetImageFiles();
                if (files.Count > 0)
                {
                    try { previewBytes = await _context.ComfyClient.GetImageAsync(files[0]); }
                    catch { previewBytes = null; }
                }
                break;
            }
            await Task.Delay(250);
        }
        if (previewBytes is null)
        {
            if (IsGenerating && !_cancelRequested)
                OnUi(() => StatusMessage = "中间图提取超时，继续采样…");
            return;
        }
        var image = await Task.Run(() => ImageLoader.FromBytes(previewBytes));
        if (image is null) return;
        OnUi(() =>
        {
            _controlPreviewBytes = previewBytes;
            ControlPreviewImage = image;
            StatusMessage = "中间结果已生成，开始采样…";
        });
    }

    private string? ValidateModels()
    {
        var missing = new List<string>();
        if (UnetOptions.Count == 0 || !UnetOptions.Contains(UnetModel)) missing.Add("UNet 模型");
        if (ClipOptions.Count == 0 || !ClipOptions.Contains(ClipModel)) missing.Add("文本编码器（CLIP）");
        if (VaeOptions.Count == 0 || !VaeOptions.Contains(VaeModel)) missing.Add("VAE 模型");
        return missing.Count == 0 ? null : $"请先选择{string.Join("、", missing)}";
    }

    private async Task CancelAsync()
    {
        if (!IsGenerating) return;
        _cancelRequested = true;
        OnUi(() => StatusMessage = "正在终止…");
        try
        {
            await _context.ComfyClient.InterruptAsync();
            if (_context.ComfyClient.IsMock || string.IsNullOrEmpty(_currentPromptId))
            {
                // 真实后端的预处理阶段尚未写入 _currentPromptId，ComfyUI 不会为该子任务触发主任务完成事件：
                // 由这里立即复位，配合 RunControlPreprocessAsync 的 _cancelRequested 判断退出等待，避免继续提交采样。
                OnUi(() =>
                {
                    IsGenerating = false;
                    Progress = 0;
                    LivePreviewImage = null;
                    StatusMessage = "已终止生成";
                    OnPropertyChanged(nameof(StepText));
                });
            }
        }
        catch (Exception ex)
        {
            OnUi(() => StatusMessage = $"终止失败：{Shorten(ex.Message)}");
        }
    }

    private void OnProgress(object? sender, ProgressUpdate e)
    {
        if (string.IsNullOrEmpty(_currentPromptId) || e.PromptId != _currentPromptId) return;
        OnUi(() =>
        {
            Progress = e.Percentage;
            if (e.Max > 1)
            {
                _currentStep = e.Value;
                _totalSteps = e.Max;
                StatusMessage = $"正在采样 {e.Value}/{e.Max}…";
            }
            else
            {
                _totalSteps = 8;
                _currentStep = Math.Clamp((int)Math.Round(8 * Math.Clamp(e.Percentage, 0, 100) / 100.0), 0, 8);
                StatusMessage = $"正在采样 {Math.Round(e.Percentage)}%…";
            }
            OnPropertyChanged(nameof(StepText));
        });
    }

    private void OnPreviewFrame(object? sender, PreviewFrame frame)
    {
        var activePromptId = _currentPromptId;
        if (!IsGenerating || string.IsNullOrEmpty(activePromptId) || string.IsNullOrEmpty(frame.PromptId)
            || frame.PromptId != activePromptId || _context.ComfyClient.IsMock) return;
        _previewPump.Push(frame);
    }

    private void OnError(object? sender, string message)
    {
        if (string.IsNullOrEmpty(_currentPromptId)) return;
        OnUi(() => StatusMessage = $"生成错误：{Shorten(message)}");
    }

    private async void OnCompleted(object? sender, GenerationOutcome outcome)
    {
        if (string.IsNullOrEmpty(_currentPromptId) || outcome.PromptId != _currentPromptId) return;
        var promptId = _currentPromptId;
        _currentPromptId = string.Empty;
        _lastRunSucceeded = outcome.Success;

        if (!outcome.Success)
        {
            OnUi(() =>
            {
                IsGenerating = false;
                Progress = 0;
                StatusMessage = outcome.ErrorMessage?.Contains("中断", StringComparison.Ordinal) == true
                    ? "已终止生成"
                    : $"{_activeModeLabel}失败：{Shorten(outcome.ErrorMessage)}";
                OnPropertyChanged(nameof(StepText));
            });
            return;
        }

        byte[]? bytes = null;
        var files = outcome.ImageFiles;
        // 控制生图的中间预览文件名带独立前缀，不能当成最终结果；优先取保存的成品图
        var file = files.FirstOrDefault(f =>
                       !(f.Filename ?? string.Empty).StartsWith(ControlPreviewPrefix, StringComparison.OrdinalIgnoreCase))
                   ?? files.FirstOrDefault();
        if (file is not null)
        {
            try { bytes = await _context.ComfyClient.GetImageAsync(file); }
            catch { /* 下载失败不影响状态复位 */ }
        }
        byte[]? inlinePreviewBytes = null;
        var isControlJob = _activeModeLabel == "边缘控制生图";
        if (isControlJob && _controlPreviewBytes is null)
        {
            var previewFile = files.FirstOrDefault(f =>
                (f.Filename ?? string.Empty).StartsWith(ControlPreviewPrefix, StringComparison.OrdinalIgnoreCase));
            if (previewFile is not null)
            {
                try { inlinePreviewBytes = await _context.ComfyClient.GetImageAsync(previewFile); }
                catch { /* 中间图下载失败不影响主流程 */ }
            }
        }
        BitmapImage? decoded = bytes is not null ? await Task.Run(() => ImageLoader.FromBytes(bytes)) : null;
        BitmapImage? jobThumb = bytes is not null ? await Task.Run(() => ImageLoader.FromBytes(bytes, 96)) : null;
        BitmapImage? inlinePreviewDecoded = inlinePreviewBytes is not null
            ? await Task.Run(() => ImageLoader.FromBytes(inlinePreviewBytes))
            : null;

        OnUi(() =>
        {
            _lastJobThumb = jobThumb;
            _lastJobFileName = file?.Filename;
            if (inlinePreviewDecoded is not null)
            {
                _controlPreviewBytes = inlinePreviewBytes;
                ControlPreviewImage = inlinePreviewDecoded;
            }
            if (decoded is not null)
            {
                var compareSource = _pendingCompareSource;
                _pendingCompareSource = null;
                var thumb = new MossThumbViewModel(
                    decoded, DateTime.Now, compareSource, true,
                    compareSource is not null ? "包含原图与生成结果，点击切换查看" : null,
                    firstPassLabel: "原图", secondPassLabel: "结果",
                    firstPassTitle: "原图", secondPassTitle: "生成结果");
                RecentImages.Insert(0, thumb);
                while (RecentImages.Count > 6) RecentImages.RemoveAt(RecentImages.Count - 1);
                OnPropertyChanged(nameof(HasRecentImages));
                ResultImage = decoded;
                FirstPassImage = compareSource;
                SelectedRecent = thumb;
            }
            Progress = 100;
            IsGenerating = false;
            LivePreviewImage = null;
            StatusMessage = decoded is not null
                ? $"{_activeModeLabel}完成 · {outcome.Duration.TotalSeconds:F1}s"
                : $"{_activeModeLabel}完成，但未获取到图片";
            OnPropertyChanged(nameof(StepText));
        });

        if (bytes is not null)
        {
            try
            {
                var parameters = new Dictionary<string, object?>
                {
                    ["mode"] = _activeModeLabel,
                    ["output_size"] = $"{_activeOutputWidth}×{_activeOutputHeight}",
                    ["tiled_upscale"] = TiledUpscale ? "开启" : "关闭"
                };
                if (_workMode == "i2i")
                {
                    parameters["denoise"] = I2IDenoise;
                    parameters["input_scale"] = Math.Round(_activeInputScale, 2);
                    parameters["source"] = _sourceFileName;
                }
                else if (_workMode == "control")
                {
                    parameters["control_type"] = "边缘特征（Canny）";
                    parameters["control_strength"] = ControlStrength;
                    parameters["canny_low"] = CannyLow;
                    parameters["canny_high"] = CannyHigh;
                    parameters["input_scale"] = Math.Round(_activeInputScale, 2);
                    parameters["source"] = _sourceFileName;
                }
                var entry = new HistoryEntry
                {
                    PromptId = promptId,
                    PluginId = _context.PluginId,
                    PluginName = _context.PluginDisplayName,
                    Prompt = CurrentPrompt,
                    CreatedAt = DateTime.Now,
                    Duration = outcome.Duration,
                    Parameters = parameters
                };
                await _context.HistoryService.AddAsync(entry, bytes);
            }
            catch { /* 历史写入失败不影响主流程 */ }
        }
    }

    // ===== 队列参数快照 =====

    private static readonly string[] QueueSnapshotProperties =
    {
        nameof(WorkMode), nameof(T2iPrompt), nameof(I2IPrompt), nameof(ControlPrompt),
        nameof(NegativePrompt), nameof(I2IDenoise), nameof(CannyLow), nameof(CannyHigh),
        nameof(ControlStrength), nameof(TiledUpscale), nameof(UnetModel), nameof(ClipModel), nameof(VaeModel)
    };

    private Dictionary<string, object?> CaptureJobSnapshot()
    {
        var snapshot = ArgumentSnapshot.Capture(this, QueueSnapshotProperties);
        snapshot["@size"] = Size.ToParameter();
        snapshot["@seedMode"] = SeedOptions.SeedMode;
        snapshot["@seed"] = SeedOptions.Seed;
        snapshot["@source"] = _sourceBytes;
        snapshot["@sourceName"] = _sourceFileName;
        return snapshot;
    }

    private void RestoreJobSnapshot(IReadOnlyDictionary<string, object?> snapshot)
    {
        var scalars = new Dictionary<string, object?>(StringComparer.Ordinal);
        foreach (var pair in snapshot)
            if (!pair.Key.StartsWith('@')) scalars[pair.Key] = pair.Value;
        ArgumentSnapshot.Restore(this, scalars);

        if (snapshot.TryGetValue("@source", out var sourceObj) && sourceObj is byte[] sourceBytes)
            LoadSourceImage(sourceBytes, snapshot.TryGetValue("@sourceName", out var sn) ? sn as string ?? "source.png" : "source.png");
        else
            ClearSourceImage();

        if (snapshot.TryGetValue("@size", out var sizeObj) && sizeObj is ImageSizeParameter size)
            Size.Load(size);

        if (snapshot.TryGetValue("@seedMode", out var seedMode) && seedMode is SeedMode mode)
            SeedOptions.SeedMode = mode;
        if (snapshot.TryGetValue("@seed", out var seed) && seed is long seedValue)
            SeedOptions.Seed = seedValue;
    }

    private void Notify(string message)
    {
        StatusMessage = message;
        _context.Notify(message);
    }

    private static string Shorten(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return "未知错误";
        text = text.Replace("\r", " ").Replace("\n", " ").Trim();
        return text.Length > 120 ? text[..120] + "…" : text;
    }

    private static void OnUi(Action action)
    {
        var dispatcher = Application.Current?.Dispatcher;
        if (dispatcher is null || dispatcher.CheckAccess()) action();
        else dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Background, action);
    }

    private void RaiseCommands()
    {
        (GenerateCommand as RelayCommand)?.RaiseCanExecuteChanged();
        (CancelGenerateCommand as RelayCommand)?.RaiseCanExecuteChanged();
        (OpenImageViewerCommand as RelayCommand)?.RaiseCanExecuteChanged();
        (OpenControlPreviewCommand as RelayCommand)?.RaiseCanExecuteChanged();
        (SaveControlPreviewCommand as RelayCommand)?.RaiseCanExecuteChanged();
        (CompareCommand as RelayCommand)?.RaiseCanExecuteChanged();
        (SelectRecentCommand as RelayCommand)?.RaiseCanExecuteChanged();
    }

    public void Dispose()
    {
        _previewPump.Reset();
        _jobRunner.Abort();
        _context.ComfyClient.ProgressChanged -= OnProgress;
        _context.ComfyClient.GenerationCompleted -= OnCompleted;
        _context.ComfyClient.ErrorOccurred -= OnError;
        _context.ComfyClient.PreviewFrameReceived -= OnPreviewFrame;
        _context.Settings.SettingsChanged -= OnSettingsChanged;
    }
}
