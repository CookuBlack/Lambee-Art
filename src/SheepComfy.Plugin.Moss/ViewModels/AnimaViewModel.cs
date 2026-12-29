// ============================================================================
//  Lambee Art · 羊仔本地 AI 创作台
//  Copyright (c) 2026 Cooku Black (https://github.com/CookuBlack). All rights reserved.
//  Licensed under the Lambee Art Source-Available License 1.0 — output commercial use allowed; software resale prohibited.
//  Author fingerprint: LA-8F95-C409-5058  ·  CookuBlack  ·  Lambee Art
// ============================================================================
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using System.IO;
using System.Text.Json;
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
/// Anima Turbo v1.2 插件视图模型：文生图 / 图生图（ComfyUI 原生节点，8 步蒸馏）。
/// 推荐参数：8 步、CFG 1.0、euler、simple；适用动漫 / 插画风格。
/// </summary>
public sealed class AnimaViewModel : ViewModelBase, IResultPreviewViewModel, IResultThumbActions, ISeedViewModel, IDisposable
{
    private const string SamplerNodeId = "sampler";
    private const string DecodeNodeId = "decode";
    private const string DefaultUnet = "anima-turbo-v1.2.safetensors";
    private const string DefaultClip = "qwen_3_06b_base.safetensors";
    private const string DefaultVae = "qwen_image_vae.safetensors";
    private const int Steps = 8;
    private const double Cfg = 1.0;

    private const string DefaultT2iPrompt =
        "masterpiece, best quality, score_7, safe, 1girl, long silver hair, blue eyes, white dress, standing in a flower field, gentle breeze, soft lighting, detailed background";
    private const string DefaultI2iPrompt =
        "masterpiece, best quality, score_7, safe, anime illustration, detailed lineart, soft shading, clean background";
    private const string DefaultNegative =
        "worst quality, low quality, score_1, score_2, score_3, artist name, blurry, jpeg artifacts, chromatic aberration";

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
    private byte[]? _sourceBytes;
    private string _sourceFileName = "source.png";

    private readonly QueuedJobRunner _jobRunner;
    private bool _lastRunSucceeded;
    private bool _cancelRequested;
    private BitmapImage? _lastJobThumb;
    private string? _lastJobFileName;
    private int _currentStep;
    private int _totalSteps = Steps;

    /// <summary>所有生成模式共用的种子状态、历史随机数与种子模式。</summary>
    public SeedOptions SeedOptions { get; }

    /// <summary>3D 摄像头视角（Anima 用镜头语言标签 + 固定种子实现同一构图的视角切换）。</summary>
    public CameraAngleViewModel Camera { get; } = new();

    private SeedMode _seedModeBeforeCamera = SeedMode.Random;
    private bool _cameraToggleReady;
    private string _pendingCameraTags = string.Empty;
    private bool _pendingCameraSeedLocked;
    private string _activeCameraTags = string.Empty;

    // ===== 工作模式（文生图 / 图生图） =====
    private string _workMode = "t2i";
    public string WorkMode
    {
        get => _workMode;
        set
        {
            value = value is "t2i" or "i2i" ? value : "t2i";
            if (!SetProperty(ref _workMode, value)) return;
            OnPropertyChanged(nameof(IsT2IMode));
            OnPropertyChanged(nameof(IsI2IMode));
            OnPropertyChanged(nameof(GenerateButtonText));
            OnPropertyChanged(nameof(OutputSizeText));
            OnPropertyChanged(nameof(CurrentPrompt));
            OnPropertyChanged(nameof(CurrentPromptCount));
            Size?.ApplySourceContext(_workMode != "t2i");
            if (_workMode == "i2i" && HasSourceImage) Size?.PreferSourceAspectRatio(1.0);
            RefreshPromptTranslationNotice();
        }
    }
    public bool IsT2IMode { get => _workMode == "t2i"; set { if (value) WorkMode = "t2i"; } }
    public bool IsI2IMode { get => _workMode == "i2i"; set { if (value) WorkMode = "i2i"; } }

    public string GenerateButtonText => "生成";

    // ===== 提示词 =====
    private string _t2iPrompt = DefaultT2iPrompt;
    public string T2iPrompt
    {
        get => _t2iPrompt;
        set { if (SetProperty(ref _t2iPrompt, value ?? string.Empty)) { NotifyCurrentPromptIf("t2i"); RefreshPromptTranslationNotice(); } }
    }
    public string T2iPromptCount => $"{_t2iPrompt.Length}/4000";

    private string _i2iPrompt = DefaultI2iPrompt;
    public string I2IPrompt
    {
        get => _i2iPrompt;
        set { if (SetProperty(ref _i2iPrompt, value ?? string.Empty)) { NotifyCurrentPromptIf("i2i"); RefreshPromptTranslationNotice(); } }
    }
    public string I2IPromptCount => $"{_i2iPrompt.Length}/4000";

    private string _negativePrompt = DefaultNegative;
    public string NegativePrompt
    {
        get => _negativePrompt;
        set
        {
            if (SetProperty(ref _negativePrompt, value ?? string.Empty))
            {
                OnPropertyChanged(nameof(NegativePromptCount));
                RefreshPromptTranslationNotice();
            }
        }
    }
    public string NegativePromptCount => $"{_negativePrompt.Length}/4000";

