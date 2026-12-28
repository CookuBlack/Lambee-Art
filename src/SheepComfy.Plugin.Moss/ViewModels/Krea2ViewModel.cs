// ============================================================================
//  Lambee Art · 羊仔本地 AI 创作台
//  Copyright (c) 2026 Cooku Black (https://github.com/CookuBlack). All rights reserved.
//  Licensed under the PolyForm Noncommercial License 1.0.0 — commercial use prohibited.
//  Author fingerprint: LA-4CFC-22D2-403F  ·  CookuBlack  ·  Lambee Art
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

/// <summary>Krea 2 文生图视图模型：Turbo / RAW 自动采样参数、官方风格 LoRA 触发词与全局生成队列。</summary>
public sealed class Krea2ViewModel : ViewModelBase, IResultPreviewViewModel, IResultThumbActions, ISeedViewModel, IDisposable
{
    private const string SamplerNodeId = "sampler";
    private const string DecodeNodeId = "decode";
    private const string DefaultUnet = "krea2_turbo_int8_convrot.safetensors";
    private const string DefaultClip = "qwen3vl_4b_fp8_scaled.safetensors";
    private const string DefaultVae = "qwen_image_vae.safetensors";
    private const string NoLoraOption = "不使用风格 LoRA";

    private sealed record LoraPreset(string FileName, string DisplayName, string TriggerWord, double Strength);

    private static readonly LoraPreset[] KnownLoraPresets =
    {
        new("krea2_darkbrush.safetensors", "墨色水墨（Darkbrush）", "monochrome ink wash style", 1.0),
        new("krea2_dotmatrix.safetensors", "单色点阵（Dot Matrix）", "monochrome stippling style", 1.0),
        new("krea2_kidsdrawing.safetensors", "童趣手绘（Kids Drawing）", "naive expressive sketch style", 1.0),
        new("krea2_neondrip.safetensors", "霓虹抽象（Neon Drip）", "textured abstract style", 1.0),
        new("krea2_rainywindow.safetensors", "雨窗氛围（Rainy Window）", "rainy window style", 1.0),
        new("krea2_retroanime.safetensors", "紫色复古动漫（Retro Anime）", "purple retro anime style", 1.0),
        new("krea2_softwatercolor.safetensors", "艺术水彩（Soft Watercolor）", "art deco watercolor style", 1.0),
        new("krea2_sunsetblur.safetensors", "日落动感模糊（Sunset Blur）", "ethereal motion blur style", 1.0),
        new("krea2_vintagetarot.safetensors", "复古塔罗（Vintage Tarot）", "vintage tarot style", 1.0)
    };

    private readonly IPluginContext _context;
    private readonly LivePreviewPump _previewPump;
    private readonly WorkflowTemplate _template;
    private readonly string _clientId = Guid.NewGuid().ToString("N");

    private string _currentPromptId = string.Empty;
    private int _activeOutputWidth = 1024;
    private int _activeOutputHeight = 1024;
    private string _activeEffectivePrompt = string.Empty;
    private string _activeUnetName = string.Empty;
    private string _activeVariant = "Turbo";
    private int _activeSteps = 8;
    private double _activeCfg = 1.0;
    private string _activeLoraName = string.Empty;
    private double _activeLoraStrength;
    private string _activeTriggerWord = string.Empty;
    private ObjectInfoResponse? _objectInfo;
    private bool _isGenerating;
    private double _progress;
    private string _statusMessage = "就绪";
    private BitmapImage? _resultImage;
    private BitmapImage? _livePreviewImage;
    private BitmapImage? _firstPassImage;
    private int _currentStep;
    private int _totalSteps = 8;

    // 生成队列：任务按提交顺序排队，逐个执行；参数以入队时的快照为准
    private readonly QueuedJobRunner _jobRunner;
    private bool _lastRunSucceeded;
    private bool _cancelRequested;
    private BitmapImage? _lastJobThumb;
    private string? _lastJobFileName;

    /// <summary>共享种子状态、历史随机数与种子模式。</summary>
    public SeedOptions SeedOptions { get; }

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

