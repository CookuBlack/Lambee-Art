// ============================================================================
//  Lambee Art · 羊仔本地 AI 创作台
//  Copyright (c) 2026 Cooku Black (https://github.com/CookuBlack). All rights reserved.
//  Licensed under the Lambee Art Source-Available License 1.0 — output commercial use allowed; software resale prohibited.
//  Author fingerprint: LA-AFEA-8CB9-085D  ·  CookuBlack  ·  Lambee Art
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

/// <summary>Ideogram 4.6 开放权重插件视图模型：文生图 + 图像编辑（Magic Prompt / Snapback / Ideogram 4 Scheduler）。</summary>
public sealed class Ideogram46ViewModel : ViewModelBase, IResultPreviewViewModel, IResultThumbActions, ISeedViewModel, IDisposable
{
    private const string DefaultUnet = "ideogram_4.6_int8_convrot.safetensors";
    private const string DefaultClip = "qwen3vl_8b_int8_convrot.safetensors";
    private const string DefaultVae = "flux2-vae.safetensors";
    private const string DefaultLora = "qwen3vl_8b_ideogram_4.6_magic_prompt_lora_bf16.safetensors";

    private readonly IPluginContext _context;
    private readonly LivePreviewPump _previewPump;
    private readonly WorkflowTemplate _t2iTemplate;
    private readonly WorkflowTemplate _editTemplate;
    private readonly string _clientId = Guid.NewGuid().ToString("N");
    private volatile string _currentPromptId = string.Empty;
    private ObjectInfoResponse? _objectInfo;
    private bool _isGenerating;
    private double _progress;
    private string _statusMessage = "就绪";
    private BitmapImage? _resultImage;
    private BitmapImage? _livePreviewImage;
    private BitmapImage? _sourceImage;
    private byte[]? _sourceBytes;
    private string _sourceFileName = "source.png";
    private string _sourceInfo = string.Empty;
    private BitmapImage? _pendingCompareSource;

    private readonly QueuedJobRunner _jobRunner;
    private bool _lastRunSucceeded;
    private bool _cancelRequested;
    private BitmapImage? _lastJobThumb;
    private string? _lastJobFileName;

    public SeedOptions SeedOptions { get; }

    private int _currentStep;
    private int _totalSteps = 12;

    // ===== 文件名前缀 =====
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

    // ===== 工作模式 =====
    private string _workMode = "t2i";
    public string WorkMode
    {
        get => _workMode;
        set
        {
            value = value is "edit" ? "edit" : "t2i";
            if (!SetProperty(ref _workMode, value)) return;
            OnPropertyChanged(nameof(IsT2IMode));
            OnPropertyChanged(nameof(IsEditMode));
            OnPropertyChanged(nameof(CurrentPrompt));
            OnPropertyChanged(nameof(CurrentPromptCount));
            OnPropertyChanged(nameof(OutputSizeText));
            OnPropertyChanged(nameof(ModeHint));
        }
    }
    public bool IsT2IMode { get => _workMode == "t2i"; set { if (value) WorkMode = "t2i"; } }
    public bool IsEditMode { get => _workMode == "edit"; set { if (value) WorkMode = "edit"; } }
    public string GenerateButtonText => "生成";
    public string ModeHint => _workMode == "edit"
        ? "编辑模式：单 checkpoint 完成改图，并用 Snapback 保留未编辑区域"
        : "文生图模式：12 步无 CFG，Magic Prompt 可将短提示扩写为结构化描述";

    // ===== 提示词 =====
    private string _t2iPrompt = "一张带有细腻光影与丰富细节的电影感照片，主体突出，构图平衡";
    public string T2iPrompt
    {
        get => _t2iPrompt;
        set
        {
            if (!SetProperty(ref _t2iPrompt, value ?? string.Empty)) return;
            if (_workMode == "t2i") OnPropertyChanged(nameof(CurrentPrompt));
            OnPropertyChanged(nameof(CurrentPromptCount));
        }
    }
    private string _editPrompt = "保持主体不变，将画面调整为温暖的自然光氛围，补充真实细节";
    public string EditPrompt
    {
        get => _editPrompt;
        set
        {
            if (!SetProperty(ref _editPrompt, value ?? string.Empty)) return;
            if (_workMode == "edit") OnPropertyChanged(nameof(CurrentPrompt));
            OnPropertyChanged(nameof(CurrentPromptCount));
        }
    }
    public string CurrentPrompt
    {
        get => _workMode == "edit" ? EditPrompt : T2iPrompt;
        set { if (_workMode == "edit") EditPrompt = value; else T2iPrompt = value; }
    }
    public string CurrentPromptCount => $"{CurrentPrompt.Length}/4000";

