// ============================================================================
//  Lambee Art · 羊仔本地 AI 创作台
//  Copyright (c) 2026 Cooku Black (https://github.com/CookuBlack). All rights reserved.
//  Licensed under the Lambee Art Source-Available License 1.0 — output commercial use allowed; software resale prohibited.
//  Author fingerprint: LA-FAA8-2AA4-3138  ·  CookuBlack  ·  Lambee Art
// ============================================================================
using System.Windows;
using SheepComfy.Core.ComfyUI;
using SheepComfy.Core.Plugins;

namespace SheepComfy.Plugin.Moss;

/// <summary>Anima Turbo v1.2 独立插件入口（文生图 / 图生图）。</summary>
public sealed class AnimaPlugin : ISheepPlugin
{
    private IPluginContext? _context;
    private AnimaViewModel? _viewModel;

    public PluginMetadata Metadata { get; } = new()
    {
        Id = "anima",
        DisplayName = "Anima Turbo v1.2",
        Description = "Anima Turbo v1.2 · 动漫插画文生图 / 图生图（8 步蒸馏）"
    };

    public Task InitializeAsync(IPluginContext context, CancellationToken cancellationToken = default)
    {
        _context = context;
        var t2i = LoadTemplate(context, "anima_t2i.json");
        var i2i = LoadTemplate(context, "anima_i2i.json");
        context.WorkflowParameters.RegisterGroup(
            context.PluginId,
            Metadata.DisplayName,
            "Anima Turbo v1.2 文生图与图生图参数");
        _viewModel = new AnimaViewModel(context, t2i, i2i);

        // 先让界面立即可用，后端选项 / 模型列表在后台继续加载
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
            throw new FileNotFoundException($"Anima 工作流模板缺失：{path}");
        return WorkflowTemplate.Load(path);
    }

    public FrameworkElement CreateView()
    {
        if (_viewModel is null) throw new InvalidOperationException("Anima 插件尚未初始化");
        return new AnimaView { DataContext = _viewModel };
    }

    public Task ShutdownAsync()
    {
        _context?.WorkflowParameters.UnregisterResetHandler(_context.PluginId);
        _viewModel?.Dispose();
        return Task.CompletedTask;
    }
}