// ============================================================================
//  Lambee Art · 羊仔本地 AI 创作台
//  Copyright (c) 2026 Cooku Black (https://github.com/CookuBlack). All rights reserved.
//  Licensed under the Lambee Art Source-Available License 1.0 — output commercial use allowed; software resale prohibited.
//  Author fingerprint: LA-746E-069F-7CF9  ·  CookuBlack  ·  Lambee Art
// ============================================================================
namespace SheepComfy.Core.Plugins;

/// <summary>插件的静态描述信息，来自 manifest，不依赖程序集加载。</summary>
public sealed class PluginMetadata
{
    public required string Id { get; init; }
    public required string DisplayName { get; init; }
    public string Description { get; init; } = string.Empty;
    public string Group { get; init; } = "创作工具";
    public int DefaultOrder { get; init; }
    public string IconKey { get; init; } = "Sparkles";

    // 运行时由 PluginManager 填充
    public string ManifestPath { get; set; } = string.Empty;
    public string PluginDirectory { get; set; } = string.Empty;
    public string AssemblyFile { get; set; } = string.Empty;
    public string PluginType { get; set; } = string.Empty;
}

/// <summary>插件清单文件（plugin.manifest.json）的序列化结构。
/// 主外壳只读清单即可列出全部插件，未启用的插件不会加载其程序集。</summary>
public sealed class PluginManifest
{
    public string Id { get; set; } = string.Empty;
    public string DisplayName { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public string Group { get; set; } = "创作工具";
    public int DefaultOrder { get; set; }
    public string IconKey { get; set; } = "Sparkles";
    public string AssemblyFile { get; set; } = string.Empty;
    public string PluginType { get; set; } = string.Empty;
}
