// ============================================================================
//  Lambee Art · 羊仔本地 AI 创作台
//  Copyright (c) 2026 Cooku Black (https://github.com/CookuBlack). All rights reserved.
//  Licensed under the Lambee Art Source-Available License 1.0 — output commercial use allowed; software resale prohibited.
//  Author fingerprint: LA-AFD8-C048-BCBE  ·  CookuBlack  ·  Lambee Art
// ============================================================================
using System.Windows;
using SheepComfy.Core.ComfyUI;
using SheepComfy.Core.Plugins;

namespace SheepComfy.Plugin.Moss;

/// <summary>SeedVR2 图像放大独立插件入口。</summary>
public sealed class SeedVR2Plugin : ISheepPlugin
{
    private IPluginContext? _context;
    private SeedVR2ViewModel? _viewModel;
    private SeedVR2View? _view;

    public PluginMetadata Metadata { get; } = new()
    {
        Id = "seedvr2",
        DisplayName = "SeedVR2 放大",
        Description = "SeedVR2 · 字节 Seed 一步式扩散图像修复与超分辨率放大"
    };

    public Task InitializeAsync(IPluginContext context, CancellationToken cancellationToken = default)
    {
        _context = context;
        var template = LoadTemplate(context, "seedvr2_upscale.json");
        context.WorkflowParameters.RegisterGroup(
            context.PluginId,
            Metadata.DisplayName,
            "SeedVR2 图像修复放大参数");
        _viewModel = new SeedVR2ViewModel(context, template);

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
            throw new FileNotFoundException($"SeedVR2 工作流模板缺失：{path}");
        return WorkflowTemplate.Load(path);
    }

    public FrameworkElement CreateView()
    {
        if (_viewModel is null) throw new InvalidOperationException("SeedVR2 插件尚未初始化");
        _view = new SeedVR2View { DataContext = _viewModel };
        return _view;
    }

    public Task ShutdownAsync()
    {
        _viewModel?.Dispose();
        _view = null;
        return Task.CompletedTask;
    }
}