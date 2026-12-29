// ============================================================================
//  Lambee Art · 羊仔本地 AI 创作台
//  Copyright (c) 2026 Cooku Black (https://github.com/CookuBlack). All rights reserved.
//  Licensed under the Lambee Art Source-Available License 1.0 — output commercial use allowed; software resale prohibited.
//  Author fingerprint: LA-1C23-0EA2-CDAE  ·  CookuBlack  ·  Lambee Art
// ============================================================================
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.Windows.Input;
using System.Windows.Media;
using SheepComfy.Core.Models;
using SheepComfy.Plugin.Moss.Services;

namespace SheepComfy.Plugin.Moss;

/// <summary>持久化用的单个选框快照（0–1000 归一化 yxyx）。</summary>
public sealed class LayoutBoxParameter
{
    public string? Label { get; set; }
    public string? Caption { get; set; }
    public string? Text { get; set; }
    public int? Y0 { get; set; }
    public int? X0 { get; set; }
    public int? Y1 { get; set; }
    public int? X1 { get; set; }
    public int? ColorIndex { get; set; }
}

/// <summary>选框配色表：每个选框使用固定色相区分，画布、预览与列表保持一致。</summary>
public static class LayoutBoxPalette
{
    private static readonly Color[] Colors =
    {
        Color.FromRgb(0xE1, 0x4B, 0x45),
        Color.FromRgb(0x3B, 0x82, 0xF6),
        Color.FromRgb(0x10, 0xB9, 0x81),
        Color.FromRgb(0xF5, 0x9E, 0x0B),
        Color.FromRgb(0x8B, 0x5C, 0xF6),
        Color.FromRgb(0xEC, 0x48, 0x99),
        Color.FromRgb(0x06, 0xB6, 0xD4),
        Color.FromRgb(0x84, 0xCC, 0x16)
    };

    private static readonly Brush[] Brushes = Colors.Select(c => Freeze(new SolidColorBrush(c))).ToArray();
    private static readonly Brush[] Fills = Colors.Select(c => Freeze(new SolidColorBrush(Color.FromArgb(0x24, c.R, c.G, c.B)))).ToArray();

    private static Brush Freeze(SolidColorBrush brush)
    {
        brush.Freeze();
        return brush;
    }

    public static Color GetColor(int index) => Colors[Normalize(index)];
    public static Brush GetBrush(int index) => Brushes[Normalize(index)];
    public static Brush GetFill(int index) => Fills[Normalize(index)];

    private static int Normalize(int index)
    {
        var count = Colors.Length;
        return ((index % count) + count) % count;
    }
}

/// <summary>可编辑的选框条目，坐标使用 0–1000 归一化整数，顺序对应 [y0, x0, y1, x1]。</summary>
public sealed class LayoutBoxViewModel : ViewModelBase
{
    public event Action? Changed;

    private string _caption = "画面中的主体";
    private int _y0 = 300, _x0 = 300, _y1 = 700, _x1 = 700;
    private int _colorIndex;
    private int _index = 1;
    private bool _isSelected;

    /// <summary>选框序号（从 1 开始），列表与画布标记保持一致。</summary>
    public int Index
    {
        get => _index;
        internal set
        {
            if (SetProperty(ref _index, value))
                OnPropertyChanged(nameof(TitleText));
        }
    }

    public string TitleText => $"选框 #{_index}";

    public int ColorIndex
    {
        get => _colorIndex;
        set
        {
            if (SetProperty(ref _colorIndex, value))
                OnPropertyChanged(nameof(SwatchBrush));
        }
    }

    public Brush SwatchBrush => LayoutBoxPalette.GetBrush(_colorIndex);

    public bool IsSelected
    {
        get => _isSelected;
        internal set => SetProperty(ref _isSelected, value);
    }

    public string Caption
    {
        get => _caption;
        set
        {
            if (SetProperty(ref _caption, value ?? string.Empty))
            {
                OnPropertyChanged(nameof(HasCaption));
                Changed?.Invoke();
            }
        }
    }

    public bool HasCaption => !string.IsNullOrWhiteSpace(_caption);

