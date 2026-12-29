// ============================================================================
//  Lambee Art · 羊仔本地 AI 创作台
//  Copyright (c) 2026 Cooku Black (https://github.com/CookuBlack). All rights reserved.
//  Licensed under the Lambee Art Source-Available License 1.0 — output commercial use allowed; software resale prohibited.
//  Author fingerprint: LA-21EB-E019-9FD8  ·  CookuBlack  ·  Lambee Art
// ============================================================================
using SheepComfy.Core.ComfyUI;
using SheepComfy.Core.Plugins;
using SheepComfy.Core.Services;

namespace SheepComfy.App.Services;

public sealed class PluginContext : IPluginContext
{
    public string PluginId { get; }
    public string PluginDisplayName { get; }
    public string PluginDataDirectory { get; }
    public string PluginResourceDirectory { get; }
    public IComfyClient ComfyClient { get; }
    public IHistoryService HistoryService { get; }
    public IGenerationQueue Queue { get; }
    public ISettingsService Settings { get; }
    public IWorkflowParameterService WorkflowParameters { get; }

    private readonly Action<string> _notifier;

    public PluginContext(string pluginId, string displayName, string dataRoot, string resourceDirectory,
        IComfyClient comfyClient, IHistoryService historyService, IGenerationQueue queue,
        ISettingsService settings, IWorkflowParameterService workflowParameters, Action<string> notifier)
    {
        PluginId = pluginId;
        PluginDisplayName = displayName;
        PluginDataDirectory = Path.Combine(dataRoot, "Plugins", pluginId);
        Directory.CreateDirectory(PluginDataDirectory);
        PluginResourceDirectory = resourceDirectory;
        ComfyClient = comfyClient;
        HistoryService = historyService;
        Queue = queue;
        Settings = settings;
        WorkflowParameters = workflowParameters;
        _notifier = notifier;
    }

    public void Notify(string message) => _notifier(message);
}
