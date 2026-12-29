// ============================================================================
//  Lambee Art · 羊仔本地 AI 创作台
//  Copyright (c) 2026 Cooku Black (https://github.com/CookuBlack). All rights reserved.
//  Licensed under the Lambee Art Source-Available License 1.0 — output commercial use allowed; software resale prohibited.
//  Author fingerprint: LA-52FF-8C5E-0C11  ·  CookuBlack  ·  Lambee Art
// ============================================================================
using SheepComfy.Core.Plugins;

namespace SheepComfy.Plugin.Moss.Services;

/// <summary>各生图页面共享的保存目录设置（与主外壳设置同步，静默持久化）。</summary>
public static class ImageSaveSettings
{
    /// <summary>用户选择的保存文件夹；空字符串表示使用内置图库。</summary>
    public static string GetFolder(IPluginContext context) =>
        context.Settings.Current.ImageSaveFolder ?? string.Empty;

    /// <summary>设置保存文件夹并立即静默保存；传入内置图库路径或空值时恢复默认。</summary>
    public static void SetFolder(IPluginContext context, string? folder)
    {
        var raw = folder ?? string.Empty;
        string value;
        try
        {
            var defaultDir = Path.GetFullPath(Path.Combine(context.Settings.DataRoot, "Gallery"));
            if (string.IsNullOrWhiteSpace(raw)
                || (Path.IsPathRooted(raw)
                    && string.Equals(Path.TrimEndingDirectorySeparator(Path.GetFullPath(raw)),
                        Path.TrimEndingDirectorySeparator(defaultDir),
                        StringComparison.OrdinalIgnoreCase)))
                value = string.Empty;
            else
                value = raw.Trim();
        }
        catch
        {
            value = raw.Trim();
        }

        if (string.Equals(context.Settings.Current.ImageSaveFolder, value, StringComparison.Ordinal)) return;
        context.Settings.Current.ImageSaveFolder = value;
        context.Settings.SaveQuiet();
    }

    /// <summary>实际保存目录的绝对路径（用于文件夹选择框与「打开文件夹」）。</summary>
    public static string ResolveFolder(IPluginContext context)
    {
        var raw = GetFolder(context);
        return !string.IsNullOrWhiteSpace(raw)
            ? raw
            : Path.Combine(context.Settings.DataRoot, "Gallery");
    }

    /// <summary>软件内置的默认保存目录：WorkData/Gallery。</summary>
    public static string GetDefaultFolder(IPluginContext context) =>
        Path.GetFullPath(Path.Combine(context.Settings.DataRoot, "Gallery"));

    /// <summary>
    /// 图库中已经配置过的目录（当前图库来源 + 额外添加的图库文件夹 + 当前保存目录），
    /// 供插件保存目录菜单直接复用，避免用户重复选择同一个文件夹。
    /// </summary>
    public static IReadOnlyList<string> GetReusableGalleryFolders(IPluginContext context)
    {
        var settings = context.Settings.Current;
        var result = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        void TryAdd(string? raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return;
            string full;
            try { full = Path.TrimEndingDirectorySeparator(Path.GetFullPath(raw.Trim())); }
            catch { return; }
            if (seen.Add(full)) result.Add(full);
        }

        try { seen.Add(Path.TrimEndingDirectorySeparator(GetDefaultFolder(context))); } catch { }
        TryAdd(settings.GallerySourcePath);
        foreach (var folder in settings.GalleryFolders ?? new List<string>()) TryAdd(folder);
        TryAdd(settings.ImageSaveFolder);
        return result;
    }
}