    // ===== 提示词 =====
    private string _prompt = "一只毛发蓬松的小羊站在黄昏的麦田里，电影感逆光，柔和空气感，细腻胶片质感";
    public string Prompt
    {
        get => _prompt;
        set
        {
            if (SetProperty(ref _prompt, value ?? string.Empty))
                OnPropertyChanged(nameof(PromptCount));
        }
    }
    public string PromptCount => $"{_prompt.Length}/4000";

    private string _negativePrompt = string.Empty;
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

    // ===== 尺寸 / 采样 =====
    public ImageSizeOptions Size { get; }

    private int _steps = 8;
    public int Steps
    {
        get => _steps;
        set
        {
            var clamped = Math.Clamp(value, 1, 60);
            if (!SetProperty(ref _steps, clamped)) return;
            OnPropertyChanged(nameof(SamplingSummary));
            OnPropertyChanged(nameof(OutputSizeText));
        }
    }

    private double _cfg = 1.0;
    public double Cfg
    {
        get => _cfg;
        set
        {
            var clamped = Math.Round(Math.Clamp(value, 0.0, 15.0), 1);
            if (!SetProperty(ref _cfg, clamped)) return;
            OnPropertyChanged(nameof(SamplingSummary));
        }
    }

    public string SamplingSummary => $"{Steps} 步 · CFG {Cfg:0.0} · euler + simple";
    public string SamplingHint => IsRawModel
        ? "RAW 原版推荐：52 步 · CFG 3.5 · euler + simple；单边建议 ≤ 1024 px"
        : "Turbo 蒸馏版推荐：8 步 · CFG 1.0 · euler + simple；单边支持 1024–2048 px（最高 4.0 MP）";

    private bool _tiledVae;
    public bool TiledVae
    {
        get => _tiledVae;
        set => SetProperty(ref _tiledVae, value);
    }

    public string OutputSizeText
    {
        get
        {
            var (w, h) = Size.ResolveSize();
            return $"画面：{w} × {h} px · Krea 2 {ModelVariantTag} · {Steps} 步";
        }
    }

    // ===== 风格 LoRA =====
    public ObservableCollection<string> LoraOptions { get; } = new() { NoLoraOption };

    private string _selectedLora = NoLoraOption;
    public string SelectedLora
    {
        get => _selectedLora;
        set
        {
            var v = string.IsNullOrWhiteSpace(value) ? NoLoraOption : value;
            if (!SetProperty(ref _selectedLora, v)) return;
            var preset = FindLoraPreset(v);
            if (preset is not null) LoraStrength = preset.Strength;
            OnPropertyChanged(nameof(IsLoraEnabled));
            OnPropertyChanged(nameof(LoraInfoText));
            OnPropertyChanged(nameof(SelectedLoraTip));
        }
    }
    public bool IsLoraEnabled => !string.Equals(_selectedLora, NoLoraOption, StringComparison.Ordinal);
    public bool HasLoraOptions => LoraOptions.Count > 1;
    public string SelectedLoraTip => IsLoraEnabled ? SelectedLora : "不使用风格 LoRA";

    private double _loraStrength = 1.0;
    public double LoraStrength
    {
        get => _loraStrength;
        set
        {
            var clamped = Math.Round(Math.Clamp(value, 0.0, 2.0), 2);
            if (SetProperty(ref _loraStrength, clamped))
                OnPropertyChanged(nameof(LoraInfoText));
        }
    }

    public string LoraInfoText
    {
        get
        {
            if (!IsLoraEnabled)
            {
                return HasLoraOptions
                    ? "可选：官方 9 种风格 LoRA（暗黑水墨 / 点阵 / 水彩 / 复古动漫 等），选中后自动追加触发词"
                    : "未检测到本地 LoRA：可前往「设置 → 模型下载 → Krea 2」获取官方风格 LoRA";
            }
            var preset = FindLoraPreset(SelectedLora);
            if (preset is not null)
                return $"{preset.DisplayName} · 自动追加触发词 “{preset.TriggerWord}” · 强度 {LoraStrength:0.00}";
            return $"将应用所选 LoRA · 强度 {LoraStrength:0.00}（未登记的风格不自动追加触发词）";
        }
    }

