// ============================================================================
//  Lambee Art · 羊仔本地 AI 创作台
//  Copyright (c) 2026 Cooku Black (https://github.com/CookuBlack). All rights reserved.
//  Licensed under the Lambee Art Source-Available License 1.0 — output commercial use allowed; software resale prohibited.
//  Author fingerprint: LA-EA64-74FB-18EA  ·  CookuBlack  ·  Lambee Art
// ============================================================================
using System.Windows.Input;
using System.Windows.Media.Imaging;
using SheepComfy.Core.Models;

namespace SheepComfy.App.ViewModels;

/// <summary>独立图像对比页：管理两张上传图片与展示模式，缩放平移由视图层处理。</summary>
public sealed class ImageCompareViewModel : ViewModelBase
{
    private BitmapImage? _imageA;
    private BitmapImage? _imageB;
    private string _nameA = string.Empty;
    private string _nameB = string.Empty;
    private string _sizeA = string.Empty;
    private string _sizeB = string.Empty;
    private bool _isSideBySide;

    /// <summary>两张图片任一发生变化时触发，视图据此重新计算布局。</summary>
    public event Action? ImagesChanged;

    public BitmapImage? ImageA => _imageA;
    public BitmapImage? ImageB => _imageB;
    public string NameA => _nameA;
    public string NameB => _nameB;
    public string SizeA => _sizeA;
    public string SizeB => _sizeB;
    public bool HasA => _imageA is not null;
    public bool HasB => _imageB is not null;
    public bool HasAny => _imageA is not null || _imageB is not null;
    public bool HasBoth => _imageA is not null && _imageB is not null;
    /// <summary>两张图都在且为分割线模式时使用叠加分割视图；其余情况始终显示左右两栏（A/B 两侧默认都有上传与历史选择入口）。</summary>
    public bool ShowSplitView => IsSplitMode && HasBoth;
    public bool ShowPaneLayout => !ShowSplitView;

    public string LabelA => string.IsNullOrWhiteSpace(_nameA) ? "图 A" : $"图 A · {_nameA}";
    public string LabelB => string.IsNullOrWhiteSpace(_nameB) ? "图 B" : $"图 B · {_nameB}";

    public bool IsSplitMode
    {
        get => !_isSideBySide;
        set => IsSideBySide = !value;
    }
    public bool IsSideBySide
    {
        get => _isSideBySide;
        set
        {
            if (SetProperty(ref _isSideBySide, value))
            {
                OnPropertyChanged(nameof(IsSplitMode));
                OnPropertyChanged(nameof(ShowSplitView));
                OnPropertyChanged(nameof(ShowPaneLayout));
                ModeChanged?.Invoke();
            }
        }
    }

    public event Action? ModeChanged;

    public RelayCommand SwapCommand { get; }
    public RelayCommand ClearCommand { get; }

    public ImageCompareViewModel()
    {
        SwapCommand = new RelayCommand(_ => Swap(), _ => HasA || HasB);
        ClearCommand = new RelayCommand(_ => Clear(), _ => HasA || HasB);
    }

    /// <summary>从本地文件加载图片到指定槽位。</summary>
    public void LoadImage(bool isA, string path)
    {
        try
        {
            var bytes = File.ReadAllBytes(path);
            var image = ImageLoader.FromBytes(bytes);
            if (image is null)
            {
                OnInvalidImage?.Invoke($"无法解析图片：{Path.GetFileName(path)}");
                return;
            }

            var size = $"{image.PixelWidth} × {image.PixelHeight} px";
            var name = Path.GetFileName(path);
            if (isA)
            {
                _imageA = image;
                _nameA = name;
                _sizeA = size;
            }
            else
            {
                _imageB = image;
                _nameB = name;
                _sizeB = size;
            }

            NotifyImagesChanged();
        }
        catch (Exception ex)
        {
            OnInvalidImage?.Invoke($"读取图片失败：{ex.Message}");
        }
    }

    /// <summary>从图片字节加载（用于“从历史选择”以及拖放等内存数据）。</summary>
    public void LoadImageBytes(bool isA, byte[] bytes, string name)
    {
        try
        {
            var image = ImageLoader.FromBytes(bytes);
            if (image is null)
            {
                OnInvalidImage?.Invoke($"无法解析图片：{name}");
                return;
            }
            LoadImage(isA, image, name);
        }
        catch (Exception ex)
        {
            OnInvalidImage?.Invoke($"读取图片失败：{ex.Message}");
        }
    }

    /// <summary>从已解码的位图加载（用于剪贴板粘贴与历史图片）。</summary>
    public void LoadImage(bool isA, BitmapImage image, string name)
    {
        if (image is null) return;
        var size = $"{image.PixelWidth} × {image.PixelHeight} px";
        if (isA)
        {
            _imageA = image;
            _nameA = name;
            _sizeA = size;
        }
        else
        {
            _imageB = image;
            _nameB = name;
            _sizeB = size;
        }
        NotifyImagesChanged();
    }

    public void ClearSlot(bool isA)
    {
        if (isA)
        {
            _imageA = null;
            _nameA = string.Empty;
            _sizeA = string.Empty;
        }
        else
        {
            _imageB = null;
            _nameB = string.Empty;
            _sizeB = string.Empty;
        }
        NotifyImagesChanged();
    }

    public void Clear()
    {
        _imageA = null;
        _imageB = null;
        _nameA = _nameB = string.Empty;
        _sizeA = _sizeB = string.Empty;
        NotifyImagesChanged();
    }

    public void Swap()
    {
        (_imageA, _imageB) = (_imageB, _imageA);
        (_nameA, _nameB) = (_nameB, _nameA);
        (_sizeA, _sizeB) = (_sizeB, _sizeA);
        NotifyImagesChanged();
    }

    public event Action<string>? OnInvalidImage;

    private void NotifyImagesChanged()
    {
        OnPropertyChanged(nameof(ImageA));
        OnPropertyChanged(nameof(ImageB));
        OnPropertyChanged(nameof(NameA));
        OnPropertyChanged(nameof(NameB));
        OnPropertyChanged(nameof(SizeA));
        OnPropertyChanged(nameof(SizeB));
        OnPropertyChanged(nameof(HasA));
        OnPropertyChanged(nameof(HasB));
        OnPropertyChanged(nameof(HasAny));
        OnPropertyChanged(nameof(HasBoth));
        OnPropertyChanged(nameof(ShowSplitView));
        OnPropertyChanged(nameof(ShowPaneLayout));
        OnPropertyChanged(nameof(LabelA));
        OnPropertyChanged(nameof(LabelB));
        SwapCommand.RaiseCanExecuteChanged();
        ClearCommand.RaiseCanExecuteChanged();
        ImagesChanged?.Invoke();
    }

}
