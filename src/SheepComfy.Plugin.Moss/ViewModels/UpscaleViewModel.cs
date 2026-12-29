// ============================================================================
//  Lambee Art · 羊仔本地 AI 创作台
//  Copyright (c) 2026 Cooku Black (https://github.com/CookuBlack). All rights reserved.
//  Licensed under the Lambee Art Source-Available License 1.0 — output commercial use allowed; software resale prohibited.
//  Author fingerprint: LA-FF07-1EBE-EDD2  ·  CookuBlack  ·  Lambee Art
// ============================================================================
using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media.Imaging;
using SheepComfy.Core.ComfyUI;
using SheepComfy.Core.Models;
using SheepComfy.Core.Plugins;
using SheepComfy.Core.Services;
using SheepComfy.Plugin.Moss.Services;

namespace SheepComfy.Plugin.Moss;

/// <summary>图像放大视图模型：Kandinsky ImageSR 2.0 超分辨率放大工作流。</summary>
public sealed class UpscaleViewModel : ViewModelBase, IResultPreviewViewModel, IResultThumbActions, IDisposable
{
    private const string DefaultModel = "Kandinsky-ImageSR-2.0-INT8-ConvRot.safetensors";
    private const string DefaultVae = "ae.safetensors";
    private const string DefaultDecodeMode = "fast_pixel_blend";

    private static readonly IReadOnlyList<ParameterDefinition> Definitions = new[]
    {
        Def("model_name", "1", "model_name"),
        Def("compute_dtype", "1", "compute_dtype"),
        Def("fast_gelu_fusion", "1", "fast_gelu_fusion"),
        Def("exact_mode", "1", "exact_mode"),
        Def("vae_name", "2", "vae_name"),
        Def("upscale_factor", "4", "upscale_factor"),
        Def("creativity", "4", "creativity"),
        Def("overlap", "4", "overlap"),
        Def("tile_batch_size", "4", "tile_batch_size"),
        Def("one_step_t_override", "4", "one_step_t_override"),
        Def("vae_decode_mode", "4", "vae_decode_mode"),
        Def("filename_prefix", "5", "filename_prefix")
    };

    private static ParameterDefinition Def(string key, string nodeId, string inputKey) => new()
    {
        Key = key,
        Bindings = new[] { new ParameterBinding { NodeId = nodeId, InputKey = inputKey } }
    };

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
    private readonly WorkflowTemplate _template;
    private readonly string _clientId = Guid.NewGuid().ToString("N");
    private volatile string _currentPromptId = string.Empty;
    private ObjectInfoResponse? _objectInfo;
    private bool _isGenerating;
    private double _progress;
    private string _statusMessage = "就绪";
    private BitmapImage? _resultImage;
    private BitmapImage? _livePreviewImage;
    private byte[]? _sourceBytes;
    private BitmapImage? _pendingCompareSource;
    private string _sourceFileName = "source.png";
    private BitmapImage? _sourceImage;
    private string _sourceInfo = string.Empty;

    // 生成队列：任务按提交顺序排队，逐个执行；参数以入队时的快照为准
    private readonly QueuedJobRunner _jobRunner;
    private bool _lastRunSucceeded;
    private bool _cancelRequested;
    private BitmapImage? _lastJobThumb;
    private string? _lastJobFileName;

    // ===== 放大倍数 =====
    // Kandinsky ImageSR 2.0 的 upscale_factor 仅支持 2 或 4（官方节点约束）
    private int _upscaleFactor = 2;
    public int UpscaleFactor
    {
        get => _upscaleFactor;
        set
        {
            var v = value >= 3 ? 4 : 2;
            if (!SetProperty(ref _upscaleFactor, v)) return;
            OnPropertyChanged(nameof(IsFactor2));
            OnPropertyChanged(nameof(IsFactor4));
            OnPropertyChanged(nameof(OutputSizeText));
            OnPropertyChanged(nameof(GenerateButtonText));
        }
    }
    public bool IsFactor2 { get => _upscaleFactor == 2; set { if (value) UpscaleFactor = 2; } }
    public bool IsFactor4 { get => _upscaleFactor == 4; set { if (value) UpscaleFactor = 4; } }

    // ===== 工作流参数 =====
    // 官方 creativity 取值 0–8，4 为默认（对应 one_step_t 默认值）
    private double _creativity = 4;
    public double Creativity
    {
        get => _creativity;
        set => SetProperty(ref _creativity, Math.Round(Math.Clamp(value, 0, 8)));
    }

