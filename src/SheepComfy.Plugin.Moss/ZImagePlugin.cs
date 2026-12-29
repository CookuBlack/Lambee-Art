// ============================================================================
//  Lambee Art · 羊仔本地 AI 创作台
//  Copyright (c) 2026 Cooku Black (https://github.com/CookuBlack). All rights reserved.
//  Licensed under the Lambee Art Source-Available License 1.0 — output commercial use allowed; software resale prohibited.
//  Author fingerprint: LA-32CA-E7C8-33DF  ·  CookuBlack  ·  Lambee Art
// ============================================================================
using System.Windows;
using SheepComfy.Core.ComfyUI;
using SheepComfy.Core.Plugins;

namespace SheepComfy.Plugin.Moss;

/// <summary>Z-Image Turbo 独立插件入口。</summary>
public sealed class ZImagePlugin : ISheepPlugin
{
    private IPluginContext? _context;
    private ZImageViewModel? _viewModel;
    private ZImageView? _view;

    public PluginMetadata Metadata { get; } = new()
    {
        Id = "zimage",
        DisplayName = "Z-Image Turbo",
        Description = "Z-Image Turbo · 文生图 / 图生图 / 边缘控制生图"
    };

    public Task InitializeAsync(IPluginContext context, CancellationToken cancellationToken = default)
    {
        _context = context;
        var t2i = LoadTemplate(context, "zimage_t2i.json");
        var i2i = LoadTemplate(context, "zimage_i2i.json");
        var control = LoadTemplate(context, "zimage_control.json");
        context.WorkflowParameters.RegisterGroup(
            context.PluginId,
            Metadata.DisplayName,
            "Z-Image Turbo 文生图、图生图与 Canny 边缘控制生图参数");
        _viewModel = new ZImageViewModel(context, t2i, i2i, control);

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
            throw new FileNotFoundException($"Z-Image 工作流模板缺失：{path}");
        return WorkflowTemplate.Load(path);
    }

    public FrameworkElement CreateView()
    {
        if (_viewModel is null) throw new InvalidOperationException("Z-Image 插件尚未初始化");
        _view = new ZImageView { DataContext = _viewModel };
        return _view;
    }

    public Task ShutdownAsync()
    {
        _viewModel?.Dispose();
        _view = null;
        return Task.CompletedTask;
    }
}
