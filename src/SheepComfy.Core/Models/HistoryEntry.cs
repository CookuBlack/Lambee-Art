// ============================================================================
//  Lambee Art · 羊仔本地 AI 创作台
//  Copyright (c) 2026 Cooku Black (https://github.com/CookuBlack). All rights reserved.
//  Licensed under the Lambee Art Source-Available License 1.0 — output commercial use allowed; software resale prohibited.
//  Author fingerprint: LA-453A-3DA5-C313  ·  CookuBlack  ·  Lambee Art
// ============================================================================
namespace SheepComfy.Core.Models;

public sealed class HistoryEntry
{
    public string Id { get; set; } = string.Empty;
    public string PromptId { get; set; } = string.Empty;
    public string PluginId { get; set; } = string.Empty;
    public string PluginName { get; set; } = string.Empty;
    public string Prompt { get; set; } = string.Empty;
    public string? ImageFileName { get; set; }
    public DateTime CreatedAt { get; set; }
    public TimeSpan Duration { get; set; }
    public Dictionary<string, object?> Parameters { get; set; } = new();
}