    private static LoraPreset? FindLoraPreset(string? name)
    {
        if (string.IsNullOrWhiteSpace(name) || string.Equals(name, NoLoraOption, StringComparison.Ordinal))
            return null;
        var fileName = Path.GetFileName(name);
        var stem = Path.GetFileNameWithoutExtension(fileName);
        foreach (var preset in KnownLoraPresets)
        {
            if (string.Equals(preset.FileName, fileName, StringComparison.OrdinalIgnoreCase))
                return preset;
            var presetStem = Path.GetFileNameWithoutExtension(preset.FileName);
            if (stem.StartsWith(presetStem, StringComparison.OrdinalIgnoreCase))
                return preset;
        }
        return null;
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
            var v = value ?? string.Empty;
            if (!SetProperty(ref _unetModel, v)) return;
            // 切换 Turbo / RAW 模型时自动套用官方推荐采样参数
            Steps = RecommendedSteps;
            Cfg = RecommendedCfg;
            OnPropertyChanged(nameof(ModelSummary));
            OnPropertyChanged(nameof(HasUnetModel));
            OnPropertyChanged(nameof(IsRawModel));
            OnPropertyChanged(nameof(ModelVariantTag));
            OnPropertyChanged(nameof(SamplingHint));
            OnPropertyChanged(nameof(SamplingSummary));
            OnPropertyChanged(nameof(OutputSizeText));
            OnPropertyChanged(nameof(IsRawSizeWarning));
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
    public string ModelDirectoryHint => "Krea 2 模型：主模型放 diffusion_models，Qwen3-VL 文本编码器放 text_encoders，Qwen-Image VAE 放 vae；默认 Turbo INT8 ConvRot + Qwen3-VL 4B FP8 + Qwen-Image VAE";

    public bool IsRawModel
    {
        get
        {
            var stem = Path.GetFileNameWithoutExtension(UnetModel ?? string.Empty);
            return stem.Split(new[] { '_', '-', '.', ' ' }, StringSplitOptions.RemoveEmptyEntries)
                       .Any(part => part.Equals("raw", StringComparison.OrdinalIgnoreCase));
        }
    }
    public string ModelVariantTag => IsRawModel ? "RAW" : "Turbo";
    public int RecommendedSteps => IsRawModel ? 52 : 8;
    public double RecommendedCfg => IsRawModel ? 3.5 : 1.0;

    private bool _isModelsExpanded = true;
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
    public string EmptyStateHint => "输入提示词，选择 Krea 2 模型后点击生成";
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

    // ===== 结果对比 =====
    private bool _isCompareMode;
    public bool IsCompareMode
    {
        get => _isCompareMode;
        set => SetProperty(ref _isCompareMode, value);
    }
    public BitmapImage? FirstPassImage
    {
        get => _firstPassImage;
        private set
        {
            if (!SetProperty(ref _firstPassImage, value)) return;
            OnPropertyChanged(nameof(CanCompare));
        }
    }
    public bool CanCompare => IsResultVisible && FirstPassImage is not null;
    public string FirstPassLabel => "原图";
    public string SecondPassLabel => "结果";
    public string ResultImageSizeText => ResultImage is null
        ? string.Empty
        : $"{ResultImage.PixelWidth} × {ResultImage.PixelHeight} px";

    public IHistoryService History => _context.HistoryService;

    // ===== 命令 =====
    public ICommand GenerateCommand { get; }
    public ICommand CancelGenerateCommand { get; }
    public ICommand OpenPromptEditorCommand { get; }
    public ICommand OpenNegativePromptEditorCommand { get; }
    public ICommand OpenImageViewerCommand { get; }
    public ICommand CompareCommand { get; }
    public ICommand SelectRecentCommand { get; }

    public Krea2ViewModel(IPluginContext context, WorkflowTemplate template)
    {
        _context = context;
        _template = template;
        _previewPump = new LivePreviewPump((frame, bmp) => OnUi(() =>
        {
            if (frame.PromptId == _currentPromptId && IsGenerating) LivePreviewImage = bmp;
        }));

        SeedOptions = new SeedOptions(context.PluginDataDirectory);
        Size = new ImageSizeOptions(false, "1:1", 1.0, showInputScale: false);
        Size.PropertyChanged += (_, _) =>
        {
            OnPropertyChanged(nameof(OutputSizeText));
            OnPropertyChanged(nameof(IsRawSizeWarning));
        };

        _jobRunner = new QueuedJobRunner(context.Queue, context.PluginId, "\uE945", () => IsGenerating, CancelAsync);
        GenerateCommand = new RelayCommand(_ => _ = EnqueueGenerateAsync(), _ => true);
        CancelGenerateCommand = new RelayCommand(_ => _ = CancelAsync(), _ => IsGenerating);
        OpenPromptEditorCommand = new RelayCommand(_ => OpenPromptEditor());
        OpenNegativePromptEditorCommand = new RelayCommand(_ => OpenNegativePromptEditor());
        OpenImageViewerCommand = new RelayCommand(_ => OpenImageViewer(), _ => HasResultImage && !IsGenerating);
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

    public bool IsRawSizeWarning
    {
        get
        {
            if (!IsRawModel) return false;
            var (w, h) = Size.ResolveSize();
            return Math.Max(w, h) > 1024;
        }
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
            ApplyOptions(UnetOptions, unet, _objectInfo?.GetComboOptions("UNETLoader", "unet_name"), DefaultUnet, "krea2", UnetModel, v => UnetModel = v);
            ApplyOptions(ClipOptions, clip, _objectInfo?.GetComboOptions("CLIPLoader", "clip_name"), DefaultClip, "qwen3vl", ClipModel, v => ClipModel = v);
            ApplyOptions(VaeOptions, vae, _objectInfo?.GetComboOptions("VAELoader", "vae_name"), DefaultVae, "qwen_image", VaeModel, v => VaeModel = v);
            RefreshLoraOptions(loras, _objectInfo?.GetComboOptions("LoraLoaderModelOnly", "lora_name"));
            var localCount = unet.Count + clip.Count + vae.Count;
            var kreaCount = unet.Count(x => x.Contains("krea", StringComparison.OrdinalIgnoreCase));
            ModelHint = localCount > 0
                ? $"已读取 {localCount} 个本地模型（其中 Krea 2 主模型 {kreaCount} 个） · {Math.Max(0, LoraOptions.Count - 1)} 个 LoRA"
                : string.IsNullOrWhiteSpace(root)
                    ? "未设置模型目录，使用默认 Krea 2 模型文件名"
                    : "模型目录中未找到模型，使用默认 Krea 2 模型文件名";
            OnPropertyChanged(nameof(HasLoraOptions));
            OnPropertyChanged(nameof(LoraInfoText));
            OnPropertyChanged(nameof(IsRawSizeWarning));
        });
    }