    // ===== 输出尺寸（文生图模式） =====
    public ImageSizeOptions Size { get; }

    public string OutputSizeText
    {
        get
        {
            if (_workMode == "edit")
            {
                if (_sourceImage is null) return "编辑尺寸跟随参考图（输出对齐到 32 的倍数，Snapback 开启时恢复原尺寸）";
                var w = (_sourceImage.PixelWidth / 32) * 32;
                var h = (_sourceImage.PixelHeight / 32) * 32;
                return SnapbackEnabled
                    ? $"原图 {_sourceImage.PixelWidth} × {_sourceImage.PixelHeight} px · Snapback 恢复原尺寸"
                    : $"编辑输出：{w} × {h} px（原图 {_sourceImage.PixelWidth} × {_sourceImage.PixelHeight}，向下取整到 32 的倍数）";
            }
            var (sw, sh) = Size.ResolveSize();
            return $"画面：{sw} × {sh} px · {Steps} 步";
        }
    }

    // ===== 采样参数 =====
    private int _steps = 12;
    public int Steps
    {
        get => _steps;
        set
        {
            var v = Math.Clamp(value, 4, 30);
            if (!SetProperty(ref _steps, v)) return;
            OnPropertyChanged(nameof(OutputSizeText));
        }
    }
    private double _schedulerMu = 1.25;
    public double SchedulerMu
    {
        get => _schedulerMu;
        set => SetProperty(ref _schedulerMu, Math.Round(Math.Clamp(value, 0.5, 2.5), 2));
    }
    private double _schedulerStd = 2.25;
    public double SchedulerStd
    {
        get => _schedulerStd;
        set => SetProperty(ref _schedulerStd, Math.Round(Math.Clamp(value, 1.0, 4.0), 2));
    }

    // ===== 开关 =====
    private bool _magicPromptEnabled = true;
    public bool MagicPromptEnabled
    {
        get => _magicPromptEnabled;
        set
        {
            if (SetProperty(ref _magicPromptEnabled, value))
                OnPropertyChanged(nameof(MagicPromptHint));
        }
    }
    public string MagicPromptHint => _magicPromptEnabled
        ? "短提示自动扩写为结构化描述"
        : "直接送入当前提示词";

    private bool _snapbackEnabled = true;
    public bool SnapbackEnabled
    {
        get => _snapbackEnabled;
        set
        {
            if (SetProperty(ref _snapbackEnabled, value))
                OnPropertyChanged(nameof(OutputSizeText));
        }
    }

    // ===== 参考图（图像编辑） =====
    public BitmapImage? SourceImage
    {
        get => _sourceImage;
        private set
        {
            if (!SetProperty(ref _sourceImage, value)) return;
            OnPropertyChanged(nameof(HasSourceImage));
            OnPropertyChanged(nameof(OutputSizeText));
        }
    }
    public bool HasSourceImage => _sourceImage is not null;
    public string SourceInfo { get => _sourceInfo; private set => SetProperty(ref _sourceInfo, value); }

    // ===== 模型 =====
    public ObservableCollection<string> UnetOptions { get; } = new();
    public ObservableCollection<string> ClipOptions { get; } = new();
    public ObservableCollection<string> VaeOptions { get; } = new();
    public ObservableCollection<string> LoraOptions { get; } = new();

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
    public string ClipModel { get => _clipModel; set => SetProperty(ref _clipModel, value ?? string.Empty); }
    private string _clipModel = DefaultClip;
    public string VaeModel { get => _vaeModel; set => SetProperty(ref _vaeModel, value ?? string.Empty); }
    private string _vaeModel = DefaultVae;
    public string LoraModel { get => _loraModel; set => SetProperty(ref _loraModel, value ?? string.Empty); }
    private string _loraModel = DefaultLora;

