// ============================================================================
//  Lambee Art · 羊仔本地 AI 创作台
//  Copyright (c) 2026 Cooku Black (https://github.com/CookuBlack). All rights reserved.
//  Licensed under the Lambee Art Source-Available License 1.0 — output commercial use allowed; software resale prohibited.
//  Author fingerprint: LA-5331-32C8-006F  ·  CookuBlack  ·  Lambee Art
// ============================================================================
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using System.IO;
using System.Net.Http;
using System.Runtime.InteropServices;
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
/// Moss 工作流（image_moss_image_t2i.json）的参数面板。
/// 参数默认值全部从工作流模板读取；模型列表优先来自设置中的 models 目录，其次来自后端 object_info。
/// </summary>
public sealed class MossViewModel : ViewModelBase, IResultPreviewViewModel, IResultThumbActions, ISeedViewModel, IDisposable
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
    private readonly WorkflowTemplate _template;
    private readonly WorkflowTemplate _i2iTemplate;
    private readonly WorkflowTemplate _i2iTiledTemplate;
    private readonly WorkflowTemplate _animeTemplate;
    private readonly WorkflowTemplate _depthTemplate;
    private readonly WorkflowTemplate _edgeTemplate;
    private readonly string _clientId = Guid.NewGuid().ToString("N");
    private volatile string _currentPromptId = string.Empty;
    private ObjectInfoResponse? _objectInfo;

    // 图生图：提交时上传参考图，完成后用参考图做「原图 / 结果」对比
    private BitmapImage? _pendingI2ISource;
    private bool _activeI2I;
    // 选框生图：提交瞬间的选框画布快照，完成后用于「选框画布 / 结果」对比
    private BitmapImage? _layoutSubmissionSnapshot;
    private string _activeSubmitMode = "i2i";
    private string _activeModeLabel = "图生图";
    private byte[]? _i2iSourceBytes;
    private string _i2iSourceFileName = "reference.png";

    // 生成队列：入队抓参数快照，轮到该任务时恢复快照并提交
    private readonly QueuedJobRunner _jobRunner;
    private bool _lastRunSucceeded;
    private bool _cancelRequested;
    private BitmapImage? _lastJobThumb;
    private string? _lastJobFileName;

    // 参数持久化：自动保存到插件私有目录，下次打开恢复上一次的调整
    private readonly string _parametersPath;
    private readonly DispatcherTimer _saveTimer;
    private bool _suppressSave;

    /// <summary>所有生成模式共用的种子状态、历史随机数与种子模式。</summary>
    public SeedOptions SeedOptions { get; }

    /// <summary>采样器节点 ID：进度与步数都以此节点为准。</summary>
    private const string SamplerNodeId = "18:7";

    /// <summary>二次采样新增的节点 ID（放大 + 第二遍 KSampler）。</summary>
    private const string HiresUpscaleNodeId = "hires_upscale";
    private const string HiresSamplerNodeId = "hires_sampler";
    private const string DecodeNodeId = "18:8";

    /// <summary>二采时用于单独保存首遍采样图的节点 ID（供查看 / 滑动对比）。</summary>
    private const string FirstPassDecodeNodeId = "first_pass_decode";
    private const string FirstPassSaveNodeId = "first_pass_save";
    private const string FirstPassPrefixSuffix = "_firstpass";

    /// <summary>UNet 加载节点 ID：LoRA 链从这里之后插入。</summary>
    private const string UnetNodeId = "18:1";

    // 提示词扩写（LLM 节点）在某些后端上会触发 CUDA Graph 断言失败，失败后自动关闭扩写重试一次
    private bool _lastSubmittedExpanded;
    private bool _expansionFallbackTried;
    private bool _expansionAutoDisabled;

    // 工作流默认 UNet：选中其它架构的模型导致 UNETLoader 报「无法识别模型类型」时切回它重试一次
    private string _defaultUnet = string.Empty;
    private string _lastSubmittedUnet = string.Empty;
    private bool _modelFallbackTried;

    // 参数 Key → 工作流节点槽位。节点编号与 image_moss_image_t2i.json 对应。
    private static readonly IReadOnlyList<ParameterDefinition> Definitions = new[]
    {
        Def("prompt", "18:17", "value"),
        Def("negative", "18:5", "text"),
        Def("aspect_ratio", "19", "aspect_ratio"),
        Def("megapixels", "19", "megapixels"),
        Def("steps", "18:7", "steps"),
        Def("cfg", "18:7", "cfg"),
        Def("sampler", "18:7", "sampler_name"),
        Def("scheduler", "18:7", "scheduler"),
        Def("seed", "18:7", "seed"),
        Def("denoise", "18:7", "denoise"),
        Def("unet", "18:1", "unet_name"),
        Def("weight_dtype", "18:1", "weight_dtype"),
        Def("clip", "18:2", "clip_name"),
        Def("vae", "18:3", "vae_name"),
        Def("batch_size", "18:6", "batch_size"),
        Def("skip_single_layers", "18:15", "single_layers"),
        Def("skip_start", "18:15", "start_percent"),
        Def("skip_end", "18:15", "end_percent"),
        Def("expand_prompt", "18:16", "switch"),
        Def("skip_guidance", "18:24", "switch"),
        Def("llm_temperature", "18:27", "sampling_mode.temperature"),
        Def("llm_thinking", "18:27", "thinking"),
        Def("system_prompt", "18:14", "value"),
        Def("filename_prefix", "9", "filename_prefix")
    };

    // 图生图工作流（image_moss_image_i2i.json）参数槽位：与文生图共用采样与模型节点
    private static readonly IReadOnlyList<ParameterDefinition> I2IDefinitions = new[]
    {
        Def("prompt", "18:17", "value"),
        Def("negative", "18:5", "text"),
        Def("steps", "18:7", "steps"),
        Def("cfg", "18:7", "cfg"),
        Def("sampler", "18:7", "sampler_name"),
        Def("scheduler", "18:7", "scheduler"),
        Def("seed", "18:7", "seed"),
        Def("denoise", "18:7", "denoise"),
        Def("unet", "18:1", "unet_name"),
        Def("weight_dtype", "18:1", "weight_dtype"),
        Def("clip", "18:2", "clip_name"),
        Def("vae", "18:3", "vae_name"),
        Def("skip_single_layers", "18:15", "single_layers"),
        Def("skip_start", "18:15", "start_percent"),
        Def("skip_end", "18:15", "end_percent"),
        Def("expand_prompt", "18:16", "switch"),
        Def("skip_guidance", "18:24", "switch"),
        Def("llm_temperature", "18:27", "sampling_mode.temperature"),
        Def("llm_thinking", "18:27", "thinking"),
        Def("system_prompt", "18:14", "value"),
        Def("filename_prefix", "9", "filename_prefix"),
        Def("width", "image_scale", "width"),
        Def("height", "image_scale", "height")
    };

    // 动漫转真人工作流（image_moss_anime2real.json）
    private static readonly IReadOnlyList<ParameterDefinition> AnimeDefinitions = new[]
    {
        Def("prompt", "positive", "prompt"),
        Def("negative", "negative", "prompt"),
        Def("steps", "18:7", "steps"),
        Def("cfg", "18:7", "cfg"),
        Def("sampler", "18:7", "sampler_name"),
        Def("scheduler", "18:7", "scheduler"),
        Def("seed", "18:7", "seed"),
        Def("unet", "18:1", "unet_name"),
        Def("weight_dtype", "18:1", "weight_dtype"),
        Def("clip", "18:2", "clip_name"),
        Def("vae", "18:3", "vae_name"),
        Def("megapixels", "scale", "megapixels"),
        Def("lora_strength", "lora_anime", "strength_model"),
        Def("filename_prefix", "9", "filename_prefix")
    };

    // 深度 / 边缘控制工作流（image_moss_depth_control.json / image_moss_edge_control.json）
    private static readonly IReadOnlyList<ParameterDefinition> ControlDefinitions = new[]
    {
        Def("prompt", "positive", "text"),
        Def("negative", "negative", "text"),
        Def("steps", "18:7", "steps"),
        Def("cfg", "18:7", "cfg"),
        Def("sampler", "18:7", "sampler_name"),
        Def("scheduler", "18:7", "scheduler"),
        Def("seed", "18:7", "seed"),
        Def("unet", "18:1", "unet_name"),
        Def("weight_dtype", "18:1", "weight_dtype"),
        Def("clip", "18:2", "clip_name"),
        Def("vae", "18:3", "vae_name"),
        Def("megapixels", "scale", "megapixels"),
        Def("control_strength", "control", "strength"),
        Def("control_start", "control", "start_percent"),
        Def("control_end", "control", "end_percent"),
        Def("edge_low", "canny", "low_threshold"),
        Def("edge_high", "canny", "high_threshold"),
        Def("filename_prefix", "9", "filename_prefix")
    };

    private static ParameterDefinition Def(string key, string nodeId, string inputKey) => new()
    {
        Key = key,
        Bindings = new[] { new ParameterBinding { NodeId = nodeId, InputKey = inputKey } }
    };

    // ===== 下拉选项 =====
    public ObservableCollection<string> AspectRatioOptions { get; } = new();
    public ObservableCollection<string> SamplerOptions { get; } = new();
    public ObservableCollection<string> SchedulerOptions { get; } = new();
    public ObservableCollection<string> WeightDtypeOptions { get; } = new();
    public ObservableCollection<string> UnetOptions { get; } = new();
    public ObservableCollection<string> ClipOptions { get; } = new();
    public ObservableCollection<string> VaeOptions { get; } = new();
    public ObservableCollection<MossThumbViewModel> RecentImages { get; } = new();
    public bool HasRecentImages => RecentImages.Count > 0;
    public string ProgressTitle => "正在生成";
    public string EmptyStateTitle => "小羊正在等待你的灵感";
    public string EmptyStateHint => "输入提示词，点击生成";

    /// <summary>最近使用过的种子（最多 5 条，最新在前，跨插件共享）。</summary>
    public ObservableCollection<long> RecentSeeds => SeedOptions.RecentSeeds;

    /// <summary>每一步采样得到的预览帧。</summary>

    /// <summary>可用的 LoRA 列表（本地 loras 目录 + 后端 object_info）。</summary>
    public ObservableCollection<string> LoraOptions { get; } = new();

    /// <summary>用户添加的 LoRA 条目（数量不限，按顺序串联到模型上）。</summary>
    public ObservableCollection<LoraEntryViewModel> LoraEntries { get; } = new();

    /// <summary>LoRA 区标题右侧的计数文案。</summary>
    public string LoraCountText => LoraEntries.Count == 0 ? "未添加" : $"{LoraEntries.Count} 个";

    // ===== 参数属性（默认值在构造时从工作流读取） =====
    private string _prompt = string.Empty;
    public string Prompt
    {
        get => _prompt;
        set
        {
            if (SetProperty(ref _prompt, value))
            {
                OnPropertyChanged(nameof(PromptCount));
                Layout?.RefreshJson();
            }
        }
    }
    public string PromptCount => $"{_prompt.Length}/4000";

    // 官方推荐的负面提示词模板
    private string _negativePrompt = "nsfw, worst quality, bad anatomy, watermark, jpeg artifact";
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

    private string _aspectRatio = "1:1 (Square)";
    public string AspectRatio
    {
        get => _aspectRatio;
        set
        {
            if (SetProperty(ref _aspectRatio, value))
            {
                OnPropertyChanged(nameof(HiresTargetText));
                OnPropertyChanged(nameof(SizeModeText));
                OnPropertyChanged(nameof(SizeBadgeText));
            }
        }
    }

    private double _megapixels = 1;
    public double Megapixels
    {
        get => _megapixels;
        set
        {
            if (SetProperty(ref _megapixels, value))
            {
                OnPropertyChanged(nameof(HiresTargetText));
                OnPropertyChanged(nameof(SizeModeText));
                OnPropertyChanged(nameof(SizeBadgeText));
            }
        }
    }

    // 画面尺寸两种方式：预设比例 + 百万像素，或直接指定宽高（像素）
    private bool _useCustomSize;
    private bool _customSizeInitialized;

    /// <summary>是否使用自定义宽高（false 时使用画面比例 + 分辨率预设）。</summary>
    public bool UseCustomSize
    {
        get => _useCustomSize;
        set
        {
            if (!SetProperty(ref _useCustomSize, value)) return;
            if (value && !_customSizeInitialized)
            {
                SyncCustomSizeFromPreset();
                _customSizeInitialized = true;
            }
            OnPropertyChanged(nameof(IsSizePreset));
            OnPropertyChanged(nameof(IsSizeCustom));
            OnPropertyChanged(nameof(HiresTargetText));
            OnPropertyChanged(nameof(SizeModeText));
            OnPropertyChanged(nameof(SizeBadgeText));
        }
    }

    /// <summary>两种尺寸方式的选中状态（供单选按钮双向绑定）。</summary>
    public bool IsSizePreset
    {
        get => !UseCustomSize;
        set { if (value) UseCustomSize = false; }
    }

    public bool IsSizeCustom
    {
        get => UseCustomSize;
        set { if (value) UseCustomSize = true; }
    }

    private int _customWidth = 1024;
    public int CustomWidth
    {
        get => _customWidth;
        set
        {
            var clamped = ClampDimension(value);
            if (SetProperty(ref _customWidth, clamped))
            {
                _customSizeInitialized = true;
                OnPropertyChanged(nameof(HiresTargetText));
                OnPropertyChanged(nameof(SizeBadgeText));
            }
        }
    }

    private int _customHeight = 1024;
    public int CustomHeight
    {
        get => _customHeight;
        set
        {
            var clamped = ClampDimension(value);
            if (SetProperty(ref _customHeight, clamped))
            {
                _customSizeInitialized = true;
                OnPropertyChanged(nameof(HiresTargetText));
                OnPropertyChanged(nameof(SizeBadgeText));
            }
        }
    }

    /// <summary>当前文生图输出尺寸（像素）徽标文案。</summary>
    public string SizeBadgeText
    {
        get
        {
            var (width, height) = GetBaseSize();
            return $"{width} × {height} px";
        }
    }

    /// <summary>当前文生图尺寸方式摘要（比例 + 百万像素 / 自定义宽高）。</summary>
    public string SizeModeText
    {
        get
        {
            if (UseCustomSize) return "自定义宽高 · 自动对齐 16";
            var ratio = string.IsNullOrWhiteSpace(AspectRatio) ? "1:1" : AspectRatio.Split(' ')[0];
            return $"{ratio} · {Megapixels:0.0} MP";
        }
    }

    /// <summary>自定义宽高限制在 256–2048 之间，并自动对齐到 16 的倍数。</summary>
    private static int ClampDimension(int value)
    {
        if (value <= 0) return 256;
        var aligned = (int)Math.Round(value / 16.0) * 16;
        return Math.Clamp(aligned, 256, 2048);
    }

    /// <summary>按当前预设比例与百万像素换算出自定义宽高（切换方式时的初始值）。</summary>
    private void SyncCustomSizeFromPreset()
    {
        var (width, height) = GetPresetSize();
        CustomWidth = width;
        CustomHeight = height;
    }

    /// <summary>
    /// 按后端 ResolutionSelector 的算法（1 MP = 1024×1024，按 16 对齐）计算预设尺寸。
    /// </summary>
    private (int Width, int Height) GetPresetSize()
    {
        double ratioW = 1, ratioH = 1;
        if (!string.IsNullOrWhiteSpace(AspectRatio))
        {
            var head = AspectRatio.Split(' ', '(')[0];
            var parts = head.Split(':');
            if (parts.Length == 2
                && double.TryParse(parts[0], System.Globalization.NumberStyles.Float,
                    System.Globalization.CultureInfo.InvariantCulture, out var rw)
                && double.TryParse(parts[1], System.Globalization.NumberStyles.Float,
                    System.Globalization.CultureInfo.InvariantCulture, out var rh)
                && rw > 0 && rh > 0)
            {
                ratioW = rw;
                ratioH = rh;
            }
        }

        var total = Math.Max(Megapixels, 0.1) * 1024 * 1024;
        var scale = Math.Sqrt(total / (ratioW * ratioH));
        return (Align16(ratioW * scale), Align16(ratioH * scale));
    }

    private static int Align16(double value) => Math.Max(16, (int)Math.Round(value / 16.0) * 16);

    /// <summary>当前基础出图尺寸（自定义宽高或预设比例换算结果）。</summary>
    private (int Width, int Height) GetBaseSize() =>
        UseCustomSize ? (CustomWidth, CustomHeight) : GetPresetSize();

    /// <summary>二次采样放大后的目标尺寸（16 对齐）：按当前模式的输出尺寸 × 放大倍率计算。</summary>
    private (int Width, int Height) GetHiresTargetSize()
    {
        var (width, height) = _workMode switch
        {
            "layout" => LayoutSize.ResolveSize(),
            "i2i" => I2ISize.ResolveSize(),
            "anime" => AnimeSize.ResolveSize(),
            "control" => ControlSize.ResolveSize(),
            _ => GetBaseSize()
        };
        var factor = Math.Clamp(HiresScale, 1.0, 2.0);
        return (Align16(width * factor), Align16(height * factor));
    }

    // ===== 二次采样（高清修复）：先按基础尺寸出图，再放大做第二遍重绘 =====
    private bool _enableHiresFix;
    /// <summary>是否启用二次采样。</summary>
    public bool EnableHiresFix
    {
        get => _enableHiresFix;
        set
        {
            if (SetProperty(ref _enableHiresFix, value))
            {
                OnPropertyChanged(nameof(AnimeQualityHint));
                UpdateAnimeMemoryHint();
                UpdateControlMemoryHint();
            }
        }
    }

    private double _hiresScale = 1.5;
    /// <summary>二次采样放大倍率（1.0–2.0）。</summary>
    public double HiresScale
    {
        get => _hiresScale;
        set
        {
            if (SetProperty(ref _hiresScale, value))
            {
                OnPropertyChanged(nameof(HiresTargetText));
                OnPropertyChanged(nameof(AnimeQualityHint));
                UpdateAnimeMemoryHint();
                UpdateControlMemoryHint();
            }
        }
    }

    private double _hiresDenoise = 0.45;
    /// <summary>二次采样重绘幅度（去噪强度）。</summary>
    public double HiresDenoise
    {
        get => _hiresDenoise;
        set
        {
            if (SetProperty(ref _hiresDenoise, value))
                OnPropertyChanged(nameof(AnimeQualityHint));
        }
    }

    private double _hiresSteps = 12;
    /// <summary>二次采样步数。</summary>
    public double HiresSteps
    {
        get => _hiresSteps;
        set
        {
            if (SetProperty(ref _hiresSteps, value))
                OnPropertyChanged(nameof(AnimeQualityHint));
        }
    }

    /// <summary>二次采样时是否同时保存并输出首遍采样图（开关已移到全局设置页）。</summary>
    public bool ExportFirstPassImage => _context.Settings.Current.ExportFirstPassImage;

    /// <summary>二次采样后的目标分辨率文案，实时随基础尺寸与倍率变化。</summary>
    public string HiresTargetText
    {
        get
        {
            var (width, height) = GetHiresTargetSize();
            return $"二次采样输出 {width} × {height} px";
        }
    }

    private double _steps = 25;
    public double Steps
    {
        get => _steps;
        set => SetProperty(ref _steps, value);
    }

    private double _cfg = 2.5;
    public double Cfg
    {
        get => _cfg;
        set => SetProperty(ref _cfg, value);
    }

    private string _sampler = "er_sde";
    public string Sampler
    {
        get => _sampler;
        set => SetProperty(ref _sampler, value);
    }

    private string _scheduler = "simple";
    public string Scheduler
    {
        get => _scheduler;
        set => SetProperty(ref _scheduler, value);
    }

    public long Seed
    {
        get => SeedOptions.Seed;
        set => SeedOptions.Seed = value;
    }

    /// <summary>种子输入框文本（支持手动编辑，非法输入会被忽略）。</summary>
    public string SeedText
    {
        get => SeedOptions.SeedText;
        set => SeedOptions.SeedText = value;
    }

    /// <summary>种子模式：随机 / 自动 +1 / 固定。</summary>
    public SeedMode SeedMode
    {
        get => SeedOptions.SeedMode;
        set => SeedOptions.SeedMode = value;
    }

    public string SeedModeText => SeedOptions.SeedModeText;

    /// <summary>三种种子模式的选中状态（供单选按钮双向绑定）。</summary>
    public bool IsSeedRandom
    {
        get => SeedOptions.IsSeedRandom;
        set => SeedOptions.IsSeedRandom = value;
    }

    public bool IsSeedIncrement
    {
        get => SeedOptions.IsSeedIncrement;
        set => SeedOptions.IsSeedIncrement = value;
    }

    public bool IsSeedFixed
    {
        get => SeedOptions.IsSeedFixed;
        set => SeedOptions.IsSeedFixed = value;
    }

    /// <summary>是否展示最近使用过的种子。</summary>
    public bool IsSeedHistoryOpen
    {
        get => SeedOptions.IsSeedHistoryOpen;
        set => SeedOptions.IsSeedHistoryOpen = value;
    }

    private int _currentStep;
    /// <summary>当前采样步。</summary>
    public int CurrentStep
    {
        get => _currentStep;
        private set
        {
            if (SetProperty(ref _currentStep, value)) OnPropertyChanged(nameof(StepText));
        }
    }

    private int _totalSteps;
    /// <summary>采样总步数。</summary>
    public int TotalSteps
    {
        get => _totalSteps;
        private set
        {
            if (SetProperty(ref _totalSteps, value)) OnPropertyChanged(nameof(StepText));
        }
    }

    private bool _isHiresPhase;
    private int _firstPassTotal;
    private int _hiresTotal;

    public string StepText
    {
        get
        {
            if (_isHiresPhase)
                return CurrentStep > 0 && TotalSteps > 0 ? $"二次采样 {CurrentStep} / {TotalSteps} 步" : "准备二次采样…";
            return CurrentStep > 0 && TotalSteps > 0 ? $"采样 {CurrentStep} / {TotalSteps} 步" : "准备采样…";
        }
    }

    /// <summary>默认的加速 LoRA 文件名（4 步出图）。</summary>
    public const string AccelLoraName = "moss_image_sft_4step_v2.0.safetensors";

    private bool _enableAccelLora;
    private double _stepsBeforeAccel = 25;
    private double _cfgBeforeAccel = 2.5;
    private double _animeStepsBeforeAccel = 25;
    private double _animeCfgBeforeAccel = 2.5;
    private double _controlStepsBeforeAccel = 25;
    private double _controlCfgBeforeAccel = 2.5;

    /// <summary>是否启用 4 步加速 LoRA：开启时自动切换为 4 步 / CFG 1.0，关闭时恢复原值。</summary>
    public bool EnableAccelLora
    {
        get => _enableAccelLora;
        set
        {
            if (!SetProperty(ref _enableAccelLora, value)) return;
            if (value)
            {
                _stepsBeforeAccel = Steps;
                _cfgBeforeAccel = Cfg;
                Steps = 4;
                Cfg = 1.0;
                // 动漫转真人 / 结构控制面板的步数与 CFG 同步切换到加速档位，避免界面显示与实际采样不一致
                _animeStepsBeforeAccel = AnimeSteps;
                _animeCfgBeforeAccel = AnimeCfg;
                AnimeSteps = 4;
                AnimeCfg = 1.0;
                _controlStepsBeforeAccel = ControlSteps;
                _controlCfgBeforeAccel = ControlCfg;
                ControlSteps = 4;
                ControlCfg = 1.0;
            }
            else
            {
                Steps = _stepsBeforeAccel;
                Cfg = _cfgBeforeAccel;
                AnimeSteps = _animeStepsBeforeAccel;
                AnimeCfg = _animeCfgBeforeAccel;
                ControlSteps = _controlStepsBeforeAccel;
                ControlCfg = _controlCfgBeforeAccel;
            }
            OnPropertyChanged(nameof(AnimeQualityHint));
        }
    }

    /// <summary>全局加速 LoRA 是否生效（已开启且已选择模型）。</summary>
    private bool IsAccelLoraActive => EnableAccelLora && !string.IsNullOrWhiteSpace(AccelLoraModel);

    private string _accelLoraModel = string.Empty;

    /// <summary>用户为 4 步加速指定的 LoRA 模型（必须从 LoRA 列表中选择）。</summary>
    public string AccelLoraModel
    {
        get => _accelLoraModel;
        set
        {
            if (value is null) return;
            if (SetProperty(ref _accelLoraModel, value))
            {
                OnPropertyChanged(nameof(HasAccelLoraModel));
                OnPropertyChanged(nameof(AnimeQualityHint));
            }
        }
    }

    public bool HasAccelLoraModel => !string.IsNullOrWhiteSpace(_accelLoraModel);

    private BitmapImage? _livePreviewImage;
    /// <summary>采样过程中的实时预览帧。</summary>
    public BitmapImage? LivePreviewImage
    {
        get => _livePreviewImage;
        private set
        {
            if (SetProperty(ref _livePreviewImage, value))
            {
                OnPropertyChanged(nameof(HasLivePreview));
                OnPropertyChanged(nameof(IsStageEmpty));
            }
        }
    }

    // 实时预览解码：只保留最新一帧、单线程串行解码，避免连续帧把 UI 线程和线程池压满
    private PreviewFrame? _pendingPreview;
    private int _previewWorkerBusy;
    private int _previewEpoch;

    public bool HasLivePreview => LivePreviewImage is not null;

    private double _denoise = 1;
    public double Denoise
    {
        get => _denoise;
        set => SetProperty(ref _denoise, value);
    }

    private string _unetModel = string.Empty;
    public string UnetModel
    {
        get => _unetModel;
        set
        {
            // 下拉列表清空时 WPF 会把 SelectedItem 回写为 null，这里忽略以免冲掉已保存的模型
            if (value is null) return;
            if (SetProperty(ref _unetModel, value))
            {
                OnPropertyChanged(nameof(ModelSummary));
                OnPropertyChanged(nameof(HasUnetModel));
            }
        }
    }

    private string _weightDtype = "default";
    public string WeightDtype
    {
        get => _weightDtype;
        set => SetProperty(ref _weightDtype, value);
    }

    private string _clipModel = string.Empty;
    public string ClipModel
    {
        get => _clipModel;
        set
        {
            if (value is null) return;
            SetProperty(ref _clipModel, value);
        }
    }

    private string _vaeModel = string.Empty;
    public string VaeModel
    {
        get => _vaeModel;
        set
        {
            if (value is null) return;
            SetProperty(ref _vaeModel, value);
        }
    }

    private double _batchSize = 1;
    public double BatchSize
    {
        get => _batchSize;
        set => SetProperty(ref _batchSize, value);
    }

    private string _skipSingleLayers = "22";
    public string SkipSingleLayers
    {
        get => _skipSingleLayers;
        set => SetProperty(ref _skipSingleLayers, value);
    }

    private double _skipStartPercent;
    public double SkipStartPercent
    {
        get => _skipStartPercent;
        set => SetProperty(ref _skipStartPercent, value);
    }

    private double _skipEndPercent = 0.5;
    public double SkipEndPercent
    {
        get => _skipEndPercent;
        set => SetProperty(ref _skipEndPercent, value);
    }

    private bool _enablePromptExpansion = true;
    public bool EnablePromptExpansion
    {
        get => _enablePromptExpansion;
        set => SetProperty(ref _enablePromptExpansion, value);
    }

    private bool _enableSkipGuidance;
    public bool EnableSkipGuidance
    {
        get => _enableSkipGuidance;
        set => SetProperty(ref _enableSkipGuidance, value);
    }

    private double _llmTemperature = 0.7;
    public double LlmTemperature
    {
        get => _llmTemperature;
        set => SetProperty(ref _llmTemperature, value);
    }

    private bool _llmThinking;
    public bool LlmThinking
    {
        get => _llmThinking;
        set => SetProperty(ref _llmThinking, value);
    }

    private string _systemPrompt = string.Empty;
    public string SystemPrompt
    {
        get => _systemPrompt;
        set
        {
            if (SetProperty(ref _systemPrompt, value ?? string.Empty))
                OnPropertyChanged(nameof(SystemPromptCount));
        }
    }
    public string SystemPromptCount => $"{_systemPrompt.Length}/4000";

    private string _filenamePrefix = "moss_image_t2i";
    public string FilenamePrefix
    {
        get => _filenamePrefix;
        set => SetProperty(ref _filenamePrefix, value);
    }

    // ===== 工作模式：文生图 / 选框生图 / 图生图 / 动漫转真人 / 结构控制 =====
    private string _workMode = "t2i";
    /// <summary>当前工作模式：t2i / layout / i2i / anime / control。</summary>
    public string WorkMode
    {
        get => _workMode;
        set
        {
            var mode = string.IsNullOrWhiteSpace(value) ? "t2i" : value;
            if (!SetProperty(ref _workMode, mode)) return;
            OnPropertyChanged(nameof(IsT2IMode));
            OnPropertyChanged(nameof(IsLayoutMode));
            OnPropertyChanged(nameof(IsI2IMode));
            OnPropertyChanged(nameof(IsAnime2RealMode));
            OnPropertyChanged(nameof(IsControlMode));
            OnPropertyChanged(nameof(GenerateButtonText));
            // 各模式的输出尺寸不同，切换模式后刷新二次采样目标尺寸提示
            OnPropertyChanged(nameof(HiresTargetText));
            if (mode == "layout")
            {
                SyncLayoutCanvasSize();
                Layout.RefreshJson();
            }
        }
    }

    public bool IsT2IMode
    {
        get => _workMode == "t2i";
        set { if (value) WorkMode = "t2i"; }
    }

    /// <summary>是否处于选框生图模式（MOSS-Image Layout Prompt）。</summary>
    public bool IsLayoutMode
    {
        get => _workMode == "layout";
        set { if (value) WorkMode = "layout"; }
    }

    /// <summary>选框生图：输出尺寸选项（无输入缩放）。</summary>
    public ImageSizeOptions LayoutSize { get; }

    /// <summary>选框生图：可视化布局编辑器。</summary>
    public LayoutEditorViewModel Layout { get; }

    private void OnLayoutChanged() => ScheduleSave();

    /// <summary>按当前输出尺寸同步选框画布的宽高。</summary>
    public void SyncLayoutCanvasSize()
    {
        var (w, h) = LayoutSize.ResolveSize();
        Layout.SetCanvasSize(w, h);
    }

    private void OnSizeOptionsChanged(object? sender, PropertyChangedEventArgs e)
    {
        OnPropertyChanged(nameof(HiresTargetText));
        if (ReferenceEquals(sender, I2ISize)) OnPropertyChanged(nameof(I2IOutputSizeText));
        if (ReferenceEquals(sender, AnimeSize))
        {
            UpdateAnimeMemoryHint();
            OnPropertyChanged(nameof(AnimeQualityHint));
        }
        if (ReferenceEquals(sender, ControlSize)) UpdateControlMemoryHint();
        if (ReferenceEquals(sender, LayoutSize))
        {
            SyncLayoutCanvasSize();
            Layout.RefreshJson();
        }
        ScheduleSave();
    }

    /// <summary>是否处于图生图模式（参考图重绘）。</summary>
    public bool IsI2IMode
    {
        get => _workMode == "i2i";
        set { if (value) WorkMode = "i2i"; }
    }

    public bool IsAnime2RealMode
    {
        get => _workMode == "anime";
        set { if (value) WorkMode = "anime"; }
    }

    public bool IsControlMode
    {
        get => _workMode == "control";
        set { if (value) WorkMode = "control"; }
    }

    public string GenerateButtonText => "生成";

    // ===== 图生图参数 =====
    private BitmapImage? _i2iSourceImage;
    /// <summary>图生图使用的参考图。</summary>
    public BitmapImage? I2ISourceImage
    {
        get => _i2iSourceImage;
        private set
        {
            if (!SetProperty(ref _i2iSourceImage, value)) return;
            OnPropertyChanged(nameof(HasI2IImage));
            OnPropertyChanged(nameof(I2IImageInfo));
            (OpenReferenceImageCommand as RelayCommand)?.RaiseCanExecuteChanged();
        }
    }

    public bool HasI2IImage => I2ISourceImage is not null;

    private string _i2iImageName = string.Empty;
    public string I2IImageInfo
    {
        get
        {
            if (I2ISourceImage is null) return string.Empty;
            var name = string.IsNullOrWhiteSpace(_i2iImageName) ? "参考图" : _i2iImageName;
            return $"{I2ISourceImage.PixelWidth} × {I2ISourceImage.PixelHeight} px · {name}";
        }
    }

    /// <summary>历史记录服务（图生图可从生成历史中选择参考图）。</summary>
    public IHistoryService History => _context.HistoryService;

    /// <summary>加载图生图参考图。</summary>
    public void LoadI2IImage(byte[] bytes, string fileName)
    {
        var image = ImageLoader.FromBytes(bytes);
        if (image is null)
        {
            _context.Notify("图片读取失败，请更换一张图片");
            return;
        }
        _i2iSourceBytes = bytes;
        _i2iSourceFileName = string.IsNullOrWhiteSpace(fileName) ? "reference.png" : fileName;
        _i2iImageName = fileName;
        I2ISourceImage = image;
        UpdateReferenceSourceSize(image.PixelWidth, image.PixelHeight);
        OnPropertyChanged(nameof(I2IImageInfo));
        StatusMessage = _workMode switch
        {
            "layout" => "已加载参考图，请输入提示词并点击「生成」",
            "anime" => "已加载动漫原图，点击「生成」",
            "control" => "已加载输入图像，点击「生成」",
            _ => "已加载参考图，请输入提示词并点击「生成」"
        };
    }

    /// <summary>删除图生图 / 动漫转真人 / 结构控制共用的输入图像，恢复空态重新选择。</summary>
    public void ClearI2IImage()
    {
        if (_i2iSourceBytes is null && I2ISourceImage is null && ControlPreviewImage is null) return;
        _i2iSourceBytes = null;
        _i2iSourceFileName = "reference.png";
        _i2iImageName = string.Empty;
        I2ISourceImage = null;
        _controlPreviewBytes = null;
        ControlPreviewImage = null;
        OnPropertyChanged(nameof(ControlPreviewInfo));
        (SaveControlPreviewCommand as RelayCommand)?.RaiseCanExecuteChanged();
        StatusMessage = "已删除图片，可重新选择";
    }

    private double _i2iDenoise = 0.65;
    public double I2IDenoise
    {
        get => _i2iDenoise;
        set => SetProperty(ref _i2iDenoise, value);
    }

    private bool _i2iEnableTiledUpscale;
    /// <summary>是否启用分块放大（Tiled VAE 编码 / 解码）。</summary>
    public bool I2IEnableTiledUpscale
    {
        get => _i2iEnableTiledUpscale;
        set
        {
            if (!SetProperty(ref _i2iEnableTiledUpscale, value)) return;
            OnPropertyChanged(nameof(I2IOutputSizeText));
        }
    }

    /// <summary>图生图：输入缩放（0–1）与输出尺寸（按比例+分辨率或指定宽高）。</summary>
    public ImageSizeOptions I2ISize { get; }

    public string I2IOutputSizeText => I2ISize.SizeText + (_i2iEnableTiledUpscale
        ? " · 分块 VAE 编解码（512 / 64，仅省显存）"
        : " · 采样器直接输出");

    private static int Align16(int value)
    {
        var aligned = (int)Math.Round(Math.Clamp(value, 64, 4096) / 16.0) * 16;
        return Math.Clamp(aligned, 64, 4096);
    }

    /// <summary>参考图（图生图 / 动漫转真人 / 结构控制共用）加载后同步各模式的尺寸选项。</summary>
    private void UpdateReferenceSourceSize(int width, int height)
    {
        I2ISize.SetSourceSize(width, height, adaptMegapixels: true);
        AnimeSize.SetSourceSize(width, height, adaptMegapixels: false);
        ControlSize.SetSourceSize(width, height, adaptMegapixels: false);
        UpdateAnimeMemoryHint();
        UpdateControlMemoryHint();
    }

    // ===== 动漫转真人：参考条件显存估算与生成画布 =====
    // MOSS-Image 编辑模型（ai-toolkit 格式）会在采样前为参考图预计算一整份 KV 缓存：
    // 42 层 × K/V × 3072 维 × bf16 = 每个参考 token 约 0.49 MiB；参考 token 数 = (W/16) × (H/16)。
    // 参考图与生成 latent 必须保持同尺寸：若参考小于画布，参考在 RoPE 坐标系里只占更小一块，
    // 模型会把它理解成「更大画面的局部」，从而出现扩图 / 拉远的现象。
    // 因此动漫转真人按「输入缩放决定安全生成画布（参考与画布同尺寸）→ 最终放大到所选输出尺寸」执行。
    private const int MossImageLayers = 42;
    private const int MossImageDim = 3072;
    private const int MossVaeCompression = 16;
    private const double AnimeSafeGenMegapixels = 0.85;
    private const double AnimeInputScaleFloor = 0.35;
    private bool _updatingAnimeHint;

    /// <summary>
    /// 计算动漫转真人的 MOSS 实际生成画布尺寸（参考图与采样 latent 共用该尺寸，避免扩图）。
    /// 输入缩放 0–1 映射为 0.35–1.0 的画布倍率，避免直接平方压缩导致画面发糊；
    /// 受 4GB 显存安全上限约束，输出尺寸由末端二段高清精修（或 Lanczos 放大）保证。
    /// </summary>
    private static (int Width, int Height) ResolveAnimeGenerationSize(int targetWidth, int targetHeight, double inputScale)
    {
        targetWidth = ImageSizeMath.Align16(targetWidth);
        targetHeight = ImageSizeMath.Align16(targetHeight);
        var aspect = targetWidth / (double)targetHeight;
        var baseArea = Math.Min((double)targetWidth * targetHeight, AnimeSafeGenMegapixels * 1024 * 1024);
        var scale = AnimeInputScaleFloor + (1.0 - AnimeInputScaleFloor) * Math.Clamp(inputScale, 0.0, 1.0);
        var genArea = baseArea * scale * scale;

        var h = ImageSizeMath.Align16(Math.Sqrt(Math.Max(genArea, 0.0) / aspect), ImageSizeMath.MinDimension, targetHeight);
        var w = ImageSizeMath.Align16(h * aspect, ImageSizeMath.MinDimension, targetWidth);
        return (w, h);
    }

    /// <summary>
    /// 结构控制的真实采样画布：按所选输出尺寸 × 输入缩放等比缩小（最低 0.35），
    /// 控制图、预处理和 latent 都使用该尺寸，采样 token 与显存随缩放平方下降；
    /// 未开启二次采样时，解码后由末端 Lanczos 放大到所选输出尺寸。
    /// 早期版本只缩小上传图，随后又缩放回输出尺寸，采样开销并未降低。
    /// </summary>
    private const double ControlInputScaleFloor = 0.35;

    private static (int Width, int Height) ResolveControlGenerationSize(int targetWidth, int targetHeight, double inputScale)
    {
        targetWidth = ImageSizeMath.Align16(targetWidth);
        targetHeight = ImageSizeMath.Align16(targetHeight);
        var scale = Math.Clamp(inputScale, ControlInputScaleFloor, 1.0);
        var w = ImageSizeMath.Align16((int)Math.Round(targetWidth * scale), ImageSizeMath.MinDimension, targetWidth);
        var h = ImageSizeMath.Align16((int)Math.Round(targetHeight * scale), ImageSizeMath.MinDimension, targetHeight);
        return (w, h);
    }

    private void UpdateControlMemoryHint()
    {
        var (outW, outH) = ControlSize.ResolveSize();
        var (genW, genH) = ResolveControlGenerationSize(outW, outH, ControlSize.InputScale);
        if (EnableHiresFix)
        {
            var factor = Math.Clamp(HiresScale, 1.0, 2.0);
            var (finalW, finalH) = (Align16((int)Math.Round(outW * factor)), Align16((int)Math.Round(outH * factor)));
            ControlSize.InputSizeTextOverride = $"{genW} × {genH} px → {finalW} × {finalH} px";
        }
        else
        {
            ControlSize.InputSizeTextOverride = $"{genW} × {genH} px → {outW} × {outH} px";
        }
        var percent = Math.Round((double)genW * genH / Math.Max(1, outW * outH) * 100);
        ControlSize.ExtraHint =
            $"采样画布随缩放等比减小（最低 0.35）：当前像素量约为输出的 {percent:0}%，采样更快、显存更低；成品会放大到所选输出尺寸";
    }

    private void UpdateAnimeMemoryHint()
    {
        if (_updatingAnimeHint) return;
        _updatingAnimeHint = true;
        try
        {
            var (outW, outH) = AnimeSize.ResolveSize();
            var (genW, genH) = ResolveAnimeGenerationSize(outW, outH, AnimeSize.InputScale);
            if (EnableHiresFix)
            {
                var factor = Math.Clamp(HiresScale, 1.0, 2.0);
                var (finalW, finalH) = (Align16((int)Math.Round(outW * factor)), Align16((int)Math.Round(outH * factor)));
                AnimeSize.InputSizeTextOverride = $"{genW} × {genH} px → {finalW} × {finalH} px";
            }
            else
            {
                AnimeSize.InputSizeTextOverride = $"{genW} × {genH} px → {outW} × {outH} px";
            }
            var tokens = (long)Math.Ceiling(genW / (double)MossVaeCompression)
                         * (long)Math.Ceiling(genH / (double)MossVaeCompression);
            var bytes = tokens * MossImageLayers * 2 * MossImageDim * 2;
            var gb = bytes / 1024.0 / 1024.0 / 1024.0;
            AnimeSize.ExtraHint = $"参考条件约占 {gb:0.00} GB 显存，不足时调低输入缩放";
        }
        finally
        {
            _updatingAnimeHint = false;
        }
    }

    // ===== 动漫转真人参数 =====
    private string _animePrompt = "保持原图人物的细节，将人物和背景转为写实风格，摄影级光影";
    public string AnimePrompt
    {
        get => _animePrompt;
        set
        {
            if (SetProperty(ref _animePrompt, value ?? string.Empty))
                OnPropertyChanged(nameof(AnimePromptCount));
        }
    }
    public string AnimePromptCount => $"{_animePrompt.Length}/4000";

    private string _animeNegativePrompt = "worst quality, bad anatomy, watermark, jpeg artifact, amputee, severed hands, severed feet, twisted arms, twisted legs, multiple arms, multiple fingers, multiple thighs, oily skin.";
    public string AnimeNegativePrompt
    {
        get => _animeNegativePrompt;
        set
        {
            if (SetProperty(ref _animeNegativePrompt, value ?? string.Empty))
                OnPropertyChanged(nameof(AnimeNegativePromptCount));
        }
    }
    public string AnimeNegativePromptCount => $"{_animeNegativePrompt.Length}/4000";

    private double _animeSteps = 25;
    public double AnimeSteps
    {
        get => _animeSteps;
        set
        {
            if (SetProperty(ref _animeSteps, value))
                OnPropertyChanged(nameof(AnimeQualityHint));
        }
    }

    private double _animeCfg = 2.5;
    public double AnimeCfg
    {
        get => _animeCfg;
        set
        {
            if (SetProperty(ref _animeCfg, value))
                OnPropertyChanged(nameof(AnimeQualityHint));
        }
    }

    private double _animeLoraStrength = 1.0;
    public double AnimeLoraStrength
    {
        get => _animeLoraStrength;
        set => SetProperty(ref _animeLoraStrength, Math.Round(Math.Clamp(value, 0.0, 2.0), 2));
    }

    /// <summary>动漫转真人：输入缩放（0–1）与输出尺寸（按比例+分辨率或指定宽高）。</summary>
    public ImageSizeOptions AnimeSize { get; }

    /// <summary>动漫转真人 LoRA 的「不使用」选项。</summary>
    public const string NoAnimeLoraOption = "（不使用 LoRA）";

    /// <summary>动漫转真人 LoRA 下拉选项（首项为不使用）。</summary>
    public ObservableCollection<string> AnimeLoraOptions { get; } = new();

    private string _animeLoraModel = string.Empty;
    /// <summary>是否已自动选过默认的动漫转真人 LoRA，或用户已手动改过选择（此后不再自动替换）。</summary>
    private bool _animeLoraAutoPickDone;

    /// <summary>用户选择的动漫转真人 LoRA 文件名；为空表示不加载 LoRA。</summary>
    public string AnimeLoraModel => _animeLoraModel;

    /// <summary>下拉框绑定值：空值显示为「不使用 LoRA」。</summary>
    public string AnimeLoraChoice
    {
        get => string.IsNullOrWhiteSpace(_animeLoraModel) ? NoAnimeLoraOption : _animeLoraModel;
        set
        {
            if (value is null) return;
            _animeLoraAutoPickDone = true;
            var model = value == NoAnimeLoraOption ? string.Empty : value;
            if (_animeLoraModel == model) return;
            _animeLoraModel = model;
            OnPropertyChanged();
            OnPropertyChanged(nameof(AnimeLoraModel));
            OnPropertyChanged(nameof(AnimeLoraHint));
            ScheduleSave();
        }
    }

    public string AnimeLoraHint => string.IsNullOrWhiteSpace(_animeLoraModel)
        ? "未选择时不会加载风格 LoRA；建议选择 Moss-漫转真real2anime 或 anireal_moss_lora_v1"
        : $"将加载风格 LoRA：{Path.GetFileName(_animeLoraModel)}";

    // ===== 动漫转真人：4 步加速 LoRA 与二段高清精修 =====
    /// <summary>本地已安装的 MOSS 4 步加速 LoRA 默认文件名。</summary>
    public const string DefaultAnimeAccelLora = "moss_image_sft_4step_v2.0.safetensors";
    public const string NoAnimeAccelOption = "（不使用加速 LoRA）";

    public ObservableCollection<string> AnimeAccelOptions { get; } = new();
    private string _animeAccelModel = DefaultAnimeAccelLora;
    public string AnimeAccelModel => _animeAccelModel;
    public string AnimeAccelChoice
    {
        get => string.IsNullOrWhiteSpace(_animeAccelModel) ? NoAnimeAccelOption : _animeAccelModel;
        set
        {
            if (value is null) return;
            var model = value == NoAnimeAccelOption ? string.Empty : value;
            if (_animeAccelModel == model) return;
            _animeAccelModel = model;
            OnPropertyChanged();
            OnPropertyChanged(nameof(AnimeAccelModel));
            OnPropertyChanged(nameof(AnimeAccelHint));
            OnPropertyChanged(nameof(AnimeQualityHint));
            ScheduleSave();
        }
    }
    public string AnimeAccelHint => string.IsNullOrWhiteSpace(_animeAccelModel)
        ? "不使用加速 LoRA：采样走 er_sde，建议 25 步 / CFG 2.5（质量更高但更慢）"
        : $"将串联加速 LoRA：{Path.GetFileName(_animeAccelModel)}；采样自动切为 euler/simple";

    private double _animeAccelStrength = 1.0;
    public double AnimeAccelStrength
    {
        get => _animeAccelStrength;
        set => SetProperty(ref _animeAccelStrength, Math.Round(Math.Clamp(value, 0.0, 2.0), 2));
    }

    private bool _animeEnableSharpen = true;
    /// <summary>放大后是否做轻度锐化，补偿 Lanczos 放大与 VAE 解码后的边缘发软。</summary>
    public bool AnimeEnableSharpen
    {
        get => _animeEnableSharpen;
        set
        {
            if (SetProperty(ref _animeEnableSharpen, value))
            {
                OnPropertyChanged(nameof(AnimeQualityHint));
                ScheduleSave();
            }
        }
    }

    private double _animeSharpenAlpha = 0.6;
    public double AnimeSharpenAlpha
    {
        get => _animeSharpenAlpha;
        set
        {
            if (SetProperty(ref _animeSharpenAlpha, Math.Round(Math.Clamp(value, 0.0, 1.5), 2)))
                OnPropertyChanged(nameof(AnimeQualityHint));
        }
    }

    public string AnimeQualityHint
    {
        get
        {
            var accel = IsAccelLoraActive;
            var (w, h) = AnimeSize.ResolveSize();
            var large = w * h > 1024L * 1024L;
            var stepsText = accel
                ? (large ? "建议 6–8 步 / CFG 1（当前超过 1024²）" : "建议 4 步 / CFG 1；高步数会过熟发糊")
                : "建议 25–50 步 / CFG 2.5–3（er_sde）";
            var hiresText = EnableHiresFix
                ? $"二次采样已开启（{Math.Round(HiresSteps):0} 步，重绘 {HiresDenoise:0.00}，放大 {HiresScale:0.00}×"
                  + (AnimeEnableSharpen && AnimeSharpenAlpha > 0.01 ? $" + 轻度锐化 {AnimeSharpenAlpha:0.00}" : "")
                  + "）"
                : "二次采样已关闭：仅 Lanczos 放大";
            return $"{stepsText}；{hiresText}";
        }
    }

    // ===== 深度 / 边缘控制生图参数 =====
    private bool _isDepthControl = true;
    public bool IsDepthControl
    {
        get => _isDepthControl;
        set
        {
            if (!SetProperty(ref _isDepthControl, value)) return;
            OnPropertyChanged(nameof(IsEdgeControl));
            OnPropertyChanged(nameof(ControlModeHint));
        }
    }
    public bool IsEdgeControl
    {
        get => !_isDepthControl;
        set { if (value) IsDepthControl = false; }
    }
    public string ControlModeHint => _isDepthControl
        ? "上传原图，自动生成深度图"
        : "上传原图，自动提取边缘线稿";

    /// <summary>MOSS 深度/色彩控制 LoRA 的默认文件名。</summary>
    public const string DepthControlLoraName = "moss_image_color_depth_control.safetensors";

    private string _depthControlLoraModel = DepthControlLoraName;
    /// <summary>深度控制 LoRA：可从已安装 LoRA 列表中选择，生成时加载到 UNet 上。</summary>
    public string DepthControlLoraModel
    {
        get => _depthControlLoraModel;
        set
        {
            var v = value ?? string.Empty;
            if (!SetProperty(ref _depthControlLoraModel, v)) return;
            RefreshDepthControlLoraState();
        }
    }

    private bool _depthControlLoraAvailable;
    /// <summary>当前选择的深度控制 LoRA 是否存在于本地 ComfyUI LoRA 列表。</summary>
    public bool DepthControlLoraAvailable
    {
        get => _depthControlLoraAvailable;
        private set
        {
            if (SetProperty(ref _depthControlLoraAvailable, value))
                OnPropertyChanged(nameof(DepthControlLoraHint));
        }
    }

    public string DepthControlLoraHint
    {
        get
        {
            if (string.IsNullOrWhiteSpace(DepthControlLoraModel))
                return "请选择控制 LoRA";
            return _depthControlLoraAvailable
                ? "已就绪，生成时自动加载"
                : "未找到该 LoRA，请重新选择或安装到 ComfyUI/models/loras";
        }
    }

    private void RefreshDepthControlLoraState()
    {
        DepthControlLoraAvailable = !string.IsNullOrWhiteSpace(_depthControlLoraModel)
            && LoraOptions.Contains(_depthControlLoraModel, StringComparer.OrdinalIgnoreCase);
        OnPropertyChanged(nameof(DepthControlLoraHint));
    }

    // ===== 结构控制中间图（深度图 / Canny 边缘图）：生成时由后端一并输出，展示在左侧参数区 =====
    private const string ControlPreviewPrefix = "moss_control_preview";
    private BitmapImage? _controlPreviewImage;
    private byte[]? _controlPreviewBytes;
    private string _controlPreviewLabel = "深度图";
    private bool _activeControlEdge;

    public BitmapImage? ControlPreviewImage
    {
        get => _controlPreviewImage;
        private set
        {
            if (!SetProperty(ref _controlPreviewImage, value)) return;
            OnPropertyChanged(nameof(HasControlPreviewImage));
            OnPropertyChanged(nameof(ControlPreviewInfo));
            (OpenControlPreviewCommand as RelayCommand)?.RaiseCanExecuteChanged();
            (SaveControlPreviewCommand as RelayCommand)?.RaiseCanExecuteChanged();
        }
    }
    public bool HasControlPreviewImage => _controlPreviewImage is not null;
    public string ControlPreviewInfo => _controlPreviewImage is null
        ? string.Empty
        : $"{_controlPreviewImage.PixelWidth} × {_controlPreviewImage.PixelHeight} px";

    public string ControlPreviewLabel
    {
        get => _controlPreviewLabel;
        private set
        {
            if (SetProperty(ref _controlPreviewLabel, value))
                OnPropertyChanged(nameof(ControlPreviewTitle));
        }
    }
    public string ControlPreviewTitle => $"中间结果 · {ControlPreviewLabel}";

    private string _controlPrompt = "写实摄影，自然光影，高质量细节";
    public string ControlPrompt
    {
        get => _controlPrompt;
        set
        {
            if (SetProperty(ref _controlPrompt, value ?? string.Empty))
                OnPropertyChanged(nameof(ControlPromptCount));
        }
    }
    public string ControlPromptCount => $"{_controlPrompt.Length}/4000";

    private string _controlNegativePrompt = "低质量，模糊，畸形，水印，文字";
    public string ControlNegativePrompt
    {
        get => _controlNegativePrompt;
        set
        {
            if (SetProperty(ref _controlNegativePrompt, value ?? string.Empty))
                OnPropertyChanged(nameof(ControlNegativePromptCount));
        }
    }
    public string ControlNegativePromptCount => $"{_controlNegativePrompt.Length}/4000";

    private double _controlStrength = 1.0;
    public double ControlStrength
    {
        get => _controlStrength;
        set => SetProperty(ref _controlStrength, Math.Round(Math.Clamp(value, 0.0, 10.0), 2));
    }

    private double _controlStart = 0.0;
    public double ControlStart
    {
        get => _controlStart;
        set => SetProperty(ref _controlStart, Math.Round(Math.Clamp(value, 0.0, 1.0), 3));
    }

    private double _controlEnd = 1.0;
    public double ControlEnd
    {
        get => _controlEnd;
        set => SetProperty(ref _controlEnd, Math.Round(Math.Clamp(value, 0.0, 1.0), 3));
    }

    /// <summary>结构控制：输入缩放（0–1）与输出尺寸（按比例+分辨率或指定宽高）。</summary>
    public ImageSizeOptions ControlSize { get; }

    private double _controlSteps = 25;
    public double ControlSteps
    {
        get => _controlSteps;
        set => SetProperty(ref _controlSteps, value);
    }

    private double _controlCfg = 2.5;
    public double ControlCfg
    {
        get => _controlCfg;
        set => SetProperty(ref _controlCfg, value);
    }

    private double _edgeLowThreshold = 0.1;
    public double EdgeLowThreshold
    {
        get => _edgeLowThreshold;
        set => SetProperty(ref _edgeLowThreshold, Math.Round(Math.Clamp(value, 0.01, 0.99), 2));
    }

    private double _edgeHighThreshold = 0.3;
    public double EdgeHighThreshold
    {
        get => _edgeHighThreshold;
        set => SetProperty(ref _edgeHighThreshold, Math.Round(Math.Clamp(value, 0.01, 0.99), 2));
    }

    // ===== UI 状态 =====
    private bool _showAdvanced;
    public bool ShowAdvanced
    {
        get => _showAdvanced;
        set => SetProperty(ref _showAdvanced, value);
    }

    private bool _isModelsExpanded = true;

    /// <summary>模型选择区是否展开（选好模型后可以折叠起来）。</summary>
    public bool IsModelsExpanded
    {
        get => _isModelsExpanded;
        set => SetProperty(ref _isModelsExpanded, value);
    }

    /// <summary>折叠时显示的模型摘要（当前 UNet 文件名，省略扩展名以便完整显示）。</summary>
    public string ModelSummary
    {
        get
        {
            if (string.IsNullOrWhiteSpace(UnetModel)) return "未选择模型";
            return Path.GetFileNameWithoutExtension(UnetModel);
        }
    }

    /// <summary>是否已选择 UNet 模型（供模型摘要徽标切换状态色）。</summary>
    public bool HasUnetModel => !string.IsNullOrWhiteSpace(UnetModel);

    private string _modelDirectoryHint = string.Empty;
    public string ModelDirectoryHint
    {
        get => _modelDirectoryHint;
        private set => SetProperty(ref _modelDirectoryHint, value);
    }

    private double _progress;
    public double Progress
    {
        get => _progress;
        set
        {
            if (SetProperty(ref _progress, value))
                AnimateProgress(value);
        }
    }

    private double _displayProgress;
    /// <summary>界面实际显示的进度：跟随 Progress 做带轻微过冲的弹簧动画。</summary>
    public double DisplayProgress
    {
        get => _displayProgress;
        private set => SetProperty(ref _displayProgress, value);
    }

    private DispatcherTimer? _progressTimer;
    private double _progressVelocity;
    private double _progressTarget;

    /// <summary>步骤条回弹：进度变化时用弹簧逐步追上目标值，而不是瞬间跳变。</summary>
    private void AnimateProgress(double target)
    {
        var dispatcher = Application.Current?.Dispatcher;
        if (dispatcher is null) return;
        if (!dispatcher.CheckAccess())
        {
            dispatcher.BeginInvoke(new Action(() => AnimateProgress(target)));
            return;
        }

        _progressTarget = target;
        if (target <= 0.01)
        {
            _progressTimer?.Stop();
            _progressVelocity = 0;
            DisplayProgress = 0;
            return;
        }

        if (_progressTimer is null)
        {
            _progressTimer = new DispatcherTimer(DispatcherPriority.Render) { Interval = TimeSpan.FromMilliseconds(16) };
            _progressTimer.Tick += OnProgressTick;
        }
        _progressTimer.Start();
    }

    private void OnProgressTick(object? sender, EventArgs e)
    {
        const double dt = 0.016;
        const double stiffness = 170;
        const double damping = 16;

        var x = DisplayProgress;
        var v = _progressVelocity;
        var a = (_progressTarget - x) * stiffness - v * damping;
        v += a * dt;
        x += v * dt;

        if (Math.Abs(_progressTarget - x) < 0.05 && Math.Abs(v) < 0.5)
        {
            _progressVelocity = 0;
            DisplayProgress = _progressTarget;
            _progressTimer?.Stop();
            return;
        }

        _progressVelocity = v;
        DisplayProgress = Math.Clamp(x, 0, 100);
    }

    private bool _isGenerating;
    public bool IsGenerating
    {
        get => _isGenerating;
        set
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
            (GenerateCommand as RelayCommand)?.RaiseCanExecuteChanged();
            (SelectRecentCommand as RelayCommand)?.RaiseCanExecuteChanged();
            (OpenImageViewerCommand as RelayCommand)?.RaiseCanExecuteChanged();
            (OpenFirstPassViewerCommand as RelayCommand)?.RaiseCanExecuteChanged();
            (CompareCommand as RelayCommand)?.RaiseCanExecuteChanged();
            (CancelGenerateCommand as RelayCommand)?.RaiseCanExecuteChanged();
        }
    }

    private BitmapImage? _resultImage;
    public BitmapImage? ResultImage
    {
        get => _resultImage;
        set
        {
            if (!SetProperty(ref _resultImage, value)) return;
            if (!CanCompare && IsCompareMode) IsCompareMode = false;
            if (ResultImage is null && IsShowingFirstPass) IsShowingFirstPass = false;
            OnPropertyChanged(nameof(DisplayImage));
            OnPropertyChanged(nameof(HasResult));
            OnPropertyChanged(nameof(IsResultVisible));
            OnPropertyChanged(nameof(IsStageEmpty));
            OnPropertyChanged(nameof(ResultImageSizeText));
            OnPropertyChanged(nameof(CanCompare));
            (OpenImageViewerCommand as RelayCommand)?.RaiseCanExecuteChanged();
            (CompareCommand as RelayCommand)?.RaiseCanExecuteChanged();
        }
    }
    public bool HasResult => ResultImage is not null;

    private BitmapImage? _firstPassImage;
    /// <summary>二次采样首遍的原始采样图（二采开启且输出首遍图时才有）。</summary>
    public BitmapImage? FirstPassImage
    {
        get => _firstPassImage;
        set
        {
            if (!SetProperty(ref _firstPassImage, value)) return;
            if (!CanCompare && IsCompareMode) IsCompareMode = false;
            if (FirstPassImage is null && IsShowingFirstPass) IsShowingFirstPass = false;
            OnPropertyChanged(nameof(DisplayImage));
            OnPropertyChanged(nameof(ResultImageSizeText));
            OnPropertyChanged(nameof(HasFirstPassImage));
            OnPropertyChanged(nameof(CanCompare));
            (OpenFirstPassViewerCommand as RelayCommand)?.RaiseCanExecuteChanged();
            (CompareCommand as RelayCommand)?.RaiseCanExecuteChanged();
        }
    }
    public bool HasFirstPassImage => FirstPassImage is not null;

    /// <summary>首遍图与二采图同时存在时可以进行滑动对比。</summary>
    public bool CanCompare => FirstPassImage is not null && ResultImage is not null;

    private bool _isCompareMode;
    /// <summary>是否在结果舞台内原地滑动对比（右上角对比按钮 toggle）。没有两图时强制关闭。</summary>
    public bool IsCompareMode
    {
        get => _isCompareMode;
        set
        {
            var next = value && CanCompare;
            if (!SetProperty(ref _isCompareMode, next)) return;
            OnPropertyChanged(nameof(ResultImageSizeText));
        }
    }

    private bool _isShowingFirstPass;
    /// <summary>舞台是否单独显示一次采样图（false 时显示二次采样图 / 唯一结果图）。</summary>
    public bool IsShowingFirstPass
    {
        get => _isShowingFirstPass;
        set
        {
            var next = value && FirstPassImage is not null;
            if (!SetProperty(ref _isShowingFirstPass, next)) return;
            if (next && IsCompareMode) IsCompareMode = false;
            OnPropertyChanged(nameof(DisplayImage));
            OnPropertyChanged(nameof(ResultImageSizeText));
        }
    }

    /// <summary>舞台当前显示的主图：单独查看一次采样图时为一次图，否则为二次采样图 / 唯一结果图。</summary>
    public BitmapImage? DisplayImage => IsShowingFirstPass && FirstPassImage is not null ? FirstPassImage : ResultImage;

    /// <summary>结果图像的像素尺寸文案（如 1056 × 1408 px）。对比模式下同时显示两图尺寸。</summary>
    public string ResultImageSizeText
    {
        get
        {
            var firstLabel = _selectedFirstPassLabel;
            var secondLabel = _selectedSecondPassLabel;
            if (IsShowingFirstPass && FirstPassImage is not null)
                return $"{firstLabel} {FirstPassImage.PixelWidth} × {FirstPassImage.PixelHeight} px";
            if (ResultImage is null) return string.Empty;
            var result = $"{ResultImage.PixelWidth} × {ResultImage.PixelHeight} px";
            if (IsCompareMode && FirstPassImage is not null)
                return $"{firstLabel} {FirstPassImage.PixelWidth}×{FirstPassImage.PixelHeight} · {secondLabel} {result}";
            return FirstPassImage is not null ? $"{secondLabel} {result}" : result;
        }
    }

    /// <summary>新一轮生成期间隐藏旧结果，只展示实时预览，避免旧图与新图叠加。</summary>
    public bool IsResultVisible => ResultImage is not null && !IsGenerating;

    /// <summary>画布是否为空（既没有结果图，也没有实时预览；生成过程中不显示空状态）。</summary>
    public bool IsStageEmpty => !IsGenerating && ResultImage is null && LivePreviewImage is null;

    private string _statusMessage = "就绪";
    public string StatusMessage
    {
        get => _statusMessage;
        set => SetProperty(ref _statusMessage, value);
    }

    private MossThumbViewModel? _selectedRecent;
    private string _selectedFirstPassLabel = "一次";
    private string _selectedSecondPassLabel = "二次";
    private string _selectedFirstPassTitle = "一次采样图";
    public string FirstPassLabel { get => _selectedFirstPassLabel; private set => SetProperty(ref _selectedFirstPassLabel, value); }
    public string SecondPassLabel { get => _selectedSecondPassLabel; private set => SetProperty(ref _selectedSecondPassLabel, value); }
    public MossThumbViewModel? SelectedRecent
    {
        get => _selectedRecent;
        set
        {
            if (!SetProperty(ref _selectedRecent, value)) return;
            foreach (var t in RecentImages) t.IsSelected = ReferenceEquals(t, value);
            if (value is null) return;

            FirstPassLabel = value.FirstPassLabel;
            SecondPassLabel = value.SecondPassLabel;
            _selectedFirstPassTitle = value.FirstPassTitle;
            ResultImage = value.Image;
            // 二次采样复合图 / 选框画布对比图点击后直接进入对比；
            // 图生图 / 结构控制结果保留「原图 / 结果」对比按钮，由用户主动点击进入对比。
            FirstPassImage = value.FirstPassImage;
            IsShowingFirstPass = false;
            IsCompareMode = value.FirstPassImage is not null && !value.FirstPassIsOriginal;
            OnPropertyChanged(nameof(ResultImageSizeText));
        }
    }

    /// <summary>在舞台单独查看该缩略图的一次采样图。</summary>
    public void ShowFirstPass(MossThumbViewModel thumb)
    {
        if (thumb.FirstPassImage is null || IsGenerating) return;
        if (!ReferenceEquals(SelectedRecent, thumb)) SelectedRecent = thumb;
        IsCompareMode = false;
        IsShowingFirstPass = true;
    }

    /// <summary>在舞台单独查看该缩略图的二次采样图（或唯一结果图）。</summary>
    public void ShowSecondPass(MossThumbViewModel thumb)
    {
        if (IsGenerating) return;
        if (!ReferenceEquals(SelectedRecent, thumb)) SelectedRecent = thumb;
        IsShowingFirstPass = false;
        IsCompareMode = false;
    }

    public ICommand GenerateCommand { get; }
    public ICommand CancelGenerateCommand { get; }
    public ICommand RandomSeedCommand => SeedOptions.RandomSeedCommand;
    public ICommand SelectRecentCommand { get; }
    public ICommand SetSeedModeCommand => SeedOptions.SetSeedModeCommand;
    public ICommand ApplyRecentSeedCommand => SeedOptions.ApplyRecentSeedCommand;
    public ICommand OpenPromptEditorCommand { get; }
    public ICommand OpenNegativePromptEditorCommand { get; }
    public ICommand OpenSystemPromptEditorCommand { get; }
    public ICommand OpenAnimePromptEditorCommand { get; }
    public ICommand OpenAnimeNegativePromptEditorCommand { get; }
    public ICommand OpenControlPromptEditorCommand { get; }
    public ICommand OpenControlNegativePromptEditorCommand { get; }
    public ICommand OpenImageViewerCommand { get; }
    public ICommand OpenFirstPassViewerCommand { get; }
    public ICommand OpenControlPreviewCommand { get; }
    public ICommand SaveControlPreviewCommand { get; }
    public ICommand OpenReferenceImageCommand { get; }
    public ICommand CompareCommand { get; }
    public ICommand AddLoraCommand { get; }
    public ICommand RemoveLoraCommand { get; }

    public MossViewModel(IPluginContext context, WorkflowTemplate template, WorkflowTemplate i2iTemplate,
        WorkflowTemplate i2iTiledTemplate, WorkflowTemplate animeTemplate, WorkflowTemplate depthTemplate,
        WorkflowTemplate edgeTemplate)
    {
        _context = context;
        _template = template;
        _i2iTemplate = i2iTemplate;
        _i2iTiledTemplate = i2iTiledTemplate;
        _animeTemplate = animeTemplate;
        _depthTemplate = depthTemplate;
        _edgeTemplate = edgeTemplate;
        _parametersPath = Path.Combine(context.PluginDataDirectory, "parameters.json");
        SeedOptions = new SeedOptions(context.PluginDataDirectory, defaultSeed: 0);
        SeedOptions.PropertyChanged += (_, e) => OnPropertyChanged(e.PropertyName);
        _saveTimer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(350) };
        _saveTimer.Tick += (_, _) =>
        {
            _saveTimer.Stop();
            SaveParameters();
        };

        // 图像输入模式的尺寸选项（需在加载参数前创建）
        I2ISize = new ImageSizeOptions(true, ImageSizeOptions.SourceAspectRatio, 1.0);
        AnimeSize = new ImageSizeOptions(true, ImageSizeOptions.SourceAspectRatio, 1.4);
        ControlSize = new ImageSizeOptions(true, ImageSizeOptions.SourceAspectRatio, 1.0);
        LayoutSize = new ImageSizeOptions(false, "1:1", 1.0, showInputScale: false);
        I2ISize.PropertyChanged += OnSizeOptionsChanged;
        AnimeSize.PropertyChanged += OnSizeOptionsChanged;
        ControlSize.PropertyChanged += OnSizeOptionsChanged;
        LayoutSize.PropertyChanged += OnSizeOptionsChanged;
        Layout = new LayoutEditorViewModel();
        Layout.SetSummaryProvider(() => Prompt);
        Layout.LayoutChanged += OnLayoutChanged;
        AnimeLoraOptions.Add(NoAnimeLoraOption);
        AnimeAccelOptions.Add(NoAnimeAccelOption);
        AnimeAccelOptions.Add(DefaultAnimeAccelLora);

        LoadDefaultsFromWorkflow();
        LoadParameters();
        UpdateAnimeMemoryHint();
        UpdateControlMemoryHint();
        Layout.RefreshJson();

        _jobRunner = new QueuedJobRunner(context.Queue, context.PluginId, "\uE790", () => IsGenerating, CancelGenerateAsync);
        GenerateCommand = new RelayCommand(_ => _ = EnqueueGenerateAsync(), _ => true);
        CancelGenerateCommand = new RelayCommand(_ => _ = CancelGenerateAsync(), _ => IsGenerating);
        SelectRecentCommand = new RelayCommand(o =>
        {
            if (o is not MossThumbViewModel thumb) return;
            if (IsGenerating)
            {
                // 生成期间主画布被实时预览占用，直接弹出大图查看，不必等生成结束
                Views.ImageViewerWindow.Show(Application.Current?.MainWindow, thumb.Image);
                return;
            }
            SelectedRecent = thumb;
        });
        OpenPromptEditorCommand = new RelayCommand(_ => OpenPromptEditor());
        OpenNegativePromptEditorCommand = new RelayCommand(_ => OpenNegativePromptEditor());
        OpenSystemPromptEditorCommand = new RelayCommand(_ => OpenSystemPromptEditor());
        OpenAnimePromptEditorCommand = new RelayCommand(_ => OpenAnimePromptEditor());
        OpenAnimeNegativePromptEditorCommand = new RelayCommand(_ => OpenAnimeNegativePromptEditor());
        OpenControlPromptEditorCommand = new RelayCommand(_ => OpenControlPromptEditor());
        OpenControlNegativePromptEditorCommand = new RelayCommand(_ => OpenControlNegativePromptEditor());
        OpenImageViewerCommand = new RelayCommand(_ => OpenImageViewer(), _ => ResultImage is not null && !IsGenerating);
        OpenFirstPassViewerCommand = new RelayCommand(_ => OpenFirstPassViewer(), _ => FirstPassImage is not null && !IsGenerating);
        OpenControlPreviewCommand = new RelayCommand(_ => OpenControlPreview(), _ => ControlPreviewImage is not null);
        SaveControlPreviewCommand = new RelayCommand(_ => SaveControlPreview(), _ => _controlPreviewBytes is not null);
        OpenReferenceImageCommand = new RelayCommand(_ => OpenReferenceImage(), _ => I2ISourceImage is not null);
        CompareCommand = new RelayCommand(_ => ToggleCompare(), _ => CanCompare && !IsGenerating);
        AddLoraCommand = new RelayCommand(_ => AddLoraEntry());
        RemoveLoraCommand = new RelayCommand(o =>
        {
            if (o is LoraEntryViewModel entry) RemoveLoraEntry(entry);
        });

        foreach (var entry in LoraEntries) entry.PropertyChanged += OnLoraEntryPropertyChanged;
        LoraEntries.CollectionChanged += OnLoraEntriesChanged;
        PropertyChanged += OnViewModelPropertyChanged;

        context.WorkflowParameters.RegisterResetHandler(context.PluginId, ResetToDefaults);

        context.ComfyClient.ProgressChanged += OnProgress;
        context.ComfyClient.GenerationCompleted += OnCompleted;
        context.ComfyClient.ErrorOccurred += OnError;
        context.ComfyClient.PreviewFrameReceived += OnPreviewFrame;
        context.Settings.SettingsChanged += OnSettingsChanged;
    }

    /// <summary>弹出大窗口编辑提示词。</summary>
    private void OpenPromptEditor()
    {
        var owner = Application.Current?.MainWindow;
        var text = Views.PromptEditorWindow.Show(owner, Prompt, "编辑提示词", "应用提示词");
        if (text is not null) Prompt = text;
    }

    /// <summary>弹出大窗口编辑负面提示词。</summary>
    private void OpenNegativePromptEditor()
    {
        var owner = Application.Current?.MainWindow;
        var text = Views.PromptEditorWindow.Show(owner, NegativePrompt, "编辑负面提示词", "应用负面提示词");
        if (text is not null) NegativePrompt = text;
    }

    /// <summary>弹出大窗口编辑系统提示词。</summary>
    private void OpenSystemPromptEditor()
    {
        var owner = Application.Current?.MainWindow;
        var text = Views.PromptEditorWindow.Show(owner, SystemPrompt, "编辑系统提示词", "应用系统提示词");
        if (text is not null) SystemPrompt = text;
    }

    private void OpenAnimePromptEditor()
    {
        var owner = Application.Current?.MainWindow;
        var text = Views.PromptEditorWindow.Show(owner, AnimePrompt, "编辑动漫转真人提示词", "应用提示词");
        if (text is not null) AnimePrompt = text;
    }

    private void OpenAnimeNegativePromptEditor()
    {
        var owner = Application.Current?.MainWindow;
        var text = Views.PromptEditorWindow.Show(owner, AnimeNegativePrompt, "编辑动漫转真人负面提示词", "应用负面提示词");
        if (text is not null) AnimeNegativePrompt = text;
    }

    private void OpenControlPromptEditor()
    {
        var owner = Application.Current?.MainWindow;
        var text = Views.PromptEditorWindow.Show(owner, ControlPrompt, "编辑控制生图提示词", "应用提示词");
        if (text is not null) ControlPrompt = text;
    }

    private void OpenControlNegativePromptEditor()
    {
        var owner = Application.Current?.MainWindow;
        var text = Views.PromptEditorWindow.Show(owner, ControlNegativePrompt, "编辑控制生图负面提示词", "应用负面提示词");
        if (text is not null) ControlNegativePrompt = text;
    }

    /// <summary>弹出大窗口查看结果图（支持滚轮缩放）。</summary>
    private void OpenImageViewer()
    {
        var owner = Application.Current?.MainWindow;
        if (IsShowingFirstPass && FirstPassImage is not null)
        {
            Views.ImageViewerWindow.Show(owner, FirstPassImage, _selectedFirstPassTitle);
            return;
        }
        if (ResultImage is null) return;
        Views.ImageViewerWindow.Show(owner, ResultImage);
    }

    private void OpenFirstPassViewer()
    {
        if (FirstPassImage is null) return;
        var owner = Application.Current?.MainWindow;
        Views.ImageViewerWindow.Show(owner, FirstPassImage, _selectedFirstPassTitle);
    }

    /// <summary>打开结构控制中间图（深度图 / Canny 边缘图）的全屏查看器。</summary>
    private void OpenControlPreview()
    {
        if (ControlPreviewImage is null) return;
        Views.ImageViewerWindow.Show(Application.Current?.MainWindow, ControlPreviewImage, ControlPreviewTitle);
    }

    /// <summary>点击输入图片时打开大图查看器（图生图参考图 / 动漫原图 / 控制输入图共用）。</summary>
    private void OpenReferenceImage()
    {
        if (I2ISourceImage is null) return;
        var title = _workMode switch
        {
            "anime" => "动漫原图",
            "control" => "输入图像",
            _ => "参考图"
        };
        Views.ImageViewerWindow.Show(Application.Current?.MainWindow, I2ISourceImage, title);
    }

    /// <summary>把结构控制中间图另存到磁盘。</summary>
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

    /// <summary>右上角对比按钮：在结果舞台内原地切换对比模式，再次点击取消。</summary>
    private void ToggleCompare()
    {
        if (!CanCompare || IsGenerating) return;
        if (IsShowingFirstPass)
        {
            // 从“只看一次图”切到对比：恢复二次图作底，再开启对比
            IsShowingFirstPass = false;
            IsCompareMode = true;
            return;
        }
        IsCompareMode = !IsCompareMode;
    }

    /// <summary>终止当前生成：调用后端 /interrupt，随后由 execution_interrupted 事件回到就绪态。</summary>
    private async Task CancelGenerateAsync()
    {
        if (!IsGenerating) return;
        _cancelRequested = true;
        OnUi(() => StatusMessage = "正在终止…");
        try
        {
            await _context.ComfyClient.InterruptAsync();
            // 后端中断会推送 execution_interrupted → OnCompleted 走失败分支复位；
            // Mock 后端无此事件，这里主动复位，保证界面一定会回到就绪态。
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

    /// <summary>新增一条 LoRA 设置，默认选中第一个可用 LoRA、强度 1.0。</summary>
    private void AddLoraEntry()
    {
        // 默认选一个尚未使用的 LoRA，避免重复叠加同一个
        var used = new HashSet<string>(LoraEntries.Select(e => e.LoraName), StringComparer.OrdinalIgnoreCase);
        var candidate = LoraOptions.FirstOrDefault(x => !used.Contains(x))
                        ?? LoraOptions.FirstOrDefault()
                        ?? string.Empty;
        LoraEntries.Add(new LoraEntryViewModel(candidate, 1.0));
        OnPropertyChanged(nameof(LoraCountText));
    }

    private void RemoveLoraEntry(LoraEntryViewModel entry)
    {
        if (!LoraEntries.Remove(entry)) return;
        OnPropertyChanged(nameof(LoraCountText));
    }

    /// <summary>从工作流模板读取各参数的初始值，保证界面与工作流一致。</summary>
    private void LoadDefaultsFromWorkflow()
    {
        Prompt = ReadString("18:17", "value", Prompt);
        NegativePrompt = ReadString("18:5", "text", NegativePrompt);
        AspectRatio = ReadString("19", "aspect_ratio", AspectRatio);
        Megapixels = ReadDouble("19", "megapixels", Megapixels);
        Steps = ReadDouble("18:7", "steps", Steps);
        Cfg = ReadDouble("18:7", "cfg", Cfg);
        Sampler = ReadString("18:7", "sampler_name", Sampler);
        Scheduler = ReadString("18:7", "scheduler", Scheduler);
        Seed = ReadLong("18:7", "seed", Seed);
        Denoise = ReadDouble("18:7", "denoise", Denoise);
        UnetModel = ReadString("18:1", "unet_name", UnetModel);
        _defaultUnet = UnetModel;
        WeightDtype = ReadString("18:1", "weight_dtype", WeightDtype);
        ClipModel = ReadString("18:2", "clip_name", ClipModel);
        VaeModel = ReadString("18:3", "vae_name", VaeModel);
        BatchSize = ReadDouble("18:6", "batch_size", BatchSize);
        SkipSingleLayers = ReadString("18:15", "single_layers", SkipSingleLayers);
        SkipStartPercent = ReadDouble("18:15", "start_percent", SkipStartPercent);
        SkipEndPercent = ReadDouble("18:15", "end_percent", SkipEndPercent);
        EnablePromptExpansion = ReadBool("18:16", "switch", EnablePromptExpansion);
        EnableSkipGuidance = ReadBool("18:24", "switch", EnableSkipGuidance);
        LlmTemperature = ReadDouble("18:27", "sampling_mode.temperature", LlmTemperature);
        LlmThinking = ReadBool("18:27", "thinking", LlmThinking);
        SystemPrompt = ReadString("18:14", "value", SystemPrompt);
        FilenamePrefix = ReadString("9", "filename_prefix", FilenamePrefix);

        // 图生图默认重绘幅度同样从工作流模板读取
        I2IDenoise = ReadDouble(_i2iTemplate, "18:7", "denoise", I2IDenoise);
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

    /// <summary>从后端 object_info 读取静态下拉选项（采样器/调度器/比例/精度），读不到时用内置兜底。</summary>
    private void RefreshStaticOptions()
    {
        var ratios = _objectInfo?.GetComboOptions("ResolutionSelector", "aspect_ratio");
        ApplyOptions(AspectRatioOptions, ratios, FallbackRatios, AspectRatio, v => AspectRatio = v);

        var samplers = _objectInfo?.GetComboOptions("KSampler", "sampler_name");
        ApplyOptions(SamplerOptions, samplers, FallbackSamplers, Sampler, v => Sampler = v);

        var schedulers = _objectInfo?.GetComboOptions("KSampler", "scheduler");
        ApplyOptions(SchedulerOptions, schedulers, FallbackSchedulers, Scheduler, v => Scheduler = v);

        var dtypes = _objectInfo?.GetComboOptions("UNETLoader", "weight_dtype");
        ApplyOptions(WeightDtypeOptions, dtypes, FallbackWeightDtypes, WeightDtype, v => WeightDtype = v);
    }

    /// <summary>扫描设置中的 models 目录刷新模型下拉；目录不可用时回退到后端 object_info 选项。</summary>
    private async Task RefreshModelsAsync()
    {
        var root = _context.Settings.Current.ModelsDirectory;

        var (unet, hiddenUnets) = await Task.Run(() =>
        {
            var all = ModelDirectoryScanner.Scan(root, "unet", "diffusion_models");
            var compatible = ModelDirectoryScanner.FilterCompatibleUnets(root, all, out var hidden);
            return (compatible, hidden);
        });
        var clip = await Task.Run(() => ModelDirectoryScanner.Scan(root, "clip", "text_encoders"));
        var vae = await Task.Run(() => ModelDirectoryScanner.Scan(root, "vae"));
        var loras = await Task.Run(() => ModelDirectoryScanner.Scan(root, "loras"));

        OnUi(() =>
        {
            ApplyOptions(UnetOptions, unet, _objectInfo?.GetComboOptions("UNETLoader", "unet_name"),
                UnetModel, v => UnetModel = v);
            ApplyOptions(ClipOptions, clip, _objectInfo?.GetComboOptions("CLIPLoader", "clip_name"),
                ClipModel, v => ClipModel = v);
            ApplyOptions(VaeOptions, vae, _objectInfo?.GetComboOptions("VAELoader", "vae_name"),
                VaeModel, v => VaeModel = v);

            RefreshLoraOptions(loras);

            var localCount = unet.Count + clip.Count + vae.Count;
            var hiddenHint = hiddenUnets > 0 ? $"（已隐藏 {hiddenUnets} 个与 MOSS 工作流不兼容的模型）" : string.Empty;
            ModelDirectoryHint = localCount > 0
                ? $"已从模型目录读取 {localCount} 个本地模型{hiddenHint}"
                : string.IsNullOrWhiteSpace(root)
                    ? "未设置模型目录，可在「设置」中选择 models 目录"
                    : "模型目录中未找到模型文件，已使用默认模型";
        });
    }

    /// <summary>合并本地 loras 目录与后端 object_info 的 LoRA 列表，并修正尚未选中文件的条目。</summary>
    private void RefreshLoraOptions(IReadOnlyList<string> localLoras)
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

        AddRange(localLoras);
        AddRange(_objectInfo?.GetComboOptions("LoraLoaderModelOnly", "lora_name"));
        // 保留用户已选但当前列表里没有的名称，避免下拉框显示空白
        foreach (var entry in LoraEntries)
            if (!string.IsNullOrWhiteSpace(entry.LoraName)) AddRange(new[] { entry.LoraName });
        if (!string.IsNullOrWhiteSpace(AccelLoraModel)) AddRange(new[] { AccelLoraModel });

        // 就地增删/移动，不能 Clear：清空会让绑定中的 ComboBox 把选中项回写为 null（setter 忽略 null 后属性值未变，
        // 不会再次通知界面），结果切换主题等触发模型列表刷新后，下拉框里的模型名称就消失了。
        var savedAccel = AccelLoraModel;
        var savedDepthControl = DepthControlLoraModel;
        var savedEntryNames = LoraEntries.Select(e => e.LoraName).ToList();

        SyncOptionsInPlace(LoraOptions, merged);
        if (string.IsNullOrWhiteSpace(savedDepthControl)) savedDepthControl = DepthControlLoraName;
        if (string.IsNullOrWhiteSpace(DepthControlLoraModel))
            DepthControlLoraModel = savedDepthControl;
        RefreshDepthControlLoraState();
        RefreshAnimeLoraOptions(merged);

        // 列表变化后强制通知一次，让 ComboBox 重新读取当前选中值
        OnPropertyChanged(nameof(AccelLoraModel));
        OnPropertyChanged(nameof(HasAccelLoraModel));
        if (!string.IsNullOrWhiteSpace(savedAccel) && string.IsNullOrWhiteSpace(AccelLoraModel))
            AccelLoraModel = savedAccel;

        if (LoraOptions.Count == 0) return;
        for (int i = 0; i < LoraEntries.Count; i++)
        {
            var entry = LoraEntries[i];
            if (string.IsNullOrWhiteSpace(entry.LoraName)
                && i < savedEntryNames.Count && !string.IsNullOrWhiteSpace(savedEntryNames[i]))
                entry.LoraName = savedEntryNames[i];

            if (string.IsNullOrWhiteSpace(entry.LoraName)
                || !LoraOptions.Contains(entry.LoraName, StringComparer.OrdinalIgnoreCase))
            {
                var match = LoraOptions.FirstOrDefault(x =>
                    string.Equals(x, entry.LoraName, StringComparison.OrdinalIgnoreCase));
                entry.LoraName = match ?? LoraOptions[0];
            }
        }
    }

    /// <summary>就地同步字符串选项集合（增删/移动），保留仍在列表中的现有项实例，避免清空导致 ComboBox 选中项丢失。</summary>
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

    /// <summary>刷新动漫转真人 LoRA 下拉选项：首项固定为「不使用」，保留用户当前选择（就地更新，避免清空导致选中项丢失）。</summary>
    private void RefreshAnimeLoraOptions(IReadOnlyList<string> merged)
    {
        if (!string.IsNullOrWhiteSpace(_animeLoraModel))
        {
            var match = merged.FirstOrDefault(x => string.Equals(x, _animeLoraModel, StringComparison.OrdinalIgnoreCase));
            if (match is not null) _animeLoraModel = match;
        }

        var desired = new List<string> { NoAnimeLoraOption };
        foreach (var item in merged)
            if (!desired.Contains(item, StringComparer.OrdinalIgnoreCase)) desired.Add(item);
        // 已选 LoRA 暂时不在列表中（例如尚未设置模型目录）：保留名称，避免选择被清空
        if (!string.IsNullOrWhiteSpace(_animeLoraModel) && !desired.Contains(_animeLoraModel, StringComparer.OrdinalIgnoreCase))
            desired.Add(_animeLoraModel);

        for (int i = AnimeLoraOptions.Count - 1; i >= 0; i--)
        {
            if (!desired.Contains(AnimeLoraOptions[i], StringComparer.Ordinal))
                AnimeLoraOptions.RemoveAt(i);
        }
        for (int i = 0; i < desired.Count; i++)
        {
            if (i < AnimeLoraOptions.Count && string.Equals(AnimeLoraOptions[i], desired[i], StringComparison.Ordinal))
                continue;
            var existing = -1;
            for (int j = i + 1; j < AnimeLoraOptions.Count; j++)
            {
                if (string.Equals(AnimeLoraOptions[j], desired[i], StringComparison.Ordinal))
                {
                    existing = j;
                    break;
                }
            }
            if (existing >= 0) AnimeLoraOptions.Move(existing, i);
            else AnimeLoraOptions.Insert(i, desired[i]);
        }

        // 首次可用时自动选中动漫转真人专用 LoRA（漫转真 / real2anime 等），用户手动改过选择后不再干预
        if (!_animeLoraAutoPickDone && string.IsNullOrWhiteSpace(_animeLoraModel))
        {
            var defaultLora = merged.FirstOrDefault(IsAnime2RealLoraName);
            if (defaultLora is not null)
            {
                _animeLoraAutoPickDone = true;
                _animeLoraModel = defaultLora;
                ScheduleSave();
            }
        }

        OnPropertyChanged(nameof(AnimeLoraChoice));
        OnPropertyChanged(nameof(AnimeLoraModel));
        OnPropertyChanged(nameof(AnimeLoraHint));

        // 加速 LoRA 列表与风格 LoRA 同源（均为本地 LoRA 文件），首项固定为「不使用加速 LoRA」
        if (!string.IsNullOrWhiteSpace(_animeAccelModel))
        {
            var match = merged.FirstOrDefault(x => string.Equals(x, _animeAccelModel, StringComparison.OrdinalIgnoreCase));
            if (match is not null) _animeAccelModel = match;
        }
        var accelDesired = new List<string> { NoAnimeAccelOption };
        foreach (var item in merged)
            if (!accelDesired.Contains(item, StringComparer.OrdinalIgnoreCase)) accelDesired.Add(item);
        if (!string.IsNullOrWhiteSpace(_animeAccelModel) && !accelDesired.Contains(_animeAccelModel, StringComparer.OrdinalIgnoreCase))
            accelDesired.Add(_animeAccelModel);

        for (int i = AnimeAccelOptions.Count - 1; i >= 0; i--)
            if (!accelDesired.Contains(AnimeAccelOptions[i], StringComparer.Ordinal)) AnimeAccelOptions.RemoveAt(i);
        for (int i = 0; i < accelDesired.Count; i++)
        {
            if (i < AnimeAccelOptions.Count && string.Equals(AnimeAccelOptions[i], accelDesired[i], StringComparison.Ordinal))
                continue;
            var existing = -1;
            for (int j = i + 1; j < AnimeAccelOptions.Count; j++)
                if (string.Equals(AnimeAccelOptions[j], accelDesired[i], StringComparison.Ordinal)) { existing = j; break; }
            if (existing >= 0) AnimeAccelOptions.Move(existing, i);
            else AnimeAccelOptions.Insert(i, accelDesired[i]);
        }
        OnPropertyChanged(nameof(AnimeAccelChoice));
        OnPropertyChanged(nameof(AnimeAccelModel));
        OnPropertyChanged(nameof(AnimeAccelHint));
    }

    private static bool IsAnime2RealLoraName(string name)
    {
        var file = Path.GetFileName(name);
        return file.Contains("漫转真", StringComparison.OrdinalIgnoreCase)
               || file.Contains("real2anime", StringComparison.OrdinalIgnoreCase)
               || file.Contains("anime2real", StringComparison.OrdinalIgnoreCase)
               || file.Contains("anireal", StringComparison.OrdinalIgnoreCase);
    }

    private void OnSettingsChanged(object? sender, EventArgs e)
    {
        OnPropertyChanged(nameof(ExportFirstPassImage));
        _ = RefreshModelsAsync();
    }

    /// <summary>优先使用 primary（模型目录扫描结果）；为空时回退到 secondary（后端选项）；最后确保当前值在列表中。</summary>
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

        // 就地更新选项，避免 Clear 让 ComboBox 把 SelectedItem 回写为 null 后显示空白
        SyncOptionsInPlace(target, merged);

        if (target.Count == 0) return;
        var match = target.FirstOrDefault(x => string.Equals(x, current, StringComparison.OrdinalIgnoreCase));
        setCurrent(match ?? target[0]);
    }

    private Dictionary<string, object?> CollectValues() => new()
    {
        ["prompt"] = Prompt,
        ["negative"] = NegativePrompt,
        ["aspect_ratio"] = AspectRatio,
        ["megapixels"] = Math.Round(Megapixels, 2),
        ["steps"] = (int)Math.Round(Steps),
        ["cfg"] = Cfg,
        ["sampler"] = Sampler,
        ["scheduler"] = Scheduler,
        ["seed"] = Seed,
        ["denoise"] = Denoise,
        ["unet"] = UnetModel,
        ["weight_dtype"] = WeightDtype,
        ["clip"] = ClipModel,
        ["vae"] = VaeModel,
        ["batch_size"] = (int)Math.Round(BatchSize),
        ["skip_single_layers"] = SkipSingleLayers,
        ["skip_start"] = SkipStartPercent,
        ["skip_end"] = SkipEndPercent,
        ["expand_prompt"] = EnablePromptExpansion,
        ["skip_guidance"] = EnableSkipGuidance,
        ["llm_temperature"] = LlmTemperature,
        ["llm_thinking"] = LlmThinking,
        ["system_prompt"] = SystemPrompt,
        ["filename_prefix"] = FilenamePrefix,
        ["loras"] = string.Join("，", AllLoras().Select(l => $"{Path.GetFileNameWithoutExtension(l.Name)}:{l.Strength:0.00}")),
        ["hires_fix"] = EnableHiresFix
            ? $"{HiresScale:0.00}× / 重绘 {HiresDenoise:0.00} / {Math.Round(HiresSteps):0} 步"
            : "关闭"
    };

    /// <summary>当前有效的 LoRA 列表（含加速 LoRA，过滤掉未选择文件的条目）。</summary>
    private IReadOnlyList<LoraSelection> CollectLoras()
    {
        var list = new List<LoraSelection>();
        // 加速 LoRA 放在链首，风格 LoRA 叠加在其后
        if (EnableAccelLora && !string.IsNullOrWhiteSpace(AccelLoraModel))
            list.Add(new LoraSelection(AccelLoraModel, 1.0));
        list.AddRange(LoraEntries
            .Where(e => !string.IsNullOrWhiteSpace(e.LoraName))
            .Select(e => new LoraSelection(e.LoraName, Math.Round(e.Strength, 2))));
        return list;
    }

    private IReadOnlyList<LoraSelection> AllLoras() => CollectLoras();

    /// <summary>点击生成：校验通过后把当前模式与参数快照提交到全局队列（连续点击即连续排队）。</summary>
    private Task EnqueueGenerateAsync()
    {
        var mode = _workMode;
        if (mode is "i2i" or "anime" or "control")
        {
            if (I2ISourceImage is null || _i2iSourceBytes is null)
            {
                FailNotify(mode == "control"
                    ? (IsEdgeControl ? "请先选择一张需要提取边缘的图片" : "请先选择一张需要提取深度图的图片")
                    : mode == "anime" ? "请先选择一张动漫原图" : "请先选择一张参考图");
                return Task.CompletedTask;
            }
            var prompt = mode == "anime" ? AnimePrompt : mode == "control" ? ControlPrompt : Prompt;
            if (string.IsNullOrWhiteSpace(prompt))
            {
                FailNotify(mode == "anime" ? "请先输入动漫转真人提示词" : mode == "control" ? "请先输入控制生图提示词" : "请先输入提示词");
                return Task.CompletedTask;
            }
            if (mode == "control" && EdgeHighThreshold <= EdgeLowThreshold)
            {
                FailNotify("Canny 高阈值必须大于低阈值");
                return Task.CompletedTask;
            }
        }
        else
        {
            if (string.IsNullOrWhiteSpace(Prompt))
            {
                FailNotify("请先输入提示词");
                return Task.CompletedTask;
            }
            if (mode == "layout" && Layout.Boxes.Count == 0)
            {
                FailNotify("请先打开选框布局窗口并在画布上创建至少一个选框");
                return Task.CompletedTask;
            }
        }

        var modelError = ValidateModelSelection();
        if (modelError is not null)
        {
            FailNotify(modelError);
            return Task.CompletedTask;
        }
        if (mode == "control" && !_context.ComfyClient.IsMock && !DepthControlLoraAvailable)
        {
            var loraName = string.IsNullOrWhiteSpace(DepthControlLoraModel) ? DepthControlLoraName : DepthControlLoraModel;
            FailNotify($"缺少控制 LoRA：{loraName}，请在深度控制 LoRA 下拉框中选择已安装的模型，或放入 ComfyUI/models/loras 后再生成");
            return Task.CompletedTask;
        }

        // 自动 +1 模式：先推进一格再抓快照，保证连续排队的任务各自拿到不同递增种子
        if (SeedOptions.SeedMode == SeedMode.Increment) SeedOptions.Seed += 1;
        var snapshot = CaptureJobSnapshot();
        var (outputW, outputH) = ResolveJobOutputSize();
        var promptText = mode == "anime" ? AnimePrompt : mode == "control" ? ControlPrompt : Prompt;
        var title = $"{ModeTitle(mode)} · {outputW} × {outputH}";
        _jobRunner.Enqueue(title, BuildJobSubtitle(promptText), () => RestoreJobSnapshot(snapshot), GenerateCoreAsync,
            () => (_lastJobThumb, _lastJobFileName));
        return Task.CompletedTask;
    }

    private void FailNotify(string message)
    {
        StatusMessage = message;
        _context.Notify(message);
    }

    private string ModeTitle(string mode) => mode switch
    {
        "layout" => "选框生图",
        "i2i" => "图生图",
        "anime" => "动漫转真人",
        "control" => IsEdgeControl ? "边缘控制" : "深度控制",
        _ => "文生图"
    };

    private (int Width, int Height) ResolveJobOutputSize()
    {
        if (EnableHiresFix) return GetHiresTargetSize();
        return _workMode switch
        {
            "layout" => LayoutSize.ResolveSize(),
            "i2i" => I2ISize.ResolveSize(),
            "anime" => AnimeSize.ResolveSize(),
            "control" => ControlSize.ResolveSize(),
            _ => GetBaseSize()
        };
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
        _modelFallbackTried = false;
        _expansionFallbackTried = false;
        _expansionAutoDisabled = false;

        var mode = _workMode;
        OnUi(() =>
        {
            if (mode == "layout")
            {
                SyncLayoutCanvasSize();
                Layout.RefreshJson();
            }
            IsGenerating = true;
        });

        if (!await EnsureBackendReadyAsync()) return;

        switch (mode)
        {
            case "i2i":
                await SubmitI2IAsync();
                break;
            case "anime":
                await SubmitReferenceModeAsync("anime");
                break;
            case "control":
                await SubmitReferenceModeAsync("control");
                break;
            default:
                await SubmitAsync(); // 文生图 / 选框生图（SubmitAsync 内部转交 SubmitLayoutAsync）
                break;
        }
    }

    /// <summary>
    /// 图生图提交：上传参考图到后端，使用 VAEEncode + KSampler 的纯图生图工作流，
    /// 采样参数、模型与 LoRA 与文生图共用。
    /// </summary>
    private async Task SubmitI2IAsync()
    {
        Dictionary<string, object?> values = new();
        byte[] sourceBytes = Array.Empty<byte>();
        string sourceFileName = "reference.png";
        double denoise = 0.65;
        double inputScale = 1.0;
        int outputWidth = 1024;
        int outputHeight = 1024;
        bool tiled = false;
        bool hiresEnabled = false;
        double hiresScale = 1.5, hiresSteps = 12, hiresDenoise = 0.45;
        string submitPrefix = "moss_image_i2i";
        BitmapImage? sourceImage = null;

        OnUi(() =>
        {
            Progress = 0;
            StatusMessage = "正在上传参考图…";
            SeedOptions.ApplySeedMode(_jobRunner.IsDriving);
            values = CollectValues();
            denoise = Math.Round(Math.Clamp(I2IDenoise, 0.05, 1.0), 2);
            inputScale = I2ISize.InputScale;
            (outputWidth, outputHeight) = I2ISize.ResolveSize();
            tiled = I2IEnableTiledUpscale;
            hiresEnabled = EnableHiresFix;
            hiresScale = HiresScale;
            hiresSteps = HiresSteps;
            hiresDenoise = HiresDenoise;
            submitPrefix = tiled ? "moss_image_i2i_tiled" : "moss_image_i2i";
            values["denoise"] = denoise;
            values["width"] = outputWidth;
            values["height"] = outputHeight;
            values["filename_prefix"] = submitPrefix;
            sourceBytes = _i2iSourceBytes ?? Array.Empty<byte>();
            sourceFileName = _i2iSourceFileName;
            sourceImage = I2ISourceImage;

            _activeI2I = true;
            _activeSubmitMode = "i2i";
            _activeModeLabel = "图生图";
            _pendingI2ISource = sourceImage;
            _lastSubmittedExpanded = EnablePromptExpansion;
            _lastSubmittedUnet = UnetModel;
            _isHiresPhase = false;
            _firstPassTotal = (int)Math.Max(1, Math.Round(Steps));
            _hiresTotal = hiresEnabled ? (int)Math.Round(hiresSteps) : 0;
            CurrentStep = 0;
            TotalSteps = _firstPassTotal;
            OnPropertyChanged(nameof(StepText));
            Interlocked.Increment(ref _previewEpoch);
            Interlocked.Exchange(ref _pendingPreview, null);
            LivePreviewImage = null;
            FirstPassImage = null;
            IsCompareMode = false;
        });
        SeedOptions.RememberSeed(Seed);

        try
        {
            var token = Guid.NewGuid().ToString("N")[..12];
            var ext = Path.GetExtension(sourceFileName);
            if (string.IsNullOrWhiteSpace(ext)) ext = ".png";
            var uploadBytes = sourceBytes;
            if (Math.Abs(inputScale - 1.0) > 0.001 && sourceImage is not null)
            {
                OnUi(() => StatusMessage = "正在缩放参考图…");
                var scaled = await Task.Run(() => InpaintImageProcessor.Resize(sourceImage, inputScale));
                uploadBytes = scaled.PngBytes;
                ext = ".png";
            }
            var imageName = await _context.ComfyClient.UploadImageAsync(
                uploadBytes, $"moss_i2i_{token}{ext}", "moss_i2i");

            var template = tiled ? _i2iTiledTemplate : _i2iTemplate;
            var request = template.BuildRequest(values, I2IDefinitions, _clientId);
            request.Prompt["load_image"].Inputs["image"] = imageName;
            _template.InsertLoraChain(request, UnetNodeId, CollectLoras());
            // 二次采样：首遍在所选输出尺寸采样，再放大做第二遍重绘（对比仍为「原图 / 结果」）
            if (hiresEnabled)
                ApplyHiresFix(request, hiresScale, hiresSteps, hiresDenoise, exportFirstPass: false, submitPrefix);
            if (tiled) WorkflowSizePatcher.UseTiledVaeDecode(request);

            var response = await _context.ComfyClient.SubmitAsync(request);
            _currentPromptId = response.PromptId;
            OnUi(() => StatusMessage = "正在生成…");
        }
        catch (Exception ex)
        {
            _pendingI2ISource = null;
            var message = BuildSubmitErrorMessage(ex);
            OnUi(() =>
            {
                StatusMessage = message;
                IsGenerating = false;
            });
            _context.Notify(message);
        }
    }

    private async Task ResubmitReferenceModeAsync()
    {
        switch (_activeSubmitMode)
        {
            case "anime":
                await SubmitReferenceModeAsync("anime");
                break;
            case "control":
                await SubmitReferenceModeAsync("control");
                break;
            case "layout":
                await SubmitLayoutAsync();
                break;
            default:
                await SubmitI2IAsync();
                break;
        }
    }

    private async Task<bool> EnsureBackendReadyAsync()
    {
        if (_context.ComfyClient.IsMock) return true;
        var status = await _context.ComfyClient.GetStatusAsync();
        if (status.IsAvailable) return true;
        var message = DescribeBackendProblem(status.Message);
        OnUi(() =>
        {
            StatusMessage = message;
            IsGenerating = false;
        });
        _context.Notify(message);
        return false;
    }

    /// <summary>提交动漫转真人或深度/边缘控制工作流（均需要上传一张参考/控制图）。</summary>
    private async Task SubmitReferenceModeAsync(string mode)
    {
        Dictionary<string, object?> values = new();
        byte[] sourceBytes = Array.Empty<byte>();
        string sourceFileName = "reference.png";
        BitmapImage? sourceImage = null;
        bool edge = false;
        double inputScale = 1.0;
        int outputWidth = 1024;
        int outputHeight = 1024;
        int controlGenWidth = 1024;
        int controlGenHeight = 1024;
        bool controlHiresEnabled = false;
        double controlHiresScale = 1.5, controlHiresSteps = 12, controlHiresDenoise = 0.45;
        string controlHiresPrefix = "moss_depth_control";

        OnUi(() =>
        {
            Progress = 0;
            StatusMessage = mode == "anime" ? "正在上传动漫原图…" : "正在上传输入图像…";
            SeedOptions.ApplySeedMode(_jobRunner.IsDriving);
            values = CollectValues();
            sourceBytes = _i2iSourceBytes ?? Array.Empty<byte>();
            sourceFileName = _i2iSourceFileName;
            sourceImage = I2ISourceImage;
            edge = IsEdgeControl;
            var size = mode == "anime" ? AnimeSize : ControlSize;
            inputScale = size.InputScale;
            (outputWidth, outputHeight) = size.ResolveSize();
            (controlGenWidth, controlGenHeight) = ResolveControlGenerationSize(outputWidth, outputHeight, inputScale);
            controlHiresEnabled = mode == "control" && EnableHiresFix;
            controlHiresScale = HiresScale;
            controlHiresSteps = HiresSteps;
            controlHiresDenoise = HiresDenoise;
            controlHiresPrefix = edge ? "moss_edge_control" : "moss_depth_control";

            _activeI2I = true;
            _activeSubmitMode = mode;
            _activeControlEdge = edge;
            _activeModeLabel = mode == "anime" ? "动漫转真人" : (edge ? "边缘控制生图" : "深度控制生图");
            _pendingI2ISource = sourceImage;
            _lastSubmittedExpanded = false;
            _lastSubmittedUnet = UnetModel;
            _isHiresPhase = false;
            _firstPassTotal = mode == "anime"
                ? (int)Math.Max(1, Math.Round(AnimeSteps))
                : (int)Math.Max(1, Math.Round(ControlSteps));
            _hiresTotal = mode == "anime" && EnableHiresFix
                ? (int)Math.Round(HiresSteps)
                : controlHiresEnabled
                    ? (int)Math.Round(controlHiresSteps)
                    : 0;
            CurrentStep = 0;
            TotalSteps = _firstPassTotal;
            OnPropertyChanged(nameof(StepText));
            Interlocked.Increment(ref _previewEpoch);
            Interlocked.Exchange(ref _pendingPreview, null);
            LivePreviewImage = null;
            FirstPassImage = null;
            IsCompareMode = false;
            if (mode == "control")
            {
                _controlPreviewBytes = null;
                ControlPreviewImage = null;
            }
        });
        SeedOptions.RememberSeed(Seed);

        try
        {
            var token = Guid.NewGuid().ToString("N")[..12];
            var ext = Path.GetExtension(sourceFileName);
            if (string.IsNullOrWhiteSpace(ext)) ext = ".png";
            var uploadBytes = sourceBytes;
            // 结构控制：输入缩放控制真实采样画布（控制图 / 预处理 / latent 同用 controlGen*）。
            // 上传前先把控制图压到采样画布，既降低深度 / 边缘预处理开销，也避免大图重复缩放。
            if (mode == "control" && sourceImage is not null
                && (sourceImage.PixelWidth != controlGenWidth || sourceImage.PixelHeight != controlGenHeight))
            {
                OnUi(() => StatusMessage = "正在缩放输入图片…");
                var scaled = await Task.Run(() => InpaintImageProcessor.ResizeTo(sourceImage, controlGenWidth, controlGenHeight));
                uploadBytes = scaled.PngBytes;
                ext = ".png";
            }
            var imageName = await _context.ComfyClient.UploadImageAsync(
                uploadBytes, $"moss_{mode}_{token}{ext}", mode == "anime" ? "moss_anime" : "moss_control");

            PromptRequest request;
            if (mode == "anime")
            {
                values["prompt"] = AnimePrompt;
                values["negative"] = AnimeNegativePrompt;
                // 全局 4 步加速 LoRA：顶部开关统一控制，文生图 / 图生图 / 动漫转真人 / 结构控制共用
                var animeAccelEnabled = IsAccelLoraActive;
                var animeSampler = animeAccelEnabled ? "euler" : "er_sde";
                var animeSteps = (int)Math.Round(AnimeSteps);
                var animeCfg = AnimeCfg;
                values["steps"] = animeSteps;
                values["cfg"] = animeCfg;
                values["sampler"] = animeSampler;
                values["scheduler"] = "simple";
                values["denoise"] = 1.0;
                values["lora_strength"] = Math.Round(AnimeLoraStrength, 2);
                values["filename_prefix"] = "moss_anime2real";
                request = _animeTemplate.BuildRequest(values, AnimeDefinitions, _clientId);
                request.Prompt["load_image"].Inputs["image"] = imageName;
                // 参考条件必须与采样 latent 保持同尺寸：MOSS 的参考图以自身中心坐标进入 RoPE，
                // 若参考小于画布，模型会把参考解读为更大画面的局部，导致「扩图 / 镜头拉远」。
                // 所以参考图与 latent 共用 scale 节点输出；由输入缩放控制该安全画布，末端再放大到目标输出尺寸。
                request.Prompt["positive"].Inputs["images.image_0"] = new object?[] { "scale", 0 };
                request.Prompt["negative"].Inputs["images.image_0"] = new object?[] { "scale", 0 };
                var (genWidth, genHeight) = ResolveAnimeGenerationSize(outputWidth, outputHeight, inputScale);
                WorkflowSizePatcher.RewriteScaleToExactSize(request, "scale", genWidth, genHeight, crop: "center");

                var animeLora = AnimeLoraModel;
                object?[] modelLink = new object?[] { "18:1", 0 };
                if (string.IsNullOrWhiteSpace(animeLora))
                {
                    // 用户未选择风格 LoRA：绕过 lora_anime 节点
                    request.Prompt.Remove("lora_anime");
                }
                else if (request.Prompt.TryGetValue("lora_anime", out var loraNode))
                {
                    loraNode.Inputs["lora_name"] = animeLora;
                    loraNode.Inputs["strength_model"] = Math.Round(AnimeLoraStrength, 2);
                    modelLink = new object?[] { "lora_anime", 0 };
                }
                // 串联 4 步加速 LoRA（Euler-native），必须配合 euler/simple + 4步/CFG1；
                // 不使用加速 LoRA 时移除该节点，保留原有 er_sde 流程。
                if (animeAccelEnabled)
                {
                    request.Prompt["lora_accel"] = new PromptNode
                    {
                        ClassType = "LoraLoaderModelOnly",
                        Inputs = new Dictionary<string, object?>
                        {
                            ["model"] = modelLink,
                            ["lora_name"] = AccelLoraModel,
                            ["strength_model"] = 1.0
                        }
                    };
                    modelLink = new object?[] { "lora_accel", 0 };
                }
                else
                {
                    request.Prompt.Remove("lora_accel");
                }
                // 官方注意力后端（与动漫转真实流一致）：位于 LoRA 链之后、跳过层引导之前
                if (request.Prompt.TryGetValue("attention", out var attentionNode))
                {
                    attentionNode.Inputs["model"] = modelLink;
                    modelLink = new object?[] { "attention", 0 };
                }
                else
                {
                    request.Prompt.Remove("attention");
                }
                if (request.Prompt.TryGetValue("skip_layer", out var skipLayer))
                    skipLayer.Inputs["model"] = modelLink;

                // 二次采样（与文生图同一套逻辑：所选画面尺寸 × 放大倍率 → 第二遍重绘）：
                // 动漫模式首遍在安全生成画布采样，二采在像素空间放大到 画面尺寸 × HiresScale 后用纯文本条件重绘，
                // 避免参考图 KV 缓存随输出尺寸暴涨；未开启时仅把画布 Lanczos 放大到所选输出尺寸。
                if (EnableHiresFix)
                {
                    var (hiresW, hiresH) = GetHiresTargetSize();
                    WorkflowSizePatcher.AppendAnimeHiresRefine(
                        request, "18:8", "9", hiresW, hiresH,
                        (int)Math.Max(1, Math.Round(HiresSteps)), animeCfg, HiresDenoise,
                        animeSampler, "simple", Seed);
                }
                else if (genWidth != outputWidth || genHeight != outputHeight)
                {
                    WorkflowSizePatcher.AppendFinalScale(request, "18:8", "9", outputWidth, outputHeight);
                }
                // 轻度锐化（官方 ImageSharpen 节点，对应共享流里的锐化步骤）：放在保存节点前，对放大与未放大结果都生效
                if (AnimeEnableSharpen && AnimeSharpenAlpha > 0.01)
                    WorkflowSizePatcher.AppendSharpen(request, "9", AnimeSharpenAlpha);
            }
            else
            {
                var controlAccelEnabled = IsAccelLoraActive;
                values["prompt"] = ControlPrompt;
                values["negative"] = ControlNegativePrompt;
                values["steps"] = (int)Math.Round(ControlSteps);
                values["cfg"] = ControlCfg;
                values["sampler"] = controlAccelEnabled ? "euler" : "er_sde";
                values["scheduler"] = "simple";
                values["denoise"] = 1.0;
                values["control_strength"] = Math.Round(ControlStrength, 2);
                values["control_start"] = ControlStart;
                values["control_end"] = ControlEnd;
                values["edge_low"] = EdgeLowThreshold;
                values["edge_high"] = EdgeHighThreshold;
                values["filename_prefix"] = edge ? "moss_edge_control" : "moss_depth_control";
                request = (edge ? _edgeTemplate : _depthTemplate).BuildRequest(values, ControlDefinitions, _clientId);
                request.Prompt["load_control"].Inputs["image"] = imageName;
                // 深度 / 边缘控制必须加载官方控制 LoRA（固定在 UNet 与控制节点之间），避免未加载 LoRA 时控制失效
                if (request.Prompt.TryGetValue("lora_control", out var controlLora))
                {
                    controlLora.Inputs["model"] = new object?[] { UnetNodeId, 0 };
                    controlLora.Inputs["lora_name"] = string.IsNullOrWhiteSpace(DepthControlLoraModel)
                        ? DepthControlLoraName
                        : DepthControlLoraModel;
                    controlLora.Inputs["strength_model"] = 1.0;
                }
                object?[] controlModelLink = new object?[] { "lora_control", 0 };
                if (controlAccelEnabled)
                {
                    request.Prompt["lora_accel"] = new PromptNode
                    {
                        ClassType = "LoraLoaderModelOnly",
                        Inputs = new Dictionary<string, object?>
                        {
                            ["model"] = controlModelLink,
                            ["lora_name"] = AccelLoraModel,
                            ["strength_model"] = 1.0
                        }
                    };
                    controlModelLink = new object?[] { "lora_accel", 0 };
                }
                else
                {
                    request.Prompt.Remove("lora_accel");
                }
                request.Prompt["18:7"].Inputs["model"] = controlModelLink;
                // 按「输出尺寸 × 输入缩放」的真实采样画布改写 scale 节点（depth: load_control → scale；edge: canny → scale）
                WorkflowSizePatcher.RewriteScaleToExactSize(request, "scale", controlGenWidth, controlGenHeight);
                // 额外保存控制预处理中间图（深度图 / Canny 边缘图），完成后下载展示在左侧参数区
                request.Prompt["control_preview_save"] = new PromptNode
                {
                    ClassType = "SaveImage",
                    Inputs = new Dictionary<string, object?>
                    {
                        ["images"] = new object?[] { "scale", 0 },
                        ["filename_prefix"] = ControlPreviewPrefix
                    }
                };
                // 结构控制二次采样：首遍按采样画布生成，再放大到输出尺寸重绘；未开启时 Lanczos 放大到所选输出尺寸
                if (controlHiresEnabled)
                    ApplyHiresFix(request, controlHiresScale, controlHiresSteps, controlHiresDenoise,
                        exportFirstPass: false, controlHiresPrefix);
                else if (controlGenWidth != outputWidth || controlGenHeight != outputHeight)
                    WorkflowSizePatcher.AppendFinalScale(request, "18:8", "9", outputWidth, outputHeight);
            }

            if (I2IEnableTiledUpscale) WorkflowSizePatcher.UseTiledVaeDecode(request);

            // 结构控制两阶段提交：先把深度 / 边缘预处理单独跑完并展示中间图，再提交采样
            if (mode == "control" && !_context.ComfyClient.IsMock)
            {
                await RunControlPreprocessAsync(request, edge);
                if (!IsGenerating) return; // 用户在预处理阶段取消了生成
                // 中间图已单独输出并展示，主采样流程不再重复保存
                request.Prompt.Remove("control_preview_save");
            }

            var response = await _context.ComfyClient.SubmitAsync(request);
            _currentPromptId = response.PromptId;
            OnUi(() => StatusMessage = "正在生成…");
        }
        catch (Exception ex)
        {
            _pendingI2ISource = null;
            var message = BuildSubmitErrorMessage(ex);
            OnUi(() =>
            {
                StatusMessage = message;
                IsGenerating = false;
            });
            _context.Notify(message);
        }
    }

    /// <summary>
    /// 结构控制第一阶段：仅提交「加载输入图 → 深度估计 / Canny 边缘 → 缩放到输出尺寸 → 保存」预处理子图，
    /// 等待完成并立即展示中间结果，随后主流程再提交采样，满足「先给出中间结果，再继续采样」。
    /// </summary>
    private async Task RunControlPreprocessAsync(PromptRequest mainRequest, bool edge)
    {
        var prep = new PromptRequest { ClientId = _clientId, Prompt = new Dictionary<string, PromptNode>() };
        foreach (var id in new[] { "load_control", edge ? "canny" : "depth_est", "scale", "control_preview_save" })
        {
            if (mainRequest.Prompt.TryGetValue(id, out var node))
                prep.Prompt[id] = node;
        }
        if (prep.Prompt.Count == 0) return;

        var label = edge ? "边缘特征图" : "深度图";
        OnUi(() => StatusMessage = edge ? "正在提取边缘特征图…" : "正在估计深度图…");
        var previewBytes = await PreprocessAndWaitAsync(prep, edge);
        if (previewBytes is null)
        {
            if (IsGenerating) OnUi(() => StatusMessage = "中间图提取超时，继续采样…");
            return;
        }
        var image = await Task.Run(() => ImageLoader.FromBytes(previewBytes));
        if (image is null) return;
        OnUi(() =>
        {
            _controlPreviewBytes = previewBytes;
            ControlPreviewLabel = label;
            ControlPreviewImage = image;
            StatusMessage = "中间结果已生成，开始采样…";
        });
    }

    /// <summary>提交预处理子图并轮询历史记录，拿到中间图字节后返回；超时或取消返回 null。</summary>
    private async Task<byte[]?> PreprocessAndWaitAsync(PromptRequest prepRequest, bool edge)
    {
        var response = await _context.ComfyClient.SubmitAsync(prepRequest);
        var deadline = DateTime.UtcNow.AddSeconds(180);
        while (DateTime.UtcNow < deadline && IsGenerating)
        {
            HistoryRecord? record = null;
            try { record = await _context.ComfyClient.GetHistoryAsync(response.PromptId); }
            catch { /* 历史尚未写入时重试 */ }
            if (record is not null)
            {
                var files = record.GetImageFiles();
                if (files.Count == 0) return null;
                try { return await _context.ComfyClient.GetImageAsync(files[0]); }
                catch { return null; }
            }
            await Task.Delay(250);
        }
        return null;
    }

    /// <summary>检查 LoRA、UNet / CLIP / VAE 是否都已选择；未选择时返回提示文案。</summary>
    private string? ValidateModelSelection()
    {
        if (LoraEntries.Any(e => string.IsNullOrWhiteSpace(e.LoraName)))
            return "LoRA 列表中有未选择模型的条目：请在下拉框中选择模型，或点击右侧 × 移除该条目";

        if (EnableAccelLora && (string.IsNullOrWhiteSpace(AccelLoraModel)
            || !LoraOptions.Contains(AccelLoraModel, StringComparer.OrdinalIgnoreCase)))
            return "请先为 4 步加速 LoRA 选择一个模型后再生成";

        var missing = new List<string>();
        if (!IsModelChosen(UnetOptions, UnetModel)) missing.Add("UNet 模型");
        if (!IsModelChosen(ClipOptions, ClipModel)) missing.Add("文本编码器（CLIP）");
        if (!IsModelChosen(VaeOptions, VaeModel)) missing.Add("VAE 模型");
        if (missing.Count == 0) return null;

        var hasEmptyOptions = UnetOptions.Count == 0 || ClipOptions.Count == 0 || VaeOptions.Count == 0;
        return hasEmptyOptions
            ? $"请先选择{string.Join("、", missing)}：未检测到可用模型，请检查「设置」中的模型目录"
            : $"请先选择{string.Join("、", missing)}后再生成";
    }

    private static bool IsModelChosen(ObservableCollection<string> options, string? current) =>
        options.Count > 0 && !string.IsNullOrWhiteSpace(current) && options.Contains(current);

    /// <summary>把后端连接失败 / 500 等底层异常翻译成用户能看懂的提示。</summary>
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
        ex is HttpRequestException or System.Net.Sockets.SocketException or TaskCanceledException
        || ex.InnerException is HttpRequestException or System.Net.Sockets.SocketException;

    /// <summary>
    /// 选框生图：将画布选框编译为 MOSS-Image 官方 layout JSON（summary/items + abs_centralized/yxyx），
    /// 关闭提示词扩写、按所选输出尺寸写入 latent 后提交文生图工作流。
    /// </summary>
    private async Task SubmitLayoutAsync()
    {
        Dictionary<string, object?> values = new();
        string layoutJson = string.Empty;
        int outW = 1024, outH = 1024;
        bool hiresEnabled = false;
        double hiresScale = 1.5, hiresSteps = 12, hiresDenoise = 0.45;
        OnUi(() =>
        {
            _activeI2I = false;
            _activeSubmitMode = "layout";
            _activeModeLabel = "选框生图";
            _pendingI2ISource = null;
            Progress = 0;
            StatusMessage = "正在提交选框布局…";
            SeedOptions.ApplySeedMode(_jobRunner.IsDriving);
            values = CollectValues();
            values["expand_prompt"] = false;
            (outW, outH) = LayoutSize.ResolveSize();
            Layout.SetCanvasSize(outW, outH);
            layoutJson = Layout.BuildPromptJson();
            // 记录本次提交时的选框画布快照，完成后用于「选框画布 / 生成结果」对比
            _layoutSubmissionSnapshot = LayoutSnapshotRenderer.Render(Layout);
            hiresEnabled = EnableHiresFix;
            hiresScale = HiresScale;
            hiresSteps = HiresSteps;
            hiresDenoise = HiresDenoise;
            _lastSubmittedExpanded = false;
            _lastSubmittedUnet = values.TryGetValue("unet", out var u) ? u as string ?? string.Empty : string.Empty;
            _isHiresPhase = false;
            _firstPassTotal = (int)Math.Round(Steps);
            _hiresTotal = hiresEnabled ? (int)Math.Round(hiresSteps) : 0;
            CurrentStep = 0;
            TotalSteps = _firstPassTotal;
            OnPropertyChanged(nameof(StepText));
            Interlocked.Increment(ref _previewEpoch);
            Interlocked.Exchange(ref _pendingPreview, null);
            LivePreviewImage = null;
            FirstPassImage = null;
            IsCompareMode = false;
        });
        SeedOptions.RememberSeed(Seed);

        try
        {
            var request = _template.BuildRequest(values, Definitions, _clientId);
            // 布局 JSON 必须原样送入文本编码器，绕过 LLM 提示词扩写分支（18:16 → 18:17）
            if (request.Prompt.TryGetValue("18:16", out var switchNode))
                switchNode.Inputs["switch"] = false;
            if (request.Prompt.TryGetValue("18:17", out var promptNode))
                promptNode.Inputs["value"] = layoutJson;
            if (request.Prompt.TryGetValue("18:6", out var latentNode))
            {
                latentNode.Inputs["width"] = outW;
                latentNode.Inputs["height"] = outH;
            }
            request.Prompt.Remove("19");
            if (request.Prompt.TryGetValue("9", out var saveNode))
                saveNode.Inputs["filename_prefix"] = "moss_image_layout";
            _template.InsertLoraChain(request, UnetNodeId, CollectLoras());
            // 二次采样：首遍按输出尺寸生成，再放大重绘；对比首图仍为选框画布快照
            if (hiresEnabled)
                ApplyHiresFix(request, hiresScale, hiresSteps, hiresDenoise,
                    exportFirstPass: false, "moss_image_layout");
            if (I2IEnableTiledUpscale) WorkflowSizePatcher.UseTiledVaeDecode(request);
            var response = await _context.ComfyClient.SubmitAsync(request);
            _currentPromptId = response.PromptId;
            OnUi(() => StatusMessage = "正在生成…");
        }
        catch (Exception ex)
        {
            var message = BuildSubmitErrorMessage(ex);
            OnUi(() =>
            {
                StatusMessage = message;
                IsGenerating = false;
            });
            _context.Notify(message);
        }
    }

    /// <summary>按当前界面参数提交一次任务；调用方负责设置 IsGenerating。</summary>
    private async Task SubmitAsync()
    {
        if (_workMode == "layout")
        {
            await SubmitLayoutAsync();
            return;
        }
        Dictionary<string, object?> values = new();
        bool expanded = false;
        bool hiresEnabled = false;
        double hiresSteps = 0;
        double hiresDenoise = 0.45;
        double hiresScale = 1.5;
        bool exportFirstPass = true;
        string submitPrefix = "moss_image_t2i";
        OnUi(() =>
        {
            _activeI2I = false;
            _pendingI2ISource = null;
            Progress = 0;
            StatusMessage = "正在提交任务…";
            SeedOptions.ApplySeedMode(_jobRunner.IsDriving);
            values = CollectValues();
            expanded = EnablePromptExpansion;
            hiresEnabled = EnableHiresFix;
            hiresSteps = HiresSteps;
            hiresDenoise = HiresDenoise;
            hiresScale = HiresScale;
            exportFirstPass = ExportFirstPassImage;
            submitPrefix = FilenamePrefix;
        });
        _lastSubmittedExpanded = expanded;
        _lastSubmittedUnet = values.TryGetValue("unet", out var submittedUnet) ? submittedUnet as string ?? string.Empty : string.Empty;

        OnUi(() =>
        {
            _isHiresPhase = false;
            _firstPassTotal = (int)Math.Round(Steps);
            _hiresTotal = hiresEnabled ? (int)Math.Round(HiresSteps) : 0;
            CurrentStep = 0;
            TotalSteps = _firstPassTotal;
            OnPropertyChanged(nameof(StepText));
            // 新一轮生成：作废上一轮还在排队的预览帧
            Interlocked.Increment(ref _previewEpoch);
            Interlocked.Exchange(ref _pendingPreview, null);
            LivePreviewImage = null;
            FirstPassImage = null;
            IsCompareMode = false;
        });
        SeedOptions.RememberSeed(Seed);

        try
        {
            var request = _template.BuildRequest(values, Definitions, _clientId);
            // 自定义宽高：直接把空 Latent 节点的宽高写死，并移除不再被引用的 ResolutionSelector 节点
            if (UseCustomSize && request.Prompt.TryGetValue("18:6", out var latentNode))
            {
                latentNode.Inputs["width"] = CustomWidth;
                latentNode.Inputs["height"] = CustomHeight;
                request.Prompt.Remove("19");
            }
            // 在 UNet 之后按顺序串联所有 LoRA（LoraLoaderModelOnly），无 LoRA 时不改动工作流
            _template.InsertLoraChain(request, UnetNodeId, CollectLoras());
            // 二次采样：在首遍采样之后插入 LatentUpscaleBy + 第二遍 KSampler，并把 VAE 解码接到第二遍结果上
            if (hiresEnabled)
                ApplyHiresFix(request, hiresScale, hiresSteps, hiresDenoise, exportFirstPass, submitPrefix);
            if (I2IEnableTiledUpscale) WorkflowSizePatcher.UseTiledVaeDecode(request);
            var response = await _context.ComfyClient.SubmitAsync(request);
            _currentPromptId = response.PromptId;
            OnUi(() => StatusMessage = "正在生成…");
        }
        catch (Exception ex)
        {
            var message = BuildSubmitErrorMessage(ex);
            OnUi(() =>
            {
                StatusMessage = message;
                IsGenerating = false;
            });
            _context.Notify(message);
        }
    }

    /// <summary>
    /// 二次采样（Hires Fix）：把首遍采样得到的 Latent 放大到目标尺寸，再用相同模型 / 条件做第二遍
    /// KSampler（低重绘幅度补充细节），最后把 VAEDecode 的输入改接到第二遍采样结果。
    /// exportFirstPass 为真时，额外解码并保存首遍采样图，供单独查看 / 滑动对比。
    /// </summary>
    private static void ApplyHiresFix(PromptRequest request, double scale, double hiresSteps, double hiresDenoise,
        bool exportFirstPass, string filenamePrefix)
    {
        if (!request.Prompt.TryGetValue(SamplerNodeId, out var firstSampler)) return;
        if (!request.Prompt.TryGetValue(DecodeNodeId, out var decode)) return;

        // 输出首遍图：独立 VAEDecode 直接解码首遍采样结果，再用独立 SaveImage 保存（文件名带 _firstpass 后缀便于区分）
        if (exportFirstPass)
        {
            var vae = decode.Inputs.TryGetValue("vae", out var vaeInput) ? vaeInput : new object?[] { "18:3", 0 };
            request.Prompt[FirstPassDecodeNodeId] = new PromptNode
            {
                ClassType = "VAEDecode",
                Inputs = new Dictionary<string, object?>
                {
                    ["samples"] = new object?[] { SamplerNodeId, 0 },
                    ["vae"] = vae
                }
            };
            request.Prompt[FirstPassSaveNodeId] = new PromptNode
            {
                ClassType = "SaveImage",
                Inputs = new Dictionary<string, object?>
                {
                    ["images"] = new object?[] { FirstPassDecodeNodeId, 0 },
                    ["filename_prefix"] = (string.IsNullOrWhiteSpace(filenamePrefix) ? "moss_image_t2i" : filenamePrefix) + FirstPassPrefixSuffix
                }
            };
        }
        else
        {
            request.Prompt.Remove(FirstPassDecodeNodeId);
            request.Prompt.Remove(FirstPassSaveNodeId);
        }

        // 用 LatentUpscaleBy 按倍率放大：不依赖 VAE 的 8x/16x 下采样假设，Flux2（16x）下尺寸也准确
        request.Prompt[HiresUpscaleNodeId] = new PromptNode
        {
            ClassType = "LatentUpscaleBy",
            Inputs = new Dictionary<string, object?>
            {
                ["samples"] = new object?[] { SamplerNodeId, 0 },
                ["upscale_method"] = "bicubic",
                ["scale_by"] = Math.Round(Math.Clamp(scale, 1.0, 2.0), 2)
            }
        };

        request.Prompt[HiresSamplerNodeId] = new PromptNode
        {
            ClassType = "KSampler",
            Inputs = new Dictionary<string, object?>
            {
                ["seed"] = firstSampler.Inputs.TryGetValue("seed", out var seed) ? seed : 0L,
                ["steps"] = (int)Math.Round(hiresSteps),
                ["cfg"] = firstSampler.Inputs.TryGetValue("cfg", out var cfg) ? cfg : 2.5,
                ["sampler_name"] = firstSampler.Inputs.TryGetValue("sampler_name", out var sampler) ? sampler : "er_sde",
                ["scheduler"] = firstSampler.Inputs.TryGetValue("scheduler", out var scheduler) ? scheduler : "simple",
                ["denoise"] = Math.Round(Math.Clamp(hiresDenoise, 0.05, 0.95), 2),
                ["model"] = firstSampler.Inputs["model"],
                ["positive"] = firstSampler.Inputs["positive"],
                ["negative"] = firstSampler.Inputs["negative"],
                ["latent_image"] = new object?[] { HiresUpscaleNodeId, 0 }
            }
        };

        decode.Inputs["samples"] = new object?[] { HiresSamplerNodeId, 0 };
    }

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

    /// <summary>识别 cudaMallocAsync 下 CUDA Graph 捕获失败的报错特征。</summary>
    private static bool IsCudaGraphCaptureFailure(string? message)
    {
        if (string.IsNullOrEmpty(message)) return false;
        return message.Contains("capture_free_streams", StringComparison.OrdinalIgnoreCase)
               || message.Contains("CUDAMallocAsyncAllocator", StringComparison.OrdinalIgnoreCase)
               || message.Contains("INTERNAL ASSERT FAILED", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>识别 UNETLoader 无法识别所选模型架构的报错特征。</summary>
    private static bool IsUnsupportedModelFailure(string? message)
    {
        if (string.IsNullOrEmpty(message)) return false;
        return message.Contains("Could not detect model type", StringComparison.OrdinalIgnoreCase)
               || message.Contains("UNSUPPORTED DIFFUSION MODEL", StringComparison.OrdinalIgnoreCase);
    }

    private void OnProgress(object? sender, ProgressUpdate update)
    {
        if (update.PromptId != _currentPromptId) return;

        // 采样步数以采样器节点为准（进度事件里还可能包含提示词扩写等其它节点）
        int value;
        int max;
        bool hires;
        if (update.NodeStates is not null)
        {
            // 二次采样节点出现后优先展示第二遍进度，否则看首遍采样器节点
            if (update.NodeStates.TryGetValue(HiresSamplerNodeId, out var hiresState))
            {
                value = hiresState.Value;
                max = hiresState.Max;
                hires = true;
            }
            else if (update.NodeStates.TryGetValue(SamplerNodeId, out var sampler))
            {
                value = sampler.Value;
                max = sampler.Max;
                hires = false;
            }
            else
            {
                // 汇总进度里没有采样器节点（如提示词扩写阶段）时忽略，避免把其它节点进度当成采样步数
                return;
            }
        }
        else if (update.NodeId == HiresSamplerNodeId)
        {
            value = update.Value;
            max = update.Max;
            hires = true;
        }
        else if (update.NodeId == SamplerNodeId)
        {
            value = update.Value;
            max = update.Max;
            hires = false;
        }
        else
        {
            // 其它节点（如 LLM 扩写）进度不作为采样步数展示
            return;
        }

        void Apply()
        {
            if (_isHiresPhase != hires)
            {
                _isHiresPhase = hires;
                OnPropertyChanged(nameof(StepText));
            }

            CurrentStep = value;
            if (max > 0) TotalSteps = max;

            if (_hiresTotal > 0)
            {
                // 两遍采样合并成一条进度：首遍占前半段，二次采样接着走到 100%
                var firstTotal = _firstPassTotal > 0 ? _firstPassTotal : max;
                if (hires)
                    Progress = Math.Clamp((firstTotal + value) * 100.0 / (firstTotal + _hiresTotal), 0, 100);
                else
                    Progress = Math.Clamp((value * (double)firstTotal / Math.Max(max, 1)) * 100.0 / (firstTotal + _hiresTotal), 0, 100);
            }
            else
            {
                Progress = max > 0 ? Math.Clamp(value * 100.0 / max, 0, 100) : 0;
            }
        }

        var dispatcher = Application.Current?.Dispatcher;
        if (dispatcher is null || dispatcher.CheckAccess()) Apply();
        else dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Background, new Action(Apply));
    }

    /// <summary>接收采样过程的实时预览帧：只解码最新一帧，旧的未处理帧直接丢弃。</summary>
    private void OnPreviewFrame(object? sender, PreviewFrame frame)
    {
        var activePromptId = _currentPromptId;
        if (!IsGenerating || string.IsNullOrEmpty(activePromptId) || string.IsNullOrEmpty(frame.PromptId)
            || frame.PromptId != activePromptId) return;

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
                    // 二次采样阶段的预览帧步数属于第二遍，不覆盖合并进度里的步数显示
                    if (step > 0 && !_isHiresPhase) CurrentStep = step;
                }));
            }
        }
        finally
        {
            Volatile.Write(ref _previewWorkerBusy, 0);
            // 收尾瞬间可能又来了新帧，重新拉起一次解码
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
        _lastRunSucceeded = outcome.Success;
        bool i2iRun = _activeI2I;
        string submitMode = _activeSubmitMode;
        var pendingSource = _pendingI2ISource;

        // 选了不兼容的 UNet（如超分 / 其它架构模型）时后端会报「无法识别模型类型」：切回工作流默认模型重试一次
        if (!outcome.Success && !_modelFallbackTried && IsUnsupportedModelFailure(outcome.ErrorMessage))
        {
            if (!string.IsNullOrWhiteSpace(_defaultUnet)
                && !string.Equals(_lastSubmittedUnet, _defaultUnet, StringComparison.OrdinalIgnoreCase))
            {
                _modelFallbackTried = true;
                OnUi(() =>
                {
                    UnetModel = _defaultUnet;
                    Progress = 0;
                    StatusMessage = i2iRun
                        ? "所选 UNet 模型不被当前图生图工作流支持，已切回默认 MOSS 模型重试…"
                        : "所选 UNet 模型不被当前工作流支持，已切回默认 MOSS 模型重试…";
                });
                if (i2iRun) await ResubmitReferenceModeAsync();
                else await SubmitAsync();
                return;
            }
        }

        // 提示词扩写在 cudaMallocAsync 后端上会触发 CUDA Graph 断言失败：自动关闭扩写重试一次
        if (!outcome.Success && _lastSubmittedExpanded && !_expansionFallbackTried
            && IsCudaGraphCaptureFailure(outcome.ErrorMessage))
        {
            _expansionFallbackTried = true;
            _expansionAutoDisabled = true;
            OnUi(() =>
            {
                EnablePromptExpansion = false;
                Progress = 0;
                StatusMessage = "提示词扩写在该后端上触发了 CUDA 错误，已自动关闭扩写并重试…";
            });
            if (i2iRun) await ResubmitReferenceModeAsync();
            else await SubmitAsync();
            return;
        }

        // 二次采样可能同时输出首遍图（文件名带 _firstpass）与二采图；结构控制还会输出中间图（moss_control_preview）
        ImageFileInfo? firstPassFile = null;
        ImageFileInfo? resultFile = null;
        ImageFileInfo? controlPreviewFile = null;
        if (outcome.Success)
        {
            foreach (var file in outcome.ImageFiles)
            {
                if (file.Filename.Contains(ControlPreviewPrefix, StringComparison.OrdinalIgnoreCase))
                    controlPreviewFile ??= file;
                else if (file.Filename.Contains(FirstPassPrefixSuffix, StringComparison.OrdinalIgnoreCase))
                    firstPassFile ??= file;
                else
                    resultFile ??= file;
            }
            // 若只返回一张图（未开二采或仅输出一张），它就是结果图
            if (resultFile is null && firstPassFile is not null)
            {
                resultFile = firstPassFile;
                firstPassFile = null;
            }
        }

        byte[]? bytes = null;
        byte[]? firstPassBytes = null;
        byte[]? controlPreviewBytes = null;
        if (resultFile is not null)
        {
            try { bytes = await _context.ComfyClient.GetImageAsync(resultFile); }
            catch { /* 图片获取失败不影响流程 */ }
        }
        if (firstPassFile is not null)
        {
            try { firstPassBytes = await _context.ComfyClient.GetImageAsync(firstPassFile); }
            catch { /* 首遍图获取失败不影响主流程 */ }
        }
        if (controlPreviewFile is not null)
        {
            try { controlPreviewBytes = await _context.ComfyClient.GetImageAsync(controlPreviewFile); }
            catch { /* 中间图获取失败不影响主流程 */ }
        }

        // 大图解码放到线程池，避免完成瞬间卡住 UI 线程
        BitmapImage? decoded = bytes is not null
            ? await Task.Run(() => ImageLoader.FromBytes(bytes))
            : null;
        BitmapImage? firstPassDecoded = firstPassBytes is not null
            ? await Task.Run(() => ImageLoader.FromBytes(firstPassBytes))
            : null;
        BitmapImage? controlPreviewDecoded = controlPreviewBytes is not null
            ? await Task.Run(() => ImageLoader.FromBytes(controlPreviewBytes))
            : null;
        BitmapImage? jobThumb = bytes is not null
            ? await Task.Run(() => ImageLoader.FromBytes(bytes, 96))
            : null;

        _pendingI2ISource = null;

        OnUi(() =>
        {
            _lastJobThumb = jobThumb;
            _lastJobFileName = resultFile?.Filename;
            if (controlPreviewDecoded is not null)
            {
                _controlPreviewBytes = controlPreviewBytes;
                ControlPreviewLabel = _activeSubmitMode == "control"
                    ? (_activeControlEdge ? "边缘特征图" : "深度图")
                    : "中间预览";
                ControlPreviewImage = controlPreviewDecoded;
            }
            if (decoded is not null)
            {
                // 生成结果与对比首图共用一个缩略图位置：缩略图以最终结果为主图，角标标识为复合图。
                // - 选框生图：首图为提交时的选框画布快照（「选框画布 / 生成结果」）
                // - 图生图 / 动漫转真人 / 结构控制：首图为输入的参考图 / 原图（「原图 / 结果」）
                // - 文生图开二次采样：首图为一次采样图（「一次 / 二次」）
                MossThumbViewModel thumb;
                if (submitMode == "layout")
                {
                    var canvasSnapshot = _layoutSubmissionSnapshot;
                    _layoutSubmissionSnapshot = null;
                    thumb = new MossThumbViewModel(
                        decoded,
                        DateTime.Now,
                        canvasSnapshot,
                        firstPassIsOriginal: false,
                        layersToolTip: "包含选框画布与生成结果，点击切换查看",
                        firstPassLabel: "选框画布",
                        secondPassLabel: "结果",
                        firstPassTitle: "选框画布",
                        secondPassTitle: "生成结果");
                }
                else
                {
                    thumb = new MossThumbViewModel(
                        decoded,
                        DateTime.Now,
                        i2iRun ? pendingSource : firstPassDecoded,
                        i2iRun);
                }
                RecentImages.Insert(0, thumb);
                while (RecentImages.Count > 6) RecentImages.RemoveAt(RecentImages.Count - 1);
                OnPropertyChanged(nameof(HasRecentImages));
                SelectedRecent = thumb;
            }
            else
            {
                FirstPassImage = firstPassDecoded;
            }

            Progress = outcome.Success ? 100 : 0;
            IsGenerating = false;
            if (_isHiresPhase)
            {
                _isHiresPhase = false;
                OnPropertyChanged(nameof(StepText));
            }
            if (!outcome.Success)
                StatusMessage = outcome.ErrorMessage?.Contains("中断", StringComparison.Ordinal) == true
                    ? "已终止生成"
                    : i2iRun
                        ? $"{_activeModeLabel}失败：{Shorten(outcome.ErrorMessage)}"
                        : $"生成失败：{Shorten(outcome.ErrorMessage)}";
            else if (ResultImage is null)
                StatusMessage = i2iRun ? $"{_activeModeLabel}完成，但未获取到图片" : "生成完成，但未获取到图片";
            else
                StatusMessage = i2iRun
                    ? $"{_activeModeLabel}完成 · {outcome.Duration.TotalSeconds:F1}s"
                    : _expansionAutoDisabled
                        ? $"完成 · {outcome.Duration.TotalSeconds:F1}s（已自动关闭提示词扩写）"
                        : $"完成 · {outcome.Duration.TotalSeconds:F1}s";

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
            var parameters = CollectValues();
            parameters["mode"] = i2iRun ? _activeModeLabel : submitMode == "layout" ? "选框生图" : "文生图";
            if (submitMode == "layout")
            {
                var (layoutW, layoutH) = LayoutSize.ResolveSize();
                parameters["output_size"] = $"{layoutW}×{layoutH}";
                parameters["layout_boxes"] = $"{Layout.Boxes.Count} 个选框";
            }
            if (i2iRun)
            {
                parameters["source"] = _i2iSourceFileName;
                if (_activeSubmitMode == "i2i")
                {
                    parameters["denoise"] = Math.Round(I2IDenoise, 2);
                    parameters["input_scale"] = Math.Round(I2ISize.InputScale, 2);
                    var (i2iW, i2iH) = I2ISize.ResolveSize();
                    parameters["output_size"] = $"{i2iW}×{i2iH}";
                    parameters["tiled_upscale"] = I2IEnableTiledUpscale ? "开启" : "关闭";
                }
                else if (_activeSubmitMode == "anime")
                {
                    parameters["prompt"] = AnimePrompt;
                    parameters["lora_strength"] = Math.Round(AnimeLoraStrength, 2);
                    parameters["anime_lora"] = string.IsNullOrWhiteSpace(AnimeLoraModel) ? "不使用" : AnimeLoraModel;
                    parameters["accel_lora"] = IsAccelLoraActive ? AccelLoraModel : "不使用";
                    parameters["hires_fix"] = EnableHiresFix
                        ? $"{HiresScale:0.00}× / 重绘 {HiresDenoise:0.00} / {Math.Round(HiresSteps):0} 步"
                        : "关闭";
                    parameters["sharpen"] = AnimeEnableSharpen && AnimeSharpenAlpha > 0.01
                        ? $"开启（{AnimeSharpenAlpha:0.00}）"
                        : "关闭";
                    parameters["input_scale"] = Math.Round(AnimeSize.InputScale, 2);
                    var (animeW, animeH) = EnableHiresFix ? GetHiresTargetSize() : AnimeSize.ResolveSize();
                    parameters["output_size"] = $"{animeW}×{animeH}";
                }
                else if (_activeSubmitMode == "control")
                {
                    parameters["prompt"] = ControlPrompt;
                    parameters["control_type"] = IsEdgeControl ? "边缘特征（Canny）" : "深度图";
                    parameters["control_strength"] = Math.Round(ControlStrength, 2);
                    parameters["input_scale"] = Math.Round(ControlSize.InputScale, 2);
                    var (controlW, controlH) = ControlSize.ResolveSize();
                    parameters["output_size"] = $"{controlW}×{controlH}";
                }
            }
            await _context.HistoryService.AddAsync(new HistoryEntry
            {
                PromptId = outcome.PromptId,
                PluginId = _context.PluginId,
                PluginName = _context.PluginDisplayName,
                Prompt = i2iRun && _activeSubmitMode == "anime"
                    ? AnimePrompt
                    : i2iRun && _activeSubmitMode == "control"
                        ? ControlPrompt
                        : Prompt,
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

    private static string Shorten(string? message)
    {
        var text = (message ?? "未知错误").Replace("\r", " ").Replace("\n", " ").Trim();
        return text.Length > 300 ? text[..300] + "…" : text;
    }

    private void OnError(object? sender, string message)
    {
        OnUi(() => StatusMessage = message);
    }

    private static void OnUi(Action action)
    {
        var dispatcher = Application.Current?.Dispatcher;
        if (dispatcher is null || dispatcher.CheckAccess()) action();
        else dispatcher.Invoke(action);
    }

    // ===== 队列参数快照 =====
    // 注意顺序：EnableAccelLora 会联动改写 Steps/Cfg/各模式步数与 CFG，必须排在这些属性之前恢复
    private static readonly string[] QueueSnapshotProperties =
    {
        nameof(WorkMode), nameof(EnableAccelLora), nameof(AccelLoraModel),
        nameof(Prompt), nameof(NegativePrompt), nameof(AspectRatio), nameof(Megapixels),
        nameof(UseCustomSize), nameof(CustomWidth), nameof(CustomHeight),
        nameof(Steps), nameof(Cfg), nameof(Sampler), nameof(Scheduler),
        nameof(Denoise), nameof(UnetModel), nameof(WeightDtype), nameof(ClipModel), nameof(VaeModel),
        nameof(BatchSize), nameof(SkipSingleLayers), nameof(SkipStartPercent), nameof(SkipEndPercent),
        nameof(EnablePromptExpansion), nameof(EnableSkipGuidance), nameof(LlmTemperature), nameof(LlmThinking),
        nameof(SystemPrompt), nameof(FilenamePrefix),
        nameof(EnableHiresFix), nameof(HiresScale), nameof(HiresDenoise), nameof(HiresSteps),
        nameof(I2IDenoise), nameof(I2IEnableTiledUpscale),
        nameof(AnimePrompt), nameof(AnimeNegativePrompt), nameof(AnimeSteps), nameof(AnimeCfg),
        nameof(AnimeLoraChoice), nameof(AnimeLoraStrength), nameof(AnimeAccelChoice), nameof(AnimeAccelStrength),
        nameof(AnimeEnableSharpen), nameof(AnimeSharpenAlpha),
        nameof(IsDepthControl), nameof(DepthControlLoraModel), nameof(ControlPrompt), nameof(ControlNegativePrompt),
        nameof(ControlStrength), nameof(ControlStart), nameof(ControlEnd),
        nameof(ControlSteps), nameof(ControlCfg), nameof(EdgeLowThreshold), nameof(EdgeHighThreshold)
    };

    private Dictionary<string, object?> CaptureJobSnapshot()
    {
        var snapshot = ArgumentSnapshot.Capture(this, QueueSnapshotProperties);
        snapshot["@i2iSize"] = I2ISize.ToParameter();
        snapshot["@animeSize"] = AnimeSize.ToParameter();
        snapshot["@controlSize"] = ControlSize.ToParameter();
        snapshot["@layoutSize"] = LayoutSize.ToParameter();
        snapshot["@layoutBoxes"] = Layout.ToParameters();
        snapshot["@source"] = _i2iSourceBytes;
        snapshot["@sourceName"] = _i2iSourceFileName;
        snapshot["@loras"] = LoraEntries.Select(e => (e.LoraName, e.Strength)).ToArray();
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

        if (snapshot.TryGetValue("@source", out var sourceObj) && sourceObj is byte[] sourceBytes)
            LoadI2IImage(sourceBytes, snapshot.TryGetValue("@sourceName", out var sn) ? sn as string ?? "reference.png" : "reference.png");
        else
            ClearI2IImage();

        if (snapshot.TryGetValue("@i2iSize", out var i2iObj) && i2iObj is ImageSizeParameter i2iSize) I2ISize.Load(i2iSize);
        if (snapshot.TryGetValue("@animeSize", out var animeObj) && animeObj is ImageSizeParameter animeSize) AnimeSize.Load(animeSize);
        if (snapshot.TryGetValue("@controlSize", out var controlObj) && controlObj is ImageSizeParameter controlSize) ControlSize.Load(controlSize);
        if (snapshot.TryGetValue("@layoutSize", out var layoutSizeObj) && layoutSizeObj is ImageSizeParameter layoutSize) LayoutSize.Load(layoutSize);
        if (snapshot.TryGetValue("@layoutBoxes", out var boxesObj) && boxesObj is List<LayoutBoxParameter> boxes)
            Layout.LoadParameters(boxes);
        SyncLayoutCanvasSize();
        Layout.RefreshJson();

        if (snapshot.TryGetValue("@loras", out var lorasObj) && lorasObj is (string Name, double Strength)[] loras)
            RestoreLoras(loras);

        if (snapshot.TryGetValue("@seedMode", out var seedMode) && seedMode is SeedMode mode)
            SeedOptions.SeedMode = mode;
        if (snapshot.TryGetValue("@seed", out var seed) && seed is long seedValue)
            SeedOptions.Seed = seedValue;
    }

    private void RestoreLoras((string Name, double Strength)[] loras)
    {
        LoraEntries.Clear();
        foreach (var (name, strength) in loras)
            LoraEntries.Add(new LoraEntryViewModel(name, strength));
        OnPropertyChanged(nameof(LoraCountText));
    }

    // ===== 参数持久化 =====

    /// <summary>所有需要持久化的参数属性名（界面状态与派生属性不保存）。</summary>
    private static readonly HashSet<string> PersistedProperties = new()
    {
        nameof(Prompt), nameof(NegativePrompt), nameof(AspectRatio), nameof(Megapixels),
        nameof(UseCustomSize), nameof(CustomWidth), nameof(CustomHeight),
        nameof(Steps), nameof(Cfg), nameof(Sampler), nameof(Scheduler), nameof(Seed),
        nameof(SeedMode), nameof(Denoise), nameof(UnetModel), nameof(WeightDtype),
        nameof(ClipModel), nameof(VaeModel), nameof(BatchSize), nameof(SkipSingleLayers),
        nameof(SkipStartPercent), nameof(SkipEndPercent), nameof(EnablePromptExpansion),
        nameof(EnableSkipGuidance), nameof(LlmTemperature), nameof(LlmThinking),
        nameof(SystemPrompt), nameof(FilenamePrefix), nameof(EnableAccelLora),
        nameof(AccelLoraModel), nameof(IsModelsExpanded),
        nameof(EnableHiresFix), nameof(HiresScale), nameof(HiresDenoise), nameof(HiresSteps),
        nameof(WorkMode), nameof(I2IDenoise),
        nameof(I2IEnableTiledUpscale),
        nameof(AnimePrompt), nameof(AnimeNegativePrompt), nameof(AnimeSteps), nameof(AnimeCfg),
        nameof(AnimeLoraStrength), nameof(AnimeAccelStrength),
        nameof(AnimeEnableSharpen), nameof(AnimeSharpenAlpha),
        nameof(IsDepthControl), nameof(ControlPrompt), nameof(ControlNegativePrompt),
        nameof(ControlStrength), nameof(ControlStart), nameof(ControlEnd),
        nameof(ControlSteps), nameof(ControlCfg), nameof(EdgeLowThreshold), nameof(EdgeHighThreshold)
    };

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is not null && PersistedProperties.Contains(e.PropertyName))
            ScheduleSave();
    }

    private void OnLoraEntriesChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (e.OldItems is not null)
            foreach (LoraEntryViewModel item in e.OldItems)
                item.PropertyChanged -= OnLoraEntryPropertyChanged;
        if (e.NewItems is not null)
            foreach (LoraEntryViewModel item in e.NewItems)
                item.PropertyChanged += OnLoraEntryPropertyChanged;

        OnPropertyChanged(nameof(LoraCountText));
        ScheduleSave();
    }

    private void OnLoraEntryPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(LoraEntryViewModel.LoraName) or nameof(LoraEntryViewModel.Strength))
            ScheduleSave();
    }

    /// <summary>防抖保存：连续拖动滑块 / 输入文字时只在停顿后写一次文件。</summary>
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
            var dto = new MossParameters
            {
                Prompt = Prompt,
                NegativePrompt = NegativePrompt,
                AspectRatio = AspectRatio,
                Megapixels = Megapixels,
                UseCustomSize = UseCustomSize,
                CustomWidth = CustomWidth,
                CustomHeight = CustomHeight,
                IsModelsExpanded = IsModelsExpanded,
                Steps = Steps,
                Cfg = Cfg,
                Sampler = Sampler,
                Scheduler = Scheduler,
                Seed = Seed,
                SeedMode = SeedMode.ToString(),
                Denoise = Denoise,
                UnetModel = UnetModel,
                WeightDtype = WeightDtype,
                ClipModel = ClipModel,
                VaeModel = VaeModel,
                BatchSize = BatchSize,
                SkipSingleLayers = SkipSingleLayers,
                SkipStartPercent = SkipStartPercent,
                SkipEndPercent = SkipEndPercent,
                EnablePromptExpansion = EnablePromptExpansion,
                EnableSkipGuidance = EnableSkipGuidance,
                LlmTemperature = LlmTemperature,
                LlmThinking = LlmThinking,
                SystemPrompt = SystemPrompt,
                FilenamePrefix = FilenamePrefix,
                EnableAccelLora = _enableAccelLora,
                AccelLoraModel = AccelLoraModel,
                StepsBeforeAccel = _stepsBeforeAccel,
                CfgBeforeAccel = _cfgBeforeAccel,
                EnableHiresFix = EnableHiresFix,
                HiresScale = HiresScale,
                HiresDenoise = HiresDenoise,
                HiresSteps = HiresSteps,
                WorkMode = WorkMode,
                I2IDenoise = I2IDenoise,
                I2IEnableTiledUpscale = I2IEnableTiledUpscale,
                I2ISize = I2ISize.ToParameter(),
                LayoutSize = LayoutSize.ToParameter(),
                LayoutBoxes = Layout.ToParameters(),
                AnimePrompt = AnimePrompt,
                AnimeNegativePrompt = AnimeNegativePrompt,
                AnimeSteps = AnimeSteps,
                AnimeCfg = AnimeCfg,
                AnimeSize = AnimeSize.ToParameter(),
                AnimeLoraModel = AnimeLoraModel,
                AnimeLoraAutoPickDone = _animeLoraAutoPickDone,
                AnimeLoraStrength = AnimeLoraStrength,
                AnimeAccelModel = AnimeAccelModel,
                AnimeAccelStrength = AnimeAccelStrength,
                AnimeEnableSharpen = AnimeEnableSharpen,
                AnimeSharpenAlpha = AnimeSharpenAlpha,
                IsDepthControl = IsDepthControl,
                DepthControlLoraModel = DepthControlLoraModel,
                ControlPrompt = ControlPrompt,
                ControlNegativePrompt = ControlNegativePrompt,
                ControlStrength = ControlStrength,
                ControlStart = ControlStart,
                ControlEnd = ControlEnd,
                ControlSize = ControlSize.ToParameter(),
                ControlSteps = ControlSteps,
                ControlCfg = ControlCfg,
                EdgeLowThreshold = EdgeLowThreshold,
                EdgeHighThreshold = EdgeHighThreshold,
                Loras = LoraEntries
                    .Select(l => new LoraParameter { Name = l.LoraName, Strength = l.Strength })
                    .ToList()
            };
            var json = JsonSerializer.Serialize(dto, new JsonSerializerOptions { WriteIndented = true });
            File.WriteAllText(_parametersPath, json);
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
            var dto = JsonSerializer.Deserialize<MossParameters>(File.ReadAllText(_parametersPath));
            if (dto is null) return;

            _suppressSave = true;
            try
            {
                if (dto.Prompt is not null) Prompt = dto.Prompt;
                if (!string.IsNullOrWhiteSpace(dto.NegativePrompt)) NegativePrompt = dto.NegativePrompt;
                if (dto.AspectRatio is not null) AspectRatio = dto.AspectRatio;
                if (dto.Megapixels is not null) Megapixels = dto.Megapixels.Value;
                if (dto.CustomWidth is not null) CustomWidth = dto.CustomWidth.Value;
                if (dto.CustomHeight is not null) CustomHeight = dto.CustomHeight.Value;
                if (dto.UseCustomSize is not null) UseCustomSize = dto.UseCustomSize.Value;
                if (dto.IsModelsExpanded is not null) IsModelsExpanded = dto.IsModelsExpanded.Value;
                if (dto.Steps is not null) Steps = dto.Steps.Value;
                if (dto.Cfg is not null) Cfg = dto.Cfg.Value;
                if (dto.Sampler is not null) Sampler = dto.Sampler;
                if (dto.Scheduler is not null) Scheduler = dto.Scheduler;
                if (dto.Seed is not null) Seed = dto.Seed.Value;
                if (!string.IsNullOrWhiteSpace(dto.SeedMode)
                    && Enum.TryParse<SeedMode>(dto.SeedMode, true, out var mode))
                    SeedMode = mode;
                if (dto.Denoise is not null) Denoise = dto.Denoise.Value;
                if (dto.UnetModel is not null) UnetModel = dto.UnetModel;
                if (dto.WeightDtype is not null) WeightDtype = dto.WeightDtype;
                if (dto.ClipModel is not null) ClipModel = dto.ClipModel;
                if (dto.VaeModel is not null) VaeModel = dto.VaeModel;
                if (dto.BatchSize is not null) BatchSize = dto.BatchSize.Value;
                if (dto.SkipSingleLayers is not null) SkipSingleLayers = dto.SkipSingleLayers;
                if (dto.SkipStartPercent is not null) SkipStartPercent = dto.SkipStartPercent.Value;
                if (dto.SkipEndPercent is not null) SkipEndPercent = dto.SkipEndPercent.Value;
                if (dto.EnablePromptExpansion is not null) EnablePromptExpansion = dto.EnablePromptExpansion.Value;
                if (dto.EnableSkipGuidance is not null) EnableSkipGuidance = dto.EnableSkipGuidance.Value;
                if (dto.LlmTemperature is not null) LlmTemperature = dto.LlmTemperature.Value;
                if (dto.LlmThinking is not null) LlmThinking = dto.LlmThinking.Value;
                if (dto.SystemPrompt is not null) SystemPrompt = dto.SystemPrompt;
                if (dto.FilenamePrefix is not null) FilenamePrefix = dto.FilenamePrefix;

                if (dto.StepsBeforeAccel is > 0) _stepsBeforeAccel = dto.StepsBeforeAccel.Value;
                if (dto.CfgBeforeAccel is > 0) _cfgBeforeAccel = dto.CfgBeforeAccel.Value;

                // 直接恢复开关字段，避免 setter 用默认值覆盖已保存的步数 / CFG
                var accel = dto.EnableAccelLora ?? false;
                if (_enableAccelLora != accel)
                {
                    _enableAccelLora = accel;
                    OnPropertyChanged(nameof(EnableAccelLora));
                }

                if (dto.AccelLoraModel is not null)
                    AccelLoraModel = dto.AccelLoraModel;
                else if (_enableAccelLora)
                    // 旧版本参数没有保存加速 LoRA 模型名，回退到默认加速 LoRA
                    AccelLoraModel = AccelLoraName;

                if (dto.EnableHiresFix is not null) EnableHiresFix = dto.EnableHiresFix.Value;
                if (dto.HiresScale is not null) HiresScale = dto.HiresScale.Value;
                if (dto.HiresDenoise is not null) HiresDenoise = dto.HiresDenoise.Value;
                if (dto.HiresSteps is not null) HiresSteps = dto.HiresSteps.Value;

                // 兼容旧版参数文件：旧图生图 / 局部修复模式迁移到新的 WorkMode
                if (!string.IsNullOrWhiteSpace(dto.WorkMode)) WorkMode = dto.WorkMode;
                else if (dto.IsI2IMode == true || dto.IsInpaintMode == true) WorkMode = "i2i";
                if (dto.I2IDenoise is not null) I2IDenoise = dto.I2IDenoise.Value;
                if (dto.I2IEnableTiledUpscale is not null) I2IEnableTiledUpscale = dto.I2IEnableTiledUpscale.Value;
                if (dto.I2ISize is not null)
                {
                    I2ISize.Load(dto.I2ISize);
                }
                else if (dto.I2IInputScale is not null || dto.I2IOutputWidth is not null || dto.I2IOutputHeight is not null)
                {
                    // 旧版参数迁移：输入缩放 + 固定输出宽高
                    var legacy = new ImageSizeParameter { InputScale = dto.I2IInputScale };
                    if (dto.I2IOutputWidth is > 0 && dto.I2IOutputHeight is > 0)
                    {
                        legacy.UseCustomSize = true;
                        legacy.CustomWidth = dto.I2IOutputWidth;
                        legacy.CustomHeight = dto.I2IOutputHeight;
                    }
                    I2ISize.Load(legacy);
                }
                if (dto.LayoutSize is not null) LayoutSize.Load(dto.LayoutSize);
                if (dto.LayoutBoxes is not null) Layout.LoadParameters(dto.LayoutBoxes);
                // 旧版默认提示词迁移为工作流推荐的提示词；用户自己改过的保留
                const string oldAnimePrompt = "保持原图人物的五官与动作，将动漫画面转换为真实摄影风格，自然光影，细腻肤质，高细节";
                const string oldAnimeNegativePrompt = "动漫风格，插画，二次元，低质量，模糊，畸形，水印，文字";
                if (dto.AnimePrompt is not null && dto.AnimePrompt != oldAnimePrompt) AnimePrompt = dto.AnimePrompt;
                if (dto.AnimeNegativePrompt is not null && dto.AnimeNegativePrompt != oldAnimeNegativePrompt)
                    AnimeNegativePrompt = dto.AnimeNegativePrompt;
                if (dto.AnimeSteps is not null) AnimeSteps = dto.AnimeSteps.Value;
                if (dto.AnimeCfg is not null) AnimeCfg = dto.AnimeCfg.Value;
                // 旧版动漫面板自带加速 LoRA，默认保存为 4 步 / CFG 1；现在统一由顶部全局开关控制，
                // 若全局未开启加速则迁移回 er_sde 的推荐步数，避免 4 步 CFG 1 直接出糊图
                if (!_enableAccelLora && AnimeSteps <= 6 && AnimeCfg <= 1.05)
                {
                    AnimeSteps = 25;
                    AnimeCfg = 2.5;
                }
                if (dto.AnimeSize is not null)
                    AnimeSize.Load(dto.AnimeSize);
                else if (dto.AnimeMegapixels is not null)
                    AnimeSize.Load(new ImageSizeParameter { Megapixels = dto.AnimeMegapixels });
                if (dto.AnimeLoraAutoPickDone is not null) _animeLoraAutoPickDone = dto.AnimeLoraAutoPickDone.Value;
                if (dto.AnimeLoraModel is not null)
                {
                    _animeLoraModel = dto.AnimeLoraModel;
                    OnPropertyChanged(nameof(AnimeLoraModel));
                    OnPropertyChanged(nameof(AnimeLoraChoice));
                    OnPropertyChanged(nameof(AnimeLoraHint));
                }
                if (dto.AnimeLoraStrength is not null) AnimeLoraStrength = dto.AnimeLoraStrength.Value;
                // 旧参数文件没有加速 LoRA 字段：保留默认启用的 4 步加速 LoRA（与用户已保存的 4 步 / CFG 1 匹配）
                if (dto.AnimeAccelModel is not null)
                {
                    _animeAccelModel = dto.AnimeAccelModel;
                    OnPropertyChanged(nameof(AnimeAccelModel));
                    OnPropertyChanged(nameof(AnimeAccelChoice));
                    OnPropertyChanged(nameof(AnimeAccelHint));
                    // 更早的版本没有全局加速开关：若旧配置启用了动漫加速 LoRA，则迁移到全局开关
                    if (dto.EnableAccelLora is null && dto.AnimeAccelModel != NoAnimeAccelOption
                        && !string.IsNullOrWhiteSpace(dto.AnimeAccelModel))
                    {
                        _enableAccelLora = true;
                        OnPropertyChanged(nameof(EnableAccelLora));
                        if (string.IsNullOrWhiteSpace(AccelLoraModel)) AccelLoraModel = dto.AnimeAccelModel;
                    }
                }
                if (dto.AnimeAccelStrength is not null) AnimeAccelStrength = dto.AnimeAccelStrength.Value;
                if (dto.AnimeEnableSharpen is not null) AnimeEnableSharpen = dto.AnimeEnableSharpen.Value;
                if (dto.AnimeSharpenAlpha is not null) AnimeSharpenAlpha = dto.AnimeSharpenAlpha.Value;
                OnPropertyChanged(nameof(AnimeQualityHint));
                if (dto.IsDepthControl is not null) IsDepthControl = dto.IsDepthControl.Value;
                if (!string.IsNullOrWhiteSpace(dto.DepthControlLoraModel)) DepthControlLoraModel = dto.DepthControlLoraModel;
                if (dto.ControlPrompt is not null) ControlPrompt = dto.ControlPrompt;
                if (dto.ControlNegativePrompt is not null) ControlNegativePrompt = dto.ControlNegativePrompt;
                if (dto.ControlStrength is not null) ControlStrength = dto.ControlStrength.Value;
                if (dto.ControlStart is not null) ControlStart = dto.ControlStart.Value;
                if (dto.ControlEnd is not null) ControlEnd = dto.ControlEnd.Value;
                if (dto.ControlSize is not null)
                    ControlSize.Load(dto.ControlSize);
                else if (dto.ControlMegapixels is not null)
                    ControlSize.Load(new ImageSizeParameter { Megapixels = dto.ControlMegapixels });
                if (dto.ControlSteps is not null) ControlSteps = dto.ControlSteps.Value;
                if (dto.ControlCfg is not null) ControlCfg = dto.ControlCfg.Value;
                if (dto.EdgeLowThreshold is not null) EdgeLowThreshold = dto.EdgeLowThreshold.Value;
                if (dto.EdgeHighThreshold is not null) EdgeHighThreshold = dto.EdgeHighThreshold.Value;

                LoraEntries.Clear();
                if (dto.Loras is not null)
                {
                    foreach (var lora in dto.Loras)
                    {
                        if (string.IsNullOrWhiteSpace(lora.Name)) continue;
                        LoraEntries.Add(new LoraEntryViewModel(lora.Name, lora.Strength));
                    }
                }
                OnPropertyChanged(nameof(LoraCountText));
                RefreshDepthControlLoraState();
            }
            finally
            {
                _suppressSave = false;
            }
        }
        catch
        {
            // 参数文件损坏时忽略，使用工作流默认值
        }
    }

    /// <summary>把全部工作流参数恢复为模板默认值（设置页「恢复默认」调用）。</summary>
    public void ResetToDefaults()
    {
        void Apply()
        {
            _suppressSave = true;
            try
            {
                LoraEntries.Clear();
                LoadDefaultsFromWorkflow();
                SeedMode = SeedMode.Random;
                _stepsBeforeAccel = Steps;
                _cfgBeforeAccel = Cfg;
                if (_enableAccelLora)
                {
                    _enableAccelLora = false;
                    OnPropertyChanged(nameof(EnableAccelLora));
                }
                UseCustomSize = false;
                CustomWidth = 1024;
                CustomHeight = 1024;
                _customSizeInitialized = false;
                IsModelsExpanded = true;
                AccelLoraModel = string.Empty;
                EnableHiresFix = false;
                HiresScale = 1.5;
                HiresDenoise = 0.45;
                HiresSteps = 12;
                WorkMode = "t2i";
                I2ISourceImage = null;
                _i2iSourceBytes = null;
                _i2iImageName = string.Empty;
                _i2iSourceFileName = "reference.png";
                I2ISize.Reset(ImageSizeOptions.SourceAspectRatio, 1.0);
                I2IEnableTiledUpscale = false;
                LayoutSize.Reset("1:1", 1.0);
                Layout.Clear();
                AnimePrompt = "保持原图人物的细节，将人物和背景转为写实风格，摄影级光影";
                AnimeNegativePrompt = "worst quality, bad anatomy, watermark, jpeg artifact, amputee, severed hands, severed feet, twisted arms, twisted legs, multiple arms, multiple fingers, multiple thighs, oily skin.";
                AnimeSteps = 25;
                AnimeCfg = 2.5;
                AnimeSize.Reset(ImageSizeOptions.SourceAspectRatio, 1.4);
                _animeLoraModel = string.Empty;
                _animeLoraAutoPickDone = false;
                OnPropertyChanged(nameof(AnimeLoraModel));
                _animeAccelModel = DefaultAnimeAccelLora;
                AnimeAccelStrength = 1.0;
                AnimeEnableSharpen = true;
                AnimeSharpenAlpha = 0.6;
                OnPropertyChanged(nameof(AnimeAccelModel));
                OnPropertyChanged(nameof(AnimeAccelChoice));
                OnPropertyChanged(nameof(AnimeLoraChoice));
                OnPropertyChanged(nameof(AnimeLoraHint));
                AnimeLoraStrength = 1.0;
                IsDepthControl = true;
                DepthControlLoraModel = DepthControlLoraName;
                ControlPrompt = "写实摄影，自然光影，高质量细节";
                ControlNegativePrompt = "低质量，模糊，畸形，水印，文字";
                ControlStrength = 1.0;
                ControlStart = 0.0;
                ControlEnd = 1.0;
                ControlSize.Reset(ImageSizeOptions.SourceAspectRatio, 1.0);
                ControlSteps = 25;
                ControlCfg = 2.5;
                EdgeLowThreshold = 0.1;
                EdgeHighThreshold = 0.3;
                OnPropertyChanged(nameof(HasI2IImage));
                OnPropertyChanged(nameof(I2IImageInfo));
                SeedOptions.ClearManualSeedFlag();
                IsSeedHistoryOpen = false;
                try { if (File.Exists(_parametersPath)) File.Delete(_parametersPath); } catch { }
            }
            finally
            {
                _suppressSave = false;
            }
        }

        OnUi(Apply);
    }

    // ===== 工作流默认值读取 =====
    private bool TryGetInput(WorkflowTemplate template, string nodeId, string inputKey, out object? raw)
    {
        raw = null;
        return template.Nodes.TryGetValue(nodeId, out var node)
               && node.Inputs.TryGetValue(inputKey, out raw) && raw is not null;
    }

    private bool TryGetInput(string nodeId, string inputKey, out object? raw) =>
        TryGetInput(_template, nodeId, inputKey, out raw);

    private string ReadString(WorkflowTemplate template, string nodeId, string inputKey, string fallback)
    {
        if (!TryGetInput(template, nodeId, inputKey, out var raw)) return fallback;
        if (raw is JsonElement je)
            return je.ValueKind == JsonValueKind.String ? je.GetString() ?? fallback : je.ToString();
        return raw?.ToString() ?? fallback;
    }

    private string ReadString(string nodeId, string inputKey, string fallback) =>
        ReadString(_template, nodeId, inputKey, fallback);

    private double ReadDouble(WorkflowTemplate template, string nodeId, string inputKey, double fallback)
    {
        if (!TryGetInput(template, nodeId, inputKey, out var raw)) return fallback;
        if (raw is JsonElement je && je.ValueKind == JsonValueKind.Number && je.TryGetDouble(out var d)) return d;
        return double.TryParse(raw?.ToString(), System.Globalization.NumberStyles.Float,
            System.Globalization.CultureInfo.InvariantCulture, out var parsed) ? parsed : fallback;
    }

    private double ReadDouble(string nodeId, string inputKey, double fallback) =>
        ReadDouble(_template, nodeId, inputKey, fallback);

    private long ReadLong(string nodeId, string inputKey, long fallback)
    {
        if (!TryGetInput(nodeId, inputKey, out var raw)) return fallback;
        if (raw is JsonElement je && je.ValueKind == JsonValueKind.Number)
        {
            if (je.TryGetInt64(out var l)) return l;
            if (je.TryGetDouble(out var d)) return (long)d;
        }
        return long.TryParse(raw?.ToString(), out var parsed) ? parsed : fallback;
    }

    private bool ReadBool(string nodeId, string inputKey, bool fallback)
    {
        if (!TryGetInput(nodeId, inputKey, out var raw)) return fallback;
        if (raw is JsonElement je)
        {
            if (je.ValueKind == JsonValueKind.True) return true;
            if (je.ValueKind == JsonValueKind.False) return false;
        }
        return bool.TryParse(raw?.ToString(), out var parsed) ? parsed : fallback;
    }

    // ===== 兜底选项（后端未提供 object_info 选项时使用） =====
    // 与后端 ResolutionSelector 的候选值保持一致
    private static readonly string[] FallbackRatios =
    {
        "1:1 (Square)", "2:3 (Portrait Photo)", "3:2 (Photo)", "3:4 (Portrait Standard)",
        "4:3 (Standard)", "9:16 (Portrait Widescreen)", "16:9 (Widescreen)", "21:9 (Ultrawide)"
    };
    private static readonly string[] FallbackSamplers =
    {
        "er_sde", "euler", "euler_ancestral", "dpmpp_2m", "dpmpp_2m_sde", "ddim", "uni_pc"
    };
    private static readonly string[] FallbackSchedulers =
    {
        "simple", "normal", "karras", "exponential", "sgm_uniform", "beta"
    };
    private static readonly string[] FallbackWeightDtypes =
    {
        "default", "fp8_e4m3fn", "fp8_e4m3fn_fast", "fp8_e5m2"
    };

    public void Dispose()
    {
        _jobRunner.Abort();
        _saveTimer.Stop();
        _progressTimer?.Stop();
        SaveParameters();
        _context.WorkflowParameters.UnregisterResetHandler(_context.PluginId);
        _context.ComfyClient.ProgressChanged -= OnProgress;
        _context.ComfyClient.GenerationCompleted -= OnCompleted;
        _context.ComfyClient.ErrorOccurred -= OnError;
        _context.ComfyClient.PreviewFrameReceived -= OnPreviewFrame;
        _context.Settings.SettingsChanged -= OnSettingsChanged;
    }
}

