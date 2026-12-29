// ============================================================================
//  Lambee Art · 羊仔本地 AI 创作台
//  Copyright (c) 2026 Cooku Black (https://github.com/CookuBlack). All rights reserved.
//  Licensed under the Lambee Art Source-Available License 1.0 — output commercial use allowed; software resale prohibited.
//  Author fingerprint: LA-2971-5B4D-E060  ·  CookuBlack  ·  Lambee Art
// ============================================================================
using System.Collections.ObjectModel;
using System.IO;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using SheepComfy.Core.ComfyUI;
using SheepComfy.Core.Models;
using SheepComfy.Core.Plugins;
using SheepComfy.Core.Services;
using SheepComfy.Plugin.Moss.Services;

namespace SheepComfy.Plugin.Moss;

/// <summary>Qwen Image 2.1 Turbo 插件视图模型：生图 / 编辑 / 扩图 / 移除 / 局部重绘，全部基于 ComfyUI 官方节点。</summary>
public sealed class QwenViewModel : ViewModelBase, IResultPreviewViewModel, IResultThumbActions, ISeedViewModel, IDisposable
{
    private const string SamplerNodeId = "custom";
    private const string DecodeNodeId = "18:8";
    private const string DefaultUnet = "Qwen image-2.1-Tubro\\qwen_image_2.1_turbo_int8_convrot.safetensors";
    private const string DefaultClip = "qwen3vl_8b_int8_convrot.safetensors";
    private const string DefaultVae = "qwen_image_2.1_vae_bf16.safetensors";
    private const string DefaultNegative = "低画质，模糊，畸变，文字水印，错误结构";
    public const int MaxEditReferenceCount = 10;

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
    private readonly WorkflowTemplate _editTemplate;
    private readonly WorkflowTemplate _outpaintTemplate;
    private readonly WorkflowTemplate _removeTemplate;
    private readonly WorkflowTemplate _redrawTemplate;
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
    private PendingInpaintRequest? _pendingInpaintJob;
    private byte[]? _sourceBytes;
    private string _sourceFileName = "source.png";
    private byte[]? _maskBytes;
    private string _maskFileName = "mask.png";

    // 生成队列：任务按提交顺序排队，逐个执行；参数以入队时的快照为准
    private readonly QueuedJobRunner _jobRunner;
    private bool _lastRunSucceeded;
    private bool _cancelRequested;
    private BitmapImage? _lastJobThumb;
    private string? _lastJobFileName;

    /// <summary>移除 / 重绘的待回贴任务：Job 按输入缩放后的工作尺寸处理，完成后回到未缩放的原始全分辨率。</summary>
    private sealed class PendingInpaintRequest
    {
        public InpaintCropJob Job { get; init; } = null!;
        public BitmapSource OriginalBitmap { get; init; } = null!;
        public byte[] OriginalMask { get; init; } = Array.Empty<byte>();
        public int OriginalWidth { get; init; }
        public int OriginalHeight { get; init; }
        public byte[] FullReferencePng { get; init; } = Array.Empty<byte>();
    }

    /// <summary>所有生成模式共用的种子状态、历史随机数与种子模式。</summary>
    public SeedOptions SeedOptions { get; }

    // ===== 工作模式 =====
    private string _workMode = "t2i";
    public string WorkMode
    {
        get => _workMode;
        set
        {
            value = value is "t2i" or "edit" or "outpaint" or "remove" or "redraw" ? value : "t2i";
            if (!SetProperty(ref _workMode, value)) return;
            OnPropertyChanged(nameof(IsT2IMode));
            OnPropertyChanged(nameof(IsEditMode));
            OnPropertyChanged(nameof(IsOutpaintMode));
            OnPropertyChanged(nameof(IsRemoveMode));
            OnPropertyChanged(nameof(IsRedrawMode));
            OnPropertyChanged(nameof(ShowSizeOptions));
            OnPropertyChanged(nameof(GenerateButtonText));
            OnPropertyChanged(nameof(OutputSizeText));
            OnPropertyChanged(nameof(CurrentPrompt));
            OnPropertyChanged(nameof(CurrentPromptCount));
            OnPropertyChanged(nameof(CanAddEditReference));
            OnPropertyChanged(nameof(EditReferenceHint));
            OnPropertyChanged(nameof(EditReferenceCountText));
            IsCompareMode = false;
            OnPropertyChanged(nameof(CanCompare));
            OnPropertyChanged(nameof(CompareImage));
            OnPropertyChanged(nameof(FirstPassImage));
            // 扩图会扩展画布，不提供「原图尺寸」选项；移除 / 重绘支持输入缩放但输出恒为原图尺寸
            Size?.ApplySourceContext(_workMode != "t2i", allowSourceSizeOption: _workMode != "outpaint");
            if (_workMode == "outpaint") NotifyOutpaintCanvasChanged();
        }
    }
    public bool IsT2IMode { get => _workMode == "t2i"; set { if (value) WorkMode = "t2i"; } }
    public bool IsEditMode { get => _workMode == "edit"; set { if (value) WorkMode = "edit"; } }
    public bool IsOutpaintMode { get => _workMode == "outpaint"; set { if (value) WorkMode = "outpaint"; } }
    public bool IsRemoveMode { get => _workMode == "remove"; set { if (value) WorkMode = "remove"; } }
    public bool IsRedrawMode { get => _workMode == "redraw"; set { if (value) WorkMode = "redraw"; } }
    /// <summary>移除 / 局部重绘的「输出尺寸」面板关闭（输出恒为未缩放原图尺寸），输入缩放面板在图片下方独立显示。</summary>
    public bool ShowSizeOptions => _workMode is not ("remove" or "redraw");

    public string GenerateButtonText => "生成";

    // ===== 各模式提示词 =====
    private string _t2iPrompt = "一张高清写实摄影作品，主体清晰，光影自然，细节丰富";
    public string T2iPrompt
    {
        get => _t2iPrompt;
        set { if (SetProperty(ref _t2iPrompt, value ?? string.Empty)) NotifyCurrentPromptIf("t2i"); }
    }
    public string T2iPromptCount => $"{_t2iPrompt.Length}/4000";

    private string _editPrompt = "只修改描述中的内容，其余保持原图不变，保持原图风格、色调、光影与人物特征";
    public string EditPrompt
    {
        get => _editPrompt;
        set { if (SetProperty(ref _editPrompt, value ?? string.Empty)) NotifyCurrentPromptIf("edit"); }
    }
    public string EditPromptCount => $"{_editPrompt.Length}/4000";

    private string _outpaintPrompt = "移除图像中的灰色区域，无缝自然延展为完整图像。";
    public string OutpaintPrompt
    {
        get => _outpaintPrompt;
        set { if (SetProperty(ref _outpaintPrompt, value ?? string.Empty)) NotifyCurrentPromptIf("outpaint"); }
    }
    public string OutpaintPromptCount => $"{_outpaintPrompt.Length}/4000";

    private string _removePrompt = "移除图像中的绿色区域";
    public string RemovePrompt
    {
        get => _removePrompt;
        set { if (SetProperty(ref _removePrompt, value ?? string.Empty)) NotifyCurrentPromptIf("remove"); }
    }
    public string RemovePromptCount => $"{_removePrompt.Length}/4000";

