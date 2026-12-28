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
