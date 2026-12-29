// ============================================================================
//  Lambee Art · 羊仔本地 AI 创作台
//  Copyright (c) 2026 Cooku Black (https://github.com/CookuBlack). All rights reserved.
//  Licensed under the Lambee Art Source-Available License 1.0 — output commercial use allowed; software resale prohibited.
//  Author fingerprint: LA-C1E5-A42D-4A66  ·  CookuBlack  ·  Lambee Art
// ============================================================================
using System.Globalization;
using System.Windows.Data;
using System.Windows.Media;

namespace SheepComfy.App.Converters;

/// <summary>
/// 资源占用读数 → 负载语义色：
/// 正常（&lt;60%）用克制的鼠尾草绿，偏高（60–85%）用琥珀色，高负载（≥85%）才用警示红。
/// 颜色表达的是“负载是否健康”，而不是固定用品牌红吓人；深浅主题下都保持足够对比。
/// </summary>
public sealed class LoadMeterBrushConverter : IValueConverter
{
    public static readonly SolidColorBrush NormalBrush = Freeze(Color.FromRgb(0x6E, 0x9F, 0x88));
    public static readonly SolidColorBrush WarnBrush = Freeze(Color.FromRgb(0xD2, 0x9E, 0x55));
    public static readonly SolidColorBrush HighBrush = Freeze(Color.FromRgb(0xE1, 0x4B, 0x45));

    public static Brush BrushFor(double percent)
    {
        if (double.IsNaN(percent) || percent < 60) return NormalBrush;
        return percent < 85 ? WarnBrush : HighBrush;
    }

    private static SolidColorBrush Freeze(Color color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }

    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) =>
        BrushFor(value is double d ? d : 0);

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
        Binding.DoNothing;
}