    private string _modelHint = string.Empty;
    public string ModelHint { get => _modelHint; private set => SetProperty(ref _modelHint, value); }
    public string ModelSummary => string.IsNullOrWhiteSpace(UnetModel)
        ? "未选择模型"
        : Path.GetFileNameWithoutExtension(UnetModel);
    public bool HasUnetModel => !string.IsNullOrWhiteSpace(UnetModel);

    private bool _isModelPanelExpanded = true;
    public bool IsModelPanelExpanded { get => _isModelPanelExpanded; set => SetProperty(ref _isModelPanelExpanded, value); }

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
            if (!SetProperty(ref _progress, value))
            {
                OnPropertyChanged(nameof(ProgressText));
                OnPropertyChanged(nameof(DisplayProgress));
            }
        }
    }
    public double DisplayProgress => Progress;
    public string ProgressText => $"{Math.Round(_progress)}%";
    public string StepText => _isGenerating
        ? (_totalSteps > 0 ? $"{Math.Min(_currentStep + 1, _totalSteps)} / {_totalSteps} 步" : ProgressText)
        : string.Empty;
    public string ProgressTitle => "正在生成";
    public string EmptyStateTitle => "小羊正在等待你的灵感";
    public string EmptyStateHint => "填写提示词，点击生成";
    public string StatusMessage { get => _statusMessage; set => SetProperty(ref _statusMessage, value); }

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
            OnPropertyChanged(nameof(ResultSizeText));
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
    public string ResultSizeText => ResultImage is null
        ? string.Empty
        : $"{ResultImage.PixelWidth} × {ResultImage.PixelHeight} px";
    public string ResultImageSizeText => ResultSizeText;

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

    // ===== 结果对比（原图 / 编辑结果） =====
    private bool _isCompareMode;
    public bool IsCompareMode { get => _isCompareMode; set => SetProperty(ref _isCompareMode, value); }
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
    public string SecondPassLabel => "编辑结果";

    public IHistoryService History => _context.HistoryService;

    // ===== 命令 =====
    public ICommand GenerateCommand { get; }
    public ICommand CancelGenerateCommand { get; }
    public ICommand OpenImageViewerCommand { get; }
    public ICommand CompareCommand { get; }
    public ICommand SelectRecentCommand { get; }

    public Ideogram46ViewModel(IPluginContext context, WorkflowTemplate t2iTemplate, WorkflowTemplate editTemplate)
    {
        _context = context;
        _previewPump = new LivePreviewPump((frame, bmp) => OnUi(() =>
        {
            if (frame.PromptId == _currentPromptId && IsGenerating) LivePreviewImage = bmp;
        }));        _t2iTemplate = t2iTemplate;
        _editTemplate = editTemplate;
        SeedOptions = new SeedOptions(context.PluginDataDirectory);
        Size = new ImageSizeOptions(includeSourceRatio: false, defaultAspectRatio: "1:1",
            defaultMegapixels: 1.5, showInputScale: false);
        Size.PropertyChanged += (_, _) => OnPropertyChanged(nameof(OutputSizeText));

        _jobRunner = new QueuedJobRunner(context.Queue, context.PluginId, "\uE8B3", () => IsGenerating, CancelAsync);
        GenerateCommand = new RelayCommand(_ => _ = EnqueueGenerateAsync(), _ => true);
        CancelGenerateCommand = new RelayCommand(_ => _ = CancelAsync(), _ => IsGenerating);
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

        _context.WorkflowParameters.RegisterResetHandler(context.PluginId, ResetToDefaults);
        _context.ComfyClient.ProgressChanged += OnProgress;
        _context.ComfyClient.GenerationCompleted += OnCompleted;
        _context.ComfyClient.ErrorOccurred += OnError;
        _context.ComfyClient.PreviewFrameReceived += OnPreviewFrame;
        _context.Settings.SettingsChanged += OnSettingsChanged;
    }

    public async Task InitializeAsync(CancellationToken cancellationToken = default)
    {
        try { _objectInfo = await _context.ComfyClient.GetObjectInfoAsync(cancellationToken); }
        catch { _objectInfo = null; }
        await RefreshOptionsAsync();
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

    private async Task RefreshOptionsAsync()
    {
        var root = _context.Settings.Current.ModelsDirectory;
        var (unets, clips, vaes, loras) = await Task.Run(() =>
        (
            ModelDirectoryScanner.Scan(root, "diffusion_models", "unet"),
            ModelDirectoryScanner.Scan(root, "text_encoders", "clip"),
            ModelDirectoryScanner.Scan(root, "vae"),
            ModelDirectoryScanner.Scan(root, "loras")
        ));

        OnUi(() =>
        {
            ApplyOptions(UnetOptions, unets, _objectInfo?.GetComboOptions("UNETLoader", "unet_name"), DefaultUnet,
                x => x.Contains("ideogram", StringComparison.OrdinalIgnoreCase), v => UnetModel = v);
            ApplyOptions(ClipOptions, clips, _objectInfo?.GetComboOptions("CLIPLoader", "clip_name"), DefaultClip,
                x => x.Contains("qwen3", StringComparison.OrdinalIgnoreCase) || x.Contains("qwen3vl", StringComparison.OrdinalIgnoreCase)
                     || x.Contains("ideogram", StringComparison.OrdinalIgnoreCase), v => ClipModel = v);
            ApplyOptions(VaeOptions, vaes, _objectInfo?.GetComboOptions("VAELoader", "vae_name"), DefaultVae,
                x => x.Contains("flux2", StringComparison.OrdinalIgnoreCase) || x.Contains("ideogram", StringComparison.OrdinalIgnoreCase),
                v => VaeModel = v);
            ApplyOptions(LoraOptions, loras, _objectInfo?.GetComboOptions("LoraLoader", "lora_name"), DefaultLora,
                x => x.Contains("ideogram", StringComparison.OrdinalIgnoreCase)
                     || x.Contains("magic_prompt", StringComparison.OrdinalIgnoreCase)
                     || x.Contains("magic-prompt", StringComparison.OrdinalIgnoreCase),
                v => LoraModel = v);

            var count = unets.Concat(clips).Concat(vaes).Concat(loras).Count();
            ModelHint = count > 0
                ? $"已读取 {count} 个本地模型文件"
                : string.IsNullOrWhiteSpace(root)
                    ? "未设置模型目录，使用默认 Ideogram 4.6 模型"
                    : "模型目录中未找到 Ideogram 4.6 模型，使用默认模型";
        });
    }

    private static void ApplyOptions(ObservableCollection<string> target, IReadOnlyList<string>? primary,
        IReadOnlyList<string>? secondary, string fallback, Func<string, bool> accept, Action<string> setCurrent)
    {
        var merged = new List<string>();
        void AddRange(IEnumerable<string>? items)
        {
            if (items is null) return;
            foreach (var item in items)
            {
                if (string.IsNullOrWhiteSpace(item)) continue;
                if (!accept(item) && !string.Equals(item, fallback, StringComparison.OrdinalIgnoreCase)) continue;
                if (!merged.Contains(item, StringComparer.OrdinalIgnoreCase)) merged.Add(item);
            }
        }
        AddRange(primary);
        AddRange(secondary);
        AddRange(new[] { fallback });
        target.Clear();
        foreach (var item in merged) target.Add(item);

        var match = merged.FirstOrDefault(x => x.Contains(Path.GetFileNameWithoutExtension(fallback), StringComparison.OrdinalIgnoreCase)
                                               && x.EndsWith(Path.GetExtension(fallback), StringComparison.OrdinalIgnoreCase))
                    ?? merged.FirstOrDefault(x => x.Contains("int8", StringComparison.OrdinalIgnoreCase))
                    ?? merged.FirstOrDefault(x => accept(x))
                    ?? merged[0];
        if (!string.IsNullOrWhiteSpace(match)) setCurrent(match);
    }

    private void OnSettingsChanged(object? sender, EventArgs e) => _ = RefreshOptionsAsync();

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
        OnPropertyChanged(nameof(OutputSizeText));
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
        OnPropertyChanged(nameof(OutputSizeText));
        StatusMessage = "已删除图片，可重新选择";
    }

    private void OpenImageViewer()
    {
        if (ResultImage is not null)
            Views.ImageViewerWindow.Show(Application.Current?.MainWindow, ResultImage, "Ideogram 4.6 生成结果");
    }

    // ===== 生成 =====
    private Task EnqueueGenerateAsync()
    {
        if (string.IsNullOrWhiteSpace(CurrentPrompt))
        {
            Notify("请输入提示词");
            return Task.CompletedTask;
        }
        if (_workMode == "edit" && _sourceBytes is null)
        {
            Notify("图像编辑模式请先选择一张参考图");
            return Task.CompletedTask;
        }
        var modelError = ValidateModels();
        if (modelError is not null)
        {
            Notify(modelError);
            return Task.CompletedTask;
        }

        if (SeedOptions.SeedMode == SeedMode.Increment) SeedOptions.Seed += 1;
        var snapshot = CaptureJobSnapshot();
        var modeLabel = _workMode == "edit" ? "图像编辑" : "文生图";
        var title = _workMode == "edit"
            ? $"Ideogram 4.6 · 图像编辑 · {Path.GetFileName(_sourceFileName)}"
            : $"Ideogram 4.6 · 文生图 · {Size.SizeText}";
        _jobRunner.Enqueue(title, _workMode == "edit" ? Path.GetFileName(_sourceFileName) : modeLabel,
            () => RestoreJobSnapshot(snapshot), GenerateCoreAsync, () => (_lastJobThumb, _lastJobFileName));
        return Task.CompletedTask;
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
        _pendingCompareSource = _workMode == "edit" ? SourceImage : null;
        FirstPassImage = null;
        OnUi(() =>
        {
            IsGenerating = true;
            Progress = 0;
            _currentStep = 0;
            _totalSteps = Steps;
            OnPropertyChanged(nameof(StepText));
            LivePreviewImage = null;
            StatusMessage = _workMode == "edit" ? "正在上传参考图…" : "正在提交任务…";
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
        var template = _workMode == "edit" ? _editTemplate : _t2iTemplate;
        var request = template.BuildRequest(new Dictionary<string, object?>(), Array.Empty<ParameterDefinition>(), _clientId);

        request.Prompt["1"].Inputs["unet_name"] = UnetModel;
        request.Prompt["2"].Inputs["clip_name"] = ClipModel;
        request.Prompt["3"].Inputs["vae_name"] = VaeModel;
        request.Prompt["5"].Inputs["value"] = CurrentPrompt;

        SeedOptions.ApplySeedMode(_jobRunner.IsDriving);
        SeedOptions.RememberSeed(SeedOptions.Seed);
        request.Prompt["11"].Inputs["noise_seed"] = SeedOptions.Seed;

        request.Prompt["15"].Inputs["steps"] = Steps;
        request.Prompt["15"].Inputs["mu"] = SchedulerMu;
        request.Prompt["15"].Inputs["std"] = SchedulerStd;

        if (_workMode == "edit")
        {
            var uploadBytes = _sourceBytes!;
            var ext = Path.GetExtension(_sourceFileName);
            if (string.IsNullOrWhiteSpace(ext)) ext = ".png";
            var token = Guid.NewGuid().ToString("N")[..12];
            var name = await _context.ComfyClient.UploadImageAsync(uploadBytes, $"ideogram_{token}{ext}", "ideogram");
            request.Prompt["55"].Inputs["image"] = name;
            if (!SnapbackEnabled)
            {
                request.Prompt.Remove("61");
                request.Prompt["18"].Inputs["images"] = new object?[] { "14", 0 };
            }
        }
        else
        {
            var (w, h) = Size.ResolveSize();
            request.Prompt["17"].Inputs["width"] = w;
            request.Prompt["17"].Inputs["height"] = h;
            request.Prompt["15"].Inputs["width"] = w;
            request.Prompt["15"].Inputs["height"] = h;
            request.Prompt["7"].Inputs["width"] = w;
            request.Prompt["7"].Inputs["height"] = h;
        }

        if (MagicPromptEnabled)
        {
            request.Prompt["4"].Inputs["lora_name"] = LoraModel;
            request.Prompt["6"].Inputs["value"] = true;
            request.Prompt["7"].Inputs["prompt"] = CurrentPrompt;
            if (_workMode == "t2i")
            {
                var (w, h) = Size.ResolveSize();
                request.Prompt["7"].Inputs["width"] = w;
                request.Prompt["7"].Inputs["height"] = h;
            }
        }
        else
        {
            // 关闭 Magic Prompt：跳过 LoRA 与扩写节点，提示词直接送入 CLIPTextEncode
            foreach (var id in new[] { "4", "6", "7", "8", "52" }) request.Prompt.Remove(id);
            request.Prompt["9"].Inputs["text"] = CurrentPrompt;
        }

        request.Prompt["18"].Inputs["filename_prefix"] = _workMode == "edit" ? "ideogram46_edit" : "ideogram46_t2i";
        return request;
    }

    private string? ValidateModels()
    {
        var missing = new List<string>();
        if (UnetOptions.Count == 0 || !UnetOptions.Contains(UnetModel)) missing.Add("Ideogram 4.6 主模型");
        if (ClipOptions.Count == 0 || !ClipOptions.Contains(ClipModel)) missing.Add("Qwen3-VL 文本编码器");
        if (VaeOptions.Count == 0 || !VaeOptions.Contains(VaeModel)) missing.Add("FLUX.2 VAE");
        if (MagicPromptEnabled && (LoraOptions.Count == 0 || !LoraOptions.Contains(LoraModel)))
            missing.Add("Magic Prompt LoRA（或关闭 Magic Prompt）");
        return missing.Count == 0 ? null : $"请先选择{string.Join("、", missing)}（可在「设置 → 基础模型下载 → Ideogram 4.6」下载）";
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
                _totalSteps = Steps;
                _currentStep = Math.Clamp((int)Math.Round(Steps * Math.Clamp(e.Percentage, 0, 100) / 100.0), 0, Steps);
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
                    : $"生成失败：{Shorten(outcome.ErrorMessage)}";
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

        var isEdit = _workMode == "edit";
        var promptText = CurrentPrompt;
        var compareSource = isEdit ? _pendingCompareSource : null;
        var sizeText = isEdit ? OutputSizeText : Size.SizeText;

        OnUi(() =>
        {
            _lastJobThumb = jobThumb;
            _lastJobFileName = file?.Filename;
            if (decoded is not null)
            {
                _pendingCompareSource = null;
                var thumb = new MossThumbViewModel(
                    decoded, DateTime.Now, compareSource, isEdit,
                    isEdit && compareSource is not null ? "包含原图与编辑结果，点击切换查看" : null,
                    firstPassLabel: "原图", secondPassLabel: "编辑结果",
                    firstPassTitle: "原图", secondPassTitle: "编辑结果");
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
                ? $"生成完成 · {outcome.Duration.TotalSeconds:F1}s"
                : "生成完成，但未获取到图片";
        });

        if (bytes is not null)
        {
            try
            {
                var modeName = isEdit ? "图像编辑" : "文生图";
                var entry = new HistoryEntry
                {
                    PromptId = promptId,
                    PluginId = _context.PluginId,
                    PluginName = _context.PluginDisplayName,
                    Prompt = promptText,
                    CreatedAt = DateTime.Now,
                    Duration = outcome.Duration,
                    Parameters = new Dictionary<string, object?>
                    {
                        ["模式"] = modeName,
                        ["画面"] = sizeText,
                        ["步数"] = Steps,
                        ["mu"] = SchedulerMu,
                        ["std"] = SchedulerStd,
                        ["Magic Prompt"] = MagicPromptEnabled ? "开启" : "关闭",
                        ["Snapback"] = isEdit ? (SnapbackEnabled ? "开启" : "关闭") : "—",
                        ["seed"] = SeedOptions.Seed,
                        ["unet"] = UnetModel,
                        ["clip"] = ClipModel,
                        ["lora"] = MagicPromptEnabled ? LoraModel : "未使用",
                        ["vae"] = VaeModel,
                        ["参考图"] = isEdit ? _sourceFileName : "—",
                        ["输出尺寸"] = decoded is not null ? $"{decoded.PixelWidth}×{decoded.PixelHeight}" : string.Empty
                    }
                };
                await _context.HistoryService.AddAsync(entry, bytes);
            }
            catch { /* 历史写入失败不影响主流程 */ }
        }
    }

    // ===== 队列参数快照 =====

    private static readonly string[] QueueSnapshotProperties =
    {
        nameof(WorkMode), nameof(T2iPrompt), nameof(EditPrompt), nameof(MagicPromptEnabled), nameof(SnapbackEnabled),
        nameof(Steps), nameof(SchedulerMu), nameof(SchedulerStd),
        nameof(UnetModel), nameof(ClipModel), nameof(VaeModel), nameof(LoraModel)
    };

    private Dictionary<string, object?> CaptureJobSnapshot()
    {
        var snapshot = ArgumentSnapshot.Capture(this, QueueSnapshotProperties);
        snapshot["@source"] = _sourceBytes;
        snapshot["@sourceName"] = _sourceFileName;
        snapshot["@seedMode"] = SeedOptions.SeedMode;
        snapshot["@seed"] = SeedOptions.Seed;
        snapshot["@sizeAspect"] = Size.AspectRatio;
        snapshot["@sizeMegapixels"] = Size.Megapixels;
        return snapshot;
    }

    private void RestoreJobSnapshot(IReadOnlyDictionary<string, object?> snapshot)
    {
        var scalars = new Dictionary<string, object?>(StringComparer.Ordinal);
        foreach (var pair in snapshot)
            if (!pair.Key.StartsWith('@')) scalars[pair.Key] = pair.Value;
        ArgumentSnapshot.Restore(this, scalars);

        if (snapshot.TryGetValue("@sizeAspect", out var aspectObj) && aspectObj is string aspect)
            Size.AspectRatio = aspect;
        if (snapshot.TryGetValue("@sizeMegapixels", out var mpObj) && mpObj is double mp)
            Size.Megapixels = mp;

        if (snapshot.TryGetValue("@source", out var sourceObj) && sourceObj is byte[] sourceBytes)
            LoadSourceImage(sourceBytes, snapshot.TryGetValue("@sourceName", out var sn) ? sn as string ?? "source.png" : "source.png");
        else
            ClearSourceImage();

        if (snapshot.TryGetValue("@seedMode", out var seedMode) && seedMode is SeedMode mode)
            SeedOptions.SeedMode = mode;
        if (snapshot.TryGetValue("@seed", out var seed) && seed is long seedValue)
            SeedOptions.Seed = seedValue;
    }

    private void ResetToDefaults()
    {
        WorkMode = "t2i";
        T2iPrompt = "一张带有细腻光影与丰富细节的电影感照片，主体突出，构图平衡";
        EditPrompt = "保持主体不变，将画面调整为温暖的自然光氛围，补充真实细节";
        Steps = 12;
        SchedulerMu = 1.25;
        SchedulerStd = 2.25;
        MagicPromptEnabled = true;
        SnapbackEnabled = true;
        UnetModel = DefaultUnet;
        ClipModel = DefaultClip;
        VaeModel = DefaultVae;
        LoraModel = DefaultLora;
        IsModelPanelExpanded = true;
        Size.Reset("1:1", 1.5);
        ClearSourceImage();
        SeedOptions.SeedMode = SeedMode.Random;
        SeedOptions.Seed = Random.Shared.NextInt64(1, 999_999_999_999_999);
        SeedOptions.ClearManualSeedFlag();
        StatusMessage = "已恢复默认参数";
        _ = RefreshOptionsAsync();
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