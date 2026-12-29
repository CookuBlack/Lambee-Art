// ============================================================================
//  Lambee Art · 羊仔本地 AI 创作台
//  Copyright (c) 2026 Cooku Black (https://github.com/CookuBlack). All rights reserved.
//  Licensed under the Lambee Art Source-Available License 1.0 — output commercial use allowed; software resale prohibited.
//  Author fingerprint: LA-D386-1DD8-F921  ·  CookuBlack  ·  Lambee Art
// ============================================================================
using System.Windows;
using SheepComfy.Core.ComfyUI;
using SheepComfy.Core.Plugins;

namespace SheepComfy.Plugin.Moss;

/// <summary>Qwen Image 2.1 Turbo 独立插件入口。</summary>
public sealed class QwenPlugin : ISheepPlugin
{
    private IPluginContext? _context;
    private QwenViewModel? _viewModel;
    private QwenView? _view;

    public PluginMetadata Metadata { get; } = new()
    {
        Id = "qwen",
        DisplayName = "Qwen Image 2.1",
        Description = "Qwen Image 2.1 Turbo · 生图 / 图像编辑 / 扩图 / 元素移除 / 局部重绘"
    };

    public Task InitializeAsync(IPluginContext context, CancellationToken cancellationToken = default)
    {
        _context = context;
        var t2i = LoadTemplate(context, "qwen_t2i.json");
        var edit = LoadTemplate(context, "qwen_edit.json");
        var outpaint = LoadTemplate(context, "qwen_outpaint.json");
        var remove = LoadTemplate(context, "qwen_remove.json");
        var redraw = LoadTemplate(context, "qwen_redraw.json");
        context.WorkflowParameters.RegisterGroup(
            context.PluginId,
            Metadata.DisplayName,
            "Qwen Image 2.1 Turbo 生图、图像编辑、扩图、元素移除与局部重绘参数");
        _viewModel = new QwenViewModel(context, t2i, edit, outpaint, remove, redraw);

        // 先让视图立即可用，后端选项/模型列表在后台继续加载
        _ = LoadBackendAsync();
        return Task.CompletedTask;

        async Task LoadBackendAsync()
        {
            try { await _viewModel.InitializeAsync(cancellationToken); }
            catch { /* 后台初始化失败不阻断界面 */ }
        }
    }

    private static WorkflowTemplate LoadTemplate(IPluginContext context, string fileName)
    {
        var path = Path.Combine(context.PluginResourceDirectory, "Workflows", fileName);
        if (!File.Exists(path))
            throw new FileNotFoundException($"Qwen 工作流模板缺失：{path}");
        return WorkflowTemplate.Load(path);
    }

    public FrameworkElement CreateView()
    {
        if (_viewModel is null) throw new InvalidOperationException("Qwen 插件尚未初始化");
        _view = new QwenView { DataContext = _viewModel };
        return _view;
    }

    public Task ShutdownAsync()
    {
        _viewModel?.Dispose();
        _view = null;
        return Task.CompletedTask;
    }
}
