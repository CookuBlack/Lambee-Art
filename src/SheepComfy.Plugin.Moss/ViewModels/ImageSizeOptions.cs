// ============================================================================
//  Lambee Art · 羊仔本地 AI 创作台
//  Copyright (c) 2026 Cooku Black (https://github.com/CookuBlack). All rights reserved.
//  Licensed under the Lambee Art Source-Available License 1.0 — output commercial use allowed; software resale prohibited.
//  Author fingerprint: LA-1E38-2BF2-13EB  ·  CookuBlack  ·  Lambee Art
// ============================================================================
using System.Collections.ObjectModel;
using SheepComfy.Core.Models;
using SheepComfy.Plugin.Moss.Services;

namespace SheepComfy.Plugin.Moss;

/// <summary>输入缩放 + 输出尺寸参数的持久化快照。</summary>
public sealed class ImageSizeParameter
{
    public string? AspectRatio { get; set; }
    public double? Megapixels { get; set; }
    public bool? UseCustomSize { get; set; }
    public bool? UseSourceSize { get; set; }
    /// <summary>「按原图缩放」模式下的倍率（0.25–2.0，默认 1.0 即原图尺寸）。</summary>
    public double? SourceScale { get; set; }
    public int? CustomWidth { get; set; }
    public int? CustomHeight { get; set; }
    public double? InputScale { get; set; }
}

/// <summary>
/// 图像输入类工作流共用的尺寸选项：
/// 输入缩放 0–1（送入模型前缩放输入图片）；输出尺寸可按「比例 + 分辨率（百万像素）」换算，或直接指定宽高。
/// </summary>
public sealed class ImageSizeOptions : ViewModelBase
{
    public const string SourceAspectRatio = "原图比例";

    private readonly bool _includeSourceRatio;
    private bool _sourceSizeEnabled;
    private bool _restoreSourceRatio;
    private bool _restoreSourceSize;
    private bool _showInputScale;

    private int _sourceWidth = 1024;
    private int _sourceHeight = 1024;
    private bool _hasSource;

    // 未手动修改时，随原图尺寸 / 比例 / 分辨率自动联动
    private bool _megapixelsAuto = true;
    private bool _aspectAuto = true;
    private bool _customAuto = true;

    private Func<(int Width, int Height)>? _aspectProvider;

    public ObservableCollection<string> AspectRatioOptions { get; } = new();

    private string _aspectRatio = "1:1";
    private double _megapixels = 1.0;
    private bool _useCustomSize;
    private bool _useSourceSize;
    private double _sourceScale = 1.0;
    private int _customWidth = 1024;
    private int _customHeight = 1024;
    private double _inputScale = 1.0;

    public ImageSizeOptions(bool includeSourceRatio, string defaultAspectRatio = "1:1",
        double defaultMegapixels = 1.0, bool showInputScale = true)
    {
        _includeSourceRatio = includeSourceRatio;
        _sourceSizeEnabled = includeSourceRatio;
        _showInputScale = showInputScale;

        if (includeSourceRatio) AspectRatioOptions.Add(SourceAspectRatio);
        foreach (var ratio in ImageSizeMath.StandardAspectRatios)
            if (!AspectRatioOptions.Contains(ratio)) AspectRatioOptions.Add(ratio);

        _aspectRatio = AspectRatioOptions.Contains(defaultAspectRatio) ? defaultAspectRatio : AspectRatioOptions[0];
        _megapixels = Math.Round(Math.Clamp(defaultMegapixels, 0.1, 4.0), 2);
    }

    /// <summary>
    /// 一次性同步当前工作模式是否具备原图输入：文生图模式关闭输入缩放、「原图比例」与「原图尺寸」，
    /// 切回图像输入模式时恢复用户此前选择的原图相关设置。
    /// </summary>
    public void ApplySourceContext(bool hasSourceInput, bool allowSourceSizeOption = true)
    {
        ShowInputScale = hasSourceInput;
        SetSourceSizeEnabled(hasSourceInput && allowSourceSizeOption);
        NotifySizeChanged();
    }

