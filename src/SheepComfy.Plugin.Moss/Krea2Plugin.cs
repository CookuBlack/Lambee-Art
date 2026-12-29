// ============================================================================
//  Lambee Art · 羊仔本地 AI 创作台
//  Copyright (c) 2026 Cooku Black (https://github.com/CookuBlack). All rights reserved.
//  Licensed under the Lambee Art Source-Available License 1.0 — output commercial use allowed; software resale prohibited.
//  Author fingerprint: LA-36CA-3833-57B8  ·  CookuBlack  ·  Lambee Art
// ============================================================================
using System.Windows;
using SheepComfy.Core.ComfyUI;
using SheepComfy.Core.Plugins;

namespace SheepComfy.Plugin.Moss;

/// <summary>Krea 2 独立插件入口（文生图 / 图生图，Turbo / RAW，多 LoRA）。</summary>
public sealed class Krea2Plugin : ISheepPlugin
{
    private IPluginContext? _context;
    private Krea2ViewModel? _viewModel;
    private Krea2View? _view;

    public PluginMetadata Metadata { get; } = new()
    {
        Id = "krea2",
        DisplayName = "Krea 2",
        Description = "Krea 2 · 文生图 / 图生图（Turbo 8 步 / RAW 52 步 · 多 LoRA）"
    };

    public Task InitializeAsync(IPluginContext context, CancellationToken cancellationToken = default)
    {
        _context = context;
        var t2iPath = Path.Combine(context.PluginResourceDirectory, "Workflows", "krea2_t2i.json");
        if (!File.Exists(t2iPath))
            throw new FileNotFoundException($"Krea 2 文生图工作流模板缺失：{t2iPath}");
        var i2iPath = Path.Combine(context.PluginResourceDirectory, "Workflows", "krea2_i2i.json");
        if (!File.Exists(i2iPath))
            throw new FileNotFoundException($"Krea 2 图生图工作流模板缺失：{i2iPath}");
        var t2iTemplate = WorkflowTemplate.Load(t2iPath);
        var i2iTemplate = WorkflowTemplate.Load(i2iPath);

        context.WorkflowParameters.RegisterGroup(
            context.PluginId,
            Metadata.DisplayName,
            "Krea 2 文生图 / 图生图参数（Turbo / RAW · 多 LoRA）");
        _viewModel = new Krea2ViewModel(context, t2iTemplate, i2iTemplate);

        // 先让视图立即可用，后端选项 / 模型列表在后台继续加载
        _ = LoadBackendAsync();
        return Task.CompletedTask;

        async Task LoadBackendAsync()
        {
            try { await _viewModel.InitializeAsync(cancellationToken); }
            catch { /* 后台初始化失败不阻断界面 */ }
        }
    }

    public FrameworkElement CreateView()
    {
        if (_viewModel is null) throw new InvalidOperationException("Krea 2 插件尚未初始化");
        _view = new Krea2View { DataContext = _viewModel };
        return _view;
    }

    public Task ShutdownAsync()
    {
        _viewModel?.Dispose();
        _view = null;
        return Task.CompletedTask;
    }
}