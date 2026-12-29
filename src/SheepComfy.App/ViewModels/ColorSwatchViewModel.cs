// ============================================================================
//  Lambee Art · 羊仔本地 AI 创作台
//  Copyright (c) 2026 Cooku Black (https://github.com/CookuBlack). All rights reserved.
//  Licensed under the Lambee Art Source-Available License 1.0 — output commercial use allowed; software resale prohibited.
//  Author fingerprint: LA-AC03-2476-5362  ·  CookuBlack  ·  Lambee Art
// ============================================================================
using System.Windows.Media;
using SheepComfy.Core.Models;

namespace SheepComfy.App.ViewModels;

/// <summary>色块筛选中的一枚候选颜色：展示用画刷 + 预计算的 CIELAB 值。</summary>
public sealed class ColorSwatchViewModel : ViewModelBase
{
    public string Name { get; }
    public string Hex { get; }
    public SolidColorBrush Brush { get; }
    public double L { get; }
    public double A { get; }
    public double B { get; }

    private bool _isSelected;
    public bool IsSelected
    {
        get => _isSelected;
        set => SetProperty(ref _isSelected, value);
    }

    public ColorSwatchViewModel(string name, string hex)
    {
        Name = name;
        Hex = hex.StartsWith('#') ? hex.ToUpperInvariant() : "#" + hex.ToUpperInvariant();
        ColorLab.TryParseHex(Hex, out var r, out var g, out var b);
        var color = Color.FromRgb(r, g, b);
        Brush = new SolidColorBrush(color);
        Brush.Freeze();
        (L, A, B) = ColorLab.FromRgb(r, g, b);
    }

    public string Tooltip => $"{Name} · {Hex}";
}