    private static void ApplyOptions(ObservableCollection<string> target, IReadOnlyList<string>? primary,
        IReadOnlyList<string>? secondary, string defaultModel, string keyword, string current, Action<string> setCurrent)
    {
        var candidates = new List<string>();
        void AddRange(IEnumerable<string>? items)
        {
            if (items is null) return;
            foreach (var item in items)
            {
                if (string.IsNullOrWhiteSpace(item)) continue;
                if (!candidates.Contains(item, StringComparer.OrdinalIgnoreCase)) candidates.Add(item);
            }
        }
        AddRange(primary);
        AddRange(secondary);

        var merged = new List<string>(candidates);
        if (!merged.Contains(defaultModel, StringComparer.OrdinalIgnoreCase)) merged.Add(defaultModel);
        if (!target.SequenceEqual(merged, StringComparer.Ordinal))
        {
            target.Clear();
            foreach (var item in merged) target.Add(item);
        }

        var match = candidates.FirstOrDefault(x => string.Equals(x, current, StringComparison.OrdinalIgnoreCase))
                    ?? candidates.FirstOrDefault(x => x.Contains(keyword, StringComparison.OrdinalIgnoreCase))
                    ?? merged.FirstOrDefault(x => string.Equals(x, defaultModel, StringComparison.OrdinalIgnoreCase));
        if (!string.IsNullOrWhiteSpace(match) && !string.Equals(match, current, StringComparison.Ordinal))
            setCurrent(match);
    }

