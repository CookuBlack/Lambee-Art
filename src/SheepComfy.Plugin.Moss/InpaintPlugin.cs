// ============================================================================
//  Lambee Art · 羊仔本地 AI 创作台
//  Copyright (c) 2026 Cooku Black (https://github.com/CookuBlack). All rights reserved.
//  Licensed under the Lambee Art Source-Available License 1.0 — output commercial use allowed; software resale prohibited.
//  Author fingerprint: LA-F727-0FBB-945D  ·  CookuBlack  ·  Lambee Art
// ============================================================================
using System.Windows;
using SheepComfy.Core.ComfyUI;
using SheepComfy.Core.Plugins;

namespace SheepComfy.Plugin.Moss;

/// <summary>面部修复插件入口：独立导航页面，涂抹面部区域后局部重绘，支持任意绘图模型。</summary>
public sealed class InpaintPlugin : ISheepPlugin
{
    private IPluginContext? _context;
    private InpaintViewModel? _viewModel;
    private InpaintView? _view;

    public PluginMetadata Metadata { get; private set; } = new()
    {
        Id = "inpaint",
        DisplayName = "面部修复",
        Description = "涂抹面部区域 · 重绘五官与皮肤细节（支持任意扩散模型，默认推荐 Z-Image Turbo）"
    };

    public Task InitializeAsync(IPluginContext context, CancellationToken cancellationToken = default)
    {
        _context = context;

        var unetWorkflowPath = Path.Combine(context.PluginResourceDirectory, "Workflows", "image_inpaint_unet.json");
        if (!File.Exists(unetWorkflowPath))
            throw new FileNotFoundException($"工作流模板缺失：{unetWorkflowPath}");

        var unetTemplate = WorkflowTemplate.Load(unetWorkflowPath);
        context.WorkflowParameters.RegisterGroup(
            context.PluginId,
            Metadata.DisplayName,
            "面部修复提示词、重绘幅度、采样参数与绘图模型等全部工作流参数");
        _viewModel = new InpaintViewModel(context, unetTemplate);

        // 先让视图立即可用，后端选项/模型列表在后台继续加载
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
        if (_viewModel is null) throw new InvalidOperationException("插件尚未初始化");
        _view ??= new InpaintView { DataContext = _viewModel };
        return _view;
    }

    public Task ShutdownAsync()
    {
        _viewModel?.Dispose();
        _view = null;
        return Task.CompletedTask;
    }
}