    /// <summary>
    /// 载入参考图（或切换到图生图类模式）时，把输出自动切换为「原图比例 + 默认 1MP」。
    /// 避免沿用文生图阶段选过的竖屏/方图比例，把横版参考图硬拉伸后导致图生图完全不参考原图。
    /// </summary>
    public void PreferSourceAspectRatio(double megapixels = 1.0)
    {
        if (!_includeSourceRatio || !_hasSource) return;
        _useCustomSize = false;
        _useSourceSize = false;
        _aspectAuto = true;
        _aspectRatio = SourceAspectRatio;
        _megapixels = Math.Round(Math.Clamp(megapixels, 0.1, 4.0), 2);
        _megapixelsAuto = false;
        OnPropertyChanged(nameof(AspectRatio));
        OnPropertyChanged(nameof(Megapixels));
        OnPropertyChanged(nameof(UseSourceSize));
        OnPropertyChanged(nameof(UseCustomSize));
        OnPropertyChanged(nameof(IsSourceSizeMode));
        OnPropertyChanged(nameof(IsRatioMode));
        OnPropertyChanged(nameof(IsCustomMode));
        NotifySizeChanged();
    }

    /// <summary>
    /// 启用 / 停用原图相关能力（「原图比例」与「原图尺寸」），如文生图模式没有原图，两者都不应出现。
    /// 停用时会临时记住原图尺寸/比例选择，重新启用后自动恢复。
    /// </summary>
    public void SetSourceSizeEnabled(bool enabled)
    {
        if (!_includeSourceRatio) return;
        if (_sourceSizeEnabled == enabled) return;
        _sourceSizeEnabled = enabled;

        if (enabled)
        {
            if (!AspectRatioOptions.Contains(SourceAspectRatio))
                AspectRatioOptions.Insert(0, SourceAspectRatio);
            if (_restoreSourceSize)
            {
                _restoreSourceSize = false;
                _restoreSourceRatio = false;
                _useSourceSize = true;
                _useCustomSize = false;
                OnPropertyChanged(nameof(UseSourceSize));
                OnPropertyChanged(nameof(IsSourceSizeMode));
                OnPropertyChanged(nameof(IsRatioMode));
                OnPropertyChanged(nameof(IsCustomMode));
            }
            else if (_restoreSourceRatio || (_aspectAuto && _hasSource))
            {
                _restoreSourceRatio = false;
                _aspectRatio = SourceAspectRatio;
                OnPropertyChanged(nameof(AspectRatio));
            }
        }
        else
        {
            AspectRatioOptions.Remove(SourceAspectRatio);
            if (_aspectRatio == SourceAspectRatio)
            {
                _restoreSourceRatio = true;
                _aspectRatio = "1:1";
                OnPropertyChanged(nameof(AspectRatio));
            }
            if (_useSourceSize)
            {
                _restoreSourceSize = true;
                _useSourceSize = false;
                OnPropertyChanged(nameof(UseSourceSize));
                OnPropertyChanged(nameof(IsSourceSizeMode));
                OnPropertyChanged(nameof(IsRatioMode));
                OnPropertyChanged(nameof(IsCustomMode));
            }
        }
        NotifySizeChanged();
    }

    /// <summary>是否显示输入缩放区域（文生图模式无需显示）。</summary>
    public bool ShowInputScale
    {
        get => _showInputScale;
        set => SetProperty(ref _showInputScale, value);
    }

    /// <summary>输入图片缩放比例（0–1）：只影响送入模型的输入图片大小，不直接决定输出尺寸。</summary>
    public double InputScale
    {
        get => _inputScale;
        set
        {
            var clamped = Math.Round(Math.Clamp(value, 0.0, 1.0), 2);
            if (SetProperty(ref _inputScale, clamped))
            {
                OnPropertyChanged(nameof(InputSizeText));
                OnPropertyChanged(nameof(InputScaleTip));
            }
        }
    }

    private string? _inputSizeTextOverride;

