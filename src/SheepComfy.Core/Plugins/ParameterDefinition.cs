// ============================================================================
//  Lambee Art · 羊仔本地 AI 创作台
//  Copyright (c) 2026 Cooku Black (https://github.com/CookuBlack). All rights reserved.
//  Licensed under the Lambee Art Source-Available License 1.0 — output commercial use allowed; software resale prohibited.
//  Author fingerprint: LA-3AD6-B0EF-81EA  ·  CookuBlack  ·  Lambee Art
// ============================================================================
namespace SheepComfy.Core.Plugins;

public enum ParameterKind
{
    Text,
    MultilineText,
    Slider,
    Combo,
    Integer,
    Seed,
    Toggle
}

/// <summary>一个界面控件到工作流输入槽位的映射定义。</summary>
public sealed class ParameterDefinition
{
    public string Key { get; init; } = string.Empty;
    public string Label { get; init; } = string.Empty;
    public string? Hint { get; init; }
    public ParameterKind Kind { get; init; } = ParameterKind.Text;

    public object? DefaultValue { get; init; }

    public double Min { get; init; }
    public double Max { get; init; } = 100;
    public double Step { get; init; } = 1;
    public int Decimals { get; init; }
    public int MaxLength { get; init; } = 800;
    public string? Suffix { get; init; }

    /// <summary>动态选项来源：ComfyUI object_info 中的节点类名，如 "CheckpointLoaderSimple"。</summary>
    public string? OptionsFromNode { get; init; }

    /// <summary>动态选项来源：该节点下的输入 key，如 "ckpt_name"。</summary>
    public string? OptionsFromInput { get; init; }

    /// <summary>静态选项（当没有动态来源时使用）。</summary>
    public IReadOnlyList<string>? Options { get; init; }

    /// <summary>此参数写入工作流的一个或多个槽位。</summary>
    public IReadOnlyList<ParameterBinding> Bindings { get; init; } = Array.Empty<ParameterBinding>();
}

public sealed class ParameterBinding
{
    public string NodeId { get; init; } = string.Empty;
    public string InputKey { get; init; } = string.Empty;
}

/// <summary>预设：一组已保存的参数取值。</summary>
public sealed class ParameterPreset
{
    public string Name { get; set; } = string.Empty;
    public Dictionary<string, object?> Values { get; set; } = new();
    public DateTime SavedAt { get; set; }
}