    public int Y0 { get => _y0; set => SetMinEdge(ref _y0, value, _y1, nameof(Y0)); }
    public int X0 { get => _x0; set => SetMinEdge(ref _x0, value, _x1, nameof(X0)); }
    public int Y1 { get => _y1; set => SetMaxEdge(ref _y1, value, _y0, nameof(Y1)); }
    public int X1 { get => _x1; set => SetMaxEdge(ref _x1, value, _x0, nameof(X1)); }

    public int Width
    {
        get => _x1 - _x0;
        set => SetRect(_x0, _y0, _x0 + Math.Clamp(value, MossLayoutBuilder.MinBoxSpan, 1000), _y1);
    }

    public int Height
    {
        get => _y1 - _y0;
        set => SetRect(_x0, _y0, _x1, _y0 + Math.Clamp(value, MossLayoutBuilder.MinBoxSpan, 1000));
    }

    public string PositionText => $"{X0 / 10}% , {Y0 / 10}%  ·  {Width / 10}% × {Height / 10}%";

    private void SetMinEdge(ref int field, int value, int maxEdge, string name)
    {
        var clamped = Math.Clamp(value, 0, maxEdge - MossLayoutBuilder.MinBoxSpan);
        if (field == clamped) return;
        field = clamped;
        NotifyRectChanged(name);
    }

    private void SetMaxEdge(ref int field, int value, int minEdge, string name)
    {
        var clamped = Math.Clamp(value, minEdge + MossLayoutBuilder.MinBoxSpan, 1000);
        if (field == clamped) return;
        field = clamped;
        NotifyRectChanged(name);
    }

    private void NotifyRectChanged(string name)
    {
        OnPropertyChanged(name);
        OnPropertyChanged(nameof(Width));
        OnPropertyChanged(nameof(Height));
        OnPropertyChanged(nameof(PositionText));
        Changed?.Invoke();
    }

    /// <summary>统一设置矩形（归一化 0–1000），自动保证最小尺寸与边界。</summary>
    public void SetRect(int x0, int y0, int x1, int y1)
    {
        var minX = Math.Clamp(Math.Min(x0, x1), 0, 1000 - MossLayoutBuilder.MinBoxSpan);
        var maxX = Math.Clamp(Math.Max(x0, x1), minX + MossLayoutBuilder.MinBoxSpan, 1000);
        var minY = Math.Clamp(Math.Min(y0, y1), 0, 1000 - MossLayoutBuilder.MinBoxSpan);
        var maxY = Math.Clamp(Math.Max(y0, y1), minY + MossLayoutBuilder.MinBoxSpan, 1000);

        if (_x0 == minX && _x1 == maxX && _y0 == minY && _y1 == maxY) return;
        _x0 = minX; _x1 = maxX; _y0 = minY; _y1 = maxY;
        OnPropertyChanged(nameof(X0));
        OnPropertyChanged(nameof(X1));
        OnPropertyChanged(nameof(Y0));
        OnPropertyChanged(nameof(Y1));
        OnPropertyChanged(nameof(Width));
        OnPropertyChanged(nameof(Height));
        OnPropertyChanged(nameof(PositionText));
        Changed?.Invoke();
    }

    public void MoveBy(int dx, int dy)
    {
        var w = Width;
        var h = Height;
        var nx = Math.Clamp(X0 + dx, 0, 1000 - w);
        var ny = Math.Clamp(Y0 + dy, 0, 1000 - h);
        SetRect(nx, ny, nx + w, ny + h);
    }

    public MossLayoutBox ToDto() => new()
    {
        Label = "object",
        Caption = _caption,
        Text = string.Empty,
        Y0 = _y0,
        X0 = _x0,
        Y1 = _y1,
        X1 = _x1
    };