    /// <summary>特定模式可覆盖输入缩放下方的尺寸说明（例如动漫转真人需要展示实际生成画布而非上传尺寸）。</summary>
    public string? InputSizeTextOverride
    {
        get => _inputSizeTextOverride;
        set
        {
            if (_inputSizeTextOverride == value) return;
            _inputSizeTextOverride = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(InputSizeText));
            OnPropertyChanged(nameof(InputScaleTip));
        }
    }

    public string InputSizeText
    {
        get
        {
            if (!_showInputScale) return string.Empty;
            if (_inputSizeTextOverride is not null) return _inputSizeTextOverride;
            if (!_hasSource) return "选择图片后可调整输入缩放";
            var (tw, th) = ImageSizeMath.ComputeScaledSize(_sourceWidth, _sourceHeight, _inputScale);
            return $"{tw} × {th} px";
        }
    }

    /// <summary>输入缩放的悬浮说明：原图尺寸与显存提示等附加信息，避免占用界面空间。</summary>
    public string InputScaleTip
    {
        get
        {
            var parts = new List<string>();
            if (_hasSource) parts.Add($"原图 {_sourceWidth} × {_sourceHeight} px");
            if (!string.IsNullOrWhiteSpace(_extraHint)) parts.Add(_extraHint.Trim());
            parts.Add("缩放仅影响送入模型的尺寸");
            return string.Join("\n", parts);
        }
    }

    private string _extraHint = string.Empty;

    /// <summary>输入缩放区块下方的补充说明（例如动漫转真人的参考条件显存估算）。</summary>
    public string ExtraHint
    {
        get => _extraHint;
        set
        {
            value ??= string.Empty;
            if (_extraHint == value) return;
            _extraHint = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(HasExtraHint));
            OnPropertyChanged(nameof(InputScaleTip));
        }
    }

    public bool HasExtraHint => !string.IsNullOrWhiteSpace(_extraHint);

    /// <summary>当前输入缩放后的像素尺寸；尚无原图时返回 (0, 0)。</summary>
    public (int Width, int Height) ScaledInputSize()
    {
        if (!_hasSource) return (0, 0);
        return ImageSizeMath.ComputeScaledSize(_sourceWidth, _sourceHeight, _inputScale);
    }

    // ===== 输出尺寸 =====

    public string AspectRatio
    {
        get => _aspectRatio;
        set
        {
            // 下拉刷新清空列表时会回写 null，忽略以保留当前选择
            if (string.IsNullOrWhiteSpace(value)) return;
            if (!AspectRatioOptions.Contains(value)) return;
            if (_aspectRatio == value) return;
            _aspectRatio = value;
            _aspectAuto = false;
            OnPropertyChanged();
            NotifySizeChanged();
        }
    }

    public double Megapixels
    {
        get => _megapixels;
        set
        {
            var clamped = Math.Round(Math.Clamp(value, 0.1, 4.0), 2);
            if (_megapixels == clamped) return;
            _megapixels = clamped;
            _megapixelsAuto = false;
            OnPropertyChanged();
            NotifySizeChanged();
        }
    }

    /// <summary>是否显示「原图尺寸」选项（仅当前工作模式具备原图输入时显示）。</summary>
    public bool ShowSourceSizeOption => _includeSourceRatio && _sourceSizeEnabled;

    /// <summary>是否允许选中「原图尺寸」（需要先上传原图）。</summary>
    public bool CanUseSourceSize => ShowSourceSizeOption && _hasSource;

    /// <summary>「按原图缩放」悬浮说明。</summary>
    public string SourceSizeTip => _hasSource
        ? "按上传原图的像素尺寸等比缩放输出（倍率 0.25–2.0，1.00 即原图尺寸）"
        : "上传图片后可选：按原图像素尺寸等比缩放输出";

    /// <summary>「按原图缩放」的缩放倍率：输出宽高 = 原图像素 × 倍率，并保持比例按 16 对齐。</summary>
    public double SourceScale
    {
        get => _sourceScale;
        set
        {
            var clamped = Math.Round(Math.Clamp(value, 0.25, 2.0), 2);
            if (Math.Abs(_sourceScale - clamped) < 0.0001) return;
            _sourceScale = clamped;
            OnPropertyChanged();
            NotifySizeChanged();
        }
    }

    /// <summary>「按原图缩放」说明文字：展示按原图与倍率换算后的实际输出尺寸。</summary>
    public string SourceSizeNote
    {
        get
        {
            if (!_hasSource) return "上传图片后可按原图等比缩放输出（倍率 1.00 即原图尺寸）";
            var (w, h) = ResolveSourceSize();
            var detail = Math.Abs(_sourceScale - 1.0) < 0.001
                ? $"与原图 {_sourceWidth} × {_sourceHeight} 一致"
                : $"原图 {_sourceWidth} × {_sourceHeight} × {_sourceScale:0.00}";
            return $"输出 {w} × {h} px（{detail}，按 16 对齐）";
        }
    }

    /// <summary>按原图尺寸与倍率等比换算输出宽高；超过 4096 时保持比例整体收缩。</summary>
    private (int Width, int Height) ResolveSourceSize()
    {
        var scale = Math.Clamp(_sourceScale, 0.25, 2.0);
        var maxSide = Math.Max(_sourceWidth, _sourceHeight);
        if (maxSide > 0 && maxSide * scale > ImageSizeMath.MaxDimension)
            scale = ImageSizeMath.MaxDimension / (double)maxSide;
        return (ImageSizeMath.Align16(_sourceWidth * scale), ImageSizeMath.Align16(_sourceHeight * scale));
    }

    public bool UseSourceSize
    {
        get => _useSourceSize;
        set
        {
            if (value && !CanUseSourceSize) return;
            if (_useSourceSize == value) return;
            _useSourceSize = value;
            if (value) _useCustomSize = false;
            OnPropertyChanged();
            OnPropertyChanged(nameof(IsSourceSizeMode));
            OnPropertyChanged(nameof(IsRatioMode));
            OnPropertyChanged(nameof(IsCustomMode));
            NotifySizeChanged();
        }
    }

    public bool UseCustomSize
    {
        get => _useCustomSize;
        set
        {
            if (_useCustomSize == value) return;
            _useCustomSize = value;
            if (value) _useSourceSize = false;
            OnPropertyChanged();
            OnPropertyChanged(nameof(IsSourceSizeMode));
            OnPropertyChanged(nameof(IsRatioMode));
            OnPropertyChanged(nameof(IsCustomMode));
            NotifySizeChanged();
        }
    }

    public bool IsSourceSizeMode
    {
        get => _useSourceSize;
        set { if (value) UseSourceSize = true; }
    }

    public bool IsRatioMode
    {
        get => !_useCustomSize && !_useSourceSize;
        set
        {
            if (!value) return;
            UseSourceSize = false;
            UseCustomSize = false;
        }
    }

    public bool IsCustomMode
    {
        get => _useCustomSize;
        set { if (value) UseCustomSize = true; }
    }

    public int CustomWidth
    {
        get => _customWidth;
        set
        {
            var clamped = ImageSizeMath.Align16(value);
            if (_customWidth == clamped) return;
            _customWidth = clamped;
            _customAuto = false;
            OnPropertyChanged();
            NotifySizeChanged();
        }
    }

    public int CustomHeight
    {
        get => _customHeight;
        set
        {
            var clamped = ImageSizeMath.Align16(value);
            if (_customHeight == clamped) return;
            _customHeight = clamped;
            _customAuto = false;
            OnPropertyChanged();
            NotifySizeChanged();
        }
    }

    /// <summary>当前实际输出尺寸（原图尺寸、自定义宽高，或比例 + 百万像素换算结果）。</summary>
    public (int Width, int Height) ResolveSize()
    {
        if (_useSourceSize && CanUseSourceSize)
            return ResolveSourceSize();
        if (_useCustomSize) return (_customWidth, _customHeight);
        return ResolveRatioSize();
    }

    public string SizeText
    {
        get
        {
            var (w, h) = ResolveSize();
            var detail = _useSourceSize && CanUseSourceSize
                ? (Math.Abs(_sourceScale - 1.0) < 0.001 ? "与原图一致" : $"原图 ×{_sourceScale:0.00}")
                : _useCustomSize
                    ? "自定义宽高"
                    : $"{(string.IsNullOrWhiteSpace(_aspectRatio) ? "1:1" : _aspectRatio)} · {_megapixels:0.0} MP";
            return $"画面：{w} × {h} px（{detail}）";
        }
    }

    /// <summary>画面尺寸卡片右上角的像素尺寸摘要（如 1024 × 1024 px）。</summary>
    public string SizeBadgeText
    {
        get
        {
            var (w, h) = ResolveSize();
            return $"{w} × {h} px";
        }
    }

    /// <summary>画面尺寸卡片的副标题：当前采用的方式与参数摘要。</summary>
    public string SizeModeText
    {
        get
        {
            if (_useSourceSize && CanUseSourceSize)
                return Math.Abs(_sourceScale - 1.0) < 0.001
                    ? "与原图一致 · 原始像素"
                    : $"按原图缩放 · ×{_sourceScale:0.00}";
            if (_useCustomSize) return "自定义宽高 · 自动对齐 16";
            var ratio = string.IsNullOrWhiteSpace(_aspectRatio) ? "1:1" : _aspectRatio.Split(' ')[0];
            return $"{ratio} · {_megapixels:0.0} MP";
        }
    }

    private (int Width, int Height) ResolveRatioSize()
    {
        var (sw, sh) = GetAspectSource();
        return ImageSizeMath.PresetSize(_aspectRatio, _megapixels, sw, sh);
    }

    private (int Width, int Height) GetAspectSource()
    {
        if (_aspectProvider is not null)
        {
            var (pw, ph) = _aspectProvider();
            if (pw > 0 && ph > 0) return (pw, ph);
        }
        return _hasSource ? (_sourceWidth, _sourceHeight) : (0, 0);
    }

    /// <summary>设置参考图原始尺寸；未手动修改过的比例 / 分辨率 / 自定义宽高会自动跟随。</summary>
    public void SetSourceSize(int width, int height, bool adaptMegapixels = true)
    {
        if (width <= 0 || height <= 0) return;
        _sourceWidth = width;
        _sourceHeight = height;
        _hasSource = true;

        if (_aspectAuto && ShowSourceSizeOption)
        {
            _aspectRatio = SourceAspectRatio;
            OnPropertyChanged(nameof(AspectRatio));
        }

        if (adaptMegapixels && _megapixelsAuto)
        {
            var mp = Math.Clamp(Math.Round((double)width * height / 1_048_576.0, 1), 0.5, 4.0);
            if (Math.Abs(_megapixels - mp) > 0.001)
            {
                _megapixels = mp;
                OnPropertyChanged(nameof(Megapixels));
            }
        }

        if (_customAuto) SyncCustomFromRatio();
        NotifySizeChanged();
    }

    /// <summary>原图比例来源变化（例如扩图扩展像素变化）时刷新显示与自动宽高。</summary>
    public void NotifySourceChanged()
    {
        if (_customAuto) SyncCustomFromRatio();
        NotifySizeChanged();
    }

    /// <summary>指定「原图比例」的实际尺寸来源（如扩图后的画布尺寸）。</summary>
    public void SetAspectProvider(Func<(int Width, int Height)>? provider)
    {
        _aspectProvider = provider;
        if (_customAuto) SyncCustomFromRatio();
        NotifySizeChanged();
    }

    private void SyncCustomFromRatio()
    {
        var (w, h) = ResolveRatioSize();
        if (_customWidth == w && _customHeight == h) return;
        _customWidth = w;
        _customHeight = h;
        OnPropertyChanged(nameof(CustomWidth));
        OnPropertyChanged(nameof(CustomHeight));
    }

    private void NotifySizeChanged()
    {
        if (_customAuto)
        {
            var (w, h) = ResolveRatioSize();
            if (_customWidth != w || _customHeight != h)
            {
                _customWidth = w;
                _customHeight = h;
                OnPropertyChanged(nameof(CustomWidth));
                OnPropertyChanged(nameof(CustomHeight));
            }
        }
        OnPropertyChanged(nameof(SizeText));
        OnPropertyChanged(nameof(SizeBadgeText));
        OnPropertyChanged(nameof(SizeModeText));
        OnPropertyChanged(nameof(InputSizeText));
        OnPropertyChanged(nameof(InputScaleTip));
        OnPropertyChanged(nameof(ShowSourceSizeOption));
        OnPropertyChanged(nameof(SourceSizeNote));
        OnPropertyChanged(nameof(SourceSizeTip));
        OnPropertyChanged(nameof(CanUseSourceSize));
        OnPropertyChanged(nameof(SourceScale));
    }

    // ===== 持久化 =====

    public ImageSizeParameter ToParameter() => new()
    {
        AspectRatio = _aspectRatio,
        Megapixels = _megapixels,
        UseCustomSize = _useCustomSize,
        UseSourceSize = _useSourceSize,
        SourceScale = _sourceScale,
        CustomWidth = _customWidth,
        CustomHeight = _customHeight,
        InputScale = _inputScale
    };

    public void Load(ImageSizeParameter p)
    {
        if (!string.IsNullOrWhiteSpace(p.AspectRatio) && AspectRatioOptions.Contains(p.AspectRatio)
            && (ShowSourceSizeOption || p.AspectRatio != SourceAspectRatio))
        {
            _aspectRatio = p.AspectRatio;
            _aspectAuto = false;
            OnPropertyChanged(nameof(AspectRatio));
        }
        if (p.Megapixels is > 0)
        {
            _megapixels = Math.Round(Math.Clamp(p.Megapixels.Value, 0.1, 4.0), 2);
            _megapixelsAuto = false;
            OnPropertyChanged(nameof(Megapixels));
        }
        if (p.InputScale is not null)
        {
            _inputScale = Math.Round(Math.Clamp(p.InputScale.Value, 0.0, 1.0), 2);
            OnPropertyChanged(nameof(InputScale));
        }
        if (p.SourceScale is > 0)
            _sourceScale = Math.Round(Math.Clamp(p.SourceScale.Value, 0.25, 2.0), 2);
        if (p.CustomWidth is > 0)
        {
            _customWidth = ImageSizeMath.Align16(p.CustomWidth.Value);
            _customAuto = false;
            OnPropertyChanged(nameof(CustomWidth));
        }
        if (p.CustomHeight is > 0)
        {
            _customHeight = ImageSizeMath.Align16(p.CustomHeight.Value);
            _customAuto = false;
            OnPropertyChanged(nameof(CustomHeight));
        }
        if (p.UseSourceSize == true && CanUseSourceSize)
        {
            _useSourceSize = true;
            _useCustomSize = false;
        }
        else if (p.UseCustomSize is not null)
        {
            _useCustomSize = p.UseCustomSize.Value;
            _useSourceSize = false;
        }
        OnPropertyChanged(nameof(UseSourceSize));
        OnPropertyChanged(nameof(IsSourceSizeMode));
        OnPropertyChanged(nameof(UseCustomSize));
        OnPropertyChanged(nameof(IsRatioMode));
        OnPropertyChanged(nameof(IsCustomMode));
        NotifySizeChanged();
    }

    /// <summary>恢复默认：比例、分辨率、自定义宽高与输入缩放全部回到初始状态。</summary>
    public void Reset(string? defaultAspectRatio = null, double? defaultMegapixels = null)
    {
        _aspectAuto = true;
        _megapixelsAuto = true;
        _customAuto = true;
        _useCustomSize = false;
        _useSourceSize = false;
        _restoreSourceSize = false;
        _restoreSourceRatio = false;
        _inputScale = 1.0;
        _sourceScale = 1.0;

        var aspect = defaultAspectRatio ?? (ShowSourceSizeOption ? SourceAspectRatio : "1:1");
        _aspectRatio = AspectRatioOptions.Contains(aspect) ? aspect : AspectRatioOptions[0];
        _megapixels = Math.Round(Math.Clamp(defaultMegapixels ?? 1.0, 0.1, 4.0), 2);

        OnPropertyChanged(nameof(AspectRatio));
        OnPropertyChanged(nameof(Megapixels));
        OnPropertyChanged(nameof(UseCustomSize));
        OnPropertyChanged(nameof(UseSourceSize));
        OnPropertyChanged(nameof(IsSourceSizeMode));
        OnPropertyChanged(nameof(IsRatioMode));
        OnPropertyChanged(nameof(IsCustomMode));
        OnPropertyChanged(nameof(InputScale));
        NotifySizeChanged();
    }
}
