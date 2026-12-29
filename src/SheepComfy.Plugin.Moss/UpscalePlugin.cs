// ============================================================================
//  Lambee Art · 羊仔本地 AI 创作台
//  Copyright (c) 2026 Cooku Black (https://github.com/CookuBlack). All rights reserved.
//  Licensed under the Lambee Art Source-Available License 1.0 — output commercial use allowed; software resale prohibited.
//  Author fingerprint: LA-8E38-2457-F8D1  ·  CookuBlack  ·  Lambee Art
// ============================================================================
using System.Windows;
using SheepComfy.Core.ComfyUI;
using SheepComfy.Core.Plugins;

namespace SheepComfy.Plugin.Moss;

/// <summary>图像放大（Kandinsky ImageSR 2.0）独立插件入口。</summary>
public sealed class UpscalePlugin : ISheepPlugin
{
    private IPluginContext? _context;
    private UpscaleViewModel? _viewModel;
    private UpscaleView? _view;

    public PluginMetadata Metadata { get; } = new()
    {
        Id = "upscale",
        DisplayName = "图像放大",
        Description = "Kandinsky ImageSR 2.0 · AI 超分辨率无损放大"
    };

    public Task InitializeAsync(IPluginContext context, CancellationToken cancellationToken = default)
    {
        _context = context;
        var template = LoadTemplate(context, "upscale_1x.json");
        context.WorkflowParameters.RegisterGroup(
            context.PluginId,
            Metadata.DisplayName,
            "Kandinsky ImageSR 2.0 超分辨率放大参数");
        _viewModel = new UpscaleViewModel(context, template);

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
            throw new FileNotFoundException($"图像放大工作流模板缺失：{path}");
        return WorkflowTemplate.Load(path);
    }

    public FrameworkElement CreateView()
    {
        if (_viewModel is null) throw new InvalidOperationException("图像放大插件尚未初始化");
        _view = new UpscaleView { DataContext = _viewModel };
        return _view;
    }

    public Task ShutdownAsync()
    {
        _viewModel?.Dispose();
        _view = null;
        return Task.CompletedTask;
    }
}