    public void Load(LayoutBoxParameter p, int index)
    {
        _caption = p.Caption ?? string.Empty;
        _colorIndex = p.ColorIndex ?? index;
        _index = index + 1;
        _x0 = Math.Clamp(Math.Min(p.X0 ?? 300, p.X1 ?? 700), 0, 1000 - MossLayoutBuilder.MinBoxSpan);
        _x1 = Math.Clamp(Math.Max(p.X0 ?? 300, p.X1 ?? 700), _x0 + MossLayoutBuilder.MinBoxSpan, 1000);
        _y0 = Math.Clamp(Math.Min(p.Y0 ?? 300, p.Y1 ?? 700), 0, 1000 - MossLayoutBuilder.MinBoxSpan);
        _y1 = Math.Clamp(Math.Max(p.Y0 ?? 300, p.Y1 ?? 700), _y0 + MossLayoutBuilder.MinBoxSpan, 1000);
        OnPropertyChanged(nameof(TitleText));
        OnPropertyChanged(nameof(ColorIndex));
        OnPropertyChanged(nameof(SwatchBrush));
        OnPropertyChanged(nameof(Caption));
        OnPropertyChanged(nameof(HasCaption));
        OnPropertyChanged(nameof(Y0));
        OnPropertyChanged(nameof(X0));
        OnPropertyChanged(nameof(Y1));
        OnPropertyChanged(nameof(X1));
        OnPropertyChanged(nameof(Width));
        OnPropertyChanged(nameof(Height));
        OnPropertyChanged(nameof(PositionText));
    }

    public static LayoutBoxViewModel FromDefault(int index)
    {
        // 多个框依次错开，避免完全重叠
        var offset = (index % 4) * 70;
        var vm = new LayoutBoxViewModel
        {
            Index = index + 1,
            ColorIndex = index,
            Caption = "画面中的主体"
        };
        vm.SetRect(240 + offset, 200 + offset, 760 + offset, 800 + offset);
        return vm;
    }
}

/// <summary>Moss「选框生图」布局编辑器的视图模型：管理选框集合、画布尺寸与官方 JSON 生成。</summary>
public sealed class LayoutEditorViewModel : ViewModelBase
{
    public event Action? LayoutChanged;

    private readonly RelayCommand _clearCommand;
    private readonly RelayCommand _removeSelectedCommand;

    private LayoutBoxViewModel? _selectedBox;
    private int _canvasWidth = 1024;
    private int _canvasHeight = 1024;
    private string _layoutJsonPreview = string.Empty;
    private Func<string> _summaryProvider = () => string.Empty;
    private int _nextColorIndex;

    public ObservableCollection<LayoutBoxViewModel> Boxes { get; } = new();

    public LayoutEditorViewModel()
    {
        Boxes.CollectionChanged += OnBoxesCollectionChanged;
        _clearCommand = new RelayCommand(_ => Clear(), _ => Boxes.Count > 0);
        _removeSelectedCommand = new RelayCommand(_ => RemoveBox(SelectedBox), _ => CanRemove);
        SelectBoxCommand = new RelayCommand(p => { if (p is LayoutBoxViewModel box) SelectedBox = box; });
        RemoveBoxCommand = new RelayCommand(p => { if (p is LayoutBoxViewModel box) RemoveBox(box); });
    }

    public ICommand ClearCommand => _clearCommand;
    public ICommand RemoveSelectedCommand => _removeSelectedCommand;
    public ICommand SelectBoxCommand { get; }
    public ICommand RemoveBoxCommand { get; }

    public bool HasBoxes => Boxes.Count > 0;

    public LayoutBoxViewModel? SelectedBox
    {
        get => _selectedBox;
        set
        {
            if (ReferenceEquals(_selectedBox, value)) return;
            if (_selectedBox is not null) _selectedBox.IsSelected = false;
            _selectedBox = value;
            if (_selectedBox is not null) _selectedBox.IsSelected = true;
            OnPropertyChanged();
            OnPropertyChanged(nameof(HasSelection));
            OnPropertyChanged(nameof(CanRemove));
            _removeSelectedCommand.RaiseCanExecuteChanged();
        }
    }

    public bool HasSelection => _selectedBox is not null;
    public bool CanRemove => _selectedBox is not null;

