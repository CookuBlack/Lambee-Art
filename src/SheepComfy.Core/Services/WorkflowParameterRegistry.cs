// ============================================================================
//  Lambee Art · 羊仔本地 AI 创作台
//  Copyright (c) 2026 Cooku Black (https://github.com/CookuBlack). All rights reserved.
//  Licensed under the Lambee Art Source-Available License 1.0 — output commercial use allowed; software resale prohibited.
//  Author fingerprint: LA-3510-C10B-BD38  ·  CookuBlack  ·  Lambee Art
// ============================================================================
namespace SheepComfy.Core.Services;

/// <summary>一个可恢复默认值的工作流参数分组（由插件注册）。</summary>
public sealed class WorkflowParameterGroup
{
    public string Id { get; init; } = string.Empty;
    public string DisplayName { get; init; } = string.Empty;
    public string Description { get; init; } = string.Empty;
}

/// <summary>
/// 工作流参数重置入口：插件注册分组与重置回调；设置页据此提供「恢复默认」。
/// 插件尚未加载时，重置操作退化为删除该插件的参数文件，下次加载即使用默认值。
/// </summary>
public interface IWorkflowParameterService
{
    IReadOnlyList<WorkflowParameterGroup> Groups { get; }
    event EventHandler? GroupsChanged;
    void RegisterGroup(string id, string displayName, string description);
    void RegisterResetHandler(string id, Action resetHandler);
    void UnregisterResetHandler(string id);
    bool Reset(string id);
}

public sealed class WorkflowParameterRegistry : IWorkflowParameterService
{
    private readonly string _dataRoot;
    private readonly List<WorkflowParameterGroup> _groups = new();
    private readonly Dictionary<string, Action> _handlers = new(StringComparer.OrdinalIgnoreCase);

    public WorkflowParameterRegistry(string dataRoot) => _dataRoot = dataRoot;

    public IReadOnlyList<WorkflowParameterGroup> Groups => _groups;
    public event EventHandler? GroupsChanged;

    public void RegisterGroup(string id, string displayName, string description)
    {
        if (_groups.Any(g => string.Equals(g.Id, id, StringComparison.OrdinalIgnoreCase))) return;
        _groups.Add(new WorkflowParameterGroup
        {
            Id = id,
            DisplayName = displayName,
            Description = description
        });
        GroupsChanged?.Invoke(this, EventArgs.Empty);
    }

    public void RegisterResetHandler(string id, Action resetHandler) => _handlers[id] = resetHandler;

    public void UnregisterResetHandler(string id) => _handlers.Remove(id);

    public bool Reset(string id)
    {
        if (_handlers.TryGetValue(id, out var handler))
        {
            handler();
            return true;
        }

        // 插件未加载：删除已保存参数，下次加载自动回到工作流默认值
        var path = Path.Combine(_dataRoot, "Plugins", id, "parameters.json");
        if (!File.Exists(path)) return false;
        try
        {
            File.Delete(path);
            return true;
        }
        catch
        {
            return false;
        }
    }
}
