// ============================================================================
//  Lambee Art · 羊仔本地 AI 创作台
//  Copyright (c) 2026 Cooku Black (https://github.com/CookuBlack). All rights reserved.
//  Licensed under the Lambee Art Source-Available License 1.0 — output commercial use allowed; software resale prohibited.
//  Author fingerprint: LA-8185-3F1F-B90C  ·  CookuBlack  ·  Lambee Art
// ============================================================================
using System.Windows;
using SheepComfy.Core.ComfyUI;
using SheepComfy.Core.Plugins;

namespace SheepComfy.Plugin.Moss;

/// <summary>Ideogram 4.6 开放权重（文生图 / 图像编辑）独立插件入口。</summary>
public sealed class Ideogram46Plugin : ISheepPlugin
{
    private IPluginContext? _context;
    private Ideogram46ViewModel? _viewModel;
    private Ideogram46View? _view;

    public PluginMetadata Metadata { get; } = new()
    {
        Id = "ideogram46",
        DisplayName = "Ideogram 4.6",
        Description = "Ideogram 4.6 · 开放权重文生图与图像编辑（Magic Prompt / Snapback）"
    };

    public Task InitializeAsync(IPluginContext context, CancellationToken cancellationToken = default)
    {
        _context = context;
        var t2iTemplate = LoadTemplate(context, "ideogram46_t2i.json");
        var editTemplate = LoadTemplate(context, "ideogram46_edit.json");
        context.WorkflowParameters.RegisterGroup(
            context.PluginId,
            Metadata.DisplayName,
            "Ideogram 4.6 文生图与图像编辑参数");
        _viewModel = new Ideogram46ViewModel(context, t2iTemplate, editTemplate);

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
            throw new FileNotFoundException($"Ideogram 4.6 工作流模板缺失：{path}");
        return WorkflowTemplate.Load(path);
    }

    public FrameworkElement CreateView()
    {
        if (_viewModel is null) throw new InvalidOperationException("Ideogram 4.6 插件尚未初始化");
        _view = new Ideogram46View { DataContext = _viewModel };
        return _view;
    }

    public Task ShutdownAsync()
    {
        _viewModel?.Dispose();
        _view = null;
        return Task.CompletedTask;
    }
}