/// <summary>持久化到 parameters.json 的工作流参数。</summary>
public sealed class MossParameters
{
    public string? Prompt { get; set; }
    public string? NegativePrompt { get; set; }
    public string? AspectRatio { get; set; }
    public double? Megapixels { get; set; }
    public bool? UseCustomSize { get; set; }
    public int? CustomWidth { get; set; }
    public int? CustomHeight { get; set; }
    public bool? IsModelsExpanded { get; set; }
    public double? Steps { get; set; }
    public double? Cfg { get; set; }
    public string? Sampler { get; set; }
    public string? Scheduler { get; set; }
    public long? Seed { get; set; }
    public string? SeedMode { get; set; }
    public double? Denoise { get; set; }
    public string? UnetModel { get; set; }
    public string? WeightDtype { get; set; }
    public string? ClipModel { get; set; }
    public string? VaeModel { get; set; }
    public double? BatchSize { get; set; }
    public string? SkipSingleLayers { get; set; }
    public double? SkipStartPercent { get; set; }
    public double? SkipEndPercent { get; set; }
    public bool? EnablePromptExpansion { get; set; }
    public bool? EnableSkipGuidance { get; set; }
    public double? LlmTemperature { get; set; }
    public bool? LlmThinking { get; set; }
    public string? SystemPrompt { get; set; }
    public string? FilenamePrefix { get; set; }
    public bool? EnableAccelLora { get; set; }
    public string? AccelLoraModel { get; set; }
    public double? StepsBeforeAccel { get; set; }
    public double? CfgBeforeAccel { get; set; }
    public bool? EnableHiresFix { get; set; }
    public double? HiresScale { get; set; }
    public double? HiresDenoise { get; set; }
    public double? HiresSteps { get; set; }
    public bool? ExportFirstPassImage { get; set; }
    public string? WorkMode { get; set; }
    public bool? IsI2IMode { get; set; }
    public double? I2IDenoise { get; set; }
    /// <summary>旧版图生图字段，仅用于迁移读取。</summary>
    public double? I2IInputScale { get; set; }
    public int? I2IOutputWidth { get; set; }
    public int? I2IOutputHeight { get; set; }
    public bool? I2IEnableTiledUpscale { get; set; }
    /// <summary>图生图：输入缩放与输出尺寸。</summary>
    public ImageSizeParameter? I2ISize { get; set; }
    /// <summary>选框生图：输出尺寸与选框列表。</summary>
    public ImageSizeParameter? LayoutSize { get; set; }
    public List<LayoutBoxParameter>? LayoutBoxes { get; set; }
    public string? AnimePrompt { get; set; }
    public string? AnimeNegativePrompt { get; set; }
    public double? AnimeSteps { get; set; }
    public double? AnimeCfg { get; set; }
    /// <summary>旧版动漫转真人分辨率字段，仅用于迁移读取。</summary>
    public double? AnimeMegapixels { get; set; }
    public ImageSizeParameter? AnimeSize { get; set; }
    public string? AnimeLoraModel { get; set; }
    public bool? AnimeLoraAutoPickDone { get; set; }
    public double? AnimeLoraStrength { get; set; }
    public string? AnimeAccelModel { get; set; }
    public double? AnimeAccelStrength { get; set; }
    public bool? AnimeEnableSharpen { get; set; }
    public double? AnimeSharpenAlpha { get; set; }
    public bool? IsDepthControl { get; set; }
    public string? DepthControlLoraModel { get; set; }
    public string? ControlPrompt { get; set; }
    public string? ControlNegativePrompt { get; set; }
    public double? ControlStrength { get; set; }
    public double? ControlStart { get; set; }
    public double? ControlEnd { get; set; }
    /// <summary>旧版结构控制分辨率字段，仅用于迁移读取。</summary>
    public double? ControlMegapixels { get; set; }
    public ImageSizeParameter? ControlSize { get; set; }
    public double? ControlSteps { get; set; }
    public double? ControlCfg { get; set; }
    public double? EdgeLowThreshold { get; set; }
    public double? EdgeHighThreshold { get; set; }
    /// <summary>旧版局部修复模式字段，仅用于迁移读取。</summary>
    public bool? IsInpaintMode { get; set; }
    public List<LoraParameter>? Loras { get; set; }
}

