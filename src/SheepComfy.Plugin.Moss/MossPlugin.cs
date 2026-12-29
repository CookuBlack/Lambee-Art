// ============================================================================
//  Lambee Art · 羊仔本地 AI 创作台
//  Copyright (c) 2026 Cooku Black (https://github.com/CookuBlack). All rights reserved.
//  Licensed under the Lambee Art Source-Available License 1.0 — output commercial use allowed; software resale prohibited.
//  Author fingerprint: LA-8B00-1FED-BEE1  ·  CookuBlack  ·  Lambee Art
// ============================================================================
using System.Windows;
using SheepComfy.Core.ComfyUI;
using SheepComfy.Core.Plugins;

namespace SheepComfy.Plugin.Moss;

/// <summary>Moss 插件入口。主外壳通过 manifest + 反射加载，不直接引用本程序集。</summary>
public sealed class MossPlugin : ISheepPlugin
{
    private IPluginContext? _context;
    private MossViewModel? _viewModel;
    private MossView? _view;

    public PluginMetadata Metadata { get; private set; } = new()
    {
        Id = "moss",
        DisplayName = "Moss",
        Description = "Moss 图像生成工作流（文生图 / 图生图 / 动漫转真人 / 深度与边缘控制）"
    };

    public Task InitializeAsync(IPluginContext context, CancellationToken cancellationToken = default)
    {
        _context = context;

        var template = LoadTemplate(context, "image_moss_image_t2i.json");
        var i2iTemplate = LoadTemplate(context, "image_moss_image_i2i.json");
        var i2iTiledTemplate = LoadTemplate(context, "image_moss_image_i2i_tiled.json");
        var animeTemplate = LoadTemplate(context, "image_moss_anime2real.json");
        var depthTemplate = LoadTemplate(context, "image_moss_depth_control.json");
        var edgeTemplate = LoadTemplate(context, "image_moss_edge_control.json");
        context.WorkflowParameters.RegisterGroup(
            context.PluginId,
            Metadata.DisplayName,
            "提示词、画面比例、分辨率、采样参数、模型、LoRA、图生图、动漫转真人与深度/边缘控制等全部工作流参数");
        _viewModel = new MossViewModel(context, template, i2iTemplate, i2iTiledTemplate, animeTemplate, depthTemplate, edgeTemplate);

        // 先让视图立即可用，后端选项/模型列表在后台继续加载，避免启动或切换页面时被后端连接阻塞
        _ = LoadBackendAsync();
        return Task.CompletedTask;

        async Task LoadBackendAsync()
        {
            try { await _viewModel.InitializeAsync(cancellationToken); }
            catch { /* 后台初始化失败不阻断界面，ViewModel 内部会更新状态提示 */ }
        }
    }

    private static WorkflowTemplate LoadTemplate(IPluginContext context, string fileName)
    {
        var path = Path.Combine(context.PluginResourceDirectory, "Workflows", fileName);
        if (!File.Exists(path))
            throw new FileNotFoundException($"工作流模板缺失：{path}");
        return WorkflowTemplate.Load(path);
    }

    public FrameworkElement CreateView()
    {
        if (_viewModel is null) throw new InvalidOperationException("插件尚未初始化");
        _view ??= new MossView { DataContext = _viewModel };
        return _view;
    }

    public Task ShutdownAsync()
    {
        _viewModel?.Dispose();
        _view = null;
        return Task.CompletedTask;
    }
}