    private double _overlap = 0.25;
    public double Overlap
    {
        get => _overlap;
        set => SetProperty(ref _overlap, Math.Round(Math.Clamp(value, 0, 0.5), 2));
    }

    private double _tileBatchSize = 1;
    public double TileBatchSize
    {
        get => _tileBatchSize;
        set => SetProperty(ref _tileBatchSize, Math.Round(Math.Clamp(value, 1, 4)));
    }

    private string _oneStepTOverride = "auto";
    public string OneStepTOverride
    {
        get => _oneStepTOverride;
        set => SetProperty(ref _oneStepTOverride, NormalizeOneStepT(value));
    }

    /// <summary>
    /// 官方节点只接受 auto 或校准过的单步时间（0–1 之间的小数）；
    /// 输入非法时回退为 auto，避免把无效值送进工作流导致采样失败。
    /// </summary>
    private static string NormalizeOneStepT(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return "auto";
        var text = value.Trim();
        if (string.Equals(text, "auto", StringComparison.OrdinalIgnoreCase)) return "auto";
        return double.TryParse(text, System.Globalization.NumberStyles.Float,
                   System.Globalization.CultureInfo.InvariantCulture, out var t)
               && t > 0 && t < 1
            ? t.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture)
            : "auto";
    }

    // ===== 下拉选项 =====
    public ObservableCollection<string> ModelOptions { get; } = new();
    public ObservableCollection<string> VaeOptions { get; } = new();
    public ObservableCollection<string> VaeDecodeModeOptions { get; } = new();

    private string _modelName = DefaultModel;
    public string ModelName
    {
        get => _modelName;
        set
        {
            if (!SetProperty(ref _modelName, value ?? string.Empty)) return;
            OnPropertyChanged(nameof(ModelSummary));
            OnPropertyChanged(nameof(HasModel));
        }
    }

    public string ModelSummary => string.IsNullOrWhiteSpace(ModelName)
        ? "未选择模型"
        : Path.GetFileNameWithoutExtension(ModelName);
    public bool HasModel => !string.IsNullOrWhiteSpace(ModelName);

    private bool _isModelPanelExpanded = true;
    /// <summary>模型选择区是否展开（折叠后仅显示当前模型摘要）。</summary>
    public bool IsModelPanelExpanded
    {
        get => _isModelPanelExpanded;
        set => SetProperty(ref _isModelPanelExpanded, value);
    }

    private string _vaeName = DefaultVae;
    public string VaeName
    {
        get => _vaeName;
        set => SetProperty(ref _vaeName, value ?? string.Empty);
    }

    private string _vaeDecodeMode = DefaultDecodeMode;
    public string VaeDecodeMode
    {
        get => _vaeDecodeMode;
        set => SetProperty(ref _vaeDecodeMode, value ?? string.Empty);
    }

    private string _modelHint = string.Empty;
    public string ModelHint { get => _modelHint; private set => SetProperty(ref _modelHint, value); }

    // ===== 参考图 =====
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
    public string SourceInfo { get => _sourceInfo; private set => SetProperty(ref _sourceInfo, value); }

    public string OutputSizeText
    {
        get
        {
            if (_sourceImage is null) return $"放大 {_upscaleFactor}× · 选择图片后显示放大后尺寸";
            return $"放大后：{_sourceImage.PixelWidth * _upscaleFactor} × {_sourceImage.PixelHeight * _upscaleFactor} px（{_upscaleFactor}×）";
        }
    }

    public string GenerateButtonText => "生成";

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
                OnPropertyChanged(nameof(StepText));
            }
        }
    }
    public double DisplayProgress => Progress;
    public string ProgressText => $"{Math.Round(_progress)}%";
    public string StepText => _isGenerating ? ProgressText : string.Empty;
    public string ProgressTitle => "正在放大";
    public string EmptyStateTitle => "小羊正在等待你的灵感";
    public string EmptyStateHint => "选择图片，点击生成";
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

    // ===== 结果对比（原图 / 放大结果）=====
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
    public string SecondPassLabel => "放大结果";

    public IHistoryService History => _context.HistoryService;

    // ===== 命令 =====
    public ICommand GenerateCommand { get; }
    public ICommand CancelGenerateCommand { get; }
    public ICommand OpenImageViewerCommand { get; }
    public ICommand CompareCommand { get; }
    public ICommand SelectRecentCommand { get; }

    public UpscaleViewModel(IPluginContext context, WorkflowTemplate template)
    {
        _context = context;
        _previewPump = new LivePreviewPump((frame, bmp) => OnUi(() =>
        {
            if (frame.PromptId == _currentPromptId && IsGenerating) LivePreviewImage = bmp;
        }));        _template = template;

        _jobRunner = new QueuedJobRunner(context.Queue, context.PluginId, "\uE8A5", () => IsGenerating, CancelAsync);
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
        var (models, vaes) = await Task.Run(() =>
        (
            ModelDirectoryScanner.Scan(root, "upscale_models", "diffusion_models", "unet"),
            ModelDirectoryScanner.Scan(root, "vae")
        ));

        OnUi(() =>
        {
            ApplyOptions(ModelOptions, models, _objectInfo?.GetComboOptions("KandinskyImageSR2Loader", "model_name"),
                DefaultModel, "kandinsky", v => ModelName = v);
            ApplyOptions(VaeOptions, vaes, _objectInfo?.GetComboOptions("VAELoader", "vae_name"),
                DefaultVae, "ae", v => VaeName = v);

            var modes = _objectInfo?.GetComboOptions("KandinskyImageSR2Upscale", "vae_decode_mode");
            var mergedModes = new List<string>();
            void AddMode(string? m)
            {
                if (!string.IsNullOrWhiteSpace(m) && !mergedModes.Contains(m, StringComparer.OrdinalIgnoreCase))
                    mergedModes.Add(m);
            }
            if (modes is not null) foreach (var m in modes) AddMode(m);
            AddMode(DefaultDecodeMode);
            AddMode("tile");
            AddMode("standard");
            VaeDecodeModeOptions.Clear();
            foreach (var m in mergedModes) VaeDecodeModeOptions.Add(m);
            var modeMatch = mergedModes.FirstOrDefault(x => string.Equals(x, VaeDecodeMode, StringComparison.OrdinalIgnoreCase));
            if (modeMatch is null) modeMatch = mergedModes.FirstOrDefault(x =>
                string.Equals(x, DefaultDecodeMode, StringComparison.OrdinalIgnoreCase)) ?? mergedModes[0];
            VaeDecodeMode = modeMatch;

            var localCount = models.Count + vaes.Count;
            ModelHint = localCount > 0
                ? $"已读取 {localCount} 个本地模型"
                : string.IsNullOrWhiteSpace(root)
                    ? "未设置模型目录，使用默认放大模型"
                    : "模型目录中未找到放大模型，使用默认模型";
        });
    }

    private static void ApplyOptions(ObservableCollection<string> target, IReadOnlyList<string>? primary,
        IReadOnlyList<string>? secondary, string fallback, string preferredKeyword, Action<string> setCurrent)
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
        AddRange(new[] { fallback });
        target.Clear();
        foreach (var item in merged) target.Add(item);

        var match = merged.FirstOrDefault(x => string.Equals(x, fallback, StringComparison.OrdinalIgnoreCase))
                    ?? merged.FirstOrDefault(x => x.Contains(preferredKeyword, StringComparison.OrdinalIgnoreCase))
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
            Views.ImageViewerWindow.Show(Application.Current?.MainWindow, ResultImage, "图像放大结果");
    }

    // ===== 生成 =====
    /// <summary>点击生成：校验通过后把本次参数快照提交到全局队列（连续点击即连续排队）。</summary>
    private Task EnqueueGenerateAsync()
    {
        if (_sourceBytes is null || SourceImage is null)
        {
            Notify("请先选择一张需要放大的图片");
            return Task.CompletedTask;
        }
        var modelError = ValidateModels();
        if (modelError is not null)
        {
            Notify(modelError);
            return Task.CompletedTask;
        }

        var snapshot = CaptureJobSnapshot();
        var (ow, oh) = ResolveJobOutputSize();
        var title = ow > 0 && oh > 0
            ? $"图像放大 {UpscaleFactor}× · {ow} × {oh}"
            : $"图像放大 {UpscaleFactor}×";
        _jobRunner.Enqueue(title, Path.GetFileName(_sourceFileName), () => RestoreJobSnapshot(snapshot), GenerateCoreAsync,
            () => (_lastJobThumb, _lastJobFileName));
        return Task.CompletedTask;
    }

    private (int Width, int Height) ResolveJobOutputSize()
    {
        if (SourceImage is null) return (0, 0);
        return (SourceImage.PixelWidth * UpscaleFactor, SourceImage.PixelHeight * UpscaleFactor);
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
        _pendingCompareSource = SourceImage;
        FirstPassImage = null;
        OnUi(() =>
        {
            IsGenerating = true;
            Progress = 0;
            LivePreviewImage = null;
            StatusMessage = "正在上传参考图…";
        });

        try
        {
            var sourceBytes = _sourceBytes;
            if (sourceBytes is null)
            {
                Notify("请先选择一张需要放大的图片");
                OnUi(() => IsGenerating = false);
                return;
            }
            var token = Guid.NewGuid().ToString("N")[..12];
            var ext = Path.GetExtension(_sourceFileName);
            if (string.IsNullOrWhiteSpace(ext)) ext = ".png";
            var imageName = await _context.ComfyClient.UploadImageAsync(
                sourceBytes, $"upscale_{token}{ext}", "upscale");

            var request = BuildRequest(imageName);
            var response = await _context.ComfyClient.SubmitAsync(request);
            _currentPromptId = response.PromptId;
            OnUi(() => StatusMessage = "正在放大…");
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

    private PromptRequest BuildRequest(string imageName)
    {
        var values = new Dictionary<string, object?>
        {
            ["model_name"] = ModelName,
            ["vae_name"] = VaeName,
            ["upscale_factor"] = UpscaleFactor.ToString(),
            ["creativity"] = (int)Math.Round(Creativity),
            ["overlap"] = Overlap,
            ["tile_batch_size"] = (int)Math.Round(TileBatchSize),
            ["one_step_t_override"] = OneStepTOverride,
            ["vae_decode_mode"] = VaeDecodeMode,
            ["filename_prefix"] = "kandinsky_sr2"
        };
        var request = _template.BuildRequest(values, Definitions, _clientId);
        request.Prompt["3"].Inputs["image"] = imageName;
        return request;
    }

    private string? ValidateModels()
    {
        var missing = new List<string>();
        if (ModelOptions.Count == 0 || !ModelOptions.Contains(ModelName)) missing.Add("放大模型（ImageSR）");
        if (VaeOptions.Count == 0 || !VaeOptions.Contains(VaeName)) missing.Add("VAE 模型");
        return missing.Count == 0 ? null : $"请先选择{string.Join("、", missing)}后再生成";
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
            StatusMessage = $"正在放大 {Math.Round(e.Percentage)}%…";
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
                    : $"放大失败：{Shorten(outcome.ErrorMessage)}";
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
                var compareSource = _pendingCompareSource;
                _pendingCompareSource = null;
                var thumb = new MossThumbViewModel(
                    decoded, DateTime.Now, compareSource, true,
                    compareSource is not null ? "包含原图与放大结果，点击切换查看" : null,
                    firstPassLabel: "原图", secondPassLabel: "放大结果",
                    firstPassTitle: "原图", secondPassTitle: "放大结果");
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
                ? $"放大完成 · {outcome.Duration.TotalSeconds:F1}s"
                : "放大完成，但未获取到图片";
        });

        if (bytes is not null)
        {
            try
            {
                var entry = new HistoryEntry
                {
                    PromptId = promptId,
                    PluginId = _context.PluginId,
                    PluginName = _context.PluginDisplayName,
                    Prompt = $"AI 超分辨率放大 {UpscaleFactor}×",
                    CreatedAt = DateTime.Now,
                    Duration = outcome.Duration,
                    Parameters = new Dictionary<string, object?>
                    {
                        ["mode"] = "图像放大",
                        ["upscale_factor"] = $"{UpscaleFactor}×",
                        ["creativity"] = (int)Math.Round(Creativity),
                        ["overlap"] = Overlap,
                        ["tile_batch_size"] = (int)Math.Round(TileBatchSize),
                        ["vae_decode_mode"] = VaeDecodeMode,
                        ["unet"] = ModelName,
                        ["vae"] = VaeName,
                        ["source"] = _sourceFileName,
                        ["output_size"] = decoded is not null ? $"{decoded.PixelWidth}×{decoded.PixelHeight}" : string.Empty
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
        nameof(UpscaleFactor), nameof(Creativity), nameof(Overlap), nameof(TileBatchSize),
        nameof(OneStepTOverride), nameof(VaeDecodeMode), nameof(ModelName), nameof(VaeName)
    };

    private Dictionary<string, object?> CaptureJobSnapshot()
    {
        var snapshot = ArgumentSnapshot.Capture(this, QueueSnapshotProperties);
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