public sealed class LoraParameter
{
    public string Name { get; set; } = string.Empty;
    public double Strength { get; set; } = 1.0;
}

/// <summary>一条 LoRA 设置：选择的 LoRA 文件与强度。</summary>
public sealed class LoraEntryViewModel : ViewModelBase
{
    private string _loraName;
    public string LoraName
    {
        get => _loraName;
        set
        {
            // 下拉列表刷新清空时忽略 null，避免把已保存的 LoRA 选择冲掉
            if (value is null) return;
            if (SetProperty(ref _loraName, value))
                OnPropertyChanged(nameof(IsMissingName));
        }
    }

    /// <summary>该条目尚未选择 LoRA 模型（界面高亮提示，生成前会被校验拦截）。</summary>
    public bool IsMissingName => string.IsNullOrWhiteSpace(_loraName);

    private double _strength;
    public double Strength
    {
        get => _strength;
        set => SetProperty(ref _strength, value);
    }

    public LoraEntryViewModel(string loraName, double strength)
    {
        _loraName = loraName;
        _strength = strength;
    }
}

/// <summary>最近作品缩略图项。带对比首图时表示“复合图”（一次+二次 / 原图+结果 / 选框画布+结果共用一个位置）。</summary>
public sealed class MossThumbViewModel : ViewModelBase
{
    /// <summary>缩略图主图（二采图；未开二采时为唯一结果图）。</summary>
    public BitmapImage Image { get; }

