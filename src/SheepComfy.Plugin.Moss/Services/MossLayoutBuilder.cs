// ============================================================================
//  Lambee Art · 羊仔本地 AI 创作台
//  Copyright (c) 2026 Cooku Black (https://github.com/CookuBlack). All rights reserved.
//  Licensed under the Lambee Art Source-Available License 1.0 — output commercial use allowed; software resale prohibited.
//  Author fingerprint: LA-4DDF-AB17-96F2  ·  CookuBlack  ·  Lambee Art
// ============================================================================
using System.Text.Json;

namespace SheepComfy.Plugin.Moss.Services;

/// <summary>
/// 选框元素的类型；对应 MOSS-Image layout JSON 的 items[].label。
/// </summary>
public enum MossBoxLabel
{
    Character,
    Object,
    Text
}

/// <summary>
/// 一个画布选框。坐标使用 0–1000 归一化整数（与 ComfyUI Create Bounding Boxes 的 element.bbox 一致），
/// 顺序为 [y0, x0, y1, x1]；输出尺寸变化时按比例自动适配，不会漂移。
/// </summary>
public sealed class MossLayoutBox
{
    public string Label { get; set; } = "object";
    public string Caption { get; set; } = string.Empty;
    public string Text { get; set; } = string.Empty;
    public int Y0 { get; set; } = 300;
    public int X0 { get; set; } = 300;
    public int Y1 { get; set; } = 700;
    public int X1 { get; set; } = 700;

    public static string LabelFromEnum(MossBoxLabel label) => label switch
    {
        MossBoxLabel.Character => "character",
        MossBoxLabel.Text => "text",
        _ => "object"
    };

    public static MossBoxLabel EnumFromLabel(string? label) => label switch
    {
        "character" => MossBoxLabel.Character,
        "text" => MossBoxLabel.Text,
        _ => MossBoxLabel.Object
    };
}

/// <summary>
/// 构建 MOSS-Image 官方 layout prompt JSON。
/// 格式与 ComfyUI 内置节点 MOSSImageLayoutPrompt 完全一致：
/// summary.caption + items[label/caption/text/bbox] + bbox_coord_space="abs_centralized" + bbox_format="yxyx"。
/// 坐标以画布中心为原点（x 向右、y 向下，范围 ±W/2、±H/2），顺序 [y_min, x_min, y_max, x_max]。
/// 参考：comfy_extras/nodes_moss_image.py::MOSSImageLayoutPrompt.execute。
/// </summary>
public static class MossLayoutBuilder
{
    public const int MinBoxSpan = 30;

    /// <summary>把归一化 [0,1000] 的 yxyx 框换算成目标画布的绝对中心像素坐标。</summary>
    public static int[] ToAbsoluteBbox(MossLayoutBox box, int width, int height)
    {
        Normalize(box.Y0, box.Y1, out var ny0, out var ny1);
        Normalize(box.X0, box.X1, out var nx0, out var nx1);

        var halfW = width / 2;
        var halfH = height / 2;
        return new[]
        {
            RoundHalfAway(ny0 * height / 1000.0) - halfH,
            RoundHalfAway(nx0 * width / 1000.0) - halfW,
            RoundHalfAway(ny1 * height / 1000.0) - halfH,
            RoundHalfAway(nx1 * width / 1000.0) - halfW
        };
    }

    /// <summary>构建可直接作为正向提示词送入 MOSS 文本编码器的 layout JSON 字符串（中文不转义）。</summary>
    public static string BuildLayoutJson(string summaryCaption, IReadOnlyList<MossLayoutBox> boxes, int width, int height)
    {
        var items = new List<Dictionary<string, object?>>();
        foreach (var box in boxes)
        {
            var label = box.Label;
            if (label != "character" && label != "text") label = "object";
            var item = new Dictionary<string, object?>
            {
                ["label"] = label,
                ["caption"] = box.Caption.Trim(),
                ["bbox"] = ToAbsoluteBbox(box, width, height)
            };
            if (label == "text")
                item["text"] = box.Text.Trim();
            items.Add(item);
        }

        var layout = new Dictionary<string, object?>
        {
            ["summary"] = new Dictionary<string, object?> { ["caption"] = summaryCaption.Trim() },
            ["items"] = items,
            ["bbox_coord_space"] = "abs_centralized",
            ["bbox_format"] = "yxyx"
        };
        return JsonSerializer.Serialize(layout, new JsonSerializerOptions
        {
            Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
            WriteIndented = false
        });
    }

    /// <summary>生成便于用户查看的缩进版 JSON（中文原样显示，不做 \uXXXX 转义）。</summary>
    public static string BuildPrettyLayoutJson(string summaryCaption, IReadOnlyList<MossLayoutBox> boxes, int width, int height)
    {
        var json = BuildLayoutJson(summaryCaption, boxes, width, height);
        using var doc = JsonDocument.Parse(json);
        return JsonSerializer.Serialize(doc.RootElement, new JsonSerializerOptions
        {
            Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
            WriteIndented = true
        });
    }

    private static void Normalize(int a, int b, out int min, out int max)
    {
        min = Math.Clamp(Math.Min(a, b), 0, 1000 - MinBoxSpan);
        max = Math.Clamp(Math.Max(a, b), min + MinBoxSpan, 1000);
    }

    private static int RoundHalfAway(double value) => (int)Math.Round(value, MidpointRounding.AwayFromZero);
}
