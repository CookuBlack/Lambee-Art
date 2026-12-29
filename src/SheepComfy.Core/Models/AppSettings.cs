// ============================================================================
//  Lambee Art · 羊仔本地 AI 创作台
//  Copyright (c) 2026 Cooku Black (https://github.com/CookuBlack). All rights reserved.
//  Licensed under the Lambee Art Source-Available License 1.0 — output commercial use allowed; software resale prohibited.
//  Author fingerprint: LA-41E7-5972-CE62  ·  CookuBlack  ·  Lambee Art
// ============================================================================
namespace SheepComfy.Core.Models;

public sealed class AppSettings
{
    /// <summary>主题模式：System（跟随系统）/ Dark / Light，默认跟随系统。</summary>
    public string Theme { get; set; } = "System";

    /// <summary>用户是否手动选择过主题；旧配置没有该字段时为 false，升级后自动改为跟随系统。</summary>
    public bool ThemeChosen { get; set; }

    /// <summary>界面语言：zh-CN（简体中文）/ en-US（English），默认简体中文。</summary>
    public string Language { get; set; } = "zh-CN";

    public bool AutoStartBackend { get; set; } = true;

    /// <summary>后端启动方式：Auto = 应用自动拉起 ComfyUI；Manual = 用户自行启动，应用只负责连接。</summary>
    public string BackendStartMode { get; set; } = "Auto";

    /// <summary>默认使用内置 Mock 后端，首次打开即可看到完整界面；设置里可切到真实 ComfyUI。</summary>
    public bool UseMockBackend { get; set; } = true;

    public string ComfyUIPython { get; set; } = "python";
    public string ComfyUIPath { get; set; } = string.Empty;
    public string ComfyUIArgs { get; set; } = "--listen 127.0.0.1 --preview-method auto";
    public int ComfyUIPort { get; set; } = 8188;

    /// <summary>ComfyUI 的 models 目录（内含 unet / clip / vae 等子目录）。插件据此列出本地模型文件供用户选择。</summary>
    public string ModelsDirectory { get; set; } = string.Empty;

    /// <summary>二次采样时是否同时输出一次采样图（供查看与滑动对比）。</summary>
    public bool ExportFirstPassImage { get; set; } = true;

    /// <summary>每个插件的启用状态、顺序、分组覆盖。</summary>
    public Dictionary<string, PluginState> Plugins { get; set; } = new();

    /// <summary>用户通过长按拖动自定义的导航项顺序（仅组内生效，记录各导航项 Id 的先后）。</summary>
    public List<string> NavItemOrder { get; set; } = new();

    /// <summary>图库图像大小（10–120，越大图片越大、排列越稀疏；越小图片越小、排列越密）。</summary>
    public double GalleryImageSize { get; set; } = 55;

    /// <summary>图库右侧详情栏是否收起，展开后可继续查看选中图片的详情。</summary>
    public bool GalleryDetailCollapsed { get; set; }

    /// <summary>用户添加到图库的额外图片来源文件夹（绝对路径）。</summary>
    public List<string> GalleryFolders { get; set; } = new();

    /// <summary>当前选中的图库来源路径；空字符串表示内置应用图库。</summary>
    public string GallerySourcePath { get; set; } = string.Empty;

    /// <summary>图库是否完全展开子文件夹；关闭时子文件夹以一沓图片的文件夹卡片展示。</summary>
    public bool GalleryIncludeSubfolders { get; set; }

    /// <summary>是否显示右下角资源监视悬浮球；关闭后隐藏悬浮球并停止后台采样。</summary>
    public bool ShowResourceMonitor { get; set; } = true;

    /// <summary>右下角资源监视悬浮球的拖动偏移（相对默认右下角位置）。</summary>
    public double ResourceBallOffsetX { get; set; }
    public double ResourceBallOffsetY { get; set; }

    /// <summary>生成队列是否使用竖向悬浮条展示（false 时使用标题栏下拉面板）。</summary>
    public bool QueueFloatingBar { get; set; } = true;

    /// <summary>累计使用 Lambee Art 的时长（秒），退出与定时自动保存。</summary>
    public double TotalUsageSeconds { get; set; }

    /// <summary>生成图像保存到图库时的文件名前缀；留空时使用默认值 LambeeArt。</summary>
    public string ImageNamePrefix { get; set; } = "LambeeArt";

    /// <summary>生成图像的保存文件夹；留空时使用内置图库 WorkData/Gallery。</summary>
    public string ImageSaveFolder { get; set; } = string.Empty;

    /// <summary>用户是否已经完成或跳过首次启动的新手引导。</summary>
    public bool HasSeenGuide { get; set; }
}

public sealed class PluginState
{
    public bool Enabled { get; set; } = true;
    public int Order { get; set; }
    public string? Group { get; set; }
}