    private void RefreshLoraOptions(IReadOnlyList<string>? localLoras, IReadOnlyList<string>? backendLoras)
    {
        var merged = new List<string>();
        void AddRange(IEnumerable<string>? items)
        {
            if (items is null) return;
            foreach (var item in items)
            {
                if (string.IsNullOrWhiteSpace(item)) continue;
                if (string.Equals(item, NoLoraOption, StringComparison.OrdinalIgnoreCase)) continue;
                if (!merged.Contains(item, StringComparer.OrdinalIgnoreCase)) merged.Add(item);
            }
        }
        AddRange(localLoras);
        AddRange(backendLoras);

        var ordered = merged
            .OrderBy(GetKnownLoraOrder)
            .ThenBy(x => x, StringComparer.OrdinalIgnoreCase)
            .ToList();

        var desired = new List<string>(ordered.Count + 1) { NoLoraOption };
        desired.AddRange(ordered);
        if (LoraOptions.SequenceEqual(desired, StringComparer.Ordinal))
        {
            OnPropertyChanged(nameof(HasLoraOptions));
            OnPropertyChanged(nameof(LoraInfoText));
            return;
        }

        var previousSelected = _selectedLora;
        var previousStrength = _loraStrength;
        LoraOptions.Clear();
        foreach (var item in desired) LoraOptions.Add(item);

        var kept = ordered.FirstOrDefault(x => string.Equals(x, previousSelected, StringComparison.OrdinalIgnoreCase));
        if (!string.IsNullOrEmpty(kept))
        {
            SelectedLora = kept;
            LoraStrength = previousStrength;
        }
        else
        {
            SelectedLora = NoLoraOption;
        }
        OnPropertyChanged(nameof(HasLoraOptions));
        OnPropertyChanged(nameof(LoraInfoText));
    }

    private static int GetKnownLoraOrder(string name)
    {
        var fileName = Path.GetFileName(name);
        var stem = Path.GetFileNameWithoutExtension(fileName);
        for (int i = 0; i < KnownLoraPresets.Length; i++)
        {
            var presetStem = Path.GetFileNameWithoutExtension(KnownLoraPresets[i].FileName);
            if (string.Equals(KnownLoraPresets[i].FileName, fileName, StringComparison.OrdinalIgnoreCase)
                || stem.StartsWith(presetStem, StringComparison.OrdinalIgnoreCase))
                return i;
        }
        return KnownLoraPresets.Length;
    }

    private void OnSettingsChanged(object? sender, EventArgs e) => _ = RefreshModelsAsync();

    // ===== 提示词编辑 =====
    private void OpenPromptEditor()
    {
        var text = Views.PromptEditorWindow.Show(Application.Current?.MainWindow, Prompt, "编辑 Krea 2 提示词", "应用提示词");
        if (text is not null) Prompt = text;
    }

    private void OpenNegativePromptEditor()
    {
        var text = Views.PromptEditorWindow.Show(Application.Current?.MainWindow, NegativePrompt, "编辑负面提示词", "应用负面提示词");
        if (text is not null) NegativePrompt = text;
    }

    private void OpenImageViewer()
    {
        if (ResultImage is not null)
            Views.ImageViewerWindow.Show(Application.Current?.MainWindow, ResultImage, "Krea 2 生成结果");
    }

    // ===== 生成 =====
    private Task EnqueueGenerateAsync()
    {
        if (string.IsNullOrWhiteSpace(Prompt))
        {
            Notify("请先输入提示词");
            return Task.CompletedTask;
        }
        var modelError = ValidateModels();
        if (modelError is not null)
        {
            Notify(modelError);
            return Task.CompletedTask;
        }
        if (IsRawModel && IsRawSizeWarning)
            StatusMessage = "提示：RAW 原版单边超过 1024 px 可能降低细节，Turbo 支持 1024–2048 px";

        if (SeedOptions.SeedMode == SeedMode.Increment) SeedOptions.Seed += 1;
        var snapshot = CaptureJobSnapshot();
        var (outputW, outputH) = Size.ResolveSize();
        var title = $"文生图 · {outputW} × {outputH} · {ModelVariantTag}";
        _jobRunner.Enqueue(title, BuildJobSubtitle(Prompt), () => RestoreJobSnapshot(snapshot), GenerateCoreAsync,
            () => (_lastJobThumb, _lastJobFileName));
        return Task.CompletedTask;
    }

    private static string BuildJobSubtitle(string? prompt)
    {
        var text = (prompt ?? string.Empty).Replace("\r", " ").Replace("\n", " ").Trim();
        if (text.Length == 0) return string.Empty;
        return text.Length > 46 ? text[..46] + "…" : text;
    }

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
        FirstPassImage = null;