    public string CurrentPrompt
    {
        get => _workMode == "i2i" ? I2IPrompt : T2iPrompt;
        set
        {
            if (_workMode == "i2i") I2IPrompt = value;
            else T2iPrompt = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(CurrentPromptCount));
        }
    }
    public string CurrentPromptCount => $"{CurrentPrompt.Length}/4000";

    // ===== 中文提示词自动转换提示 =====
    private string _promptTranslationNotice = string.Empty;
    public string PromptTranslationNotice
    {
        get => _promptTranslationNotice;
        private set
        {
            if (!SetProperty(ref _promptTranslationNotice, value)) return;
            OnPropertyChanged(nameof(HasPromptTranslationNotice));
        }
    }
    public bool HasPromptTranslationNotice => !string.IsNullOrWhiteSpace(_promptTranslationNotice);

    private void RefreshPromptTranslationNotice()
    {
        var positiveHasChinese = AnimaPromptTranslator.ContainsChinese(CurrentPrompt);
        var negativeHasChinese = AnimaPromptTranslator.ContainsChinese(NegativePrompt);
        if (!positiveHasChinese && !negativeHasChinese)
        {
            PromptTranslationNotice = string.Empty;
            return;
        }

        var note = "检测到中文提示词：Anima 模型只识别英文标签，生成时会自动转换为英文";
        if (positiveHasChinese)
        {
            _ = AnimaPromptTranslator.Translate(CurrentPrompt, out _, out var left);
            if (!string.IsNullOrWhiteSpace(left))
                note += $"（未识别词：{Shorten(left)}，建议用右上角标签库补充英文标签）";
        }
        PromptTranslationNotice = note;
    }

    private void NotifyCurrentPromptIf(string mode)
    {
        if (_workMode != mode) return;
        OnPropertyChanged(nameof(CurrentPrompt));
        OnPropertyChanged(nameof(CurrentPromptCount));
        OnPropertyChanged(mode == "i2i" ? nameof(I2IPromptCount) : nameof(T2iPromptCount));
    }

    // ===== 输入缩放 + 输出尺寸 / 图生图参数 =====
    public ImageSizeOptions Size { get; }

    public string OutputSizeText
    {
        get
        {
            var (w, h) = Size.ResolveSize();
            if (IsT2IMode && EnableHiresFix)
            {
                var (tw, th) = GetHiresTargetSize();
                return $"画面：{w} × {h} → {tw} × {th} px · 首遍 {Steps} 步 + 二次采样 {_activeHiresStepsDisplay()} 步";
            }
            return $"画面：{w} × {h} px · Anima Turbo {Steps} 步";
        }
    }

    private int _activeHiresStepsDisplay() => Math.Max(1, (int)Math.Round(HiresSteps));

    // ===== 二次采样（高清修复，仅文生图） =====
    private bool _enableHiresFix;
    /// <summary>文生图是否启用二次采样：先按基础尺寸出图，再放大做第二遍低重绘幅度精修。</summary>
    public bool EnableHiresFix
    {
        get => _enableHiresFix;
        set
        {
            if (!SetProperty(ref _enableHiresFix, value)) return;
            OnPropertyChanged(nameof(HiresTargetText));
            OnPropertyChanged(nameof(OutputSizeText));
            if (!_suppressSave) ScheduleSave();
        }
    }

    private double _hiresScale = 1.5;
    /// <summary>二次采样放大倍率（1.0–2.0）。</summary>
    public double HiresScale
    {
        get => _hiresScale;
        set
        {
            var v = Math.Round(Math.Clamp(double.IsNaN(value) ? 1.5 : value, 1.0, 2.0), 2);
            if (!SetProperty(ref _hiresScale, v)) return;
            OnPropertyChanged(nameof(HiresTargetText));
            OnPropertyChanged(nameof(OutputSizeText));
            if (!_suppressSave) ScheduleSave();
        }
    }

    private double _hiresDenoise = 0.45;
    /// <summary>二次采样重绘幅度（去噪强度）。</summary>
    public double HiresDenoise
    {
        get => _hiresDenoise;
        set
        {
            var v = Math.Round(Math.Clamp(double.IsNaN(value) ? 0.45 : value, 0.1, 0.85), 2);
            if (!SetProperty(ref _hiresDenoise, v)) return;
            if (!_suppressSave) ScheduleSave();
        }
    }

    private double _hiresSteps = 8;
    /// <summary>二次采样步数。</summary>
    public double HiresSteps
    {
        get => _hiresSteps;
        set
        {
            var v = Math.Clamp(Math.Round(double.IsNaN(value) ? 8 : value), 1, 40);
            if (!SetProperty(ref _hiresSteps, v)) return;
            OnPropertyChanged(nameof(HiresTargetText));
            OnPropertyChanged(nameof(OutputSizeText));
            if (!_suppressSave) ScheduleSave();
        }
    }

    /// <summary>二次采样输出尺寸（16 对齐）：基础输出尺寸 × 放大倍率。</summary>
    public (int Width, int Height) GetHiresTargetSize()
    {
        var (w, h) = Size.ResolveSize();
        var factor = Math.Clamp(HiresScale, 1.0, 2.0);
        return (ImageSizeMath.Align16(w * factor), ImageSizeMath.Align16(h * factor));
    }

    /// <summary>按本次任务固化的参数计算二次采样输出尺寸（不受界面后续改动影响）。</summary>
    private (int Width, int Height) ResolveActiveHiresTarget()
    {
        var (w, h) = Size.ResolveSize();
        var factor = Math.Clamp(_activeHiresScale, 1.0, 2.0);
        return (ImageSizeMath.Align16(w * factor), ImageSizeMath.Align16(h * factor));
    }

    public string HiresTargetText
    {
        get
        {
            var (w, h) = Size.ResolveSize();
            var (tw, th) = GetHiresTargetSize();
            return $"首遍 {w} × {h} px → 二次采样输出 {tw} × {th} px";
        }
    }

    // 生成瞬间固化的二次采样参数快照（与队列恢复后的属性保持一致）
    private bool _activeHiresEnabled;
    private int _activeHiresSteps;
    private double _activeHiresScale = 1.5;
    private double _activeHiresDenoise = 0.45;
    private bool _activeFirstPassExport;
    private bool _isHiresPhase;
    private int _firstPassTotal = Steps;
    private int _hiresTotal;

    private double _i2iDenoise = 0.65;
    public double I2IDenoise
    {
        get => _i2iDenoise;
        set => SetProperty(ref _i2iDenoise, Math.Round(Math.Clamp(value, 0.05, 1.0), 2));
    }

    private bool _tiledUpscale;
    /// <summary>编 / 解码改用分块 VAE，降低大尺寸输出的显存峰值（不改变输出尺寸）。</summary>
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
            // 图生图默认按参考图比例输出，避免沿用文生图尺寸造成拉伸变形、生成结果不参考原图
            if (_workMode == "i2i") Size.PreferSourceAspectRatio(1.0);
        }
        StatusMessage = "已加载参考图";
    }

    /// <summary>删除参考图，恢复空态导入。</summary>
    public void ClearSourceImage()
    {
        if (_sourceBytes is null && SourceImage is null) return;
        _sourceBytes = null;
        _sourceFileName = "source.png";
        SourceImage = null;
        SourceInfo = string.Empty;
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
    public string ModelDirectoryHint => "请选择 Anima Turbo v1.2 所需的 UNET / CLIP / VAE 模型（可在「设置 → 模型」中下载）";

    private bool _isModelsExpanded = true;
    public bool IsModelsExpanded
    {
        get => _isModelsExpanded;
        set => SetProperty(ref _isModelsExpanded, value);
    }

    // ===== LoRA（与 MOSS 共用 StyleLoraPanel 与串联逻辑） =====
    /// <summary>可用的 LoRA 列表（本地 loras 目录 + 后端 object_info）。</summary>
    public ObservableCollection<string> LoraOptions { get; } = new();

    /// <summary>用户添加的 LoRA 条目（数量不限，按顺序串联到 UNet 上）。</summary>
    public ObservableCollection<LoraEntryViewModel> LoraEntries { get; } = new();

    /// <summary>LoRA 区标题右侧的计数文案。</summary>
    public string LoraCountText => LoraEntries.Count == 0 ? "未添加" : $"{LoraEntries.Count} 个";

    /// <summary>本地目录或后端可确认存在的 LoRA（用于生成前校验文件是否缺失）。</summary>
    private readonly HashSet<string> _availableLoraNames = new(StringComparer.OrdinalIgnoreCase);

    // ===== 参数自动保存（写入插件数据目录的 parameters.json） =====
    private readonly string _parametersPath;
    private readonly DispatcherTimer _saveTimer;
    private bool _suppressSave;
    private static readonly HashSet<string> PersistedPropertyNames = new()
    {
        nameof(WorkMode), nameof(T2iPrompt), nameof(I2IPrompt), nameof(NegativePrompt),
        nameof(I2IDenoise), nameof(TiledUpscale), nameof(UnetModel), nameof(ClipModel),
        nameof(VaeModel), nameof(IsModelsExpanded),
        nameof(EnableHiresFix), nameof(HiresScale), nameof(HiresDenoise), nameof(HiresSteps)
    };

    // ===== 运行状态 =====
    public bool IsGenerating
    {
        get => _isGenerating;
        private set
        {
            if (!SetProperty(ref _isGenerating, value)) return;
            if (value)
            {
                IsCompareMode = false;
                IsShowingFirstPass = false;
            }
            else
            {
                // 生成结束（完成 / 终止 / 失败）后必须收起实时预览，否则它会一直盖在结果图上方，导致点击最近结果缩略图看似“无法切换”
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
    public string StepText => _isGenerating
        ? (_isHiresPhase && _hiresTotal > 0 ? $"二采 {_currentStep}/{_totalSteps}" : $"{_currentStep}/{_totalSteps}")
        : string.Empty;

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
    public BitmapImage? DisplayImage => LivePreviewImage ?? (IsShowingFirstPass && FirstPassImage is not null ? FirstPassImage : ResultImage);
    public bool HasResultImage => DisplayImage is not null;
    public bool HasLivePreview => LivePreviewImage is not null;

    private bool _isShowingFirstPass;
    /// <summary>结果区当前单独显示的是对比首图（一次采样 / 参考图）而非主结果。</summary>
    public bool IsShowingFirstPass
    {
        get => _isShowingFirstPass;
        private set
        {
            if (!SetProperty(ref _isShowingFirstPass, value)) return;
            OnPropertyChanged(nameof(DisplayImage));
            OnPropertyChanged(nameof(HasResultImage));
            OnPropertyChanged(nameof(IsStageEmpty));
            OnPropertyChanged(nameof(ResultImageSizeText));
        }
    }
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
            var fpLabel = string.IsNullOrWhiteSpace(value.FirstPassLabel) ? "参考图" : value.FirstPassLabel;
            var spLabel = string.IsNullOrWhiteSpace(value.SecondPassLabel) ? "结果" : value.SecondPassLabel;
            if (!string.Equals(_firstPassLabel, fpLabel, StringComparison.Ordinal) ||
                !string.Equals(_secondPassLabel, spLabel, StringComparison.Ordinal))
            {
                _firstPassLabel = fpLabel;
                _secondPassLabel = spLabel;
                OnPropertyChanged(nameof(FirstPassLabel));
                OnPropertyChanged(nameof(SecondPassLabel));
            }
            IsCompareMode = false;
            IsShowingFirstPass = false;
            OnPropertyChanged(nameof(ResultImageSizeText));
        }
    }
    public void ShowFirstPass(MossThumbViewModel thumb)
    {
        if (thumb.FirstPassImage is null || IsGenerating) return;
        if (!ReferenceEquals(SelectedRecent, thumb)) SelectedRecent = thumb;
        IsCompareMode = false;
        IsShowingFirstPass = true;
    }
    public void ShowSecondPass(MossThumbViewModel thumb)
    {
        if (IsGenerating) return;
        if (!ReferenceEquals(SelectedRecent, thumb)) SelectedRecent = thumb;
        IsCompareMode = false;
        IsShowingFirstPass = false;
    }

    // ===== 结果对比（参考图 / 结果图） =====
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
            if (value is null && _isShowingFirstPass) IsShowingFirstPass = false;
            OnPropertyChanged(nameof(CanCompare));
            OnPropertyChanged(nameof(DisplayImage));
            OnPropertyChanged(nameof(HasResultImage));
            OnPropertyChanged(nameof(IsStageEmpty));
            OnPropertyChanged(nameof(ResultImageSizeText));
        }
    }
    public bool CanCompare => IsResultVisible && FirstPassImage is not null;
    private string _firstPassLabel = "参考图";
    private string _secondPassLabel = "结果";
    public string FirstPassLabel => _firstPassLabel;
    public string SecondPassLabel => _secondPassLabel;
    public string ResultImageSizeText
    {
        get
        {
            var img = IsShowingFirstPass && FirstPassImage is not null ? FirstPassImage : ResultImage;
            return img is null ? string.Empty : $"{img.PixelWidth} × {img.PixelHeight} px";
        }
    }

    public IHistoryService History => _context.HistoryService;

    // ===== 命令 =====
    public ICommand GenerateCommand { get; }
    public ICommand CancelGenerateCommand { get; }
    public ICommand OpenPromptEditorCommand { get; }
    public ICommand OpenNegativePromptEditorCommand { get; }
    public ICommand OpenImageViewerCommand { get; }
    public ICommand CompareCommand { get; }
    public ICommand SelectRecentCommand { get; }
    public ICommand AddLoraCommand { get; }
    public ICommand RemoveLoraCommand { get; }
    public ICommand CameraPresetCommand { get; }

    public AnimaViewModel(IPluginContext context, WorkflowTemplate t2iTemplate, WorkflowTemplate i2iTemplate)
    {
        _context = context;
        _previewPump = new LivePreviewPump((frame, bmp) => OnUi(() =>
        {
            if (frame.PromptId == _currentPromptId && IsGenerating) LivePreviewImage = bmp;
        }));        _t2iTemplate = t2iTemplate;
        _i2iTemplate = i2iTemplate;

        SeedOptions = new SeedOptions(context.PluginDataDirectory);
        _parametersPath = Path.Combine(context.PluginDataDirectory, "parameters.json");
        _saveTimer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(350) };
        _saveTimer.Tick += (_, _) =>
        {
            _saveTimer.Stop();
            SaveParameters();
        };

        Size = new ImageSizeOptions(true, "1:1", 1.0, showInputScale: false);
        Size.ApplySourceContext(false);
        Size.PropertyChanged += (_, _) =>
        {
            OnPropertyChanged(nameof(OutputSizeText));
            OnPropertyChanged(nameof(HiresTargetText));
            ScheduleSave();
        };

        _jobRunner = new QueuedJobRunner(context.Queue, context.PluginId, "\uE790", () => IsGenerating, CancelAsync);
        GenerateCommand = new RelayCommand(_ => EnqueueGenerate(), _ => true);
        CancelGenerateCommand = new RelayCommand(_ => _ = CancelAsync(), _ => IsGenerating);
        OpenPromptEditorCommand = new RelayCommand(_ => OpenPromptEditor());
        OpenNegativePromptEditorCommand = new RelayCommand(_ => OpenNegativePromptEditor());
        OpenImageViewerCommand = new RelayCommand(_ => OpenImageViewer(), _ => HasResultImage && !IsGenerating);
        CompareCommand = new RelayCommand(_ => IsCompareMode = !IsCompareMode, _ => CanCompare);
        AddLoraCommand = new RelayCommand(_ => AddLoraEntry());
        RemoveLoraCommand = new RelayCommand(o =>
        {
            if (o is LoraEntryViewModel entry) RemoveLoraEntry(entry);
        });
        CameraPresetCommand = new RelayCommand(o => Camera.ApplyPreset(o as string));
        Camera.PropertyChanged += OnCameraPropertyChanged;
        Camera.ParametersChanged += (_, _) => ScheduleSave();
        LoraEntries.CollectionChanged += OnLoraEntriesChanged;
        LoadParameters();
        // LoadParameters 在首次运行（参数文件尚不存在）时会提前返回，这里统一启用开关监听并补上种子锁定
        RefreshPromptTranslationNotice();
        _cameraToggleReady = true;
        if (Camera.IsEnabled) ApplyCameraSeedLock(true);
        PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is not null && PersistedPropertyNames.Contains(e.PropertyName))
                ScheduleSave();
        };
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

        _context.WorkflowParameters.RegisterResetHandler(context.PluginId, ResetToDefaults);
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
        var (unet, clip, vae, loras) = await Task.Run(() =>
        (
            ModelDirectoryScanner.Scan(root, "unet", "diffusion_models"),
            ModelDirectoryScanner.Scan(root, "clip", "text_encoders"),
            ModelDirectoryScanner.Scan(root, "vae"),
            ModelDirectoryScanner.Scan(root, "loras")
        ));

        OnUi(() =>
        {
            ApplyOptions(UnetOptions, unet, _objectInfo?.GetComboOptions("UNETLoader", "unet_name"),
                UnetModel, "anima-turbo", DefaultUnet, v => UnetModel = v);
            ApplyOptions(ClipOptions, clip, _objectInfo?.GetComboOptions("CLIPLoader", "clip_name"),
                ClipModel, "qwen_3_06b", DefaultClip, v => ClipModel = v);
            ApplyOptions(VaeOptions, vae, _objectInfo?.GetComboOptions("VAELoader", "vae_name"),
                VaeModel, "qwen_image_vae", DefaultVae, v => VaeModel = v);
            RefreshLoraOptions(loras);

            var localCount = unet.Count + clip.Count + vae.Count;
            ModelHint = localCount > 0
                ? $"已读取 {localCount} 个本地模型" + (loras.Count > 0 ? $" · {loras.Count} 个 LoRA" : string.Empty)
                : string.IsNullOrWhiteSpace(root)
                    ? "未设置模型目录，可在「设置 → 模型」中下载并配置"
                    : "模型目录中未找到模型，可在「设置 → 模型」中下载并配置";
        });
    }

    /// <summary>合并本地 loras 目录与后端 object_info 的 LoRA 列表，并修正尚未选中文件的条目。</summary>
    private void RefreshLoraOptions(IReadOnlyList<string> localLoras)
    {
        var merged = new List<string>();
        var available = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        void AddRange(IEnumerable<string>? items)
        {
            if (items is null) return;
            foreach (var item in items)
            {
                if (string.IsNullOrWhiteSpace(item)) continue;
                available.Add(item);
                if (!merged.Contains(item, StringComparer.OrdinalIgnoreCase)) merged.Add(item);
            }
        }

        AddRange(localLoras);
        AddRange(_objectInfo?.GetComboOptions("LoraLoaderModelOnly", "lora_name"));
        AddRange(_objectInfo?.GetComboOptions("LoraLoader", "lora_name"));
        // 已选但当前列表里没有的名称只保留在下拉选项里，方便用户看到当前选择；
// 不计入 _availableLoraNames，这样生成前校验能发现「文件已被移走」的失效条目。
        foreach (var entry in LoraEntries)
        {
            if (!string.IsNullOrWhiteSpace(entry.LoraName)
                && !merged.Contains(entry.LoraName, StringComparer.OrdinalIgnoreCase))
                merged.Add(entry.LoraName);
        }

        _availableLoraNames.Clear();
        foreach (var name in available) _availableLoraNames.Add(name);

        SyncOptionsInPlace(LoraOptions, merged);
    }

    private static void SyncOptionsInPlace(ObservableCollection<string> target, IReadOnlyList<string> desired)
    {
        for (int i = target.Count - 1; i >= 0; i--)
        {
            if (!desired.Contains(target[i], StringComparer.OrdinalIgnoreCase))
                target.RemoveAt(i);
        }
        for (int i = 0; i < desired.Count; i++)
        {
            if (i < target.Count && string.Equals(target[i], desired[i], StringComparison.OrdinalIgnoreCase))
                continue;
            var existing = -1;
            for (int j = i + 1; j < target.Count; j++)
            {
                if (string.Equals(target[j], desired[i], StringComparison.OrdinalIgnoreCase))
                {
                    existing = j;
                    break;
                }
            }
            if (existing >= 0) target.Move(existing, i);
            else target.Insert(i, desired[i]);
        }
    }

    private void AddLoraEntry()
    {
        var used = new HashSet<string>(LoraEntries.Select(e => e.LoraName), StringComparer.OrdinalIgnoreCase);
        var candidate = LoraOptions.FirstOrDefault(x => !used.Contains(x))
                        ?? LoraOptions.FirstOrDefault()
                        ?? string.Empty;
        LoraEntries.Add(new LoraEntryViewModel(candidate, 1.0));
    }

    private void RemoveLoraEntry(LoraEntryViewModel entry) => LoraEntries.Remove(entry);

    private void OnLoraEntriesChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (e.NewItems is not null)
        {
            foreach (var item in e.NewItems)
            {
                if (item is LoraEntryViewModel entry)
                    entry.PropertyChanged += OnLoraEntryPropertyChanged;
            }
        }
        OnPropertyChanged(nameof(LoraCountText));
        ScheduleSave();
    }

    private void OnLoraEntryPropertyChanged(object? sender, PropertyChangedEventArgs e) => ScheduleSave();

    private void OnCameraPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(CameraAngleViewModel.IsEnabled) || !_cameraToggleReady) return;
        ApplyCameraSeedLock(Camera.IsEnabled);
    }

    /// <summary>开启 3D 视角时把种子切到「固定」并记住当前种子；关闭时恢复之前的种子模式。</summary>
    private void ApplyCameraSeedLock(bool enabled)
    {
        if (enabled)
        {
            if (SeedOptions.SeedMode != SeedMode.Fixed) _seedModeBeforeCamera = SeedOptions.SeedMode;
            SeedOptions.SeedMode = SeedMode.Fixed;
            Camera.LockedSeed = SeedOptions.Seed;
        }
        else
        {
            Camera.LockedSeed = null;
            SeedOptions.SeedMode = _seedModeBeforeCamera;
        }
    }

    // ===== 参数持久化 =====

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
            var dto = new AnimaParameters
            {
                WorkMode = WorkMode,
                T2iPrompt = T2iPrompt,
                I2IPrompt = I2IPrompt,
                NegativePrompt = NegativePrompt,
                I2IDenoise = I2IDenoise,
                TiledUpscale = TiledUpscale,
                EnableHiresFix = EnableHiresFix,
                HiresScale = Math.Round(HiresScale, 2),
                HiresDenoise = Math.Round(HiresDenoise, 2),
                HiresSteps = Math.Round(HiresSteps),
                UnetModel = UnetModel,
                ClipModel = ClipModel,
                VaeModel = VaeModel,
                IsModelsExpanded = IsModelsExpanded,
                Size = Size.ToParameter(),
                Loras = LoraEntries
                    .Select(l => new AnimaLoraParameter { Name = l.LoraName, Strength = l.Strength })
                    .ToList(),
                Camera = new AnimaCameraParameter
                {
                    IsEnabled = Camera.IsEnabled,
                    SubjectFacingBack = Camera.SubjectFacingBack,
                    SubjectYaw = Math.Round(Camera.SubjectYaw, 1),
                    Azimuth = Math.Round(Camera.Azimuth, 1),
                    Elevation = Math.Round(Camera.Elevation, 1),
                    Zoom = Math.Round(Camera.Zoom, 1),
                    Roll = Math.Round(Camera.Roll, 1)
                }
            };
            File.WriteAllText(_parametersPath,
                JsonSerializer.Serialize(dto, new JsonSerializerOptions { WriteIndented = true }));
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
            var dto = JsonSerializer.Deserialize<AnimaParameters>(File.ReadAllText(_parametersPath));
            if (dto is null) return;

            _suppressSave = true;
            try
            {
                if (!string.IsNullOrWhiteSpace(dto.WorkMode)) WorkMode = dto.WorkMode;
                if (dto.T2iPrompt is not null) T2iPrompt = dto.T2iPrompt;
                if (dto.I2IPrompt is not null) I2IPrompt = dto.I2IPrompt;
                if (dto.NegativePrompt is not null) NegativePrompt = dto.NegativePrompt;
                if (dto.I2IDenoise is not null) I2IDenoise = dto.I2IDenoise.Value;
                if (dto.TiledUpscale is not null) TiledUpscale = dto.TiledUpscale.Value;
                if (dto.EnableHiresFix is not null) EnableHiresFix = dto.EnableHiresFix.Value;
                if (dto.HiresScale is not null) HiresScale = dto.HiresScale.Value;
                if (dto.HiresDenoise is not null) HiresDenoise = dto.HiresDenoise.Value;
                if (dto.HiresSteps is not null) HiresSteps = dto.HiresSteps.Value;
                if (!string.IsNullOrWhiteSpace(dto.UnetModel)) UnetModel = dto.UnetModel;
                if (!string.IsNullOrWhiteSpace(dto.ClipModel)) ClipModel = dto.ClipModel;
                if (!string.IsNullOrWhiteSpace(dto.VaeModel)) VaeModel = dto.VaeModel;
                if (dto.IsModelsExpanded is not null) IsModelsExpanded = dto.IsModelsExpanded.Value;
                if (dto.Size is not null) Size.Load(dto.Size);
                if (dto.Loras is not null)
                {
                    LoraEntries.Clear();
                    foreach (var lora in dto.Loras)
                    {
                        if (string.IsNullOrWhiteSpace(lora.Name)) continue;
                        LoraEntries.Add(new LoraEntryViewModel(lora.Name,
                            Math.Round(Math.Clamp(lora.Strength ?? 1.0, 0.0, 2.0), 2)));
                    }
                }
                if (dto.Camera is not null)
                {
                    if (dto.Camera.SubjectYaw is double subjectYaw)
                    {
                        // 新版本保存的精确人体朝向优先；旧参数文件没有 SubjectYaw 时退回背面开关
                        Camera.SubjectYaw = subjectYaw;
                    }
                    else
                    {
                        Camera.SubjectFacingBack = dto.Camera.SubjectFacingBack ?? false;
                    }
                    Camera.Azimuth = dto.Camera.Azimuth ?? 0;
                    Camera.Elevation = dto.Camera.Elevation ?? 0;
                    Camera.Zoom = dto.Camera.Zoom ?? 5;
                    Camera.Roll = dto.Camera.Roll ?? 0;
                    Camera.IsEnabled = dto.Camera.IsEnabled ?? false;
                }
            }
            finally
            {
                _suppressSave = false;
                _cameraToggleReady = true;
                if (Camera.IsEnabled) ApplyCameraSeedLock(true);
            }
        }
        catch
        {
            // 参数文件损坏时退回默认值
        }
    }

    private sealed class AnimaParameters
    {
        public string? WorkMode { get; set; }
        public string? T2iPrompt { get; set; }
        public string? I2IPrompt { get; set; }
        public string? NegativePrompt { get; set; }
        public double? I2IDenoise { get; set; }
        public bool? TiledUpscale { get; set; }
        public bool? EnableHiresFix { get; set; }
        public double? HiresScale { get; set; }
        public double? HiresDenoise { get; set; }
        public double? HiresSteps { get; set; }
        public string? UnetModel { get; set; }
        public string? ClipModel { get; set; }
        public string? VaeModel { get; set; }
        public bool? IsModelsExpanded { get; set; }
        public ImageSizeParameter? Size { get; set; }
        public List<AnimaLoraParameter>? Loras { get; set; }
        public AnimaCameraParameter? Camera { get; set; }
    }

    private sealed class AnimaCameraParameter
    {
        public bool? IsEnabled { get; set; }
        public bool? SubjectFacingBack { get; set; }
        public double? SubjectYaw { get; set; }
        public double? Azimuth { get; set; }
        public double? Elevation { get; set; }
        public double? Zoom { get; set; }
        public double? Roll { get; set; }
    }

    private sealed class AnimaLoraParameter
    {
        public string? Name { get; set; }
        public double? Strength { get; set; }
    }

    /// <summary>当前有效的 LoRA 列表（过滤尚未选择文件的条目）。</summary>
    private IReadOnlyList<LoraSelection> CollectLoras() => LoraEntries
        .Where(e => !string.IsNullOrWhiteSpace(e.LoraName))
        .Select(e => new LoraSelection(e.LoraName, Math.Round(e.Strength, 2)))
        .ToList();

    private static void ApplyOptions(ObservableCollection<string> target, IReadOnlyList<string>? primary,
        IReadOnlyList<string>? secondary, string current, string preferredKeyword, string fallback, Action<string> setCurrent)
    {
        var merged = new List<string>();
        void Add(string? item)
        {
            if (string.IsNullOrWhiteSpace(item)) return;
            if (!merged.Contains(item, StringComparer.OrdinalIgnoreCase)) merged.Add(item);
        }

        foreach (var item in primary ?? Array.Empty<string>()) Add(item);
        foreach (var item in secondary ?? Array.Empty<string>()) Add(item);
        Add(current);
        // 始终保留工作流默认模型名：即使本地缺少，也能在生成前给出明确的缺模型提示与下载入口
        Add(fallback);

        target.Clear();
        foreach (var item in merged) target.Add(item);

        var match = merged.FirstOrDefault(x => string.Equals(x, current, StringComparison.OrdinalIgnoreCase));
        if (match is null) match = merged.FirstOrDefault(x => x.Contains(preferredKeyword, StringComparison.OrdinalIgnoreCase));
        if (match is null) match = merged.FirstOrDefault(x => x.Contains("anima", StringComparison.OrdinalIgnoreCase)) ?? merged[0];
        if (!string.IsNullOrWhiteSpace(match)) setCurrent(match);
    }

    private void OnSettingsChanged(object? sender, EventArgs e) => _ = RefreshModelsAsync();

    // ===== 提示词编辑 =====
    private void OpenPromptEditor()
    {
        var title = _workMode == "i2i" ? "编辑图生图提示词" : "编辑文生图提示词";
        var text = Views.PromptEditorWindow.Show(Application.Current?.MainWindow, CurrentPrompt, title, "应用提示词",
            enableTagPicker: true);
        if (text is not null) CurrentPrompt = text;
    }

    private void OpenNegativePromptEditor()
    {
        var text = Views.PromptEditorWindow.Show(Application.Current?.MainWindow, NegativePrompt, "编辑负面提示词", "应用负面提示词",
            enableTagPicker: true, negativeTags: true);
        if (text is not null) NegativePrompt = text;
    }

    private void OpenImageViewer()
    {
        if (ResultImage is not null)
            Views.ImageViewerWindow.Show(Application.Current?.MainWindow, ResultImage, "Anima Turbo v1.2 生成结果");
    }

    // ===== 生成 =====
    /// <summary>点击生成：校验通过后把本次参数快照提交到全局队列（连续点击即连续排队）。</summary>
    private void EnqueueGenerate()
    {
        if (_workMode == "i2i" && _sourceBytes is null)
        {
            Notify("请先选择一张参考图");
            return;
        }
        if (string.IsNullOrWhiteSpace(CurrentPrompt))
        {
            Notify("请先输入提示词");
            return;
        }
        var modelError = ValidateModels();
        if (modelError is not null)
        {
            Notify(modelError);
            return;
        }
        var loraError = ValidateLoras();
        if (loraError is not null)
        {
            Notify(loraError);
            return;
        }

        // 3D 视角开启时：始终固定并锁定当前种子（允许用户改种子后重新锁定），保证调角度重生成构图一致
        if (Camera.IsEnabled)
        {
            SeedOptions.SeedMode = SeedMode.Fixed;
            Camera.LockedSeed = SeedOptions.Seed;
        }
        // 自动 +1 模式：先推进一格再抓快照，保证连续排队的任务各自拿到不同递增种子
        else if (SeedOptions.SeedMode == SeedMode.Increment) SeedOptions.Seed += 1;
        var snapshot = CaptureJobSnapshot();
        var (outputW, outputH) = IsT2IMode && EnableHiresFix ? GetHiresTargetSize() : Size.ResolveSize();
        var title = $"{ModeTitle(_workMode)} · {outputW} × {outputH}";
        _jobRunner.Enqueue(title, BuildJobSubtitle(CurrentPrompt), () => RestoreJobSnapshot(snapshot), GenerateCoreAsync,
            () => (_lastJobThumb, _lastJobFileName));
    }

    private static string ModeTitle(string mode) => mode == "i2i" ? "图生图" : "文生图";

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
        _pendingCompareSource = _workMode == "i2i" ? SourceImage : null;
        FirstPassImage = null;
        _activeModeLabel = ModeTitle(_workMode);
        // 固化本次任务的二次采样参数（队列恢复快照后与界面一致）
        _activeHiresEnabled = _workMode == "t2i" && EnableHiresFix;
        _activeHiresScale = Math.Clamp(HiresScale, 1.0, 2.0);
        _activeHiresDenoise = Math.Round(Math.Clamp(HiresDenoise, 0.1, 0.85), 2);
        _activeHiresSteps = Math.Max(1, (int)Math.Round(HiresSteps));
        _activeFirstPassExport = _activeHiresEnabled && _context.Settings.Current.ExportFirstPassImage;
        _firstPassTotal = Steps;
        _hiresTotal = _activeHiresEnabled ? _activeHiresSteps : 0;
        _isHiresPhase = false;

        OnUi(() =>
        {
            IsGenerating = true;
            Progress = 0;
            _currentStep = 0;
            _totalSteps = Steps;
            OnPropertyChanged(nameof(StepText));
            LivePreviewImage = null;
            StatusMessage = _activeHiresEnabled ? "正在准备首遍采样…" : "正在提交任务…";
        });

        try
        {
            var request = await BuildRequestAsync();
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
        var template = _workMode == "i2i" ? _i2iTemplate : _t2iTemplate;
        var request = template.BuildRequest(new Dictionary<string, object?>(), Array.Empty<ParameterDefinition>(), _clientId);

        request.Prompt["unet"].Inputs["unet_name"] = UnetModel;
        request.Prompt["clip"].Inputs["clip_name"] = ClipModel;
        request.Prompt["vae"].Inputs["vae_name"] = VaeModel;
        // GGUF 量化版自动切换到 ComfyUI-GGUF 加载节点，其余保持官方原生节点
        if (UnetModel.EndsWith(".gguf", StringComparison.OrdinalIgnoreCase))
        {
            request.Prompt["unet"] = new PromptNode
            {
                ClassType = "UnetLoaderGGUF",
                Inputs = new Dictionary<string, object?> { ["unet_name"] = UnetModel }
            };
        }
        if (ClipModel.EndsWith(".gguf", StringComparison.OrdinalIgnoreCase))
        {
            request.Prompt["clip"] = new PromptNode
            {
                ClassType = "CLIPLoaderGGUF",
                Inputs = new Dictionary<string, object?>
                {
                    ["clip_name"] = ClipModel,
                    ["type"] = "stable_diffusion"
                }
            };
        }
        // 在 UNet 之后插入 LoRA 链（LoraLoaderModelOnly），并把采样器的 model 输入改接到链尾
        var loras = CollectLoras();
        if (loras.Count > 0)
            template.InsertLoraChain(request, "unet", loras);
        var cameraTags = _pendingCameraTags;
        if (string.IsNullOrWhiteSpace(cameraTags) && Camera.IsEnabled && !_pendingCameraSeedLocked)
            cameraTags = Camera.ShotTags;
        _activeCameraTags = cameraTags ?? string.Empty;
        // Anima 文本编码器只理解英文标签与英文描述；中文输入先离线转换为英文再提交
        var positivePrompt = AnimaPromptTranslator.Translate(CurrentPrompt, out var positiveTranslated, out _);
        var negativePrompt = AnimaPromptTranslator.Translate(NegativePrompt, out var negativeTranslated, out _);
        if (positiveTranslated || negativeTranslated) RefreshPromptTranslationNotice();
        request.Prompt["pos"].Inputs["text"] = string.IsNullOrWhiteSpace(_activeCameraTags)
            ? positivePrompt
            : $"{positivePrompt}, {_activeCameraTags}";
        request.Prompt["neg"].Inputs["text"] = negativePrompt;
        request.Prompt["sampler"].Inputs["steps"] = Steps;
        request.Prompt["sampler"].Inputs["cfg"] = Cfg;
        request.Prompt["sampler"].Inputs["sampler_name"] = "euler";
        request.Prompt["sampler"].Inputs["scheduler"] = "simple";
        if (!_pendingCameraSeedLocked)
        {
            SeedOptions.ApplySeedMode(_jobRunner.IsDriving);
        }
        SeedOptions.RememberSeed(SeedOptions.Seed);
        request.Prompt["sampler"].Inputs["seed"] = SeedOptions.Seed;
        request.Prompt["save"].Inputs["filename_prefix"] = _workMode == "i2i"
            ? "anima_turbo_i2i"
            : "anima_turbo_t2i";

        var (outputWidth, outputHeight) = Size.ResolveSize();
        var inputScale = _workMode == "t2i" ? 1.0 : Size.InputScale;
        _activeOutputWidth = outputWidth;
        _activeOutputHeight = outputHeight;
        _activeInputScale = inputScale;

        if (_workMode == "i2i")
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
            var name = await _context.ComfyClient.UploadImageAsync(uploadBytes, $"anima_i2i_{token}{ext}", "anima");
            request.Prompt["load_image"].Inputs["image"] = name;
            request.Prompt["image_scale"].Inputs["width"] = outputWidth;
            request.Prompt["image_scale"].Inputs["height"] = outputHeight;
            request.Prompt["sampler"].Inputs["denoise"] = I2IDenoise;

            if (TiledUpscale)
            {
                request.Prompt["vae_encode"] = new PromptNode
                {
                    ClassType = "VAEEncodeTiled",
                    Inputs = new Dictionary<string, object?>
                    {
                        ["pixels"] = new object?[] { "image_scale", 0 },
                        ["vae"] = new object?[] { "vae", 0 },
                        ["tile_size"] = 512,
                        ["overlap"] = 64,
                        ["temporal_size"] = 64,
                        ["temporal_overlap"] = 8
                    }
                };
            }
        }
        else
        {
            request.Prompt["latent"].Inputs["width"] = outputWidth;
            request.Prompt["latent"].Inputs["height"] = outputHeight;
        }

        // 文生图二次采样：首遍解码图放大后做第二遍低重绘幅度精修，最终输出改接二采结果
        if (_workMode == "t2i" && _activeHiresEnabled)
        {
            var (hiresW, hiresH) = ResolveActiveHiresTarget();
            var applied = WorkflowSizePatcher.AppendAnimaHiresFix(
                request,
                SamplerNodeId,
                DecodeNodeId,
                "save",
                hiresW,
                hiresH,
                _activeHiresSteps,
                Cfg,
                _activeHiresDenoise,
                _activeFirstPassExport,
                "anima_turbo_t2i",
                TiledUpscale);
            if (applied)
            {
                _activeOutputWidth = hiresW;
                _activeOutputHeight = hiresH;
            }
        }

        if (TiledUpscale)
        {
            request.Prompt[DecodeNodeId] = new PromptNode
            {
                ClassType = "VAEDecodeTiled",
                Inputs = new Dictionary<string, object?>
                {
                    ["samples"] = new object?[] { SamplerNodeId, 0 },
                    ["vae"] = new object?[] { "vae", 0 },
                    ["tile_size"] = 512,
                    ["overlap"] = 64,
                    ["temporal_size"] = 64,
                    ["temporal_overlap"] = 8
                }
            };
        }
        return request;
    }

    private string? ValidateModels()
    {
        var missing = new List<string>();
        if (UnetOptions.Count == 0 || !UnetOptions.Contains(UnetModel)) missing.Add("UNet 模型");
        if (ClipOptions.Count == 0 || !ClipOptions.Contains(ClipModel)) missing.Add("文本编码器（CLIP）");
        if (VaeOptions.Count == 0 || !VaeOptions.Contains(VaeModel)) missing.Add("VAE 模型");
        if (missing.Count > 0) return $"请先选择{string.Join("、", missing)}";

        if (_context.ComfyClient.IsMock) return null;
        if (UnetModel.EndsWith(".gguf", StringComparison.OrdinalIgnoreCase) &&
            _objectInfo is not null && !_objectInfo.Nodes.ContainsKey("UnetLoaderGGUF"))
            return "所选 GGUF 主模型需要 ComfyUI-GGUF 节点，请安装后重试";
        if (ClipModel.EndsWith(".gguf", StringComparison.OrdinalIgnoreCase) &&
            _objectInfo is not null && !_objectInfo.Nodes.ContainsKey("CLIPLoaderGGUF"))
            return "所选 GGUF 文本编码器需要 ComfyUI-GGUF 节点，请安装后重试";

        var root = _context.Settings.Current.ModelsDirectory;
        if (string.IsNullOrWhiteSpace(root) || !Directory.Exists(root)) return null;

        var missingFile =
            FindModelFile(root, new[] { "diffusion_models", "unet" }, UnetModel) ? null :
            FindModelFile(root, new[] { "text_encoders", "clip" }, ClipModel) ? "文本编码器（CLIP）" :
            FindModelFile(root, new[] { "vae" }, VaeModel) ? "VAE 模型" : null;

        if (missingFile is null) return null;
        return $"模型目录中缺少{missingFile}，可在「设置 → 模型」中下载";
    }

    private string? ValidateLoras()
    {
        if (LoraEntries.Any(e => string.IsNullOrWhiteSpace(e.LoraName)))
            return "请选择 LoRA 模型，或点击右侧 × 移除空白条目";

        if (_context.ComfyClient.IsMock) return null;
        if (_objectInfo is not null && !_objectInfo.Nodes.ContainsKey("LoraLoaderModelOnly"))
            return "当前 ComfyUI 缺少 LoraLoaderModelOnly 节点，请更新 ComfyUI 后再使用 LoRA";

        if (_availableLoraNames.Count == 0) return null;
        foreach (var entry in LoraEntries)
        {
            if (!_availableLoraNames.Contains(entry.LoraName))
                return $"未找到 LoRA 模型：{entry.LoraName}，请放入 models\\loras 后重新选择";
        }
        return null;
    }

    private static bool FindModelFile(string root, string[] folders, string modelName)
    {
        if (string.IsNullOrWhiteSpace(modelName)) return false;
        var normalized = modelName.Replace('/', Path.DirectorySeparatorChar);
        foreach (var folder in folders)
        {
            try
            {
                if (File.Exists(Path.Combine(root, folder, normalized))) return true;
            }
            catch
            {
                // 文件名含非法字符时视为不存在
            }
        }
        return false;
    }

    private async Task CancelAsync()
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
                    IsGenerating = false;
                    Progress = 0;
                    StatusMessage = "已终止生成";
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

        // 采样步数以采样器节点为准（其它节点如 LoRA 加载、VAE 编解码的进度不计入采样步数）
        int value;
        int max;
        bool hires;
        if (e.NodeStates is not null)
        {
            if (e.NodeStates.TryGetValue("hires_sampler", out var hiresState))
            {
                value = hiresState.Value;
                max = hiresState.Max;
                hires = true;
            }
            else if (e.NodeStates.TryGetValue(SamplerNodeId, out var samplerState))
            {
                value = samplerState.Value;
                max = samplerState.Max;
                hires = false;
            }
            else
            {
                return;
            }
        }
        else if (e.NodeId == "hires_sampler")
        {
            value = e.Value;
            max = e.Max;
            hires = true;
        }
        else if (e.NodeId == SamplerNodeId || e.NodeId == "KSampler")
        {
            value = e.Value;
            max = e.Max;
            hires = false;
        }
        else if (string.IsNullOrEmpty(e.NodeId))
        {
            // 没有节点标识的通用进度（如 Mock 后端）：按单段百分比推进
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
                    _totalSteps = Steps;
                    _currentStep = Math.Clamp((int)Math.Round(Steps * Math.Clamp(e.Percentage, 0, 100) / 100.0), 0, Steps);
                    StatusMessage = $"正在采样 {Math.Round(e.Percentage)}%…";
                }
                OnPropertyChanged(nameof(StepText));
            });
            return;
        }
        else
        {
            return;
        }

        OnUi(() =>
        {
            _isHiresPhase = hires;
            _currentStep = value;
            if (max > 0) _totalSteps = max;

            if (_hiresTotal > 0)
            {
                // 两遍采样合并成一条进度：首遍占前半段，二次采样接着走到 100%
                var firstTotal = _firstPassTotal > 0 ? _firstPassTotal : Math.Max(max, 1);
                if (hires)
                    Progress = Math.Clamp((firstTotal + value) * 100.0 / (firstTotal + _hiresTotal), 0, 100);
                else
                    Progress = Math.Clamp((value * (double)firstTotal / Math.Max(max, 1)) * 100.0 / (firstTotal + _hiresTotal), 0, 100);
                StatusMessage = hires
                    ? $"二次采样 {value}/{Math.Max(max, 1)} · 重绘 {_activeHiresDenoise:0.00}…"
                    : $"首遍采样 {value}/{Math.Max(max, 1)}…";
            }
            else
            {
                Progress = max > 0 ? Math.Clamp(value * 100.0 / max, 0, 100) : 0;
                StatusMessage = max > 1
                    ? $"正在采样 {value}/{max}…"
                    : $"正在采样 {Math.Round(Progress)}%…";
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
        byte[]? firstBytes = null;
        var files = outcome.ImageFiles;
        var firstFile = files.FirstOrDefault(f => f.Filename.Contains("_firstpass", StringComparison.OrdinalIgnoreCase));
        var file = files.LastOrDefault(f => !f.Filename.Contains("_firstpass", StringComparison.OrdinalIgnoreCase))
                   ?? files.LastOrDefault();
        if (file is not null)
        {
            try { bytes = await _context.ComfyClient.GetImageAsync(file); }
            catch { /* 下载失败不影响状态复位 */ }
        }
        if (firstFile is not null && !ReferenceEquals(firstFile, file))
        {
            try { firstBytes = await _context.ComfyClient.GetImageAsync(firstFile); }
            catch { /* 首遍图下载失败时仍展示终稿 */ }
        }
        BitmapImage? decoded = bytes is not null ? await Task.Run(() => ImageLoader.FromBytes(bytes)) : null;
        BitmapImage? firstDecoded = firstBytes is not null ? await Task.Run(() => ImageLoader.FromBytes(firstBytes)) : null;
        BitmapImage? jobThumb = bytes is not null ? await Task.Run(() => ImageLoader.FromBytes(bytes, 96)) : null;

        OnUi(() =>
        {
            _lastJobThumb = jobThumb;
            _lastJobFileName = file?.Filename;
            if (decoded is not null)
            {
                var compareSource = _pendingCompareSource;
                _pendingCompareSource = null;
                var hasHiresCompare = _activeHiresEnabled && firstDecoded is not null;
                var firstForCompare = compareSource ?? firstDecoded;
                var isReferenceCompare = compareSource is not null;
                string? tooltip = isReferenceCompare
                    ? "包含参考图与生成结果，点击切换查看"
                    : hasHiresCompare ? "包含首遍与二次采样两张图，点击切换查看" : null;
                var fpLabel = isReferenceCompare ? "参考图" : "首遍";
                var spLabel = isReferenceCompare ? "结果" : hasHiresCompare ? "二次采样" : "结果";
                var fpTitle = isReferenceCompare ? "参考图" : "首遍采样图";
                var spTitle = isReferenceCompare ? "生成结果" : "二次采样结果";
                var thumb = new MossThumbViewModel(
                    decoded, DateTime.Now, firstForCompare, isReferenceCompare,
                    tooltip,
                    firstPassLabel: fpLabel, secondPassLabel: spLabel,
                    firstPassTitle: fpTitle, secondPassTitle: spTitle);
                RecentImages.Insert(0, thumb);
                while (RecentImages.Count > 6) RecentImages.RemoveAt(RecentImages.Count - 1);
                OnPropertyChanged(nameof(HasRecentImages));
                ResultImage = decoded;
                FirstPassImage = firstForCompare;
                SelectedRecent = thumb;
            }
            Progress = 100;
            IsGenerating = false;
            LivePreviewImage = null;
            _isHiresPhase = false;
            var doneLabel = _activeModeLabel + (_activeHiresEnabled ? "（二次采样）" : string.Empty);
            StatusMessage = decoded is not null
                ? $"{doneLabel}完成 · {outcome.Duration.TotalSeconds:F1}s"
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
                    ["model"] = Path.GetFileNameWithoutExtension(UnetModel),
                    ["steps"] = Steps,
                    ["cfg"] = Cfg,
                    ["sampler"] = "euler · simple",
                    ["tiled_vae"] = TiledUpscale ? "开启" : "关闭"
                };
                var appliedLoras = CollectLoras();
                if (appliedLoras.Count > 0)
                    parameters["loras"] = string.Join("，", appliedLoras.Select(l =>
                        $"{Path.GetFileNameWithoutExtension(l.Name)}:{l.Strength:0.00}"));
                if (_workMode == "i2i")
                {
                    parameters["denoise"] = I2IDenoise;
                    parameters["input_scale"] = Math.Round(_activeInputScale, 2);
                    parameters["source"] = _sourceFileName;
                }
                else
                {
                    parameters["hires_fix"] = _activeHiresEnabled
                        ? $"{_activeHiresScale:0.00}× / 重绘 {_activeHiresDenoise:0.00} / {_activeHiresSteps} 步"
                        : "关闭";
                }
                if (!string.IsNullOrWhiteSpace(_activeCameraTags))
                    parameters["camera_3d"] = _activeCameraTags;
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
        nameof(WorkMode), nameof(T2iPrompt), nameof(I2IPrompt),
        nameof(NegativePrompt), nameof(I2IDenoise), nameof(TiledUpscale),
        nameof(UnetModel), nameof(ClipModel), nameof(VaeModel),
        nameof(EnableHiresFix), nameof(HiresScale), nameof(HiresDenoise), nameof(HiresSteps)
    };

    private Dictionary<string, object?> CaptureJobSnapshot()
    {
        var snapshot = ArgumentSnapshot.Capture(this, QueueSnapshotProperties);
        snapshot["@size"] = Size.ToParameter();
        snapshot["@loras"] = LoraEntries.Select(e => (e.LoraName, e.Strength)).ToArray();
        snapshot["@seedMode"] = SeedOptions.SeedMode;
        snapshot["@seed"] = SeedOptions.Seed;
        snapshot["@cameraTags"] = Camera.IsEnabled ? Camera.ShotTags : string.Empty;
        snapshot["@cameraSeedLocked"] = Camera.IsEnabled;
        snapshot["@cameraSummary"] = Camera.IsEnabled ? Camera.SummaryText : string.Empty;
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

        if (snapshot.TryGetValue("@loras", out var lorasObj) && lorasObj is (string Name, double Strength)[] loras)
        {
            LoraEntries.Clear();
            foreach (var (name, strength) in loras)
                LoraEntries.Add(new LoraEntryViewModel(name, strength));
        }

        if (snapshot.TryGetValue("@seedMode", out var seedMode) && seedMode is SeedMode mode)
            SeedOptions.SeedMode = mode;
        if (snapshot.TryGetValue("@seed", out var seed) && seed is long seedValue)
            SeedOptions.Seed = seedValue;
        _pendingCameraTags = snapshot.TryGetValue("@cameraTags", out var tags) ? tags as string ?? string.Empty : string.Empty;
        _pendingCameraSeedLocked = snapshot.TryGetValue("@cameraSeedLocked", out var locked) && locked is true;
    }

    // ===== 恢复默认参数 =====
    private void ResetToDefaults()
    {
        WorkMode = "t2i";
        T2iPrompt = DefaultT2iPrompt;
        I2IPrompt = DefaultI2iPrompt;
        NegativePrompt = DefaultNegative;
        I2IDenoise = 0.65;
        TiledUpscale = false;
        EnableHiresFix = false;
        HiresScale = 1.5;
        HiresDenoise = 0.45;
        HiresSteps = 8;
        UnetModel = DefaultUnet;
        ClipModel = DefaultClip;
        VaeModel = DefaultVae;
        IsModelsExpanded = true;
        LoraEntries.Clear();
        Camera.Reset();
        Size.Reset("1:1", 1.0);
        ClearSourceImage();
        SeedOptions.SeedMode = SeedMode.Random;
        SeedOptions.Seed = Random.Shared.NextInt64(1, 999_999_999_999_999);
        SeedOptions.ClearManualSeedFlag();
        StatusMessage = "已恢复默认参数";
        _ = RefreshModelsAsync();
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
        (CompareCommand as RelayCommand)?.RaiseCanExecuteChanged();
        (SelectRecentCommand as RelayCommand)?.RaiseCanExecuteChanged();
    }

    public void Dispose()
    {
        _previewPump.Reset();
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