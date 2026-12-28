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