    public int CanvasWidth
    {
        get => _canvasWidth;
        private set
        {
            if (SetProperty(ref _canvasWidth, value))
            {
                OnPropertyChanged(nameof(CanvasSizeText));
                RefreshJson();
            }
        }
    }

    public int CanvasHeight
    {
        get => _canvasHeight;
        private set
        {
            if (SetProperty(ref _canvasHeight, value))
            {
                OnPropertyChanged(nameof(CanvasSizeText));
                RefreshJson();
            }
        }
    }

    public string CanvasSizeText => $"画布 {_canvasWidth} × {_canvasHeight} px";

    public string LayoutJsonPreview
    {
        get => _layoutJsonPreview;
        private set => SetProperty(ref _layoutJsonPreview, value);
    }

    public void SetSummaryProvider(Func<string> provider) => _summaryProvider = provider;

    public void SetCanvasSize(int width, int height)
    {
        if (width <= 0 || height <= 0) return;
        CanvasWidth = width;
        CanvasHeight = height;
    }

    public LayoutBoxViewModel AddBox(int x0, int y0, int x1, int y1)
    {
        var box = new LayoutBoxViewModel
        {
            Index = Boxes.Count + 1,
            ColorIndex = _nextColorIndex++,
            Caption = "画面中的主体"
        };
        box.SetRect(x0, y0, x1, y1);
        Wire(box);
        Boxes.Add(box);
        SelectedBox = box;
        RefreshJson();
        LayoutChanged?.Invoke();
        return box;
    }

    public void RemoveBox(LayoutBoxViewModel? box)
    {
        if (box is null || !Boxes.Contains(box)) return;
        box.Changed -= OnBoxChanged;
        Boxes.Remove(box);
        if (ReferenceEquals(SelectedBox, box))
            SelectedBox = Boxes.LastOrDefault();
        Reindex();
        RefreshJson();
        LayoutChanged?.Invoke();
    }

    public void Clear()
    {
        foreach (var box in Boxes) box.Changed -= OnBoxChanged;
        Boxes.Clear();
        SelectedBox = null;
        _nextColorIndex = 0;
        RefreshJson();
        LayoutChanged?.Invoke();
    }

    public void RefreshJson()
    {
        LayoutJsonPreview = MossLayoutBuilder.BuildPrettyLayoutJson(_summaryProvider(), Dtos(), _canvasWidth, _canvasHeight);
    }

    public List<MossLayoutBox> Dtos() => Boxes.Select(b => b.ToDto()).ToList();

    public string BuildPromptJson() =>
        MossLayoutBuilder.BuildLayoutJson(_summaryProvider(), Dtos(), _canvasWidth, _canvasHeight);

    public List<LayoutBoxParameter> ToParameters() => Boxes.Select(b => new LayoutBoxParameter
    {
        Label = "object",
        Caption = b.Caption,
        ColorIndex = b.ColorIndex,
        Y0 = b.Y0,
        X0 = b.X0,
        Y1 = b.Y1,
        X1 = b.X1
    }).ToList();

    public void LoadParameters(IEnumerable<LayoutBoxParameter>? parameters)
    {
        Clear();
        if (parameters is null) return;
        var index = 0;
        foreach (var p in parameters)
        {
            var box = new LayoutBoxViewModel();
            box.Load(p, index++);
            Wire(box);
            Boxes.Add(box);
        }
        SelectedBox = Boxes.FirstOrDefault();
        _nextColorIndex = Boxes.Count == 0 ? 0 : Boxes.Max(b => b.ColorIndex) + 1;
        RefreshJson();
    }

    private void Wire(LayoutBoxViewModel box) => box.Changed += OnBoxChanged;

    private void OnBoxesCollectionChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        OnPropertyChanged(nameof(HasBoxes));
        _clearCommand.RaiseCanExecuteChanged();
        _removeSelectedCommand.RaiseCanExecuteChanged();
    }

    private void Reindex()
    {
        for (var i = 0; i < Boxes.Count; i++)
            Boxes[i].Index = i + 1;
    }

    private void OnBoxChanged()
    {
        RefreshJson();
        LayoutChanged?.Invoke();
    }
}