    /// <summary>对应的对比首图（一次采样图 / 参考图 / 选框画布）；普通单图时为 null。</summary>
    public BitmapImage? FirstPassImage { get; }

    /// <summary>该复合图的首图是否为图生图参考图（用于「原图 / 结果」文案）。</summary>
    public bool FirstPassIsOriginal { get; }

    private readonly string? _firstPassLabel;
    private readonly string? _secondPassLabel;
    private readonly string? _firstPassTitle;
    private readonly string? _secondPassTitle;

    /// <summary>尺寸文案里的首图简称：一次 / 原图 / 选框画布。</summary>
    public string FirstPassLabel => _firstPassLabel ?? (FirstPassIsOriginal ? "原图" : "一次");

    /// <summary>尺寸文案里的主图简称：二次 / 结果。</summary>
    public string SecondPassLabel => _secondPassLabel ?? (FirstPassIsOriginal ? "结果" : "二次");

    /// <summary>首图完整名称（查看器标题 / 图层菜单）：一次采样图 / 参考图 / 选框画布。</summary>
    public string FirstPassTitle => _firstPassTitle ?? (FirstPassIsOriginal ? "参考图" : "一次采样图");

    /// <summary>主图完整名称（查看器标题 / 图层菜单）：二次采样图 / 图生图结果 / 生成结果。</summary>
    public string SecondPassTitle => _secondPassTitle ?? (FirstPassIsOriginal ? "图生图结果" : "二次采样图");

