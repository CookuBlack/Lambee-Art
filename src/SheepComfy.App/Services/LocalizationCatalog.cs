// ============================================================================
//  Lambee Art · 羊仔本地 AI 创作台
//  Copyright (c) 2026 Cooku Black (https://github.com/CookuBlack). All rights reserved.
//  Licensed under the Lambee Art Source-Available License 1.0 — output commercial use allowed; software resale prohibited.
//  Author fingerprint: LA-A634-CBAA-391D  ·  CookuBlack  ·  Lambee Art
// ============================================================================
namespace SheepComfy.App.Services;

/// <summary>简体中文 → English 词典：界面文案以中文原文为键，缺失条目回退中文，便于增量补充。</summary>
public static class LocalizationCatalog
{
    public static readonly IReadOnlyDictionary<string, string> English = Build();

    public static string Translate(string text) =>
        English.TryGetValue(text, out var en) ? en : text;

    private static Dictionary<string, string> Build()
    {
        var d = new Dictionary<string, string>(StringComparer.Ordinal);
        void A(string zh, string en) => d[zh] = en;

        // ===== 通用 / 弹窗 =====
        A("确定", "OK");
        A("取消", "Cancel");
        A("确认", "Confirm");
        A("删除", "Delete");
        A("关闭", "Close");
        A("添加", "Add");
        A("移除", "Remove");
        A("清空", "Clear");
        A("应用", "Apply");
        A("复制", "Copy");
        A("刷新", "Refresh");
        A("退出", "Exit");
        A("退出确认", "Exit confirmation");
        A("确认退出 Lambee Art？", "Exit Lambee Art?");
        A("退出后，正在进行的生成任务会被中断，未保存的编辑也会丢失。",
            "Running generation tasks will be interrupted and unsaved edits will be lost.");
        A("设置", "Settings");
        A("图库", "Gallery");
        A("图像对比", "Compare");
        A("使用指南", "User guide");
        A("幻灯片播放", "Slideshow");

        // ===== 主窗口 / 标题栏 / 导航 =====
        A("首页", "Home");
        A("主页", "Home");
        A("系统", "System");
        A("创作工具", "Create");
        A("面部修复", "Face Repair");
        A("图像放大", "Upscale");
        A("SeedVR2 放大", "SeedVR2 Upscale");
        A("指南", "Guide");
        A("历史", "History");
        A("队列", "Queue");
        A("关闭", "Close");
        A("最小化", "Minimize");
        A("最大化", "Maximize");
        A("切换主题", "Toggle theme");
        A("打开使用指南", "Open guide");
        A("固定导航栏", "Pin navigation");
        A("收起", "Collapse");
        A("收起任务队列", "Collapse task queue");
        A("点击收起队列", "Click to collapse queue");
        A("队列悬浮条", "Floating queue");
        A("后端连接状态", "Backend connection status");
        A("生成队列 · 点击展开详情", "Generation queue · click to expand");
        A("本次会话历史（退出后自动清空，图库文件保留）",
            "Session history (cleared on exit; gallery files are kept)");
        A("演示模式 · 已就绪", "Demo mode · Ready");
        A("已就绪", "Ready");
        A("正在启动后端…", "Starting backend…");
        A("后端已就绪", "Backend ready");
        A("后端响应超时", "Backend timeout");
        A("后端启动失败", "Backend failed to start");
        A("后端未连接", "Backend disconnected");
        A("正在检测后端…", "Checking backend…");

        // ===== 首页 =====
        A("LAMBEE ART · 羊仔本地 AI 创作台", "LAMBEE ART · LOCAL AI STUDIO");
        A("羊仔本地 AI 创作台", "Local AI creation studio");
        A("本地创作台", "Local AI studio");
        A("使用时长", "Time used");
        A("绘制图像", "Images");
        A("创作工作流", "Workflows");
        A("最近作品", "Recent works");
        A("查看全部", "View all");
        A("查看全部作品", "View all works");
        A("打开图库查看全部作品", "Open the gallery to view all works");
        A("还没有作品", "No works yet");
        A("去图库看看", "Open gallery");
        A("快速开始", "Quick start");
        A("选择一个工作流", "Pick a workflow");
        A("暂无已启用的工作流", "No workflows enabled");
        A("本地目录", "Local folders");
        A("目录快捷入口", "Folder shortcuts");
        A("图库文件夹", "Gallery folder");
        A("打开图库文件夹", "Open gallery folder");
        A("ComfyUI 目录", "ComfyUI folder");
        A("打开 ComfyUI 目录", "Open ComfyUI folder");
        A("在资源管理器中查看作品与模型", "Browse outputs and models in Explorer");
        A("常用链接", "Links");
        A("打开设置", "Open settings");
        A("打开设置，配置目录与默认参数", "Open settings to configure folders and defaults");
        A("图库照片 · 左右拖动浏览", "Gallery photos · drag left or right");
        A("悬停暂停 · 左右拖动", "Hover to pause · drag to browse");
        A("累计使用 Lambee Art 的时长，自动保存并在下次启动时继续累加",
            "Total time spent in Lambee Art; saved automatically and resumed next launch");
        A("图库中保存的绘制图像总数", "Total number of images saved in the gallery");
        A("已加载的创作工作流数量", "Number of enabled creation workflows");
        A("不足 1 分钟", "Under 1 min");
        A("{0} 分钟", "{0} min");
        A("{0} 小时 {1} 分", "{0} h {1} min");
        A("{0} 天 {1} 小时", "{0} d {1} h");
        A(" 张", " images");
        A(" 个", " workflows");
        A("创作足迹", "Creative footprint");
        A("图库概览", "Gallery overview");
        A("常用工作流", "Top workflows");
        A("生成后这里会显示创作统计", "Your creative stats appear here after you generate images");
        A("近 7 天新增 {0} 张", "{0} new in the last 7 days");
        A("累计 {0} 张作品", "{0} works in total");
        A("其他", "Other");

        // ===== 设置 =====
        A("主题、后端、模型与导航栏 · 修改即时生效", "Theme, backend, models & navigation · Changes apply instantly");
        A("通用", "General");
        A("后端", "Backend");
        A("模型", "Models");
        A("工作流", "Workflows");
        A("导航栏管理", "Navigation");
        A("关于", "About");
        A("在 GitHub 打开 Lambee Art 官方仓库，点个 Star 支持作者",
            "Open the official Lambee Art repository on GitHub and leave a Star");
        A("GitHub 仓库 · Star", "GitHub repository · Star");
        A("GitHub 仓库", "GitHub repository");
        A("GitHub 开源仓库", "GitHub repository");
        A("产出可商用", "Commercial outputs allowed");
        A("版本 ", "Version ");
        A("作者", "Author");
        A("作者与版权", "Author & copyright");
        A("版权声明", "Copyright");
        A("使用许可", "License");
        A(" · 产出可商用，禁止倒卖软件本体", " · Commercial outputs allowed; resale of the software is prohibited");
        A("版权指纹", "Fingerprint");
        A("喜欢 Lambee Art？去 GitHub 点个 Star 支持作者持续更新。",
            "Enjoying Lambee Art? Give it a Star on GitHub to support future updates.");
        A("打开仓库", "Open repository");
        A("点个 Star", "Star on GitHub");
        A("去 GitHub 点个 Star", "Star on GitHub");
        A("在浏览器中打开 GitHub 仓库页面", "Open the GitHub repository page in your browser");
        A("打开 GitHub 仓库", "Open GitHub repository");
        A("在浏览器中打开 GitHub 仓库，点击页面右上角的 Star 即可支持作者",
            "Open the GitHub repository in your browser and click Star at the top right to support the author");
        A("项目主指纹：源码文件头、程序集元数据与运行期隐形水印均内嵌同一作者指纹，可追溯到原作者",
            "Project master fingerprint: source headers, assembly metadata and the runtime invisible watermark all carry the same author fingerprint");
        A("源码文件头、程序集元数据与运行期隐形水印均内嵌同一作者指纹（CookuBlack · Lambee Art），即使代码被改名或二次分发也可据此追溯原作者。",
            "Source headers, assembly metadata and the runtime invisible watermark all embed the same author fingerprint (CookuBlack · Lambee Art), so the original author can still be traced even if the code is renamed or redistributed.");
        A("感谢 ComfyUI 与所有开放权重模型、工作流的作者 · 软件产出可用于商业用途，软件本体禁止倒卖",
            "Thanks to ComfyUI and all open-weights model and workflow authors · Outputs may be used commercially; resale of the software itself is prohibited");
        A("外观", "Appearance");
        A("跟随系统", "Follow system");
        A("深色 · 纯灰质感", "Dark · Pure gray");
        A("浅色 · 奶白暖调", "Light · Warm cream");
        A("语言", "Language");
        A("语言与地区", "Language & region");
        A("界面语言切换后立即生效，并会记住你的选择；模型名称与提示词保持原文。",
            "The interface updates immediately and remembers your choice; model names and prompts stay as written.");
        A("当前跟随 Windows 系统的浅色 / 深色设置，系统切换外观时应用会自动同步。",
            "Follows the Windows light/dark setting and updates automatically when the system appearance changes.");
        A("固定使用深色主题（纯灰质感）。", "Always use the dark theme (pure gray).");
        A("固定使用浅色主题（奶白暖调）。", "Always use the light theme (warm cream).");
        A("资源监视", "Resource monitor");
        A("显示桌面右下角资源监视悬浮球", "Show the resource monitor floating ball");
        A("显示资源监视悬浮球", "Show resource monitor");
        A("开启后实时显示 CPU / 内存 / GPU / 显存占用，可随时展开并释放显存；关闭后隐藏悬浮球并停止后台采样。",
            "Shows live CPU / RAM / GPU / VRAM usage; expand anytime to free VRAM. Turn off to hide the ball and stop sampling.");
        A("开启后在桌面右下角显示 CPU / 内存 / GPU / 显存悬浮球，可展开查看并释放显存；关闭后隐藏悬浮球并停止后台采样",
            "Shows a CPU / RAM / GPU / VRAM ball at the bottom-right of the desktop; expand it to free VRAM. Turn off to hide it and stop sampling.");
        A("全部展开子文件夹", "Expand all subfolders");
        A("图库全部展开子文件夹", "Expand all gallery subfolders");
        A("开启后图库会完全展开当前目录下所有子文件夹中的图片；关闭时子文件夹以一沓图片的文件夹卡片展示，点击卡片即可进入。",
            "When on, all images in subfolders are shown flat. When off, subfolders appear as stacked-folder cards; click a card to enter.");
        A("开启后图库会递归展开当前目录下所有子文件夹里的图片；关闭时子文件夹以一沓图片的文件夹卡片展示",
            "When on, images in all subfolders are expanded. When off, subfolders appear as stacked-folder cards.");
        A("图像生成", "Image generation");
        A("二次采样时同时输出一次采样图", "Export the first-pass image with hires fix");
        A("开启后可点击结果区右上角“对比”查看两图差异，关闭则只输出二次采样图。",
            "When on, click Compare at the top-right of the result to inspect both images; when off, only the final pass is kept.");
        A("开启后二次采样会保留首遍采样图，可在结果区单独查看或与二采图滑动对比；关闭则只输出二采图",
            "When on, the first pass is kept for viewing or swipe comparison with the final pass; when off, only the final pass is exported.");
        A("ComfyUI 后端", "ComfyUI backend");
        A("使用内置演示后端（无需安装 ComfyUI）", "Use the built-in demo backend (no ComfyUI required)");
        A("启动方式", "Launch mode");
        A("应用自动启动", "Launch automatically");
        A("手动启动（自行打开后端）", "Manual (start the backend yourself)");
        A("ComfyUI 启动方式", "ComfyUI launch mode");
        A("应用启动时会自动在后台拉起 ComfyUI（已关闭控制台进度条输出，避免 Windows 下日志刷新导致的崩溃）。",
            "ComfyUI is launched automatically in the background on startup (console progress output is disabled to avoid Windows log-refresh crashes).");
        A("应用不会自动启动后端，只探测并连接你手动打开的 ComfyUI（例如通过秋叶启动器或命令行启动）。",
            "The backend is not launched automatically; the app only detects and connects to a ComfyUI you started yourself (for example via a launcher or command line).");
        A("ComfyUI 目录（包含 main.py）", "ComfyUI folder (contains main.py)");
        A("浏览…", "Browse…");
        A("启动参数", "Launch arguments");
        A("端口", "Port");
        A("需为 1–65535", "Must be 1–65535");
        A("1–65535，修改停顿后自动重连", "1–65535; reconnects automatically after you stop typing");
        A("测试连接", "Test connection");
        A("模型（基础模型下载）", "Models & downloads");
        A("模型目录（models，内含 unet / clip / vae 等子目录）", "Model folder (models with unet / clip / vae subfolders)");
        A("插件会扫描该目录下的 unet / clip / vae 模型文件，供界面下拉选择",
            "Plugins scan unet / clip / vae files in this folder for the model pickers.");
        A("重新检测", "Rescan");
        A("按上方填写的模型目录重新检测安装状态", "Rescan installed models using the folder above");
        A("本地工作流基本模型与必要 LoRA", "Base models & required LoRAs for local workflows");
        A("核心组件已就绪 {0}/{1} · 主模型、编码器任选 1 个版本 · SeedVR2 / Ideogram 4.6 / Krea 2 等分组位于列表下方",
            "Core components ready {0}/{1} · Pick one main model / encoder · SeedVR2 / Ideogram 4.6 / Krea 2 groups are lower in the list");
        A("暂无模型条目", "No model entries");
        A("未设置有效的模型目录，点击下方链接可手动下载", "No valid model folder set; use the links below to download manually");
        A("每个分组中的「主模型」「文本编码器」等组件，只需在下面任选 1 个版本下载即可，不需要全部下载；带「推荐」标签的版本优先。第一组「必要 LoRA 下载」已置顶并默认展开；SeedVR2、Ideogram 4.6 与 Krea 2 分组包含对应主模型、文本编码器 / VAE 与 LoRA 的下载地址。提供 ModelScope 与 HuggingFace 镜像（hf-mirror.com）链接，国内可直连（Ideogram 4.6 权重采用非商用许可），点击用浏览器打开，下载后放入对应子目录。",
            "For each group, download only one version of the main model / text encoder below; versions tagged Recommended are preferred. The first group (Required LoRAs) is pinned open by default; SeedVR2, Ideogram 4.6 and Krea 2 groups include download links for their main model, encoder / VAE and LoRAs. ModelScope and HuggingFace mirror (hf-mirror.com) links are provided and reachable in mainland China (Ideogram 4.6 weights are non-commercial). Click a link to open it in your browser, then place the file in the matching subfolder.");
        A("展开或收起模型下载分组", "Expand or collapse the model download group");
        A("复制本组全部链接", "Copy all links in this group");
        A("点击展开 / 收起该工作流的模型下载链接", "Click to expand or collapse model download links for this workflow");
        A("工作流参数", "Workflow parameters");
        A("各工作流的参数会自动保存，下次打开保持上一次调整的值；这里可以把它们恢复到工作流默认值（包含提示词、模型、LoRA 等全部参数）。",
            "Workflow parameters are saved automatically and restored next time. Here you can reset them to workflow defaults (prompts, models, LoRAs and more).");
        A("恢复默认", "Reset to defaults");
        A("暂无支持参数重置的工作流", "No workflows support parameter reset yet");
        A("关闭的模块不会加载，也不出现在左侧导航；可用右侧箭头调整显示顺序",
            "Disabled modules are not loaded and are hidden from the sidebar; use the arrows to reorder them.");
        A("启用", "Enabled");
        A("上移", "Move up");
        A("下移", "Move down");
        A("已将「{0}」的全部参数（提示词、模型、LoRA 等）恢复为工作流默认值。",
            "All parameters for \"{0}\" (prompts, models, LoRAs and more) were reset to workflow defaults.");
        A("「{0}」当前已是默认参数，无需恢复。", "\"{0}\" already uses default parameters.");

        // ===== 回收站（设置内，最长保留 30 天） =====
        A("回收站", "Recycle bin");
        A("设置 › 回收站", "Settings › Recycle bin");
        A("删除的图片会先移入回收站，最长保留 30 天，到期后自动彻底删除。",
            "Deleted images are moved here first and kept for up to 30 days, then permanently removed.");
        A("回收站最长保留 30 天，到期后将自动彻底删除且无法恢复。",
            "Items are kept in the recycle bin for up to 30 days, then permanently deleted and cannot be recovered.");
        A("回收站是空的", "Recycle bin is empty");
        A("删除的图片会显示在这里，可随时恢复或彻底删除。",
            "Deleted images appear here; restore them or delete them permanently at any time.");
        A("恢复", "Restore");
        A("彻底删除", "Delete permanently");
        A("清空回收站", "Empty recycle bin");
        A("彻底删除回收站中的全部图片（无法恢复）", "Permanently delete all images in the recycle bin (cannot be undone)");
        A("恢复到删除前的位置", "Restore to its original location before deletion");
        A("永久删除这张图片，无法恢复", "Permanently delete this image; cannot be undone");
        A("原位置", "Original location");
        A("{0} 张图片 · {1}", "{0} images · {1}");
        A("{0} 删除 · 剩余 {1} 天", "Deleted {0} · {1} days left");
        A("已恢复「{0}」到原位置", "Restored \"{0}\" to its original location");
        A("恢复失败：「{0}」可能正被占用或原位置不可写", "Restore failed: \"{0}\" may be in use or the original location is not writable");
        A("彻底删除后无法恢复，确定删除「{0}」吗？", "This cannot be undone. Permanently delete \"{0}\"?");
        A("已彻底删除「{0}」", "Permanently deleted \"{0}\"");
        A("彻底删除失败：「{0}」可能正被占用", "Failed to delete \"{0}\": the file may be in use");
        A("确定要彻底删除回收站中的 {0} 张图片吗？此操作无法撤销。",
            "Permanently delete all {0} images in the recycle bin? This cannot be undone.");
        A("已清空回收站", "Recycle bin emptied");
        A("清空回收站失败：部分图片可能正被占用", "Could not empty the recycle bin: some files may be in use");
        A("移入回收站", "Move to recycle bin");
        A("移入回收站（最长保留 30 天，可在设置中恢复）", "Move to recycle bin (kept up to 30 days; restore in Settings)");
        A("从图库中删除这张图片", "Delete this image from the gallery");
        A("从图库删除", "Delete from gallery");
        A("位于外部文件夹的图片：\n「{0}」\n{1}\n移入回收站后可在「设置 › 回收站」中恢复，最长保留 30 天。",
            "Image in an external folder:\n\"{0}\"\n{1}\nAfter moving it to the recycle bin you can restore it in Settings › Recycle bin; items are kept for up to 30 days.");
        A("「{0}」\n将移入回收站。\n可在「设置 › 回收站」中恢复，最长保留 30 天。",
            "\"{0}\"\nMove to the recycle bin.\nYou can restore it in Settings › Recycle bin; items are kept for up to 30 days.");
        A("已移入回收站，可在设置中恢复", "Moved to the recycle bin; restore it in Settings");
        A("批量管理", "Batch manage");
        A("完成", "Done");
        A("退出批量", "Exit batch");
        A("已选择 {0} 张", "Selected {0}");
        A("删除所选（{0}）", "Delete selected ({0})");
        A("全选当前", "Select all");
        A("取消全选", "Clear selection");
        A("点击图片勾选 / 取消，支持跨滚动多选", "Click images to select / deselect; scroll to select across the gallery");
        A("批量管理：点击图片勾选，支持全选与批量移入回收站（可在设置中恢复）",
            "Batch manage: click images to select, select all and move to the recycle bin (restorable in Settings)");
        A("将选中的 {0} 张图片移入回收站，其中 {1} 张位于外部文件夹（会从原目录移走）。\n可在「设置 › 回收站」中恢复，最长保留 30 天。",
            "Move the {0} selected images to the recycle bin? {1} of them are in external folders and will be moved from their original folders.\nYou can restore them in Settings › Recycle bin; items are kept for up to 30 days.");
        A("将选中的 {0} 张图片移入回收站。\n可在「设置 › 回收站」中恢复，最长保留 30 天。",
            "Move the {0} selected images to the recycle bin?\nYou can restore them in Settings › Recycle bin; items are kept for up to 30 days.");
        A("已将 {0} 张移入回收站，{1} 张失败（文件可能正被占用）",
            "Moved {0} images to the recycle bin; {1} failed (files may be in use)");
        A("已将 {0} 张图片移入回收站，可在设置中恢复",
            "Moved {0} images to the recycle bin; restore them in Settings");
        A("移入回收站失败：图片文件可能正被占用，请关闭占用程序后重试",
            "Could not move to the recycle bin: the image may be in use. Close the program using it and try again.");
        A("图片文件已不存在：「{0}」", "The image file no longer exists: \"{0}\"");
        A("无法读取图片：「{0}」", "Could not read the image: \"{0}\"");
        A("打开大图失败：{0}", "Could not open the image: {0}");

        // ===== 图库 =====
        A("应用图库", "App gallery");
        A("图库来源", "Gallery source");
        A("搜索提示词 / 标签 / 插件 / 模式 / 文件名", "Search prompts / tags / plugins / modes / filenames");
        A("筛选", "Filter");
        A("筛选：插件 / 模式 / 文件名 / 日期 / 色块", "Filter: plugin / mode / filename / date / color");
        A("导入图片", "Import");
        A("从本地选择图片复制到应用图库", "Copy local images into the app gallery");
        A("管理图库文件夹", "Manage gallery folders");
        A("管理图库文件夹（添加 / 移除）", "Manage gallery folders (add / remove)");
        A("刷新图库", "Refresh gallery");
        A("重新扫描当前文件夹", "Rescan current folder");
        A("幻灯片播放", "Slideshow");
        A("幻灯片播放（全屏 · 随机转场 · 随机播放时自动隐藏控制条）",
            "Slideshow (fullscreen · random transitions · controls auto-hide during playback)");
        A("瀑布流", "Masonry");
        A("网格", "Grid");
        A("流式", "List");
        A("画布", "Canvas");
        A("按图片比例高低错落的瀑布流", "Masonry layout that preserves each image's aspect ratio");
        A("自适应铺满的等宽网格", "Uniform grid that fills the available width");
        A("大图纵向流式浏览", "Large vertical scrolling list");
        A("无限画布：图片平铺无边界，按住拖动 360° 平移、Ctrl + 滚轮缩放，普通滚轮上下平移",
            "Infinite canvas: drag to pan 360°, Ctrl + wheel to zoom, wheel to scroll vertically");
        A("最新", "Newest");
        A("最早", "Oldest");
        A("随机", "Random");
        A("重新随机排列", "Reshuffle");
        A("排序切换", "Change sorting");
        A("布局切换", "Change layout");
        A("大小", "Size");
        A("图像大小", "Image size");
        A("图像大小：越小图片越小、排列越密；越大图片越大、排列越疏",
            "Image size: smaller packs more images per row; larger shows fewer, bigger images.");
        A("清除筛选", "Clear filters");
        A("清除搜索与筛选", "Clear search and filters");
        A("清空全部", "Clear all");
        A("清空搜索", "Clear search");
        A("清空文件名筛选", "Clear filename filter");
        A("清除色块", "Clear color");
        A("插件", "Plugin");
        A("模式", "Mode");
        A("全部插件", "All plugins");
        A("全部模式", "All modes");
        A("按生成插件筛选", "Filter by generation plugin");
        A("按生成模式筛选", "Filter by generation mode");
        A("文件名", "Filename");
        A("按文件名包含的关键字筛选", "Filter by keywords in the filename");
        A("日期范围", "Date range");
        A("开始日期", "Start date");
        A("结束日期", "End date");
        A("格式：yyyy-MM-dd，留空表示不限", "Format: yyyy-MM-dd; leave empty for no limit");
        A("今天", "Today");
        A("近 7 天", "7 days");
        A("近 30 天", "30 days");
        A("今年", "This year");
        A("不限", "Any");
        A("色块", "Color");
        A("色块相近阈值", "Color tolerance");
        A("相近阈值", "Tolerance");
        A("相近", "Match");
        A("色块相近阈值：阈值内的图片计入“相近”数量；列表始终按颜色相似度从高到低排序",
            "CIE76 color tolerance: images within the threshold count as matches; results are always sorted by color similarity.");
        A("结果始终按颜色相似度从高到低排列，最相似的排在最前面（不会再被筛成空结果）。",
            "Results are always sorted from most to least similar; the closest colors come first (never filtered to an empty list).");
        A("自定义色值，例如 #E14B45", "Custom color, e.g. #E14B45");
        A("搜索框：自适应剩余宽度；聚焦且为空时隐藏占位文字，避免输入光标叠在占位文字上", "");
        A("点击图片可查看大图", "Click an image to view it larger");
        A("点击查看大图", "Click to view larger");
        A("全屏查看", "View fullscreen");
        A("在小窗中查看", "Open in floating window");
        A("打开当前文件夹", "Open containing folder");
        A("复制完整提示词", "Copy full prompt");
        A("复制提示词", "Copy prompt");
        A("复制文件路径", "Copy file path");
        A("从图库删除", "Delete from gallery");
        A("从图库中删除这张图片", "Delete this image from the gallery");
        A("图片详情", "Image details");
        A("提示词", "Prompt");
        A("标签", "Tags");
        A("添加标签…", "Add tag…");
        A("添加标签（支持逗号分隔一次添加多个）", "Add tags (comma-separated to add several at once)");
        A("输入标签名称，回车或点击添加", "Enter a tag and press Enter or click Add");
        A("用于搜索与分类 · 回车添加", "For search and sorting · press Enter to add");
        A("移除标签", "Remove tag");
        A("收起详情", "Collapse details");
        A("展开详情", "Expand details");
        A("展开图片详情", "Expand image details");
        A("图像大小：越小图片越小、排列越密；越大图片越大、排列越疏", "Image size");
        A("返回上一级", "Go up");
        A("返回上一级文件夹", "Go to parent folder");
        A("重置视图", "Reset view");
        A("重置画布视图", "Reset canvas view");
        A("回到初始位置与 100% 缩放", "Return to origin and 100% zoom");
        A("按住拖动平移 · 滚轮缩放 · 双击查看大图 · 右键更多",
            "Drag to pan · wheel to zoom · double-click to view · right-click for more");
        A("按住拖动平移 · 滚轮缩放 · 双击查看大图 · 右键更多", "Drag to pan · wheel to zoom · double-click to view larger · right-click for more");
        A("无限画布：图片平铺无边界，按住拖动 360° 平移、Ctrl + 滚轮缩放，普通滚轮上下平移", "Infinite canvas");
        A("图库右键菜单：圆角浮层", "");
        A("全部展开", "Expand all");
        A("仅当前文件夹", "Current folder only");
        A("当前已完全展开子文件夹中的全部图片 · 点击切换为只看当前文件夹（子文件夹显示为卡片）",
            "All images in subfolders are shown · click to show only the current folder (subfolders as cards)");
        A("当前只展示当前文件夹的图片，子文件夹以一沓图片的卡片呈现 · 点击完全展开全部子文件夹",
            "Only images in the current folder are shown; subfolders appear as cards · click to expand all subfolders");
        A("读取中…", "Loading…");
        A("色彩分析中", "analyzing colors");
        A("按颜色相似度排序中 · {0} 张", "Sorting by color similarity · {0}");
        A("按颜色相似度排序 · {0} 张（{1} 张相近）", "Sorted by color similarity · {0} ({1} close)");
        A("{0} / {1} 张", "{0} / {1}");
        A("共 {0} 张", "{0} images");
        A("{0} 文件夹", "{0} folders");
        A("正在分析色彩 {0} / {1}", "Analyzing colors {0} / {1}");
        A("这里还没有图片", "No images here yet");
        A("没有找到匹配的图片", "No matching images");
        A("文件夹不存在或无法访问，请切换来源或移除该文件夹。", "The folder is missing or inaccessible; switch the source or remove it.");
        A("当前文件夹已不存在，请点击上一级返回。", "The current folder no longer exists; go up one level.");
        A("当前文件夹及其子文件夹中没有图片，可以切换来源或导入图片。", "No images in this folder or its subfolders; switch the source or import images.");
        A("当前文件夹没有图片，可以展开子文件夹、切换来源或导入图片。", "No images in this folder; expand subfolders, switch the source, or import images.");
        A("换个关键词，或清除搜索与筛选条件再试试。", "Try another keyword or clear the search and filters.");
        A("日期格式请用 yyyy-MM-dd，例如 2026-12-25", "Use the date format yyyy-MM-dd, e.g. 2026-12-25");
        A("图像大小 {0}：越小图片越小、排列越密；越大图片越大、排列越疏。\n拖动滑块或 Ctrl + 滚轮调整（{1}%–{2}%）",
            "Image size {0}: smaller shows more, smaller images; larger shows fewer, bigger images.\nDrag the slider or Ctrl + wheel to adjust ({1}%–{2}%)");
        A("文件夹名", "Folder name");
        A("一沓", "stack");

        // ===== 指南 =====
        A("步骤导航", "Step navigation");
        A("上一步", "Back");
        A("开始使用", "Get started");
        A("下一步", "Next");
        A("跳过引导", "Skip guide");
        A("关闭指南", "Close guide");
        A("欢迎使用 Lambee Art", "Welcome to Lambee Art");
        A("本地 AI 图像创作工作台", "Your local AI image studio");
        A("从文字生成图片、编辑已有画面，到超分辨率放大与作品管理，常用创作流程都集中在一个界面里。",
            "From text-to-image and editing to upscaling and gallery management, everyday creative tools live in one workspace.");
        A("左侧选择工具", "Pick a tool on the left");
        A("中间调整参数", "Tune settings in the middle");
        A("右侧预览结果", "Preview results on the right");
        A("选择创作工具", "Choose a creation tool");
        A("左侧导航与分组", "Sidebar and groups");
        A("导航按「创作工具」和「系统」分组。鼠标移入可展开，点击图钉可固定展开；长按拖动可以调整同一分组内的工具顺序。",
            "Navigation is grouped into Create and System. Hover to expand, click the pin to keep it open, or long-press and drag to reorder tools within a group.");
        A("生成与排队", "Generate and queue");
        A("连续提交，自动依次执行", "Submit several jobs, run them in order");
        A("填写提示词、选择模型后点击「生成」。可以连续点击把多个任务加入队列，右侧队列悬浮条会显示当前进度，也可以随时终止任务。",
            "Enter a prompt, pick a model and click Generate. Keep clicking to queue multiple jobs; the floating queue shows progress and lets you stop jobs anytime.");
        A("每个任务保留提交时的参数快照", "Each job keeps a snapshot of its settings");
        A("右侧队列条查看运行状态", "Check status in the floating queue");
        A("支持取消与自动递增种子", "Cancellation and incrementing seeds");
        A("图库与小窗", "Gallery and floating preview");
        A("整理作品、放大细节", "Organize works and inspect details");
        A("所有生成结果都会自动保存到「图库」。点击图片查看提示词与参数；右键图片选择「在小窗中查看」，即可打开独立小窗，滚轮缩放、按住左键拖动画面。",
            "Every result is saved to the Gallery. Click an image to see its prompt and settings; right-click and choose Open in floating window to zoom with the wheel and drag with the left button.");
        A("右键打开独立小窗", "Right-click to open a floating window");
        A("小窗可自由调整大小", "Resize the floating window freely");
        A("双击小窗复位缩放与位置", "Double-click to reset zoom and position");
        A("对比与幻灯片", "Compare and slideshow");
        A("高效筛选满意作品", "Review and present your best work");
        A("「图像对比」可并排或拖动分割线比较两张图片；图库右上角的幻灯片按钮全屏轮播作品，支持多种随机转场，随机播放时操作条会自动隐去。",
            "Compare shows two images side by side or with a draggable divider. The slideshow button at the top-right of the Gallery plays works fullscreen with varied random transitions and auto-hiding controls.");
        A("分割线左右拖动对比", "Drag the divider to compare");
        A("空格暂停 · 方向键切换", "Space to pause · arrows to switch");
        A("随机转场 · 控制条自动隐藏", "Random transitions · auto-hiding controls");
        A("设置与模型下载", "Settings and model downloads");
        A("一个入口管理全部资源", "Manage everything in one place");
        A("在「设置」里配置 ComfyUI 与模型目录、恢复工作流默认参数，并查看每个工作流的「基础模型下载」地址（包含 SeedVR2 与 Ideogram 4.6）。",
            "In Settings you can configure ComfyUI and model folders, reset workflow defaults, and find base model downloads for every workflow (including SeedVR2 and Ideogram 4.6).");
        A("设置 → 基础模型下载", "Settings → Model downloads");
        A("首页快捷打开图库 / ComfyUI 目录", "Open Gallery / ComfyUI folder from Home");
        A("支持切换深浅主题", "Light and dark themes");
        A("按工作流分工，一键切换", "Switch tools with one click");
        A("点击图钉固定 · 长按拖动排序", "Pin to keep open · long-press to drag");
        A("瀑布 / 网格 / 流式 · 搜索与色块筛选 · 独立小窗缩放", "Masonry / grid / list · search and color filter · floating preview");
        A("拖动对比 · 自动轮播 · 随机转场", "Swipe compare · auto play · random transitions");
        A("Ideogram 4.6 文生图与图像编辑", "Ideogram 4.6 text-to-image & editing");
        A("基础模型下载", "Model downloads");
        A("设置 → 基础模型下载", "Settings → Model downloads");

        // 新版新手指南：7 步上手 + ComfyUI 配置说明
        A("7 步快速上手", "7 quick steps");
        A("← → 切换步骤 · Esc 关闭", "← → switch steps · Esc close");
        A("Lambee Art 把「配置后端 → 选择工作流 → 填写提示词 → 生成与整理」收进一个界面。首次使用建议按左侧顺序花两分钟看完，之后可随时从标题栏「指南」重新打开。",
            "Lambee Art brings backend setup, workflows, prompting, generation and gallery management into one place. Follow the steps on the left once, then reopen this guide anytime from Guide in the title bar.");
        A("三步上手", "Three steps to start");
        A("先配好 ComfyUI 后端，再选工具生成，作品会自动保存进图库",
            "Configure ComfyUI first, pick a tool to generate, and results are saved to the Gallery automatically");
        A("全本地运行", "Fully local");
        A("模型推理、图片与提示词都留在本机，不会上传到云端",
            "Inference, images and prompts stay on your computer and are never uploaded");
        A("随时可回看", "Reopen anytime");
        A("点击标题栏左上角的「指南」，就能再次打开这份引导",
            "Click Guide at the top-left of the title bar to open this guide again");
        A("配置 ComfyUI 后端", "Configure the ComfyUI backend");
        A("首次使用只需设置一次", "Set it up once before first use");
        A("打开「设置 → 后端」。如果电脑上已经装好 ComfyUI，按下面四项把路径和启动方式填对即可；暂时不想配置，也可以保持开启「使用内置演示后端」，先体验界面和流程。",
            "Open Settings → Backend. If ComfyUI is installed, fill in the four items below; or keep Use the built-in demo backend enabled to explore the interface first.");
        A("ComfyUI 目录", "ComfyUI folder");
        A("选到包含 main.py 的根目录，例如 D:\\ComfyUI，或整合包里的 ComfyUI 文件夹",
            "Select the root folder containing main.py, e.g. D:\\ComfyUI or the ComfyUI folder inside a portable package");
        A("模型目录", "Model folder");
        A("选到 models 文件夹（内含 unet / clip / vae 等子目录），模型下拉框会从这里读取",
            "Select the models folder (containing unet / clip / vae subfolders); model menus read from here");
        A("启动方式", "Launch mode");
        A("选「应用自动启动」由软件拉起后端；选「手动启动」则先自行打开 ComfyUI",
            "Choose App auto-start to let Lambee Art launch the backend, or Manual start if you open ComfyUI yourself");
        A("测试连接", "Test connection");
        A("端口默认 8188；点击「测试连接」验证，就绪后标题栏状态胶囊会亮起品牌红圆点",
            "Port defaults to 8188. Click Test connection; when ready, the title-bar status pill shows a brand-red dot");
        A("打开后端设置", "Open backend settings");
        A("左侧导航按「创作工具」和「系统」分组：Moss 适合通用图像创作与编辑，Qwen / Z-Image / Ideogram 4.6 侧重文生图，Krea 2 支持文生图与图生图（多 LoRA 叠加），Anima 支持二次元与 3D 视角，Kandinsky、面部修复与 SeedVR2 用于放大和修复。",
            "The sidebar groups Create and System tools: Moss for general creation and editing, Qwen / Z-Image / Ideogram 4.6 for text-to-image, Krea 2 for text-to-image and img2img with multi-LoRA stacking, Anima for anime and 3D camera views, and Kandinsky, Face Repair and SeedVR2 for upscaling and restoration.");
        A("悬停展开", "Hover to expand");
        A("鼠标移入导航栏即可展开，点击图钉可让它固定常驻",
            "Move the pointer over the sidebar to expand it; click the pin to keep it open");
        A("拖动排序", "Drag to reorder");
        A("长按并拖动同一分组内的工具，把常用的放到顺手的位置",
            "Long-press and drag tools within a group to place frequently used ones where you want");
        A("按需启用", "Enable only what you need");
        A("在「设置 → 导航栏管理」里可以隐藏不常用的工具，保持界面清爽",
            "Hide rarely used tools in Settings → Navigation to keep the sidebar clean");
        A("选好工作流后，在中间填写提示词、选择模型与尺寸，点击「生成」提交。可以连续提交多个任务，右侧队列悬浮条会显示排队顺序与实时进度，支持暂停、取消或重试。",
            "Pick a workflow, enter a prompt, choose a model and size, then click Generate. Submit multiple jobs in a row; the floating queue on the right shows order and progress, and supports pause, cancel and retry.");
        A("参数快照", "Settings snapshot");
        A("每个任务都会保留提交时的参数，之后再改参数不会影响队列里的任务",
            "Every job keeps the settings used when submitted, so later edits do not affect queued jobs");
        A("队列控制", "Queue controls");
        A("展开右侧队列条查看详情、取消或重试，运行完成后结果自动进入图库",
            "Expand the queue rail to inspect, cancel or retry; finished results go straight to the Gallery");
        A("种子递增", "Seed increments");
        A("连续生成时会自动递增种子，方便一次比较多个结果",
            "Seeds increment automatically for consecutive runs, making it easy to compare results");
        A("所有生成结果都会自动保存到「图库」。点击图片查看提示词、参数与文件信息；右键图片选择「在小窗中查看」，即可打开独立小窗，滚轮缩放、按住左键拖动画面。",
            "Every result is saved to the Gallery. Click an image for its prompt, settings and file info; right-click and choose Open in floating window to zoom with the wheel and drag with the left button.");
        A("多目录与筛选", "Folders and filters");
        A("可添加多个图库目录，支持关键词搜索、色块筛选和图片尺寸调节",
            "Add multiple gallery folders, search by keyword, filter by color and adjust image size");
        A("独立小窗", "Floating preview");
        A("右键图片 →「在小窗中查看」，双击小窗即可复位缩放与位置",
            "Right-click an image → Open in floating window; double-click to reset zoom and position");
        A("回收站", "Recycle bin");
        A("删除的作品会进入「设置 → 回收站」，最长保留 30 天，可随时还原",
            "Deleted works go to Settings → Recycle bin for up to 30 days and can be restored anytime");
        A("「图像对比」可并排或拖动分割线比较两张图片；图库右上角的幻灯片按钮可以全屏轮播作品，图片之间使用溶解、淡入淡出等纯图片转场，随机播放时操作条会自动隐去。",
            "Compare shows two images side by side or with a draggable divider. The slideshow button at the top-right of the Gallery plays works fullscreen with image-only dissolves and fades, hiding the controls during random playback.");
        A("分割对比", "Split compare");
        A("左右拖动分割线查看细节，支持双侧上传或从历史记录中选择图片",
            "Drag the divider to inspect details; upload on either side or pick images from history");
        A("幻灯片", "Slideshow");
        A("空格暂停、方向键切换，图片以溶解与淡入淡出平滑过渡",
            "Space pauses, arrow keys switch, with smooth dissolve and fade transitions between images");
        A("全屏查看", "Fullscreen viewer");
        A("图库大图支持滚轮缩放与按住拖动，双击复位",
            "In the Gallery viewer, zoom with the wheel, drag to pan and double-click to reset");
        A("模型下载与外观", "Model downloads and appearance");
        A("补齐模型 + 个性化设置", "Get models and personalize the app");
        A("在「设置 → 模型」按工作流下载所需的基础模型与 LoRA，下载后放入「模型目录」对应的子文件夹；在「设置 → 通用」可以切换深浅主题、中英文语言、资源监视与图库展开方式。",
            "Download base models and LoRAs per workflow in Settings → Models, then place them in the matching subfolders of your Model folder. In Settings → General you can switch themes, language, resource monitor and gallery folder behavior.");
        A("模型下载", "Model downloads");
        A("同一组里任选一个版本即可，不必全部下载；带「推荐」标签的优先",
            "Pick just one version per group; options marked Recommended are the best place to start");
        A("下载来源", "Download sources");
        A("提供 ModelScope、HuggingFace 镜像与原站链接，点击后用浏览器打开",
            "ModelScope, HuggingFace mirror and official links open in your browser");
        A("主题与语言", "Theme and language");
        A("支持跟随系统、深色纯灰与浅色奶白，中英文可即时切换",
            "Follow system, dark gray or warm ivory themes, with instant Chinese / English switching");
        A("打开模型下载", "Open model downloads");
        A("设置", "Settings");
        A("通用", "General");
        A("后端", "Backend");
        A("模型", "Models");
        A("使用内置演示后端", "Use built-in demo backend");
        A("浏览…", "Browse…");
        A("应用自动启动", "App auto-start");
        A("手动启动", "Manual start");
        A("后端已就绪", "Backend ready");
        A("深色", "Dark");
        A("浅色", "Light");
        A("跟随系统", "System");
        A("简体中文", "简体中文");
        A("修改即时生效，并自动记住选择", "Changes apply instantly and are remembered");
        A("推荐", "Recommended");
        A("获取", "Get");
        A("主模型", "Main model");
        A("文本编码器", "Text encoder");
        A("必要 LoRA", "Required LoRA");
        A("拖动对比 · 自动轮播 · 溶解 / 淡入淡出转场", "Drag compare · autoplay · dissolve / fade transitions");
        A("ComfyUI 目录（含 main.py）", "ComfyUI folder (with main.py)");
        A("模型目录（models）", "Model folder (models)");

        // ===== 图像对比 =====
        A("并排", "Side by side");
        A("分割线", "Divider");
        A("并排对比", "Side-by-side");
        A("分割线对比", "Split compare");
        A("交换", "Swap");
        A("交换两张图", "Swap the two images");
        A("交换左右两张图", "Swap left and right images");
        A("清空", "Clear");
        A("清空对比", "Clear comparison");
        A("清空所有图片", "Clear all images");
        A("上传图片", "Upload");
        A("上传图片到右侧", "Upload image to the right");
        A("上传图片到左侧", "Upload image to the left");
        A("从历史选择", "Pick from history");
        A("从历史选择到右侧", "Pick from history for the right side");
        A("从历史选择到左侧", "Pick from history for the left side");
        A("从本次会话的生成历史中选择一张图片填入右侧", "Pick an image from this session to fill the right side");
        A("从本次会话的生成历史中选择一张图片填入左侧", "Pick an image from this session to fill the left side");
        A("选择一张图片填入右侧", "Choose an image for the right side");
        A("选择一张图片填入左侧", "Choose an image for the left side");
        A("点击选择、拖入或 Ctrl+V 粘贴", "Click to choose, drop a file, or press Ctrl+V");
        A("缩放比例", "Zoom");
        A("放大", "Zoom in");
        A("缩小", "Zoom out");
        A("适应", "Fit");
        A("原始大小", "Actual size");
        A("按原始像素 1:1 显示", "Show at 1:1 original pixels");
        A("缩放至完整显示（双击画面也可适应）", "Fit to view (double-click also fits)");
        A("移除图 A", "Remove image A");
        A("移除图 A，可重新上传", "Remove image A to upload another");
        A("移除图 B", "Remove image B");
        A("移除图 B，可重新上传", "Remove image B to upload another");
        A("移动鼠标即可实时移动对比条", "Move the pointer to move the divider live");
        A("移动鼠标即可移动对比条；长按拖动平移、滚轮缩放、双击适应；左右两侧都可上传、从历史选择或拖入图片，支持 Ctrl+V 粘贴",
            "Move the pointer to move the divider; drag to pan, wheel to zoom, double-click to fit. Both sides accept uploads, history picks, drops and Ctrl+V.");
        A("左右并排对比两张图", "Compare two images side by side");

        // ===== 图库文件夹管理 =====
        A("本地文件夹", "Local folders");
        A("内置", "Built-in");
        A("添加文件夹", "Add folder");
        A("移除文件夹", "Remove folder");
        A("从图库来源中移除（不删除磁盘文件）", "Remove from gallery sources (does not delete files)");
        A("新添加的文件夹会立即成为当前图库来源", "A newly added folder becomes the active gallery source");
        A("添加或移除本地图片文件夹；移除只会从图库来源里删掉，不会删除磁盘上的任何文件。",
            "Add or remove local image folders. Removing only drops the source from the gallery; files on disk are never deleted.");

        // ===== 历史 / 队列 =====
        A("本次会话历史", "Session history");
        A("仅记录本次运行 · 退出后自动清空，图库中的本地文件始终保留",
            "Only this run is recorded · cleared on exit; gallery files are always kept");
        A("本次会话还没有生成记录", "No generations in this session yet");
        A("生成一张作品后，这里会留下记录", "Generated images will appear here");
        A("前往图库 →", "Go to gallery →");
        A("想保存的作品都在图库里", "Saved works are in the gallery");
        A("查看大图", "View larger");
        A("双击查看大图", "Double-click to view larger");
        A("移除记录", "Remove entry");
        A("从会话历史移除（不删文件）", "Remove from session history (keeps file)");
        A("仅清空本次会话记录，不删除图库文件", "Clear session history only; gallery files are kept");
        A("任务队列", "Task queue");
        A("队列是空的", "The queue is empty");
        A("点击生成后，任务会按顺序显示在这里", "Jobs appear here in order after you click Generate");
        A("当前筛选无结果", "No results for this filter");
        A("当前筛选下没有任务", "No jobs match this filter");
        A("全部", "All");
        A("已完成", "Completed");
        A("失败", "Failed");
        A("清理已结束", "Clear finished");
        A("清理已结束任务", "Clear finished jobs");
        A("移除已完成 / 失败 / 已取消的任务", "Remove completed / failed / cancelled jobs");
        A("等待中的任务直接取消；生成中的任务会请求后端中断采样", "Queued jobs are cancelled; running jobs ask the backend to interrupt sampling");
        A("切换队列排序", "Change queue sorting");

        // ===== 资源监视 / 小窗 / 查看器 / 历史选择 =====
        A("资源监视", "Resource monitor");
        A("资源监视悬浮球", "Resource monitor ball");
        A("实时", "Live");
        A("显存", "VRAM");
        A("内存", "RAM");
        A("显存清理", "VRAM cleanup");
        A("卸载模型", "Unload models");
        A("释放显存与内存", "Free VRAM and RAM");
        A("安全释放 · 不中断生成", "Safe cleanup · does not interrupt generation");
        A("收起为悬浮球", "Collapse to ball");
        A("收起资源监视", "Collapse resource monitor");
        A("正在请求 ComfyUI 释放…", "Asking ComfyUI to free memory…");
        A("通知 ComfyUI 卸载模型并清理显存与内存缓存", "Ask ComfyUI to unload models and clear VRAM / RAM caches");
        A("通知 ComfyUI 卸载已加载的模型并释放显存缓存", "Ask ComfyUI to unload loaded models and free VRAM cache");
        A("小窗查看", "Floating preview");
        A("关闭小窗", "Close floating window");
        A("查看图片", "View image");
        A("滚轮缩放 · 按住左键拖拽移动 · 双击还原 · Esc 关闭", "Wheel to zoom · drag to pan · double-click to reset · Esc to close");
        A("从生成历史选择图片", "Pick from generation history");
        A("还没有可用的生成历史", "No generation history yet");
        A("尚未选择图片", "No image selected");
        A("生成一张作品后，就能在这里直接选用", "Generate a work to pick it here");
        A("使用此图", "Use this image");
        A("选择一张本次会话的历史作品，填入图像对比对应的一侧",
            "Choose a work from this session to fill the selected side of Compare");
        A("跳过动画", "Skip intro");
        A("直接进入首页（Esc）", "Go straight to Home (Esc)");
        A("羊仔本地 AI 创作台 · 让每一笔灵感成形", "Local AI creation studio · where every idea takes shape");
        A("本地创作台 · 让每一笔灵感成形", "Local AI studio · where every idea takes shape");

        // ===== 幻灯片控制 =====
        A("空格 暂停 · ← → 切换 · Esc 退出", "Space pause · ← → switch · Esc exit");
        A("切换播放速度", "Change slideshow speed");
        A("秒 / 张", "s / slide");
        A("{0} 秒 / 张", "{0} s / slide");
        A("随机播放", "Shuffle");
        A("随机顺序播放（R）", "Play in random order (R)");
        A("循环播放", "Loop");
        A("循环", "Loop");
        A("循环播放（L）", "Loop playback (L)");
        A("上一张", "Previous");
        A("下一张", "Next");
        A("上一张（←）", "Previous (←)");
        A("下一张（→）", "Next (→)");
        A("暂停（空格）", "Pause (Space)");
        A("继续播放（空格）", "Resume (Space)");
        A("暂停或继续", "Play or pause");
        A("退出幻灯片", "Exit slideshow");
        A("退出全屏播放（Esc）", "Exit fullscreen (Esc)");
        A("正在播放", "Now playing");
        A("自动轮播", "Auto play");
        A("已暂停", "Paused");
        A("每张停留", "Hold per slide");
        A("无法加载这张图片：{0}", "Unable to load this image: {0}");
        A("幻灯片播放 · {0}", "Slideshow · {0}");
        A("保存目录", "Save folder");
        A("添加标签...", "Add tag…");
        A("应用图库", "App gallery");
        A("{0} 加载失败：{1}", "{0} failed to load: {1}");
        A("插件不可用", "Plugin unavailable");
        A("插件清单已丢失，请检查 plugins 目录。", "Plugin manifest is missing; check the plugins folder.");
        A("移除图库文件夹", "Remove gallery folder");
        A("没有可播放的图片", "No playable images");
        A("提示词与参数", "Prompt & settings");
        A("结果预览", "Preview");
        A("生成", "Generate");
        A("生成中", "Generating");
        A("用于搜索与分类 · 回车添加", "Used for search and sorting · Enter to add");
        A("截图", "Screenshot");
        A("自由截图", "Free capture");
        A("队列", "Queue");
        A("空闲", "Idle");
        A("等待", "Waiting");
        A("再等 {0}", "+{0} waiting");
        A("{0} 个等待", "{0} waiting");
        A("生成队列", "Queue");
        A("{0:F1} 秒", "{0:F1} s");
        A("耗时", "took");
        A("无提示词", "No prompt");
        A("本地图片", "Local image");
        A("生成作品", "Generated");
        A("文生图", "Text to Image");
        A("图生图", "Image to Image");
        A("图像放大", "Upscale");
        A("图像编辑", "Image editing");
        A("动漫转真人", "Anime to Real");
        A("人像修复", "Face repair");
        A("面部修复", "Face repair");

        // ===== 模型下载与插件说明 =====
        A("{0}/{1} 已就绪", "{0}/{1} ready");
        A("任选 1 个", "Pick 1");
        A("必需", "Required");
        A("下面的多个版本只需要下载其中一个，不要全部下载", "Only one of the versions below is needed — do not download all of them");
        A("该组件必须安装，点击下方链接下载", "This component is required; click a link below to download");
        A("已就绪", "Ready");
        A("未安装", "Not installed");
        A("已检测到：{0}", "Detected: {0}");
        A("该组件尚未安装，任选下面一个版本下载到对应子目录即可", "Not installed yet; download one version below into the matching subfolder");
        A("已安装", "Installed");
        A("未下载", "Not downloaded");
        A("在当前设置的 models 目录中检测到该模型文件", "Detected in the configured models folder");
        A("当前设置的 models 目录中未检测到该版本，可点击下方按钮打开下载页", "Not found in the configured models folder; use a link below to open the download page");
        A("已在浏览器打开：{0}", "Opened in browser: {0}");
        A("无法打开链接：{0}", "Could not open link: {0}");
        A("已复制「{0}」的 {1} 条下载链接", "Copied {1} download links for “{0}”");
        A("复制失败，请检查剪贴板是否被其它程序占用", "Copy failed; the clipboard may be in use by another app");
        A("已按当前模型目录重新检测安装状态。", "Installation status rechecked for the current models folder.");
        A("Anima Turbo v1.2 · 动漫插画文生图 / 图生图（8 步蒸馏）", "Anima Turbo v1.2 · Anime illustration text-to-image / image-to-image (8-step distilled)");
        A("Ideogram 4.6 · 开放权重文生图与图像编辑（Magic Prompt / Snapback）", "Ideogram 4.6 · Open-weights text-to-image and image editing (Magic Prompt / Snapback)");
        A("涂抹面部区域 · 重绘五官与皮肤细节（支持任意扩散模型，默认推荐 Z-Image Turbo）", "Mask the face area · redraw facial features and skin detail (works with any diffusion model; Z-Image Turbo recommended)");
        A("Moss Image SFT · 图像生成工作流（文生图 / 图生图 / 动漫转真人 / 深度与边缘控制）", "Moss Image SFT · Image generation workflows (text-to-image / image-to-image / anime-to-real / depth & edge control)");
        A("Qwen Image 2.1 Turbo · 生图 / 图像编辑 / 扩图 / 元素移除 / 局部重绘", "Qwen Image 2.1 Turbo · Generation / image editing / outpaint / object removal / inpaint");
        A("SeedVR2 放大", "SeedVR2 Upscale");
        A("SeedVR2 · 字节 Seed 一步式扩散图像修复与超分辨率放大（3B / 7B）", "SeedVR2 · ByteDance Seed one-step diffusion restoration and super-resolution upscaling (3B / 7B)");
        A("Kandinsky ImageSR 2.0 · AI 超分辨率无损放大", "Kandinsky ImageSR 2.0 · AI lossless super-resolution upscaling");
        A("Z-Image Turbo · 文生图 / 图生图 / 边缘控制生图", "Z-Image Turbo · Text-to-image / image-to-image / edge-controlled generation");

        A("Anima Turbo v1.2（动漫插画 · 文生图 / 图生图）", "Anima Turbo v1.2 (Anime illustration · Text to Image / Image to Image)");
        A("主模型、文本编码器各「任选 1 个版本」即可，再配 VAE 就能使用；官方原版为 BF16，低显存可选 GGUF。推荐 8 步 · CFG 1.0 · euler · simple。",
            "Pick one version each of the main model and text encoder, plus a VAE. Official builds are BF16; choose GGUF for low VRAM. Recommended: 8 steps · CFG 1.0 · euler · simple.");
        A("主模型", "Main model");
        A("任选 1 个版本；推荐 v1.2 原版 BF16，低显存可选 GGUF（需 ComfyUI-GGUF）", "Pick one version; v1.2 original BF16 recommended, GGUF for low VRAM (requires ComfyUI-GGUF)");
        A("v1.2 原版 BF16", "v1.2 Original BF16");
        A("官方主推 · 4.18 GB", "Official pick · 4.18 GB");
        A("ModelScope 官方", "ModelScope (official)");
        A("ModelScope 镜像（推荐）", "ModelScope mirror (recommended)");
        A("ModelScope 仓库", "ModelScope repository");
        A("HF 镜像（推荐）", "HF mirror (recommended)");
        A("HF 社区仓库", "HF community repository");
        A("推荐", "Recommended");
        A("低显存", "Low VRAM");
        A("HF 镜像", "HF mirror");
        A("HF 原站", "HF official");
        A("v1.2b 原版 BF16", "v1.2b Original BF16");
        A("官方另一版 · 4.18 GB", "Alternate official build · 4.18 GB");
        A("备选", "Alternative");
        A("GGUF 量化版", "GGUF quantized");
        A("1.38–2.26 GB · 需 ComfyUI-GGUF，选一个量化档即可", "1.38–2.26 GB · requires ComfyUI-GGUF; pick one quant level");
        A("文本编码器", "Text encoder");
        A("任选 1 个版本；原版 BF16 即可，低显存可选 GGUF（需 ComfyUI-GGUF）", "Pick one version; original BF16 is fine, GGUF for low VRAM (requires ComfyUI-GGUF)");
        A("Qwen3-0.6B 原版 BF16", "Qwen3-0.6B Original BF16");
        A("官方原版 · 1.14 GB", "Official original · 1.14 GB");
        A("Qwen3-0.6B GGUF 量化版", "Qwen3-0.6B GGUF quantized");
        A("378–610 MB · 需 ComfyUI-GGUF，选一个量化档即可", "378–610 MB · requires ComfyUI-GGUF; pick one quant level");
        A("仓库列表", "Repository list");
        A("必需组件，仅 1 个版本", "Required component, single version");
        A("官方原版 · 242 MB", "Official original · 242 MB");
        A("Z-Image Turbo（文生图 / 图生图 / 边缘控制 / 局部修复）", "Z-Image Turbo (Text to Image / Image to Image / Edge Control / Inpaint)");
        A("主模型、文本编码器各「任选 1 个版本」，再配 VAE 即可；当前工作流默认 INT8 + FP8 Mixed，显存有限可选低显存版本。",
            "Pick one version each of the main model and text encoder, plus a VAE. The workflow defaults to INT8 + FP8 Mixed; choose a low-VRAM build if memory is limited.");
        A("任选 1 个版本；推荐 INT8 ConvRot（当前工作流默认），显存充足可选原版 BF16", "Pick one version; INT8 ConvRot recommended (workflow default), BF16 original with ample VRAM");
        A("BF16 原版", "BF16 Original");
        A("原版", "Original");
        A("4.30 GB 起", "From 4.30 GB");
        A("GGUF 仓库（unsloth）", "GGUF repository (unsloth)");
        A("任选 1 个版本；推荐 FP8 Mixed（当前工作流默认），省显存可选 FP4 Mixed", "Pick one version; FP8 Mixed recommended (workflow default), FP4 Mixed to save VRAM");
        A("省显存", "Saves VRAM");
        A("必需组件，与图像放大共用同一个 VAE", "Required, shared VAE with upscaling");
        A("Qwen Image 2.1 Turbo（文生图 / 图像编辑 / 扩图 / 重绘 / 移除）", "Qwen Image 2.1 Turbo (Text to Image / Image Editing / Outpaint / Inpaint / Remove)");
        A("主模型、文本编码器各「任选 1 个版本」，再配 VAE 即可；官方原版为 BF16，ComfyUI 推荐使用拆分好的 INT8 / BF16 / W4A8 单文件。",
            "Pick one version each of the main model and text encoder, plus a VAE. Official BF16 is available; ComfyUI recommends the split single-file INT8 / BF16 / W4A8 builds.");
        A("任选 1 个版本；推荐 Turbo INT8（当前工作流默认），显存充足可选 BF16", "Pick one version; Turbo INT8 recommended (workflow default), BF16 with ample VRAM");
        A("Turbo BF16 原版", "Turbo BF16 Original");
        A("按量化等级", "By quant level");
        A("任选 1 个版本；推荐 Qwen3-VL 8B INT8（当前工作流默认），省显存可选 W4A8", "Pick one version; Qwen3-VL 8B INT8 recommended (workflow default), W4A8 to save VRAM");
        A("Qwen3-VL 8B BF16 原版", "Qwen3-VL 8B BF16 Original");
        A("Moss Image（文生图 / 图生图 / 动漫转真人 / 深度与边缘控制）", "Moss Image (Text to Image / Image to Image / Anime to Real / Depth & Edge Control)");
        A("主模型、文本编码器各「任选 1 个版本」，再配 VAE 即可；推荐 SFT INT8 + Qwen3.5 9B INT8，GGUF 版需安装 ComfyUI-GGUF 节点。",
            "Pick one version each of the main model and text encoder, plus a VAE. Recommended: SFT INT8 + Qwen3.5 9B INT8; GGUF builds require the ComfyUI-GGUF node.");
        A("任选 1 个版本；推荐 SFT INT8（当前工作流默认），原版/基础版/GGUF 按需选一个", "Pick one version; SFT INT8 recommended (workflow default), or Original / Base / GGUF as needed");
        A("SFT BF16 原版", "SFT BF16 Original");
        A("INT8 · HF 镜像", "INT8 · HF mirror");
        A("基础版", "Base");
        A("Base BF16 原版", "Base BF16 Original");
        A("BF16 · HF 镜像", "BF16 · HF mirror");
        A("SFT GGUF 仓库", "SFT GGUF repository");
        A("Base GGUF 仓库", "Base GGUF repository");
        A("任选 1 个版本；推荐 Qwen3.5 9B INT8（当前工作流默认），省显存可选 W4A8", "Pick one version; Qwen3.5 9B INT8 recommended (workflow default), W4A8 to save VRAM");
        A("Qwen3.5 9B BF16 原版", "Qwen3.5 9B BF16 Original");
        A("W4A8 · HF 镜像", "W4A8 · HF mirror");
        A("官方原版 · 321 MB", "Official original · 321 MB");
        A("必要 LoRA 下载（MOSS 结构控制 / 4 步加速 · Qwen 扩图 / 重绘 / 移除）", "Required LoRA downloads (MOSS structure control / 4-step acceleration · Qwen Outpaint / Inpaint / Remove)");
        A("MOSS 结构与 4 步加速 LoRA 为对应工作流的必要 / 推荐组件，动漫转真人风格 LoRA 为可选（未安装时工作流会跳过）；Qwen 的扩图、重绘、移除 LoRA 会优先识别本地已有的工作流原版文件，也可下载下面的社区通用版本自动替代；暂无公开直链的原版文件已有会自动识别，未安装功能 LoRA 时工作流仍会运行。下载后放在 loras 目录（子目录也会自动识别）。",
            "MOSS structure and 4-step acceleration LoRAs are required / recommended for their workflows; anime-to-real style LoRAs are optional (workflows skip them when missing). For Qwen Outpaint, Inpaint and Remove, local original workflow files are preferred; otherwise download the community alternatives below. Local copies of originals without public direct links are detected automatically, and workflows still run without optional feature LoRAs. Put files in the loras folder (subfolders are detected too).");
        A("MOSS 深度 / 边缘控制 LoRA", "MOSS Depth / Edge Control LoRA");
        A("深度控制、边缘控制工作流必需；放入 loras 根目录", "Required for Depth Control and Edge Control workflows; place in the loras root");
        A("官方结构控制 LoRA", "Official structure control LoRA");
        A("约 299 MB · 官方原版", "About 299 MB · official original");
        A("MOSS 4 步加速 LoRA", "MOSS 4-step acceleration LoRA");
        A("开启顶部「4 步加速」或动漫转真人加速时使用；放入 loras 根目录", "Used when Enable 4-step acceleration or Anime-to-Real acceleration is on; place in the loras root");
        A("4-step v2.0 原版", "4-step v2.0 Original");
        A("约 1.11 GB · 官方 4 步加速权重", "About 1.11 GB · official 4-step weights");
        A("HF 镜像仓库", "HF mirror repository");
        A("Qwen 扩图 LoRA", "Qwen Outpaint LoRA");
        A("Qwen 扩图模式需要；工作流原版 GH_3750 已有会自动识别，否则下载社区通用版即可自动替代", "Needed for Qwen Outpaint; a local GH_3750 original is detected automatically, otherwise the community build below works as a drop-in replacement");
        A("工作流原版 GH_3750", "Workflow original GH_3750");
        A("工作流内置文件名 · 无公开直链，本地已有会自动识别", "Workflow built-in filename · no public direct link; local copies are detected automatically");
        A("Qwen2.1_扩图_GH_3750.safetensors", "Qwen 2.1 Outpaint GH_3750");
        A("约 152 MB", "About 152 MB");
        A("Qwen 2.1 Outpaint 通用版", "Qwen 2.1 Outpaint (community)");
        A("约 152 MB · 下载后自动替代工作流原版", "About 152 MB · drop-in replacement for the workflow original");
        A("ModelScope 社区版", "ModelScope (community)");
        A("ModelScope 仓库", "ModelScope repository");
        A("Qwen 重绘 / 一致性 LoRA", "Qwen Inpaint / Consistency LoRA");
        A("Qwen 重绘模式需要；工作流原版一致性无偏移已有会自动识别，否则下载社区通用版即可自动替代", "Needed for Qwen Inpaint; a local Consistency No-Offset original is detected automatically, otherwise the community build below works as a drop-in replacement");
        A("工作流原版一致性无偏移", "Workflow original Consistency No-Offset");
        A("Qwen2.1 一致性无偏移_GH_V1.0.safetensors", "Qwen 2.1 Consistency No-Offset GH_V1.0");
        A("Qwen 2.1 Consistency 通用版", "Qwen 2.1 Consistency (community)");
        A("Qwen 万物移除 LoRA", "Qwen Object Remove LoRA");
        A("Qwen 物品移除模式需要；工作流原版 Remove_GH 已有会自动识别，否则下载社区通用版即可自动替代", "Needed for Qwen Object Remove; a local Remove_GH original is detected automatically, otherwise the community build below works as a drop-in replacement");
        A("工作流原版 Remove_GH", "Workflow original Remove_GH");
        A("Qwen2.1_万物移除Remove_GH.safetensors", "Qwen 2.1 Remove GH");
        A("Qwen 2.1 Remove v2 通用版", "Qwen 2.1 Remove v2 (community)");
        A("Kandinsky ImageSR 2.0（图像放大）", "Kandinsky ImageSR 2.0 (Upscaling)");
        A("主模型「任选 1 个版本」即可；推荐 INT8 ConvRot，低显存可选 GGUF。VAE 与 Z-Image 共用 ae.safetensors。", "Pick one main model version; INT8 ConvRot recommended, GGUF for low VRAM. Shares ae.safetensors VAE with Z-Image.");
        A("任选 1 个版本；推荐 INT8 ConvRot（当前工作流默认），低显存可选 GGUF", "Pick one version; INT8 ConvRot recommended (workflow default), GGUF for low VRAM");
        A("4.05 GB · 需 ComfyUI-GGUF", "4.05 GB · requires ComfyUI-GGUF");
        A("GGUF 仓库", "GGUF repository");
        A("BF16 原版（Diffusers 原始权重）", "BF16 Original (Diffusers raw weights)");
        A("7.56 GB · 需自行转换为 ComfyUI 单文件", "7.56 GB · convert to a ComfyUI single file yourself");
        A("SeedVR2（字节 Seed · 图像修复与超分辨率放大）", "SeedVR2 (ByteDance Seed · restoration and super-resolution upscaling)");
        A("主模型「任选 1 个版本」再配共用 VAE 即可：3B 显存更友好、7B 画质更高；INT8 / FP8 / NVFP4 更适合本地显存。主模型放 models/diffusion_models，VAE 放 models/vae。官方一步推理（1 step · CFG 1），支持 1–4× 放大。",
            "Pick one main model version and the shared VAE: 3B is more VRAM-friendly, 7B gives higher quality; INT8 / FP8 / NVFP4 suit local VRAM. Place the main model in models/diffusion_models and the VAE in models/vae. Official one-step inference (1 step · CFG 1), supports 1–4× upscaling.");
        A("任选 1 个版本；推荐 3B INT8 ConvRot（当前工作流默认），显存充足可选 7B", "Pick one version; 3B INT8 ConvRot recommended (workflow default), 7B with ample VRAM");
        A("3.5 GB · 官方 3B 模板默认", "3.5 GB · official 3B template default");
        A("3.4 GB · INT8 异常时可替代", "3.4 GB · fallback if INT8 has issues");
        A("3B FP16 原版", "3B FP16 Original");
        A("6.8 GB · 全精度", "6.8 GB · full precision");
        A("2.0 GB · 体积最小", "2.0 GB · smallest");
        A("3B 早期 INT8", "3B early INT8");
        A("3.5 GB · 早期权重，输出更平滑", "3.5 GB · earlier weights, smoother output");
        A("8.3 GB · 官方 7B 模板默认", "8.3 GB · official 7B template default");
        A("7B 推荐", "7B Recommended");
        A("8.2 GB · 7B 备选", "8.2 GB · 7B alternative");
        A("7B FP16 原版", "7B FP16 Original");
        A("16.5 GB · 全精度", "16.5 GB · full precision");
        A("4.8 GB · 7B 低显存", "4.8 GB · 7B low VRAM");
        A("8.3 GB · 锐化变体，细节更多", "8.3 GB · sharpened variant, more detail");
        A("锐化", "Sharpened");
        A("必需组件，3B / 7B 共用，仅 1 个版本；放 models/vae（别名 ema_vae_fp16.safetensors 为同一文件）", "Required component shared by 3B / 7B, single version; place in models/vae (alias ema_vae_fp16.safetensors is the same file)");
        A("0.5 GB · 所有检查点共用", "0.5 GB · shared by all checkpoints");
        A("Ideogram 4.6（文生图 / 图像编辑 · Magic Prompt）", "Ideogram 4.6 (Text to Image / Image Editing · Magic Prompt)");
        A("主模型、文本编码器各「任选 1 个版本」，再配 Magic Prompt LoRA 与 FLUX.2 VAE 即可。INT8 套装约 20.1 GB，适合 24 GB 显存；BF16 更高精度但更占显存。权重采用 Ideogram 4.6 Non-Commercial 许可（禁止商用）；已提供国内可直连的 ModelScope 镜像，无需登录即可下载。主模型放 diffusion_models，文本编码器放 text_encoders，LoRA 放 loras，VAE 放 vae。",
            "Pick one version each of the main model and text encoder, plus Magic Prompt LoRA and FLUX.2 VAE. The INT8 bundle is about 20.1 GB for 24 GB VRAM; BF16 is more precise but uses more VRAM. The weights use the Ideogram 4.6 Non-Commercial license (commercial use prohibited). A reachable ModelScope mirror is provided in mainland China, no login required. Place the main model in diffusion_models, text encoder in text_encoders, LoRA in loras, VAE in vae.");
        A("9.59 GB · 24 GB 显存推荐", "9.59 GB · recommended for 24 GB VRAM");
        A("任选 1 个版本；推荐 INT8 ConvRot（当前工作流默认），显存充足可选 BF16", "Pick one version; INT8 ConvRot recommended (workflow default), BF16 with ample VRAM");
        A("任选 1 个版本；推荐 Qwen3-VL 8B INT8（当前工作流默认），显存充足可选 BF16", "Pick one version; Qwen3-VL 8B INT8 recommended (workflow default), BF16 with ample VRAM");
        A("HF 原站（需同意许可）", "HF official (license required)");
        A("HF 仓库页面", "HF repository page");
        A("18.6 GB · 高显存 / 高精度", "18.6 GB · high VRAM / high precision");
        A("9.35 GB · 24 GB 显存推荐", "9.35 GB · recommended for 24 GB VRAM");
        A("Comfy-Org 仓库", "Comfy-Org repository");
        A("17.5 GB · 高精度", "17.5 GB · high precision");
        A("开启「Magic Prompt」时必需，仅 1 个版本；放 models/loras，关闭 Magic Prompt 时可跳过", "Required when Magic Prompt is on, single version; place in models/loras, skip when Magic Prompt is off");
        A("必需组件，FLUX.2 VAE，仅 1 个版本；放 models/vae", "Required component, FLUX.2 VAE, single version; place in models/vae");
        A("0.34 GB · 与 Ideogram 4.0 共用", "0.34 GB · shared with Ideogram 4.0");
        A("Comfy-Org Ideogram-4 仓库", "Comfy-Org Ideogram-4 repository");

        // ===== Krea 2 文生图 / 图生图 =====
        A("Krea 2", "Krea 2");
        A("Krea 2 · 文生图 / 图生图（Turbo 8 步 / RAW 52 步 · 多 LoRA）", "Krea 2 · Text to Image / Image to Image (Turbo 8 steps / RAW 52 steps · Multi-LoRA)");
        A("Turbo 8 步 · RAW 52 步", "Turbo 8 steps · RAW 52 steps");
        A("参考图", "Reference image");
        A("选择一张参考图开始图生图", "Choose a reference image to start img2img");
        A("重绘幅度（Denoise）", "Denoise strength");
        A("越低越接近参考图，越高越自由；建议 0.45–0.75", "Lower stays closer to the reference, higher is more creative; 0.45–0.75 recommended");
        A("分块 VAE（省显存）", "Tiled VAE (saves VRAM)");
        A("编 / 解码改用 VAEEncodeTiled / VAEDecodeTiled 分块执行，降低大尺寸输出的显存峰值；不放大画面，输出尺寸仍为上方所选尺寸", "Encodes / decodes with VAEEncodeTiled / VAEDecodeTiled to lower peak VRAM on large outputs; does not upscale and keeps the size chosen above");
        A("可叠加任意多个 LoRA；Krea 2 官方风格 LoRA 会自动追加触发词", "Stack any number of LoRAs; official Krea 2 style LoRAs append their trigger words automatically");
        A("上传参考图并输入提示词后点击生成", "Upload a reference image, enter a prompt and click Generate");
        A("编辑 Krea 2 图生图提示词", "Edit Krea 2 img2img prompt");
        A("请先选择一张参考图", "Please choose a reference image first");
        A("请选择 LoRA 模型，或点击右侧 × 移除空白条目", "Select a LoRA model, or click × on the right to remove the empty entry");
        A("当前 ComfyUI 缺少 LoraLoaderModelOnly 节点，请更新 ComfyUI 后再使用 LoRA", "This ComfyUI is missing the LoraLoaderModelOnly node; update ComfyUI before using LoRA");
        A("未找到 LoRA 模型：{0}，请放入 models\\loras 后重新选择", "LoRA model not found: {0}. Put it in models\\loras and select it again");
        A("文生图完成 · {0}s", "Text to Image completed · {0}s");
        A("文生图失败：{0}", "Text to Image failed: {0}");
        A("图生图完成 · {0}s", "Image to Image completed · {0}s");
        A("图生图失败：{0}", "Image to Image failed: {0}");
        A("文生图 · {0} × {1} · {2}", "Text to Image · {0} × {1} · {2}");
        A("图生图 · {0} × {1} · {2}", "Image to Image · {0} × {1} · {2}");
        A("根据所选主模型自动识别 Turbo（8 步 · CFG 1.0）或 RAW（52 步 · CFG 3.5）", "Automatically detects Turbo (8 steps · CFG 1.0) or RAW (52 steps · CFG 3.5) from the selected main model");
        A("RAW 原版单边超过 1024 px 可能降低细节，建议切换到 Turbo 或降低分辨率", "RAW originals above 1024 px per side may lose detail; switch to Turbo or lower the resolution");
        A("采样参数", "Sampling");
        A("步数（Steps）", "Steps");
        A("引导系数（CFG）", "CFG");
        A("风格 LoRA（可选）", "Style LoRA (optional)");
        A("不使用风格 LoRA", "No style LoRA");
        A("LoRA 强度", "LoRA strength");
        A("分块 VAE 解码（省显存）", "Tiled VAE decode (saves VRAM)");
        A("解码改用 VAEDecodeTiled 分块执行，降低大尺寸输出的显存峰值；不放大画面，输出尺寸仍为上方所选尺寸", "Decodes with VAEDecodeTiled in tiles to lower peak VRAM on large outputs; does not upscale and keeps the size chosen above");
        A("负面提示词", "Negative prompt");
        A("Turbo 推荐 CFG 1.0（负面词不参与引导，建议留空）；RAW 推荐 CFG 3.5，可按需填写负面词。", "Turbo uses CFG 1.0 (negative prompt is ignored; leave empty); RAW uses CFG 3.5 and accepts a negative prompt.");
        A("在大窗口中编辑提示词", "Edit prompt in a large window");
        A("在大窗口中编辑负面提示词", "Edit negative prompt in a large window");
        A("UNet 模型", "UNet model");
        A("文本编码器（CLIP）", "Text encoder (CLIP)");
        A("VAE 模型", "VAE model");
        A("请先输入提示词", "Please enter a prompt first");
        A("请先选择{0}", "Please select {0}");
        A("Krea 2 模型：主模型放 diffusion_models，Qwen3-VL 文本编码器放 text_encoders，Qwen-Image VAE 放 vae；默认 Turbo INT8 ConvRot + Qwen3-VL 4B FP8 + Qwen-Image VAE", "Krea 2 models: main model in diffusion_models, Qwen3-VL text encoder in text_encoders, Qwen-Image VAE in vae; defaults are Turbo INT8 ConvRot + Qwen3-VL 4B FP8 + Qwen-Image VAE");
        A("可选：官方 9 种风格 LoRA（暗黑水墨 / 点阵 / 水彩 / 复古动漫 等），选中后自动追加触发词", "Optional: 9 official style LoRAs (Darkbrush / Dot Matrix / Watercolor / Retro Anime, etc.); selecting one appends its trigger word automatically");
        A("未检测到本地 LoRA：可前往「设置 → 模型下载 → Krea 2」获取官方风格 LoRA", "No local LoRAs found: go to Settings → Model downloads → Krea 2 to get the official style LoRAs");
        A("将应用所选 LoRA · 强度 {0}", "Applies the selected LoRA · strength {0}");
        A("将应用所选 LoRA，不额外追加触发词", "Applies the selected LoRA without appending a trigger word");
        A("未登记的风格不自动追加触发词", "No automatic trigger word for unregistered styles");
        A("提示：RAW 原版单边超过 1024 px 可能降低细节，Turbo 支持 1024–2048 px", "Tip: RAW originals above 1024 px per side may lose detail; Turbo supports 1024–2048 px");
        A("已读取 {0} 个本地模型（其中 Krea 2 主模型 {1} 个） · {2} 个 LoRA", "{0} local models detected ({1} Krea 2 main models) · {2} LoRAs");
        A("未设置模型目录，使用默认 Krea 2 模型文件名", "No models folder configured; using default Krea 2 model filenames");
        A("模型目录中未找到模型，使用默认 Krea 2 模型文件名", "No models found in the models folder; using default Krea 2 model filenames");
        A("Krea 2 生成结果", "Krea 2 result");
        A("编辑 Krea 2 提示词", "Edit Krea 2 prompt");
        A("小羊正在等待你的灵感", "The sheep is waiting for your idea");
        A("输入提示词，选择 Krea 2 模型后点击生成", "Enter a prompt, pick a Krea 2 model and click Generate");
        A("正在生成", "Generating");
        A("应用提示词", "Apply prompt");
        A("应用负面提示词", "Apply negative prompt");
        A("编辑负面提示词", "Edit negative prompt");
        A("编辑提示词", "Edit prompt");
        A("不自动追加触发词", "No automatic trigger word");

        // ===== Krea 2 模型下载 =====
        A("Krea 2（文生图 / 图生图 · Turbo / RAW · 多 LoRA）", "Krea 2 (Text to Image / Image to Image · Turbo / RAW · Multi-LoRA)");
        A("主模型、文本编码器各「任选 1 个版本」，再配 Qwen-Image VAE 即可；支持文生图与图生图（参考图重绘）。Turbo 推荐 8 步 · CFG 1.0（单边 1024–2048 px），RAW 原版推荐 52 步 · CFG 3.5（单边 ≤ 1024 px）。主模型放 diffusion_models，文本编码器放 text_encoders，VAE 放 vae，LoRA 放 loras（可叠加多个，官方风格 LoRA 会自动追加触发词）。INT8 Turbo 套装约 17.7 GB，社区 INT8 ConvRot Compact+ 约 8.9 GB。",
            "Pick one version each of the main model and text encoder, plus Qwen-Image VAE. Supports text-to-image and img2img (reference redraw). Turbo: 8 steps · CFG 1.0 (1024–2048 px per side). RAW: 52 steps · CFG 3.5 (≤ 1024 px per side). Place the main model in diffusion_models, text encoder in text_encoders, VAE in vae, and LoRAs in loras (stack multiple; official style LoRAs append trigger words automatically). The INT8 Turbo set is about 17.7 GB; community INT8 ConvRot Compact+ is about 8.9 GB.");
        A("Turbo INT8 ConvRot Compact+（约 9 GB）", "Turbo INT8 ConvRot Compact+ (~9 GB)");
        A("8.90 GB · 社区 INT8 / ConvRot 混合量化，画质接近 BF16，需较新的 ComfyUI（comfy-kitchen）",
            "8.90 GB · community mixed INT8 / ConvRot quantization, near-BF16 quality; requires a recent ComfyUI (comfy-kitchen)");
        A("约 9GB 低显存", "~9GB low VRAM");
        A("任选 1 个版本；推荐 Turbo INT8 ConvRot（当前工作流默认，12.57 GB），显存有限可选约 9 GB 的 INT8 ConvRot Compact+ 或 NVFP4，需要非蒸馏原版或高精度可选 RAW / BF16",
            "Pick one version; Turbo INT8 ConvRot is the default (12.57 GB). For limited VRAM choose the ~9 GB INT8 ConvRot Compact+ or NVFP4; for the undistilled original or high precision choose RAW / BF16");
        A("Krea 2（文生图 · Turbo / RAW · 风格 LoRA）", "Krea 2 (Text to Image · Turbo / RAW · Style LoRA)");
        A("任选 1 个版本；推荐 Turbo INT8 ConvRot（当前工作流默认，12.57 GB），显存有限可选 NVFP4，需要非蒸馏原版或高精度可选 RAW / BF16",
            "Pick one version; Turbo INT8 ConvRot recommended (workflow default, 12.57 GB), NVFP4 for limited VRAM, or RAW / BF16 for original non-distilled or high precision");
        A("Turbo INT8 ConvRot", "Turbo INT8 ConvRot");
        A("12.57 GB · Turbo 默认，8 步 · CFG 1.0", "12.57 GB · Turbo default, 8 steps · CFG 1.0");
        A("Turbo 推荐", "Turbo Recommended");
        A("Turbo NVFP4", "Turbo NVFP4");
        A("7.15 GB · 体积最小，适合显存有限", "7.15 GB · smallest, for limited VRAM");
        A("Turbo FP8 Scaled", "Turbo FP8 Scaled");
        A("12.24 GB · Turbo 备选", "12.24 GB · Turbo alternative");
        A("Turbo BF16 原版", "Turbo BF16 Original");
        A("24.48 GB · Turbo 全精度原版", "24.48 GB · Turbo full-precision original");
        A("RAW FP8 Scaled", "RAW FP8 Scaled");
        A("12.24 GB · RAW 默认，52 步 · CFG 3.5", "12.24 GB · RAW default, 52 steps · CFG 3.5");
        A("RAW 推荐", "RAW Recommended");
        A("RAW INT8 ConvRot", "RAW INT8 ConvRot");
        A("12.57 GB · RAW 备选", "12.57 GB · RAW alternative");
        A("RAW BF16 原版", "RAW BF16 Original");
        A("24.48 GB · RAW 全精度原版", "24.48 GB · RAW full-precision original");
        A("任选 1 个版本；推荐 Qwen3-VL 4B FP8 Scaled（当前工作流默认），显存有限可选 INT8 ConvRot，显存充足可选 BF16",
            "Pick one version; Qwen3-VL 4B FP8 Scaled recommended (workflow default), INT8 ConvRot for limited VRAM, BF16 with ample VRAM");
        A("Qwen3-VL 4B FP8 Scaled", "Qwen3-VL 4B FP8 Scaled");
        A("4.88 GB · 当前工作流默认", "4.88 GB · workflow default");
        A("Qwen3-VL 4B INT8 ConvRot", "Qwen3-VL 4B INT8 ConvRot");
        A("4.52 GB · 省显存", "4.52 GB · saves VRAM");
        A("Qwen3-VL 4B BF16 原版", "Qwen3-VL 4B BF16 Original");
        A("8.27 GB · 高精度", "8.27 GB · high precision");
        A("必需组件，Qwen-Image VAE，仅 1 个版本；放 models/vae（可与 Qwen / MOSS 工作流共用）", "Required component, Qwen-Image VAE, single version; place in models/vae (shared with Qwen / MOSS workflows)");
        A("Qwen Image VAE", "Qwen Image VAE");
        A("0.24 GB · 242 MB，Krea 2 / Qwen 系列共用", "0.24 GB · 242 MB, shared by Krea 2 / Qwen series");
        A("风格 LoRA（可选）", "Style LoRA (optional)");
        A("官方 9 种风格 LoRA，按需任选、不限数量；放 models/loras。选中后工作流自动追加触发词，推荐强度 1.0", "9 official style LoRAs; pick any number as needed and place them in models/loras. The trigger word is appended automatically; recommended strength 1.0");
        A("官方", "Official");
        A("Darkbrush 墨色水墨", "Darkbrush");
        A("Dot Matrix 单色点阵", "Dot Matrix");
        A("Kids Drawing 童趣手绘", "Kids Drawing");
        A("Neon Drip 霓虹抽象", "Neon Drip");
        A("Rainy Window 雨窗氛围", "Rainy Window");
        A("Retro Anime 紫色复古动漫", "Retro Anime");
        A("Soft Watercolor 艺术水彩", "Soft Watercolor");
        A("Sunset Blur 日落动感模糊", "Sunset Blur");
        A("Vintage Tarot 复古塔罗", "Vintage Tarot");
        A("0.44 GB · 触发词 monochrome ink wash style", "0.44 GB · trigger: monochrome ink wash style");
        A("0.44 GB · 触发词 monochrome stippling style", "0.44 GB · trigger: monochrome stippling style");
        A("0.44 GB · 触发词 naive expressive sketch style", "0.44 GB · trigger: naive expressive sketch style");
        A("0.44 GB · 触发词 textured abstract style", "0.44 GB · trigger: textured abstract style");
        A("0.44 GB · 触发词 rainy window style", "0.44 GB · trigger: rainy window style");
        A("0.44 GB · 触发词 purple retro anime style", "0.44 GB · trigger: purple retro anime style");
        A("0.44 GB · 触发词 art deco watercolor style", "0.44 GB · trigger: art deco watercolor style");
        A("0.44 GB · 触发词 ethereal motion blur style", "0.44 GB · trigger: ethereal motion blur style");
        A("0.44 GB · 触发词 vintage tarot style", "0.44 GB · trigger: vintage tarot style");
        A("HF 镜像仓库", "HF mirror repository");

        return d;
    }
}