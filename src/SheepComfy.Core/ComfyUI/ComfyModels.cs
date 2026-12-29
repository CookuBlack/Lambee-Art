// ============================================================================
//  Lambee Art · 羊仔本地 AI 创作台
//  Copyright (c) 2026 Cooku Black (https://github.com/CookuBlack). All rights reserved.
//  Licensed under the Lambee Art Source-Available License 1.0 — output commercial use allowed; software resale prohibited.
//  Author fingerprint: LA-4E16-7AC9-A9E9  ·  CookuBlack  ·  Lambee Art
// ============================================================================
using System.Text.Json;
using System.Text.Json.Serialization;

namespace SheepComfy.Core.ComfyUI;

public enum ComfyProcessState
{
    Stopped,
    Starting,
    Running,
    Unhealthy,
    Error
}

public sealed class ComfyStatus
{
    public bool IsAvailable { get; set; }
    public string? Version { get; set; }
    public int QueueRunning { get; set; }
    public int QueuePending { get; set; }
    public string? Message { get; set; }
}

/// <summary>ComfyUI /system_stats 中与资源监视相关的内存信息（字节）。</summary>
public sealed class ComfyMemoryStats
{
    public string? DeviceName { get; set; }
    public long RamTotalBytes { get; set; }
    public long RamFreeBytes { get; set; }
    public long VramTotalBytes { get; set; }
    public long VramFreeBytes { get; set; }
}

/// <summary>ComfyUI /object_info 响应。用 ExtensionData 保留原始 JSON，便于灵活解析各类节点输入。</summary>
public sealed class ObjectInfoResponse
{
    [JsonExtensionData]
    public Dictionary<string, JsonElement> Nodes { get; set; } = new();

    /// <summary>取出某节点类某输入项的候选值列表（combo 类型）。</summary>
    public IReadOnlyList<string> GetComboOptions(string nodeClass, string inputKey)
    {
        if (!Nodes.TryGetValue(nodeClass, out var node)) return Array.Empty<string>();
        if (!node.TryGetProperty("input", out var input)) return Array.Empty<string>();

        JsonElement? slot = null;
        if (input.TryGetProperty("required", out var req) && req.TryGetProperty(inputKey, out var r)) slot = r;
        else if (input.TryGetProperty("optional", out var opt) && opt.TryGetProperty(inputKey, out var o)) slot = o;

        if (slot is null) return Array.Empty<string>();
        var value = slot.Value;

        // 旧版 combo: [["opt1", "opt2", ...], {...}]
        // 新版 combo: ["COMBO", {"options": ["opt1", ...], ...}]
        if (value.ValueKind == JsonValueKind.Array && value.GetArrayLength() > 0)
        {
            var first = value[0];
            if (first.ValueKind == JsonValueKind.Array)
                return first.EnumerateArray().Select(x => x.GetString() ?? string.Empty)
                    .Where(s => s.Length > 0).ToList();

            if (first.ValueKind == JsonValueKind.String && first.GetString() == "COMBO" &&
                value.GetArrayLength() > 1 && value[1].ValueKind == JsonValueKind.Object &&
                value[1].TryGetProperty("options", out var options) && options.ValueKind == JsonValueKind.Array)
                return options.EnumerateArray().Select(x => x.GetString() ?? string.Empty)
                    .Where(s => s.Length > 0).ToList();
        }
        return Array.Empty<string>();
    }
}

/// <summary>提交给 /prompt 的节点定义。</summary>
public sealed class PromptNode
{
    [JsonPropertyName("class_type")]
    public string ClassType { get; set; } = string.Empty;

    [JsonPropertyName("inputs")]
    public Dictionary<string, object?> Inputs { get; set; } = new();
}

public sealed class PromptRequest
{
    [JsonPropertyName("prompt")]
    public Dictionary<string, PromptNode> Prompt { get; set; } = new();

    [JsonPropertyName("client_id")]
    public string ClientId { get; set; } = string.Empty;
}

public sealed class PromptResponse
{
    [JsonPropertyName("prompt_id")]
    public string PromptId { get; set; } = string.Empty;

    [JsonPropertyName("number")]
    public int Number { get; set; }

    [JsonPropertyName("node_errors")]
    public Dictionary<string, JsonElement>? NodeErrors { get; set; }
}

public sealed class HistoryRecord
{
    /// <summary>ComfyUI 的 history.prompt 是数组 [number, prompt_id, prompt, ...]，这里只保留原始结构，不参与强类型解析。</summary>
    [JsonPropertyName("prompt")]
    public JsonElement? Prompt { get; set; }

    [JsonPropertyName("outputs")]
    public Dictionary<string, JsonElement>? Outputs { get; set; }

    [JsonPropertyName("status")]
    public JsonElement Status { get; set; }

    /// <summary>从 outputs 中提取所有生成图片的定位信息（含子目录与 type）。</summary>
    public List<ImageFileInfo> GetImageFiles()
    {
        var files = new List<ImageFileInfo>();
        if (Outputs is null) return files;
        foreach (var node in Outputs.Values)
        {
            if (!node.TryGetProperty("images", out var images)) continue;
            if (images.ValueKind != JsonValueKind.Array) continue;
            foreach (var img in images.EnumerateArray())
            {
                if (!img.TryGetProperty("filename", out var fn)) continue;
                var name = fn.GetString();
                if (string.IsNullOrEmpty(name)) continue;
                files.Add(new ImageFileInfo
                {
                    Filename = name,
                    Subfolder = img.TryGetProperty("subfolder", out var sf) ? sf.GetString() ?? string.Empty : string.Empty,
                    Type = img.TryGetProperty("type", out var t) ? t.GetString() ?? "output" : "output"
                });
            }
        }
        return files;
    }
}

/// <summary>ComfyUI 输出图片的定位信息，对应 /view 接口的三个查询参数。</summary>
public sealed class ImageFileInfo
{
    public string Filename { get; set; } = string.Empty;
    public string Subfolder { get; set; } = string.Empty;
    public string Type { get; set; } = "output";
}

public sealed class ProgressUpdate
{
    public string PromptId { get; set; } = string.Empty;
    public int Value { get; set; }
    public int Max { get; set; } = 100;
    public double Percentage => Max > 0 ? Math.Clamp((double)Value / Max * 100, 0, 100) : 0;
    public string? NodeId { get; set; }
    public string? Message { get; set; }

    /// <summary>各节点的进度（节点 ID → 当前值 / 总数），用于定位采样器节点。</summary>
    public Dictionary<string, (int Value, int Max)>? NodeStates { get; set; }
}

public sealed class GenerationOutcome
{
    public string PromptId { get; set; } = string.Empty;
    public List<ImageFileInfo> ImageFiles { get; set; } = new();
    public TimeSpan Duration { get; set; }
    public bool Success { get; set; } = true;
    public string? ErrorMessage { get; set; }
}

/// <summary>采样过程中的实时预览帧。后端每采样一步推送一张低分辨率图像。</summary>
public sealed class PreviewFrame
{
    public string PromptId { get; set; } = string.Empty;
    public string? NodeId { get; set; }

    /// <summary>图像原始字节（JPEG / PNG）。</summary>
    public byte[] Bytes { get; set; } = Array.Empty<byte>();

    /// <summary>已知的采样步序（后端未携带时为 0）。</summary>
    public int Step { get; set; }
}