        OnUi(() =>
        {
            IsGenerating = true;
            Progress = 0;
            _currentStep = 0;
            _totalSteps = Math.Max(1, Steps);
            OnPropertyChanged(nameof(StepText));
            LivePreviewImage = null;
            StatusMessage = "正在提交任务…";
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

    private Task<PromptRequest> BuildRequestAsync()
    {
        var request = _template.BuildRequest(new Dictionary<string, object?>(), Array.Empty<ParameterDefinition>(), _clientId);

        request.Prompt["unet"].Inputs["unet_name"] = UnetModel;
        request.Prompt["clip"].Inputs["clip_name"] = ClipModel;
        request.Prompt["vae"].Inputs["vae_name"] = VaeModel;

        var preset = IsLoraEnabled ? FindLoraPreset(SelectedLora) : null;
        var triggerWord = preset?.TriggerWord ?? string.Empty;
        var effectivePrompt = Prompt.Trim();
        if (IsLoraEnabled && !string.IsNullOrWhiteSpace(triggerWord)
            && !effectivePrompt.Contains(triggerWord, StringComparison.OrdinalIgnoreCase))
        {
            effectivePrompt = effectivePrompt.Length == 0 ? triggerWord : $"{effectivePrompt}, {triggerWord}";
        }
        request.Prompt["pos"].Inputs["text"] = effectivePrompt;

        if (string.IsNullOrWhiteSpace(NegativePrompt))
        {
            // 与官方模板一致：无负面词时用零条件，Turbo 在 CFG 1.0 下不参与引导，RAW 在 CFG 3.5 下按官方零条件工作
            request.Prompt["neg"] = new PromptNode
            {
                ClassType = "ConditioningZeroOut",
                Inputs = new Dictionary<string, object?>
                {
                    ["conditioning"] = new object?[] { "pos", 0 }
                }
            };
        }
        else
        {
            request.Prompt["neg"] = new PromptNode
            {
                ClassType = "CLIPTextEncode",
                Inputs = new Dictionary<string, object?>
                {
                    ["clip"] = new object?[] { "clip", 0 },
                    ["text"] = NegativePrompt
                }
            };
        }

        if (IsLoraEnabled)
        {
            request.Prompt["lora"] = new PromptNode
            {
                ClassType = "LoraLoaderModelOnly",
                Inputs = new Dictionary<string, object?>
                {
                    ["model"] = new object?[] { "unet", 0 },
                    ["lora_name"] = SelectedLora,
                    ["strength_model"] = LoraStrength
                }
            };
            request.Prompt["sampler"].Inputs["model"] = new object?[] { "lora", 0 };
        }

        SeedOptions.ApplySeedMode(_jobRunner.IsDriving);
        SeedOptions.RememberSeed(SeedOptions.Seed);
        request.Prompt["sampler"].Inputs["seed"] = SeedOptions.Seed;
        request.Prompt["sampler"].Inputs["steps"] = Steps;
        request.Prompt["sampler"].Inputs["cfg"] = Cfg;

        var (outputWidth, outputHeight) = Size.ResolveSize();
        _activeOutputWidth = outputWidth;
        _activeOutputHeight = outputHeight;
        _activeEffectivePrompt = effectivePrompt;
        _activeUnetName = UnetModel;
        _activeVariant = ModelVariantTag;
        _activeSteps = Steps;
        _activeCfg = Cfg;
        _activeLoraName = IsLoraEnabled ? SelectedLora : string.Empty;
        _activeLoraStrength = LoraStrength;
        _activeTriggerWord = IsLoraEnabled ? triggerWord : string.Empty;

        request.Prompt["latent"].Inputs["width"] = outputWidth;
        request.Prompt["latent"].Inputs["height"] = outputHeight;
        request.Prompt["save"].Inputs["filename_prefix"] = IsRawModel ? "krea2_raw_t2i" : "krea2_turbo_t2i";

        if (TiledVae)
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
        return Task.FromResult(request);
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
                _totalSteps = Math.Max(1, Steps);
                _currentStep = Math.Clamp((int)Math.Round(_totalSteps * Math.Clamp(e.Percentage, 0, 100) / 100.0), 0, _totalSteps);
                StatusMessage = $"正在采样 {Math.Round(e.Percentage)}%…";
            }
            OnPropertyChanged(nameof(StepText));
        });
    }

    private void OnPreviewFrame(object? sender, PreviewFrame frame)
    {
        if (frame.PromptId != _currentPromptId || _context.ComfyClient.IsMock) return;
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
                    : $"文生图失败：{Shorten(outcome.ErrorMessage)}";
                OnPropertyChanged(nameof(StepText));
            });
            return;
        }

        byte[]? bytes = null;
        var file = outcome.ImageFiles.FirstOrDefault();
        if (file is not null)
        {
            try { bytes = await _context.ComfyClient.GetImageAsync(file); }
            catch { /* 下载失败不影响状态复位 */ }
        }
        BitmapImage? decoded = bytes is not null ? await Task.Run(() => ImageLoader.FromBytes(bytes)) : null;
        BitmapImage? jobThumb = bytes is not null ? await Task.Run(() => ImageLoader.FromBytes(bytes, 96)) : null;

        OnUi(() =>
        {
            _lastJobThumb = jobThumb;
            _lastJobFileName = file?.Filename;
            if (decoded is not null)
            {
                var thumb = new MossThumbViewModel(decoded, DateTime.Now);
                RecentImages.Insert(0, thumb);
                while (RecentImages.Count > 6) RecentImages.RemoveAt(RecentImages.Count - 1);
                OnPropertyChanged(nameof(HasRecentImages));
                ResultImage = decoded;
                FirstPassImage = null;
                SelectedRecent = thumb;
            }
            Progress = 100;
            IsGenerating = false;
            LivePreviewImage = null;
            StatusMessage = decoded is not null
                ? $"文生图完成 · {outcome.Duration.TotalSeconds:F1}s"
                : "文生图完成，但未获取到图片";
            OnPropertyChanged(nameof(StepText));
        });

        if (bytes is not null)
        {
            try
            {
                var parameters = new Dictionary<string, object?>
                {
                    ["mode"] = "文生图",
                    ["variant"] = _activeVariant,
                    ["model"] = Path.GetFileName(_activeUnetName),
                    ["sampling"] = $"{_activeSteps} 步 / CFG {_activeCfg:0.0} / euler + simple",
                    ["output_size"] = $"{_activeOutputWidth}×{_activeOutputHeight}",
                    ["tiled_vae"] = TiledVae ? "开启" : "关闭"
                };
                if (!string.IsNullOrEmpty(_activeLoraName))
                {
                    parameters["lora"] = Path.GetFileName(_activeLoraName);
                    parameters["lora_strength"] = _activeLoraStrength;
                }
                if (!string.IsNullOrEmpty(_activeTriggerWord))
                    parameters["trigger_word"] = _activeTriggerWord;
                if (!string.Equals(_activeEffectivePrompt, Prompt.Trim(), StringComparison.Ordinal))
                    parameters["prompt_with_lora"] = _activeEffectivePrompt;

                var entry = new HistoryEntry
                {
                    PromptId = promptId,
                    PluginId = _context.PluginId,
                    PluginName = _context.PluginDisplayName,
                    Prompt = Prompt,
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
        nameof(Prompt), nameof(NegativePrompt), nameof(UnetModel), nameof(Steps), nameof(Cfg),
        nameof(SelectedLora), nameof(LoraStrength), nameof(TiledVae), nameof(ClipModel), nameof(VaeModel)
    };

    private Dictionary<string, object?> CaptureJobSnapshot()
    {
        var snapshot = ArgumentSnapshot.Capture(this, QueueSnapshotProperties);
        snapshot["@size"] = Size.ToParameter();
        snapshot["@seedMode"] = SeedOptions.SeedMode;
        snapshot["@seed"] = SeedOptions.Seed;
        return snapshot;
    }

    private void RestoreJobSnapshot(IReadOnlyDictionary<string, object?> snapshot)
    {
        var scalars = new Dictionary<string, object?>(StringComparer.Ordinal);
        foreach (var pair in snapshot)
            if (!pair.Key.StartsWith('@')) scalars[pair.Key] = pair.Value;
        ArgumentSnapshot.Restore(this, scalars);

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