// ============================================================================
//  Lambee Art · 羊仔本地 AI 创作台
//  Copyright (c) 2026 Cooku Black (https://github.com/CookuBlack). All rights reserved.
//  Licensed under the Lambee Art Source-Available License 1.0 — output commercial use allowed; software resale prohibited.
//  Author fingerprint: LA-99F7-C12A-1405  ·  CookuBlack  ·  Lambee Art
// ============================================================================
using System.Windows.Media;

namespace SheepComfy.App.Services;

/// <summary>
/// 导航栏 / 首页使用的专属线性图标（24×24 视口）。统一由一套圆角描边几何构成，
/// 每个模块沿用不同轮廓，避免系统字体图标带来的“大众脸”。
/// </summary>
public static class NavIcons
{
    private static readonly Dictionary<string, Geometry> Cache = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Home"] = Parse("M3.5,11.2 L12,4 L20.5,11.2 M5.8,9.8 L5.8,19.5 L18.2,19.5 L18.2,9.8 M9.8,19.5 L9.8,14.2 L14.2,14.2 L14.2,19.5"),
        ["Palette"] = Parse("M12,20 L12,11.6 M12,11.6 C12,7.8 9.8,5.2 5.8,5.2 C5.6,9.2 7.8,11.8 12,11.6 Z M12,14.6 C12,11.2 14.2,8.9 18.2,8.9 C18.2,12.7 16,14.8 12,14.6 Z M18.6,3.2 L19.2,5 L21,5.6 L19.2,6.2 L18.6,8 L18,6.2 L16.2,5.6 L18,5 Z"),
        ["Qwen"] = Parse("M6.5,4.2 L17.5,4.2 A2.3,2.3 0 0 1 19.8,6.5 L19.8,17.5 A2.3,2.3 0 0 1 17.5,19.8 L6.5,19.8 A2.3,2.3 0 0 1 4.2,17.5 L4.2,6.5 A2.3,2.3 0 0 1 6.5,4.2 Z M12,8 A4,4 0 1 1 12,16 A4,4 0 1 1 12,8 Z M15,15 L18,18"),
        ["ZImage"] = Parse("M12,2.8 L19.5,7.1 L19.5,16.9 L12,21.2 L4.5,16.9 L4.5,7.1 Z M9,9.1 L15,9.1 L9,14.9 L15,14.9"),
        ["Krea2"] = Parse("M12,3.4 A8.6,8.6 0 1 1 12,20.6 A8.6,8.6 0 1 1 12,3.4 Z M12,8.2 L13.2,10.8 L15.8,12 L13.2,13.2 L12,15.8 L10.8,13.2 L8.2,12 L10.8,10.8 Z M18.8,2.8 L19.3,4.3 L20.8,4.8 L19.3,5.3 L18.8,6.8 L18.3,5.3 L16.8,4.8 L18.3,4.3 Z"),
        ["Anima"] = Parse("M3.2,12.2 C6.2,7.4 17.8,7.4 20.8,12.2 C17.8,16.6 6.2,16.6 3.2,12.2 Z M12,9.6 A2.7,2.7 0 1 1 12,15 A2.7,2.7 0 1 1 12,9.6 Z M10.9,11.2 A0.65,0.65 0 1 1 10.9,12.5 A0.65,0.65 0 1 1 10.9,11.2 Z M19.2,2.6 L19.7,4.1 L21.2,4.6 L19.7,5.1 L19.2,6.6 L18.7,5.1 L17.2,4.6 L18.7,4.1 Z"),
        ["Upscale"] = Parse("M4,9 L4,4 L9,4 M15,4 L20,4 L20,9 M20,15 L20,20 L15,20 M9,20 L4,20 L4,15 M12,8.2 L15.8,12 L12,15.8 L8.2,12 Z"),
        ["SeedVR2"] = Parse("M4,9 L4,4 L9,4 M15,4 L20,4 L20,9 M20,15 L20,20 L15,20 M9,20 L4,20 L4,15 M12,7.8 L13.1,10.9 L16.2,12 L13.1,13.1 L12,16.2 L10.9,13.1 L7.8,12 L10.9,10.9 Z"),
        ["Ideogram"] = Parse("M5,7 L5,5 L19,5 L19,7 M12,5 L12,19 M9.3,19 L14.7,19 M8.2,11.2 L15.8,11.2"),
        ["Brush"] = Parse("M12,3.8 A7.8,7.8 0 1 1 12,19.4 A7.8,7.8 0 1 1 12,3.8 Z M8.9,10.1 A0.9,0.9 0 1 1 8.9,11.9 A0.9,0.9 0 1 1 8.9,10.1 Z M15.1,10.1 A0.9,0.9 0 1 1 15.1,11.9 A0.9,0.9 0 1 1 15.1,10.1 Z M8.8,14.2 C10.2,15.8 13.8,15.8 15.2,14.2 M19.2,2.4 L19.8,4.1 L21.5,4.7 L19.8,5.3 L19.2,7 L18.6,5.3 L16.9,4.7 L18.6,4.1 Z"),
        ["Gallery"] = Parse("M4,4 L10,4 L10,10 L4,10 Z M14,4 L20,4 L20,13 L14,13 Z M4,14 L10,14 L10,20 L4,20 Z M14,17 L20,17 L20,20 L14,20 Z"),
        ["Compare"] = Parse("M4,5 L10.5,5 L10.5,19 L4,19 Z M13.5,5 L20,5 L20,19 L13.5,19 Z M12,3 L12,21"),
        ["Queue"] = Parse("M8.2,7 L19.8,7 M8.2,12 L19.8,12 M8.2,17 L15.5,17 M4.5,7 A1.1,1.1 0 1 1 6.7,7 A1.1,1.1 0 1 1 4.5,7 Z M4.5,12 A1.1,1.1 0 1 1 6.7,12 A1.1,1.1 0 1 1 4.5,12 Z M4.5,17 A1.1,1.1 0 1 1 6.7,17 A1.1,1.1 0 1 1 4.5,17 Z"),
        ["Settings"] = Parse("M4,7 L12,7 M16,7 L20,7 M4,12 L7,12 M11,12 L20,12 M4,17 L14,17 M18,17 L20,17 M14,5.2 A1.8,1.8 0 1 1 14,8.8 A1.8,1.8 0 1 1 14,5.2 Z M9,10.2 A1.8,1.8 0 1 1 9,13.8 A1.8,1.8 0 1 1 9,10.2 Z M16,15.2 A1.8,1.8 0 1 1 16,18.8 A1.8,1.8 0 1 1 16,15.2 Z"),
        ["Sparkles"] = Parse("M10,3 L12.1,8.9 L18,11 L12.1,13.1 L10,19 L7.9,13.1 L2,11 L7.9,8.9 Z M18.2,13.8 L19.2,16.6 L22,17.6 L19.2,18.6 L18.2,21.4 L17.2,18.6 L14.4,17.6 L17.2,16.6 Z"),
        ["Guide"] = Parse("M3.4,5.4 C6.4,4.4 9.5,4.7 12,6.2 C14.5,4.7 17.6,4.4 20.6,5.4 L20.6,17.6 C17.6,16.6 14.5,16.9 12,18.4 C9.5,16.9 6.4,16.6 3.4,17.6 Z M12,6.2 L12,18.4 M6.2,9.4 L9.4,9.4 M14.6,9.4 L17.8,9.4 M6.2,12.6 L8.8,12.6"),
        ["Folder"] = Parse("M3.4,6.6 A1.6,1.6 0 0 1 5,5 L9.2,5 L11,7.2 L19,7.2 A1.6,1.6 0 0 1 20.6,8.8 L20.6,17.4 A1.6,1.6 0 0 1 19,19 L5,19 A1.6,1.6 0 0 1 3.4,17.4 Z"),
        ["Terminal"] = Parse("M4.2,5.4 L19.8,5.4 A1.6,1.6 0 0 1 21.4,7 L21.4,17 A1.6,1.6 0 0 1 19.8,18.6 L4.2,18.6 A1.6,1.6 0 0 1 2.6,17 L2.6,7 A1.6,1.6 0 0 1 4.2,5.4 Z M6.4,10.2 L9.2,12.2 L6.4,14.2 M11.6,14.4 L16.6,14.4")
    };

    public static Geometry GuideGeometry => Cache["Guide"];
    public static Geometry FolderGeometry => Cache["Folder"];
    public static Geometry TerminalGeometry => Cache["Terminal"];
    public static Geometry SparklesGeometry => Cache["Sparkles"];
    public static Geometry PaletteGeometry => Cache["Palette"];
    public static Geometry SettingsGeometry => Cache["Settings"];

    /// <summary>GitHub 官方 Octocat 标记（16×16 实心路径），用于标题栏与「关于」页的仓库 / Star 入口。</summary>
    public static Geometry GitHubGeometry { get; } = Parse(
        "M8 0C3.58 0 0 3.58 0 8c0 3.54 2.29 6.53 5.47 7.59.4.07.55-.17.55-.38 0-.19-.01-.82-.01-1.49-2.01.37-2.53-.49-2.69-.94-.09-.23-.48-.94-.82-1.13-.28-.15-.68-.52-.01-.53.63-.01 1.08.58 1.23.82.72 1.21 1.87.87 2.33.66.07-.52.28-.87.51-1.07-1.78-.2-3.64-.89-3.64-3.95 0-.87.31-1.59.82-2.15-.08-.2-.36-1.02.08-2.12 0 0 .67-.21 2.2.82.64-.18 1.32-.27 2-.27.68 0 1.36.09 2 .27 1.53-1.04 2.2-.82 2.2-.82.44 1.1.16 1.92.08 2.12.51.56.82 1.27.82 2.15 0 3.07-1.87 3.75-3.65 3.95.29.25.54.73.54 1.48 0 1.07-.01 1.93-.01 2.2 0 .21.15.46.55.38A8.013 8.013 0 0016 8c0-4.42-3.58-8-8-8z");

    public static Geometry Get(string? key)
    {
        if (!string.IsNullOrWhiteSpace(key) && Cache.TryGetValue(key, out var geometry)) return geometry;
        return Cache["Sparkles"];
    }

    private static Geometry Parse(string data)
    {
        var geometry = Geometry.Parse(data);
        geometry.Freeze();
        return geometry;
    }
}