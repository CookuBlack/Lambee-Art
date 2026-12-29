// ============================================================================
//  Lambee Art · 羊仔本地 AI 创作台
//  Copyright (c) 2026 Cooku Black (https://github.com/CookuBlack). All rights reserved.
//  Licensed under the Lambee Art Source-Available License 1.0 — output commercial use allowed; software resale prohibited.
//  Author fingerprint: LA-ADF0-2559-766B  ·  CookuBlack  ·  Lambee Art
// ============================================================================
using System.Windows;
using SheepComfy.Core.ComfyUI;
using SheepComfy.Core.Services;

namespace SheepComfy.Core.Plugins;

/// <summary>
/// 所有前端插件的契约。
/// 新增一套界面 = 新增一个实现此接口的程序集 + manifest，主外壳无需改动。
/// </summary>
public interface ISheepPlugin
{
    PluginMetadata Metadata { get; }

    /// <summary>创建插件的视图。由插件自己负责布局与样式资源。</summary>
    FrameworkElement CreateView();

    /// <summary>初始化插件（加载工作流模板、参数映射、预设等）。</summary>
    Task InitializeAsync(IPluginContext context, CancellationToken cancellationToken = default);

    /// <summary>卸载插件时释放资源。</summary>
    Task ShutdownAsync();
}

/// <summary>插件从主外壳获得的运行时上下文，避免插件直接依赖主程序。</summary>
public interface IPluginContext
{
    string PluginId { get; }

    /// <summary>插件在 manifest 中声明的显示名，供历史记录等展示，避免各处硬编码。</summary>
    string PluginDisplayName { get; }

    /// <summary>插件私有数据目录（预设等），路径为 WorkData/Plugins/{id}。</summary>
    string PluginDataDirectory { get; }

    /// <summary>插件资源目录（程序集所在目录），用于读取随插件分发的工作流 JSON。</summary>
    string PluginResourceDirectory { get; }

    /// <summary>共享的 ComfyUI 客户端（由主外壳根据设置创建）。</summary>
    IComfyClient ComfyClient { get; }

    /// <summary>共享的历史服务（当前会话记录，图片落在共享图库）。</summary>
    IHistoryService HistoryService { get; }

    /// <summary>共享的全局生成队列：插件把生成任务提交到这里串行执行。</summary>
    IGenerationQueue Queue { get; }

    /// <summary>共享的设置服务。</summary>
    ISettingsService Settings { get; }

    /// <summary>工作流参数重置服务（注册分组与恢复默认回调）。</summary>
    IWorkflowParameterService WorkflowParameters { get; }

    /// <summary>向主外壳状态栏推送一条消息。</summary>
    void Notify(string message);
}