    public bool HasFirstPass => FirstPassImage is not null;

    private readonly string? _layersToolTip;

    public string LayersToolTip => _layersToolTip
        ?? (FirstPassIsOriginal
            ? "包含参考图与图生图结果，点击切换查看"
            : "包含一次与二次采样两张图，点击切换查看");

    public DateTime CreatedAt { get; }
    public string TimeText => CreatedAt.ToString("HH:mm");

    /// <summary>缩略图对应的原图像素尺寸。</summary>
    public string SizeText => $"{Image.PixelWidth} × {Image.PixelHeight} px";

    /// <summary>复合图角标：同时包含两张图，显示为图层图标 + 数量。</summary>
    public string ImageCount => HasFirstPass ? "2" : "1";
    public bool HasBadge => HasFirstPass;

    /// <summary>对比首图的像素尺寸文案。</summary>
    public string FirstPassSizeText => FirstPassImage is null
        ? string.Empty
        : $"{FirstPassImage.PixelWidth} × {FirstPassImage.PixelHeight} px";

    private bool _isSelected;
    public bool IsSelected
    {
        get => _isSelected;
        set => SetProperty(ref _isSelected, value);
    }

    public MossThumbViewModel(BitmapImage image, DateTime createdAt, BitmapImage? firstPassImage = null,
        bool firstPassIsOriginal = false, string? layersToolTip = null,
        string? firstPassLabel = null, string? secondPassLabel = null,
        string? firstPassTitle = null, string? secondPassTitle = null)
    {
        Image = image;
        CreatedAt = createdAt;
        FirstPassImage = firstPassImage;
        _layersToolTip = layersToolTip;
        _firstPassLabel = firstPassLabel;
        _secondPassLabel = secondPassLabel;
        _firstPassTitle = firstPassTitle;
        _secondPassTitle = secondPassTitle;
        FirstPassIsOriginal = firstPassIsOriginal;
    }
}