    private string _redrawPrompt = "按照提示自然重绘画面中标记的区域，其余区域保持不变";
    public string RedrawPrompt
    {
        get => _redrawPrompt;
        set { if (SetProperty(ref _redrawPrompt, value ?? string.Empty)) NotifyCurrentPromptIf("redraw"); }
    }
    public string RedrawPromptCount => $"{_redrawPrompt.Length}/4000";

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
            "edit" => EditPrompt,
            "outpaint" => OutpaintPrompt,
            "remove" => RemovePrompt,
            "redraw" => RedrawPrompt,
            _ => T2iPrompt
        };
        set
        {
            switch (_workMode)
            {
                case "edit": EditPrompt = value; break;
                case "outpaint": OutpaintPrompt = value; break;
                case "remove": RemovePrompt = value; break;
                case "redraw": RedrawPrompt = value; break;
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
            "edit" => nameof(EditPromptCount),
            "outpaint" => nameof(OutpaintPromptCount),
            "remove" => nameof(RemovePromptCount),
            "redraw" => nameof(RedrawPromptCount),
            _ => nameof(T2iPromptCount)
        });
    }

    // ===== 输入缩放 + 输出尺寸 / 分块 =====
    /// <summary>输入缩放（0–1）与输出尺寸（按比例+分辨率，或指定宽高）；文生图模式不显示输入缩放。</summary>
    public ImageSizeOptions Size { get; }

    private bool _tiledUpscale;
    public bool TiledUpscale
    {
        get => _tiledUpscale;
        set => SetProperty(ref _tiledUpscale, value);
    }

    public string OutputSizeText
    {
        get
        {
            // 扩图恒按「原图 + 四向扩展像素」得到的扩展画布输出：扩图如果还能按原画面尺寸输出，就等于没扩
            if (_workMode == "outpaint")
            {
                var (cw, ch) = OutpaintCanvasSize();
                return cw > 0 && ch > 0
                    ? $"输出：{cw} × {ch} px（扩展画布） · Turbo 8 步"
                    : "输出：选择原图后按扩展画布尺寸输出 · Turbo 8 步";
            }
            if (_workMode is "remove" or "redraw")
            {
                return _sourcePixelWidth > 0 && _sourcePixelHeight > 0
                    ? $"输出：{_sourcePixelWidth} × {_sourcePixelHeight} px（保持未缩放原图尺寸，仅修改遮罩区域） · Turbo 8 步"
                    : "输出：自动保持原图尺寸，仅修改遮罩区域 · Turbo 8 步";
            }
            var (w, h) = Size.ResolveSize();
            return $"画面：{w} × {h} px · Turbo 8 步";
        }
    }

    // ===== 扩图参数 =====
    private int _outpaintLeft = 256;
    public int OutpaintLeft
    {
        get => _outpaintLeft;
        set { if (SetProperty(ref _outpaintLeft, Math.Clamp(value, 0, 2048))) NotifyOutpaintCanvasChanged(); }
    }
    private int _outpaintTop = 0;
    public int OutpaintTop
    {
        get => _outpaintTop;
        set { if (SetProperty(ref _outpaintTop, Math.Clamp(value, 0, 2048))) NotifyOutpaintCanvasChanged(); }
    }
    private int _outpaintRight = 256;
    public int OutpaintRight
    {
        get => _outpaintRight;
        set { if (SetProperty(ref _outpaintRight, Math.Clamp(value, 0, 2048))) NotifyOutpaintCanvasChanged(); }
    }
    private int _outpaintBottom = 0;
    public int OutpaintBottom
    {
        get => _outpaintBottom;
        set { if (SetProperty(ref _outpaintBottom, Math.Clamp(value, 0, 2048))) NotifyOutpaintCanvasChanged(); }
    }
    private int _outpaintFeathering = 40;
    public int OutpaintFeathering { get => _outpaintFeathering; set => SetProperty(ref _outpaintFeathering, Math.Clamp(value, 0, 256)); }

    /// <summary>扩图输出方式说明：按输入缩放后的图像尺寸向外扩展并输出扩展画布，画布宽高自动对齐 16。</summary>
    public string OutpaintOutputHint
    {
        get
        {
            var (w, h) = OutpaintCanvasSize();
            var (baseW, baseH) = OutpaintBaseSize();
            return w > 0 && h > 0
                ? $"基础图 {baseW} × {baseH} px（输入缩放后）向外扩展，输出画布 {w} × {h} px（16 对齐，不缩回原图尺寸）"
                : "按输入缩放后的图像尺寸 + 四向扩展像素输出扩展画布，画布宽高自动对齐 16";
        }
    }

    public string OutpaintSummary
    {
        get
        {
            var (w, h) = OutpaintCanvasSize();
            var (_, _, left, top, right, bottom) = OutpaintLayout();
            return $"左 {left} · 上 {top} · 右 {right} · 下 {bottom} px"
                   + (w > 0 && h > 0 ? $"　→　画布 {w} × {h} px" : string.Empty);
        }
    }

    public string OutpaintCanvasText
    {
        get
        {
            var (w, h) = OutpaintCanvasSize();
            return w > 0 && h > 0 ? $"扩展后画布 {w} × {h} px" : "选择原图后显示扩展画布尺寸";
        }
    }

    private int _sourcePixelWidth;
    private int _sourcePixelHeight;

    private void NotifyOutpaintCanvasChanged()
    {
        OnPropertyChanged(nameof(OutpaintSummary));
        OnPropertyChanged(nameof(OutpaintCanvasText));
        OnPropertyChanged(nameof(OutpaintOutputHint));
        OnPropertyChanged(nameof(OutputSizeText));
    }

    private (int Width, int Height) OutpaintBaseSize()
    {
        if (_sourcePixelWidth <= 0 || _sourcePixelHeight <= 0) return (0, 0);
        // 与上传逻辑严格一致：输入缩放为 1.00 时直接使用原图原始像素尺寸（不额外拉伸），
        // 缩放时按 InpaintImageProcessor.Resize 的同一公式四舍五入对齐 16，保证画布几何与实际上传输入完全一致。
        var scale = Math.Clamp(Size.InputScale, 0.01, 1.0);
        if (Math.Abs(scale - 1.0) < 0.001) return (_sourcePixelWidth, _sourcePixelHeight);
        var w = Math.Max(16, (int)Math.Round(_sourcePixelWidth * scale / 16.0) * 16);
        var h = Math.Max(16, (int)Math.Round(_sourcePixelHeight * scale / 16.0) * 16);
        return (w, h);
    }

    /// <summary>扩图编辑器使用的基础尺寸（输入缩放后的尺寸）。</summary>
    public (int Width, int Height) OutpaintBasePixelSize => OutpaintBaseSize();

    /// <summary>
    /// 扩图几何：以「输入缩放后的图像尺寸」为基础，加上四向扩展像素；画布宽高向上对齐 16，
    /// 多出的对齐像素仅补到右边 / 下边，保证基础图不变形且宽高满足 Qwen 潜空间 16 对齐要求。
    /// </summary>
    private (int Width, int Height, int Left, int Top, int Right, int Bottom) OutpaintLayout()
    {
        var (baseW, baseH) = OutpaintBaseSize();
        if (baseW <= 0 || baseH <= 0) return (0, 0, 0, 0, 0, 0);
        int left = Math.Max(0, OutpaintLeft);
        int top = Math.Max(0, OutpaintTop);
        int right = Math.Max(0, OutpaintRight);
        int bottom = Math.Max(0, OutpaintBottom);
        int width = AlignUpTo16(baseW + left + right);
        int height = AlignUpTo16(baseH + top + bottom);
        int actualRight = Math.Max(0, width - baseW - left);
        int actualBottom = Math.Max(0, height - baseH - top);
        return (width, height, left, top, actualRight, actualBottom);
    }

    private static int AlignUpTo16(int value) => Math.Max(16, (value + 15) / 16 * 16);

    private (int Width, int Height) OutpaintCanvasSize()
    {
        var (w, h, _, _, _, _) = OutpaintLayout();
        return (w, h);
    }

    // ===== 参考图 / 遮罩图 =====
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

    /// <summary>图像编辑额外参考图（image_2 起）；与主图 image_1 合计最多 10 张。</summary>
    public ObservableCollection<QwenReferenceImage> EditReferences { get; } = new();
    public bool HasEditReferences => EditReferences.Count > 0;
    public bool CanAddEditReference => _workMode == "edit" && EditReferences.Count < MaxEditReferenceCount - 1;
    public string EditReferenceCountText => $"{EditReferences.Count + (HasSourceImage ? 1 : 0)}/{MaxEditReferenceCount}";
    public string EditReferenceHint => "原图作为 image_1，参考图按 image_2、image_3… 引用；每张参考图可单独调节输入缩放";

    public int AddEditReferences(IEnumerable<(byte[] Bytes, string FileName)> items)
    {
        var added = 0;
        foreach (var (bytes, fileName) in items)
        {
            if (EditReferences.Count >= MaxEditReferenceCount - 1) break;
            var bitmap = ImageLoader.FromBytes(bytes);
            if (bitmap is null) continue;
            var slot = EditReferences.Count + 2;
            EditReferences.Add(new QwenReferenceImage(slot, bitmap, bytes,
                string.IsNullOrWhiteSpace(fileName) ? $"reference_{slot}.png" : fileName));
            added++;
        }
        if (added > 0)
        {
            OnPropertyChanged(nameof(HasEditReferences));
            OnPropertyChanged(nameof(CanAddEditReference));
            OnPropertyChanged(nameof(EditReferenceHint));
            OnPropertyChanged(nameof(EditReferenceCountText));
            StatusMessage = $"已添加 {added} 张参考图";
        }
        return added;
    }

    public void RemoveEditReference(QwenReferenceImage item)
    {
        if (!EditReferences.Remove(item)) return;
        for (var i = 0; i < EditReferences.Count; i++)
            EditReferences[i].Slot = i + 2;
        OnPropertyChanged(nameof(HasEditReferences));
        OnPropertyChanged(nameof(CanAddEditReference));
        OnPropertyChanged(nameof(EditReferenceHint));
        OnPropertyChanged(nameof(EditReferenceCountText));
        StatusMessage = "已移除参考图";
    }
    private string _sourceInfo = string.Empty;
    public string SourceInfo { get => _sourceInfo; private set => SetProperty(ref _sourceInfo, value); }

    private BitmapImage? _maskImage;
    public BitmapImage? MaskImage
    {
        get => _maskImage;
        private set
        {
            if (!SetProperty(ref _maskImage, value)) return;
            OnPropertyChanged(nameof(HasMaskImage));
            OnPropertyChanged(nameof(MaskDrawHint));
        }
    }
    public bool HasMaskImage => _maskImage is not null;
    private BitmapSource? _maskPreviewImage;
    /// <summary>遮罩预览图：仅遮罩区域显示半透明品牌红，未绘制区域完全透明。</summary>
    public BitmapSource? MaskPreviewImage
    {
        get => _maskPreviewImage;
        private set => SetProperty(ref _maskPreviewImage, value);
    }
    public string MaskDrawHint => !HasSourceImage
        ? "请先选择原图，再绘制遮罩"
        : HasMaskImage
            ? "遮罩已绘制 · 点击下方按钮可重新编辑"
            : "尚未绘制遮罩 · 点击下方按钮打开遮罩绘制窗口";
    private byte[]? _maskPixels;
    private string _maskInfo = string.Empty;
    public string MaskInfo { get => _maskInfo; private set => SetProperty(ref _maskInfo, value); }

    /// <summary>返回当前遮罩像素（0–255，与原图同尺寸），用于再次编辑时还原画布。</summary>
    public byte[]? GetMaskPixels() => _maskPixels is { Length: > 0 } ? _maskPixels.ToArray() : null;

    /// <summary>接收遮罩绘制窗口返回的灰度遮罩，编码为 PNG 供工作流上传。</summary>
    public void SetMaskFromDrawing(byte[] mask, int width, int height)
    {
        if (width <= 0 || height <= 0 || mask.Length != width * height) return;
        var bgra = new byte[width * height * 4];
        for (var i = 0; i < mask.Length; i++)
        {
            var v = mask[i];
            var o = i * 4;
            bgra[o] = v;
            bgra[o + 1] = v;
            bgra[o + 2] = v;
            bgra[o + 3] = 255;
        }
        var source = BitmapSource.Create(width, height, 96, 96, PixelFormats.Bgra32, null, bgra, width * 4);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(source));
        using var ms = new MemoryStream();
        encoder.Save(ms);

        // 生成仅遮罩区域可见的半透明红色预览（BGRA + 遮罩透明度），避免整图被染色
        var overlay = new byte[width * height * 4];
        for (var i = 0; i < mask.Length; i++)
        {
            var alpha = (byte)(mask[i] * 0.55);
            var o = i * 4;
            overlay[o] = 0x45;      // B (#E14B45)
            overlay[o + 1] = 0x4B;  // G
            overlay[o + 2] = 0xE1;  // R
            overlay[o + 3] = alpha;
        }
        var preview = BitmapSource.Create(width, height, 96, 96, PixelFormats.Bgra32, null, overlay, width * 4);
        preview.Freeze();
        MaskPreviewImage = preview;

        _maskPixels = mask.ToArray();
        LoadMaskImage(ms.ToArray(), "绘制的遮罩.png");
        StatusMessage = "已更新遮罩（红色区域为操作区域）";
    }

    public void LoadSourceImage(byte[] bytes, string fileName)
    {
        var bitmap = ImageLoader.FromBytes(bytes);
        if (bitmap is null)
        {
            StatusMessage = "图片解码失败";
            return;
        }
        var (w, h) = ImageLoader.GetPixelSize(bytes);
        // 更换原图时旧遮罩尺寸已不匹配，直接重置
        _maskBytes = null;
        _maskPixels = null;
        MaskImage = null;
        MaskPreviewImage = null;
        MaskInfo = string.Empty;
        _sourceBytes = bytes;
        _sourceFileName = string.IsNullOrWhiteSpace(fileName) ? "source.png" : fileName;
        SourceImage = bitmap;
        SourceInfo = w > 0 && h > 0 ? $"{Path.GetFileName(_sourceFileName)} · {w} × {h}" : Path.GetFileName(_sourceFileName);
        OnPropertyChanged(nameof(MaskDrawHint));

        if (w > 0 && h > 0)
        {
            _sourcePixelWidth = w;
            _sourcePixelHeight = h;
            Size.SetSourceSize(w, h);
            OnPropertyChanged(nameof(OutpaintSummary));
            OnPropertyChanged(nameof(OutpaintCanvasText));
            OnPropertyChanged(nameof(OutpaintOutputHint));
            OnPropertyChanged(nameof(OutputSizeText));
        }
        StatusMessage = "已加载参考图";
        OnPropertyChanged(nameof(EditReferenceHint));
        OnPropertyChanged(nameof(EditReferenceCountText));
        OnPropertyChanged(nameof(CompareImage));
        OnPropertyChanged(nameof(CanCompare));
        RaiseCommands();
    }

    public void LoadMaskImage(byte[] bytes, string fileName)
    {
        var bitmap = ImageLoader.FromBytes(bytes);
        if (bitmap is null)
        {
            StatusMessage = "遮罩图解码失败";
            return;
        }
        var (w, h) = ImageLoader.GetPixelSize(bytes);
        _maskBytes = bytes;
        _maskFileName = string.IsNullOrWhiteSpace(fileName) ? "mask.png" : fileName;
        MaskImage = bitmap;
        MaskInfo = w > 0 && h > 0 ? $"{Path.GetFileName(_maskFileName)} · {w} × {h}" : Path.GetFileName(_maskFileName);
        StatusMessage = "已加载遮罩图（白色区域为操作区域）";
    }

    /// <summary>删除原图，恢复空态导入。</summary>
    public void ClearSourceImage()
    {
        if (_sourceBytes is null && SourceImage is null) return;
        _sourceBytes = null;
        _sourceFileName = "source.png";
        SourceImage = null;
        SourceInfo = string.Empty;
        _sourcePixelWidth = 0;
        _sourcePixelHeight = 0;
        _maskBytes = null;
        _maskPixels = null;
        MaskImage = null;
        MaskPreviewImage = null;
        MaskInfo = string.Empty;
        OnPropertyChanged(nameof(MaskDrawHint));
        OnPropertyChanged(nameof(OutpaintSummary));
        OnPropertyChanged(nameof(OutpaintCanvasText));
        OnPropertyChanged(nameof(OutpaintOutputHint));
        OnPropertyChanged(nameof(OutputSizeText));
        OnPropertyChanged(nameof(EditReferenceHint));
        OnPropertyChanged(nameof(EditReferenceCountText));
        OnPropertyChanged(nameof(CompareImage));
        OnPropertyChanged(nameof(CanCompare));
        RaiseCommands();
        StatusMessage = "已删除原图，可重新选择";
    }

    /// <summary>删除遮罩图，恢复空态导入。</summary>
    public void ClearMaskImage()
    {
        if (_maskBytes is null && MaskImage is null) return;
        _maskBytes = null;
        _maskPixels = null;
        _maskFileName = "mask.png";
        MaskImage = null;
        MaskPreviewImage = null;
        MaskInfo = string.Empty;
        StatusMessage = "已清除遮罩，可重新绘制";
    }

    // ===== 一致性 LoRA（编辑模式可选）=====
    public const string NoLoraOption = "不使用 LoRA";
    public ObservableCollection<string> LoraOptions { get; } = new() { NoLoraOption };
    private string _selectedEditLora = NoLoraOption;
    public string SelectedEditLora
    {
        get => _selectedEditLora;
        set
        {
            if (value is null) return;
            if (!SetProperty(ref _selectedEditLora, value)) return;
            OnPropertyChanged(nameof(IsEditLoraEnabled));
        }
    }
    private double _editLoraStrength = 0.7;
    public double EditLoraStrength
    {
        get => _editLoraStrength;
        set
        {
            if (!SetProperty(ref _editLoraStrength, Math.Round(Math.Clamp(value, 0.0, 1.5), 2))) return;
            OnPropertyChanged(nameof(EditLoraStrengthText));
        }
    }
    public bool IsEditLoraEnabled =>
        !string.IsNullOrWhiteSpace(_selectedEditLora) &&
        !string.Equals(_selectedEditLora, NoLoraOption, StringComparison.OrdinalIgnoreCase);
    public string EditLoraStrengthText => EditLoraStrength.ToString("0.00");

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
    public string ClipModel
    {
        get => _clipModel;
        set { if (SetProperty(ref _clipModel, value ?? string.Empty)) OnPropertyChanged(nameof(ModelSummary)); }
    }
    private string _vaeModel = DefaultVae;
    public string VaeModel
    {
        get => _vaeModel;
        set { if (SetProperty(ref _vaeModel, value ?? string.Empty)) OnPropertyChanged(nameof(ModelSummary)); }
    }
    private string _modelHint = string.Empty;
    public string ModelHint { get => _modelHint; private set => SetProperty(ref _modelHint, value); }
    public string ModelSummary => string.IsNullOrWhiteSpace(UnetModel)
        ? "未选择模型"
        : Path.GetFileNameWithoutExtension(UnetModel);
    public bool HasUnetModel => !string.IsNullOrWhiteSpace(UnetModel);
    public string ModelDirectoryHint => "请选择 Qwen Image 2.1 Turbo 所需的 UNet / CLIP / VAE 模型";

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
    public string ProgressTitle => "正在生成";
    public string EmptyStateTitle => "小羊正在等待你的灵感";
    public string EmptyStateHint => "输入提示词，点击生成";
    public string ProgressText => $"{Math.Round(_progress)}%";
    public string StatusMessage { get => _statusMessage; set => SetProperty(ref _statusMessage, value); }
    private int _currentStep;
    private int _totalSteps = 8;
    public string StepText => _isGenerating ? $"{_currentStep}/{_totalSteps}" : string.Empty;

    public BitmapImage? ResultImage
    {
        get => _resultImage;
        private set
        {
            if (!SetProperty(ref _resultImage, value)) return;
            if (value is null) IsCompareMode = false;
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
    public string ResultImageSizeText => ResultImage is null
        ? string.Empty
        : $"{ResultImage.PixelWidth} × {ResultImage.PixelHeight} px";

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
            OnPropertyChanged(nameof(CompareImage));
            OnPropertyChanged(nameof(ResultImageSizeText));
        }
    }
    public BitmapImage? CompareImage => FirstPassImage;
    public bool CanCompare => IsResultVisible && FirstPassImage is not null;
    public string FirstPassLabel => "原图";
    public string SecondPassLabel => "结果";

    public IHistoryService History => _context.HistoryService;

    public ICommand GenerateCommand { get; }
    public ICommand CancelGenerateCommand { get; }
    public ICommand OpenPromptEditorCommand { get; }
    public ICommand OpenNegativePromptEditorCommand { get; }
    public ICommand OpenImageViewerCommand { get; }
    public ICommand CompareCommand { get; }
    public ICommand SelectRecentCommand { get; }

    public QwenViewModel(IPluginContext context, WorkflowTemplate t2iTemplate, WorkflowTemplate editTemplate,
        WorkflowTemplate outpaintTemplate, WorkflowTemplate removeTemplate, WorkflowTemplate redrawTemplate)
    {
        _context = context;
        _previewPump = new LivePreviewPump((frame, bmp) => OnUi(() =>
        {
            if (frame.PromptId == _currentPromptId && IsGenerating) LivePreviewImage = bmp;
        }));        _t2iTemplate = t2iTemplate;
        _editTemplate = editTemplate;
        _outpaintTemplate = outpaintTemplate;
        _removeTemplate = removeTemplate;
        _redrawTemplate = redrawTemplate;

        SeedOptions = new SeedOptions(context.PluginDataDirectory);
        _jobRunner = new QueuedJobRunner(context.Queue, context.PluginId, "\uE8B9", () => IsGenerating, CancelAsync);
        Size = new ImageSizeOptions(true, "1:1", 1.0, showInputScale: false);
        Size.ApplySourceContext(false, allowSourceSizeOption: _workMode != "outpaint");
        Size.PropertyChanged += (_, _) =>
        {
            OnPropertyChanged(nameof(OutputSizeText));
            if (_workMode == "outpaint") NotifyOutpaintCanvasChanged();
        };
        Size.SetAspectProvider(() => (_sourcePixelWidth, _sourcePixelHeight));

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
            ApplyOptions(UnetOptions, unet, _objectInfo?.GetComboOptions("UNETLoader", "unet_name"), DefaultUnet, v => UnetModel = v);
            ApplyOptions(ClipOptions, clip, _objectInfo?.GetComboOptions("CLIPLoader", "clip_name"), DefaultClip, v => ClipModel = v);
            ApplyOptions(VaeOptions, vae, _objectInfo?.GetComboOptions("VAELoader", "vae_name"), DefaultVae, v => VaeModel = v);
            RefreshLoraOptions(loras);
            var localCount = unet.Count + clip.Count + vae.Count;
            ModelHint = localCount > 0
                ? $"已读取 {localCount} 个本地模型"
                : string.IsNullOrWhiteSpace(root)
                    ? "未设置模型目录，使用默认 Qwen 模型"
                    : "模型目录中未找到模型，使用默认 Qwen 模型";
        });
    }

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

        var current = SelectedEditLora;
        LoraOptions.Clear();
        LoraOptions.Add(NoLoraOption);
        foreach (var item in merged) LoraOptions.Add(item);

        if (!string.Equals(current, NoLoraOption, StringComparison.OrdinalIgnoreCase) &&
            LoraOptions.Contains(current, StringComparer.OrdinalIgnoreCase))
        {
            var match = LoraOptions.First(x => string.Equals(x, current, StringComparison.OrdinalIgnoreCase));
            if (!string.Equals(_selectedEditLora, match, StringComparison.Ordinal))
            {
                _selectedEditLora = match;
                OnPropertyChanged(nameof(SelectedEditLora));
                OnPropertyChanged(nameof(IsEditLoraEnabled));
            }
            return;
        }

        if (_selectedEditLora != NoLoraOption)
        {
            _selectedEditLora = NoLoraOption;
            OnPropertyChanged(nameof(SelectedEditLora));
            OnPropertyChanged(nameof(IsEditLoraEnabled));
        }

        if (_loraDefaultApplied) return;
        var preferred = merged.FirstOrDefault(x =>
                            x.Contains("一致性", StringComparison.OrdinalIgnoreCase) &&
                            x.Contains("Qwen", StringComparison.OrdinalIgnoreCase))
                        ?? merged.FirstOrDefault(x => x.Contains("一致性", StringComparison.OrdinalIgnoreCase))
                        ?? merged.FirstOrDefault(x => x.Contains("consistency", StringComparison.OrdinalIgnoreCase));
        if (preferred is null) return;
        _loraDefaultApplied = true;
        _selectedEditLora = LoraOptions.First(x => string.Equals(x, preferred, StringComparison.OrdinalIgnoreCase));
        OnPropertyChanged(nameof(SelectedEditLora));
        OnPropertyChanged(nameof(IsEditLoraEnabled));
    }
    private bool _loraDefaultApplied;

    /// <summary>Qwen 各功能模式优先使用的工作流原版 LoRA，随后是社区通用替代文件。</summary>
    private static string[] FunctionalLoraCandidates(string mode) => mode switch
    {
        "outpaint" => new[]
        {
            "Qwen2.1_扩图_GH_3750.safetensors",
            "qwen-image-2.1-outpaint-v2.safetensors",
            "qwen-image-2.1-outpaint.safetensors"
        },
        "redraw" => new[]
        {
            "Qwen2.1 一致性无偏移_GH_V1.0.safetensors",
            "qwen-image-2.1-consistency.safetensors",
            "qwen-image-2.1-consistency-2000.safetensors"
        },
        "remove" => new[]
        {
            "Qwen2.1_万物移除Remove_GH.safetensors",
            "qwen21_remove_v2_s1250.safetensors",
            "qwen21_remove_v2_s1500.safetensors",
            "qwen21_remove_v2_s1000.safetensors",
            "qwen21_remove_v3_s2000.safetensors"
        },
        _ => Array.Empty<string>()
    };

    /// <summary>按文件名（不区分目录与大小写）在当前可用 LoRA 中挑选第一个存在的版本。</summary>
    private string? ResolveAvailableLora(IReadOnlyList<string> candidateFiles)
    {
        foreach (var fileName in candidateFiles)
        {
            foreach (var option in LoraOptions)
            {
                if (string.IsNullOrWhiteSpace(option) || option == NoLoraOption) continue;
                var normalized = option.Replace('\\', '/');
                var slash = normalized.LastIndexOf('/');
                var name = slash >= 0 ? normalized[(slash + 1)..] : normalized;
                if (string.Equals(name, fileName, StringComparison.OrdinalIgnoreCase)) return option;
            }
        }
        return null;
    }

    /// <summary>
    /// 将工作流中内置的功能 LoRA 节点改用本机实际存在的文件；一个都没有时直接绕过该节点，
    /// 避免新建环境未下载 LoRA 时导致整个扩图 / 重绘 / 移除任务提交失败。
    /// </summary>
    private void ApplyFunctionalLora(PromptRequest request, string? nodeId, IReadOnlyList<string> candidateFiles)
    {
        if (string.IsNullOrEmpty(nodeId) || !request.Prompt.TryGetValue(nodeId, out var node)) return;
        var chosen = ResolveAvailableLora(candidateFiles);
        if (chosen is not null)
        {
            node.Inputs["lora_name"] = chosen;
            return;
        }

        if (!node.Inputs.TryGetValue("model", out var upstream) || upstream is null)
        {
            request.Prompt.Remove(nodeId);
            return;
        }
        foreach (var other in request.Prompt.Values)
        {
            if (ReferenceEquals(other, node)) continue;
            foreach (var key in other.Inputs.Keys.ToList())
            {
                if (other.Inputs[key] is object?[] arr && arr.Length == 2 &&
                    arr[0] is string sourceId && sourceId == nodeId)
                    other.Inputs[key] = upstream;
            }
        }
        request.Prompt.Remove(nodeId);
    }

    private static void ApplyOptions(ObservableCollection<string> target, IReadOnlyList<string>? primary,
        IReadOnlyList<string>? secondary, string current, Action<string> setCurrent)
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
        {
            match = merged.FirstOrDefault(x => x.Contains("qwen", StringComparison.OrdinalIgnoreCase)) ?? merged[0];
        }
        if (!string.IsNullOrWhiteSpace(match)) setCurrent(match);
    }

    private void OnSettingsChanged(object? sender, EventArgs e) => _ = RefreshModelsAsync();

    // ===== 提示词编辑 =====
    private void OpenPromptEditor()
    {
        var title = _workMode switch
        {
            "edit" => "编辑图像编辑提示词",
            "outpaint" => "编辑扩图提示词",
            "remove" => "编辑移除提示词",
            "redraw" => "编辑局部重绘提示词",
            _ => "编辑生图提示词"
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
            Views.ImageViewerWindow.Show(Application.Current?.MainWindow, ResultImage, "Qwen Image 2.1 生成结果");
    }

    // ===== 生成 =====
    /// <summary>点击生成：校验通过后把本次参数快照提交到全局队列（连续点击即连续排队）。</summary>
    private Task EnqueueGenerateAsync()
    {
        if (_workMode != "t2i" && _sourceBytes is null)
        {
            Notify("请先选择一张参考图");
            return Task.CompletedTask;
        }
        if (_workMode is "remove" or "redraw" && _maskBytes is null)
        {
            Notify("请先选择一张遮罩图（白色区域为操作区域）");
            return Task.CompletedTask;
        }
        if (string.IsNullOrWhiteSpace(CurrentPrompt))
        {
            Notify("请先输入提示词");
            return Task.CompletedTask;
        }
        if (_workMode == "outpaint" && OutpaintLeft == 0 && OutpaintTop == 0 && OutpaintRight == 0 && OutpaintBottom == 0)
        {
            Notify("扩图至少需要设置一个方向的扩展像素");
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
        var (outputW, outputH) = ResolveJobOutputSize();
        var title = $"{ModeTitle(_workMode)} · {outputW} × {outputH}";
        _jobRunner.Enqueue(title, BuildJobSubtitle(CurrentPrompt), () => RestoreJobSnapshot(snapshot), GenerateCoreAsync,
            () => (_lastJobThumb, _lastJobFileName));
        return Task.CompletedTask;
    }

    private static string ModeTitle(string mode) => mode switch
    {
        "edit" => "图像编辑",
        "outpaint" => "图像扩图",
        "remove" => "元素移除",
        "redraw" => "局部重绘",
        _ => "文生图"
    };

    private (int Width, int Height) ResolveJobOutputSize()
    {
        if (_workMode == "outpaint")
        {
            var canvas = OutpaintCanvasSize();
            if (canvas.Width > 0 && canvas.Height > 0) return canvas;
        }
        // 移除 / 局部重绘在遮罩裁剪区域采样后回贴原图，成品尺寸始终与上传原图完全一致，避免像素漂移
        if (_workMode is "remove" or "redraw" && _sourcePixelWidth > 0 && _sourcePixelHeight > 0)
            return (_sourcePixelWidth, _sourcePixelHeight);
        return Size.ResolveSize();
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
        _pendingInpaintJob = null;
        _pendingCompareSource = _workMode != "t2i" ? SourceImage : null;
        FirstPassImage = null;
        _activeModeLabel = _workMode switch
        {
            "edit" => "图像编辑",
            "outpaint" => "图像扩图",
            "remove" => "元素移除",
            "redraw" => "局部重绘",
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
            _pendingInpaintJob = null;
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
            "edit" => _editTemplate,
            "outpaint" => _outpaintTemplate,
            "remove" => _removeTemplate,
            "redraw" => _redrawTemplate,
            _ => _t2iTemplate
        };
        var request = template.BuildRequest(new Dictionary<string, object?>(), Array.Empty<ParameterDefinition>(), _clientId);
        _pendingInpaintJob = null;

        request.Prompt["18:1"].Inputs["unet_name"] = UnetModel;
        request.Prompt["18:2"].Inputs["clip_name"] = ClipModel;
        request.Prompt["18:3"].Inputs["vae_name"] = VaeModel;
        if (_workMode is "outpaint" or "redraw" or "remove")
        {
            var candidates = FunctionalLoraCandidates(_workMode);
            if (ResolveAvailableLora(candidates) is null)
                await RefreshModelsAsync();
            ApplyFunctionalLora(request, _workMode switch
            {
                "outpaint" => "lora_outpaint",
                "redraw" => "lora_redraw",
                "remove" => "lora_remove",
                _ => null
            }, candidates);
        }
        SeedOptions.ApplySeedMode(_jobRunner.IsDriving);
        SeedOptions.RememberSeed(SeedOptions.Seed);
        request.Prompt["noise"].Inputs["noise_seed"] = SeedOptions.Seed;
        request.Prompt["pos"].Inputs["prompt"] = CurrentPrompt;
        request.Prompt["pos"].Inputs["negative_prompt"] = NegativePrompt;
        request.Prompt["9"].Inputs["filename_prefix"] = _workMode switch
        {
            "edit" => "qwen_image21_edit",
            "outpaint" => "qwen_image21_outpaint",
            "remove" => "qwen_image21_remove",
            "redraw" => "qwen_image21_redraw",
            _ => "qwen_image21_t2i"
        };

        var (outputWidth, outputHeight) = Size.ResolveSize();
        if (_workMode == "outpaint")
        {
            // 扩图输出尺寸唯一：扩展画布（原图 + 四向扩展像素），不存在缩回原画面尺寸的选项
            var (canvasW, canvasH) = OutpaintCanvasSize();
            if (canvasW > 0 && canvasH > 0)
            {
                outputWidth = canvasW;
                outputHeight = canvasH;
            }
        }
        if (_workMode is "remove" or "redraw" && _sourcePixelWidth > 0 && _sourcePixelHeight > 0)
        {
            // 局部采样后回贴原图：逻辑输出尺寸恒为原图尺寸
            outputWidth = _sourcePixelWidth;
            outputHeight = _sourcePixelHeight;
        }
        var inputScale = _workMode == "t2i" ? 1.0 : Size.InputScale;
        _activeOutputWidth = outputWidth;
        _activeOutputHeight = outputHeight;
        _activeInputScale = inputScale;

        var token = Guid.NewGuid().ToString("N")[..12];
        if (_workMode is "edit" or "outpaint")
        {
            var ext = Path.GetExtension(_sourceFileName);
            if (string.IsNullOrWhiteSpace(ext)) ext = ".png";
            var uploadBytes = _sourceBytes!;
            if (Math.Abs(inputScale - 1.0) > 0.001 && SourceImage is not null)
            {
                var scaled = await Task.Run(() => InpaintImageProcessor.Resize(SourceImage, inputScale));
                uploadBytes = scaled.PngBytes;
                ext = ".png";
            }
            var name = await _context.ComfyClient.UploadImageAsync(uploadBytes, $"qwen_{_workMode}_{token}{ext}", "qwen");
            request.Prompt["load_image"].Inputs["image"] = name;
        }
        if (_workMode == "edit" && IsEditLoraEnabled)
            {
                // 一致性 LoRA 可选：串联在 UNet 与 QwenImage21Cache 之间
                request.Prompt["lora_edit"] = new PromptNode
                {
                    ClassType = "LoraLoaderModelOnly",
                    Inputs = new Dictionary<string, object?>
                    {
                        ["model"] = new object?[] { "18:1", 0 },
                        ["lora_name"] = _selectedEditLora,
                        ["strength_model"] = EditLoraStrength
                    }
                };
                request.Prompt["cache"].Inputs["model"] = new object?[] { "lora_edit", 0 };
            }
            if (_workMode == "edit")
            {
            // 多图编辑：image_1 为主图，其余按顺序接入 images.image_2 … images.image_10（官方模板上限 10 张）
            for (var i = 0; i < EditReferences.Count && i < MaxEditReferenceCount - 1; i++)
            {
                var slot = i + 2;
                var item = EditReferences[i];
                var ext = Path.GetExtension(item.FileName);
                if (string.IsNullOrWhiteSpace(ext)) ext = ".png";
                var refName = await _context.ComfyClient.UploadImageAsync(
                    item.Bytes, $"qwen_edit_ref{slot}_{token}{ext}", "qwen");
                request.Prompt[$"load_ref_{slot}"] = new PromptNode
                {
                    ClassType = "LoadImage",
                    Inputs = new Dictionary<string, object?> { ["image"] = refName }
                };
                // 每张参考图独立输入缩放：以默认 1.0MP 为基准，按缩放比例的平方换算目标像素量
                var refScale = Math.Clamp(item.InputScale, 0.0, 1.0);
                var refMegapixels = Math.Round(Math.Clamp(1.0 * refScale * refScale, 0.05, 1.0), 3);
                request.Prompt[$"scale_ref_{slot}"] = new PromptNode
                {
                    ClassType = "ImageScaleToTotalPixels",
                    Inputs = new Dictionary<string, object?>
                    {
                        ["image"] = new object?[] { $"load_ref_{slot}", 0 },
                        ["upscale_method"] = "lanczos",
                        ["megapixels"] = refMegapixels,
                        ["resolution_steps"] = 32
                    }
                };
                request.Prompt["pos"].Inputs[$"images.image_{slot}"] = new object?[] { $"scale_ref_{slot}", 0 };
            }
        }
        if (_workMode is "remove" or "redraw")
        {
            // 局部重绘 / 元素移除：先按输入缩放得到工作尺寸（遮罩同步缩放），再按遮罩外接框裁剪并缩放到 1024 长边（32 对齐）采样；
            // 完成后把结果贴回裁剪区并放大回「未缩放的原始图像尺寸」，最后按原始遮罩混合，遮罩外像素完全保留。
            if (SourceImage is null || _sourceBytes is null || _maskBytes is null)
                throw new InvalidOperationException("请先上传原图并绘制或上传遮罩");
            if (_sourcePixelWidth <= 0 || _sourcePixelHeight <= 0)
                throw new InvalidOperationException("原图尺寸无效，请重新上传原图");
            var sourceBitmap = SourceImage;
            var sourceBytes = _sourceBytes;
            var maskBytes = _maskBytes;
            var sourceW = _sourcePixelWidth;
            var sourceH = _sourcePixelHeight;
            var maskPixels = _maskPixels;
            var redraw = _workMode == "redraw";
            var scale = Math.Clamp(inputScale, 0.01, 1.0);
            var pending = await Task.Run(() =>
            {
                var pixels = maskPixels is { Length: > 0 } local && local.Length == sourceW * sourceH
                    ? (byte[])local.Clone()
                    : InpaintImageProcessor.MaskPixelsFromImage(maskBytes, sourceW, sourceH);
                BitmapSource workBitmap = sourceBitmap;
                byte[] workMask = pixels;
                int workW = sourceW, workH = sourceH;
                byte[] fullPng = Array.Empty<byte>();
                if (scale < 0.999)
                {
                    var scaled = InpaintImageProcessor.Resize(sourceBitmap, scale);
                    workBitmap = scaled.Image;
                    workW = scaled.Image.PixelWidth;
                    workH = scaled.Image.PixelHeight;
                    workMask = InpaintImageProcessor.ResizeMaskPixels(pixels, sourceW, sourceH, workW, workH);
                    fullPng = scaled.PngBytes;
                }
                var cropJob = InpaintImageProcessor.Prepare(workBitmap, workMask, workW, workH,
                    expand: 1.45, targetLongSide: 1024, alignMultiple: 32);
                return new PendingInpaintRequest
                {
                    Job = cropJob,
                    OriginalBitmap = sourceBitmap,
                    OriginalMask = pixels,
                    OriginalWidth = sourceW,
                    OriginalHeight = sourceH,
                    FullReferencePng = fullPng
                };
            });
            _pendingInpaintJob = pending;
            var job = pending.Job;

            if (redraw)
            {
                // 重绘：image_1 = 裁剪图（局部高清采样），image_2 = 整图参考（缩放后的输入图或原图，提供全局上下文）。
                // 与参考整合工作流一致：模型重绘整个裁剪区（BasicGuider + pos 潜空间），完成后由客户端按原遮罩羽化回贴原图。
                var cropName = await _context.ComfyClient.UploadImageAsync(job.ImagePng, $"qwen_redraw_crop_{token}.png", "qwen");
                request.Prompt["load_image"].Inputs["image"] = cropName;
                string fullName;
                if (pending.FullReferencePng.Length > 0)
                {
                    fullName = await _context.ComfyClient.UploadImageAsync(pending.FullReferencePng, $"qwen_redraw_full_{token}.png", "qwen");
                }
                else
                {
                    var fullExt = Path.GetExtension(_sourceFileName);
                    if (string.IsNullOrWhiteSpace(fullExt)) fullExt = ".png";
                    fullName = await _context.ComfyClient.UploadImageAsync(sourceBytes, $"qwen_redraw_full_{token}{fullExt}", "qwen");
                }
                request.Prompt["load_full"].Inputs["image"] = fullName;
            }
            else
            {
                // 移除：用半透明纯绿色覆盖裁剪图的遮罩区域，提示模型「移除图像中的绿色区域」后局部重绘
                var green = await Task.Run(() => InpaintImageProcessor.MarkMaskGreen(job.ImagePng, job.MaskPng, 0.4));
                var imageName = await _context.ComfyClient.UploadImageAsync(green, $"qwen_remove_green_{token}.png", "qwen");
                request.Prompt["load_image"].Inputs["image"] = imageName;
            }
        }

        switch (_workMode)
        {
            case "t2i":
                request.Prompt["latent"].Inputs["width"] = outputWidth;
                request.Prompt["latent"].Inputs["height"] = outputHeight;
                break;
            case "edit":
                // 编辑的初始 latent 必须来自 TextEncodeQwenImage21（pos 的第 3 个输出），
                // 与官方 Turbo 编辑模板一致；参考图缩放后的尺寸决定输出画布。
                // 不能用 EmptyLatentImage：那会从纯噪声重画整张图，导致原图风格、构图漂移。
                WorkflowSizePatcher.RewriteScaleToExactSize(request, "scale", outputWidth, outputHeight);
                break;
            case "outpaint":
                // 画布始终按「输入缩放后的图像尺寸 + 四向扩展像素」计算，并向上对齐 16 避免 Qwen 潜空间尺寸异常导致花屏
                var (canvasW, canvasH, leftPad, topPad, rightPad, bottomPad) = OutpaintLayout();
                if (canvasW > 0 && canvasH > 0)
                {
                    outputWidth = canvasW;
                    outputHeight = canvasH;
                    request.Prompt["pad"].Inputs["left"] = leftPad;
                    request.Prompt["pad"].Inputs["top"] = topPad;
                    request.Prompt["pad"].Inputs["right"] = rightPad;
                    request.Prompt["pad"].Inputs["bottom"] = bottomPad;
                }
                request.Prompt["pad"].Inputs["feathering"] = OutpaintFeathering;
                // 基础输入已按输入缩放上传；画布尺寸由 pos 的 latent 跟随，解码后再按同一尺寸兜底对齐
                WorkflowSizePatcher.RewriteScaleToExactSize(request, "scale", outputWidth, outputHeight);
                WorkflowSizePatcher.AppendFinalScale(request, DecodeNodeId, "9", outputWidth, outputHeight);
                break;
            case "remove":
            case "redraw":
                // 裁剪图 / 绿色遮罩图已按 1024 长边（32 对齐）准备，TextEncodeQwenImage21 直接以此尺寸生成 latent；
                // 不再改写整图缩放节点，也不需要额外尺寸对齐。成品由 OnCompleted 回贴到原图全分辨率。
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
            var pct = Math.Clamp(e.Percentage, 0, 100);
            if (e.Max > 1)
            {
                _currentStep = Math.Min(e.Value, e.Max);
                _totalSteps = e.Max;
                if (pct >= 100)
                {
                    // 采样走完 8/8 后还有 VAE 解码与保存，完成事件到达前不能显示 100%。
                    Progress = 98;
                    StatusMessage = "采样完成，正在解码…";
                }
                else
                {
                    Progress = Math.Min(pct, 98);
                    StatusMessage = $"正在采样 {e.Value}/{e.Max}…";
                }
            }
            else
            {
                _totalSteps = 8;
                _currentStep = Math.Clamp((int)Math.Round(8 * pct / 100.0), 0, 8);
                Progress = Math.Min(pct, 98);
                StatusMessage = pct >= 100 ? "采样完成，正在解码…" : $"正在采样 {Math.Round(pct)}%…";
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
        var pendingJob = _pendingInpaintJob;
        _pendingInpaintJob = null;

        if (!outcome.Success)
        {
            _pendingCompareSource = null;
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
        var file = outcome.ImageFiles.FirstOrDefault();
        if (file is not null)
        {
            try { bytes = await _context.ComfyClient.GetImageAsync(file); }
            catch { /* 下载失败不影响状态复位 */ }
        }
        BitmapImage? decoded = bytes is not null ? await Task.Run(() => ImageLoader.FromBytes(bytes)) : null;
        string? compositeError = null;
        if (pendingJob is not null && decoded is not null)
        {
            // 模型在（可能已缩放的）工作尺寸裁剪区生成 patch，先贴回裁剪区，再放大回未缩放的原始图像尺寸；
            // 最后只按原始遮罩混合，保证输出与原图同尺寸且遮罩外像素 100% 保留
            try
            {
                var patch = decoded;
                var pending = pendingJob;
                var composed = await Task.Run(() => InpaintImageProcessor.CompositeToOriginal(
                    patch, pending.Job, pending.OriginalBitmap, pending.OriginalMask,
                    pending.OriginalWidth, pending.OriginalHeight));
                bytes = composed.PngBytes;
                decoded = composed.Image;
            }
            catch (Exception ex)
            {
                compositeError = Shorten(ex.Message);
            }
        }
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
                ? compositeError is not null
                    ? $"{_activeModeLabel}完成，但回贴原图失败：{compositeError}"
                    : $"{_activeModeLabel}完成 · {outcome.Duration.TotalSeconds:F1}s"
                : $"{_activeModeLabel}完成，但未获取到图片";
            OnPropertyChanged(nameof(StepText));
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
                    Prompt = CurrentPrompt,
                    CreatedAt = DateTime.Now,
                    Duration = outcome.Duration,
                    Parameters = new Dictionary<string, object?>
                    {
                        ["mode"] = _activeModeLabel,
                        ["output_size"] = $"{_activeOutputWidth}×{_activeOutputHeight}",
                        ["input_scale"] = Math.Round(_activeInputScale, 2),
                        ["tiled_upscale"] = TiledUpscale ? "开启" : "关闭",
                        ["source"] = _sourceBytes is not null ? _sourceFileName : string.Empty,
                        ["references"] = EditReferences.Count + (_sourceBytes is not null ? 1 : 0),
                        ["lora"] = _workMode == "edit" && IsEditLoraEnabled
                            ? $"{_selectedEditLora} ({EditLoraStrength:0.00})"
                            : "不使用"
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
        nameof(WorkMode), nameof(T2iPrompt), nameof(EditPrompt), nameof(OutpaintPrompt),
        nameof(RemovePrompt), nameof(RedrawPrompt), nameof(NegativePrompt), nameof(TiledUpscale),
        nameof(OutpaintLeft), nameof(OutpaintTop), nameof(OutpaintRight), nameof(OutpaintBottom),
        nameof(OutpaintFeathering), nameof(SelectedEditLora), nameof(EditLoraStrength),
        nameof(UnetModel), nameof(ClipModel), nameof(VaeModel)
    };

    private Dictionary<string, object?> CaptureJobSnapshot()
    {
        var snapshot = ArgumentSnapshot.Capture(this, QueueSnapshotProperties);
        snapshot["@size"] = Size.ToParameter();
        snapshot["@seedMode"] = SeedOptions.SeedMode;
        snapshot["@seed"] = SeedOptions.Seed;
        snapshot["@source"] = _sourceBytes;
        snapshot["@sourceName"] = _sourceFileName;
        snapshot["@mask"] = _maskBytes;
        snapshot["@maskName"] = _maskFileName;
        snapshot["@maskPixels"] = _maskPixels is { Length: > 0 } ? _maskPixels.ToArray() : null;
        snapshot["@refs"] = EditReferences.Select(r => (r.Bytes, r.FileName, r.InputScale)).ToArray();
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

        if (snapshot.TryGetValue("@mask", out var maskObj) && maskObj is byte[] maskBytes)
        {
            LoadMaskImage(maskBytes, snapshot.TryGetValue("@maskName", out var mn) ? mn as string ?? "mask.png" : "mask.png");
            _maskPixels = snapshot.TryGetValue("@maskPixels", out var mp) ? mp as byte[] : null;
        }
        else
        {
            ClearMaskImage();
        }

        if (snapshot.TryGetValue("@size", out var sizeObj) && sizeObj is ImageSizeParameter size)
            Size.Load(size);

        if (snapshot.TryGetValue("@refs", out var refsObj) && refsObj is (byte[] Bytes, string FileName, double Scale)[] refs)
            RestoreEditReferences(refs);

        if (snapshot.TryGetValue("@seedMode", out var seedMode) && seedMode is SeedMode mode)
            SeedOptions.SeedMode = mode;
        if (snapshot.TryGetValue("@seed", out var seed) && seed is long seedValue)
            SeedOptions.Seed = seedValue;
    }

    private void RestoreEditReferences((byte[] Bytes, string FileName, double Scale)[] refs)
    {
        if (EditReferences.Count > 0)
        {
            EditReferences.Clear();
            OnPropertyChanged(nameof(HasEditReferences));
            OnPropertyChanged(nameof(CanAddEditReference));
            OnPropertyChanged(nameof(EditReferenceCountText));
        }
        if (refs.Length == 0) return;
        AddEditReferences(refs.Select(r => (r.Bytes, r.FileName)));
        for (var i = 0; i < refs.Length && i < EditReferences.Count; i++)
            EditReferences[i].InputScale = refs[i].Scale;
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

/// <summary>图像编辑的附加参考图（image_2 起）。</summary>
public sealed class QwenReferenceImage : ViewModelBase
{
    private int _slot;

    public QwenReferenceImage(int slot, BitmapImage image, byte[] bytes, string fileName)
    {
        _slot = slot;
        Image = image;
        Bytes = bytes;
        FileName = fileName;
    }

    public int Slot
    {
        get => _slot;
        set
        {
            if (SetProperty(ref _slot, value))
                OnPropertyChanged(nameof(Label));
        }
    }
    private double _inputScale = 1.0;
    /// <summary>参考图独立输入缩放比例（0–1），用于控制送入模型的参考图像素量。</summary>
    public double InputScale
    {
        get => _inputScale;
        set
        {
            if (SetProperty(ref _inputScale, Math.Round(Math.Clamp(value, 0.0, 1.0), 2)))
                OnPropertyChanged(nameof(ScaleText));
        }
    }
    public string ScaleText => _inputScale.ToString("0.00");
    public BitmapImage Image { get; }
    public byte[] Bytes { get; }
    public string FileName { get; }
    public string Label => $"image_{_slot}";
    public string Info => $"{Path.GetFileName(FileName)} · {Image.PixelWidth} × {Image.PixelHeight}";
}
