// ============================================================================
//  Lambee Art · 羊仔本地 AI 创作台
//  Copyright (c) 2026 Cooku Black (https://github.com/CookuBlack). All rights reserved.
//  Licensed under the Lambee Art Source-Available License 1.0 — output commercial use allowed; software resale prohibited.
//  Author fingerprint: LA-88AD-D0B0-202D  ·  CookuBlack  ·  Lambee Art
// ============================================================================
using SheepComfy.Core.Plugins;

namespace SheepComfy.App.Services;

public enum NavigationKind { Home, Plugin, Gallery, ImageCompare, Settings }

public sealed class NavigationTarget
{
    public required string Id { get; init; }
    public required string DisplayName { get; init; }
    public string IconKey { get; init; } = "Sparkles";
    public string Group { get; init; } = string.Empty;
    public NavigationKind Kind { get; init; } = NavigationKind.Plugin;
    public int Order { get; init; }
}

/// <summary>把已启用插件 + 内置页面统一成导航项，主外壳只消费此结果。</summary>
public sealed class NavigationService
{
    private readonly PluginManager _plugins;

    public NavigationService(PluginManager plugins) => _plugins = plugins;

    public IReadOnlyList<NavigationTarget> Build()
    {
        var targets = new List<NavigationTarget>
        {
            new()
            {
                Id = "__home", DisplayName = Loc.T("首页"), IconKey = "Home",
                Group = Loc.T("主页"), Order = -1000, Kind = NavigationKind.Home
            }
        };

        foreach (var plugin in _plugins.Enabled)
        {
            targets.Add(new NavigationTarget
            {
                Id = plugin.Id,
                DisplayName = Loc.T(plugin.DisplayName),
                IconKey = plugin.IconKey,
                Group = Loc.T(_plugins.GetGroup(plugin)),
                Order = _plugins.GetOrder(plugin),
                Kind = NavigationKind.Plugin
            });
        }

        // 「历史」已移至标题栏右上角（会话级记录）；导航栏此处为持久化的本地图库
        targets.Add(new NavigationTarget
        {
            Id = "__gallery", DisplayName = Loc.T("图库"), IconKey = "Gallery",
            Group = Loc.T("系统"), Order = 9000, Kind = NavigationKind.Gallery
        });
        targets.Add(new NavigationTarget
        {
            Id = "__compare", DisplayName = Loc.T("图像对比"), IconKey = "Compare",
            Group = Loc.T("系统"), Order = 9001, Kind = NavigationKind.ImageCompare
        });
        targets.Add(new NavigationTarget
        {
            Id = "__settings", DisplayName = Loc.T("设置"), IconKey = "Settings",
            Group = Loc.T("系统"), Order = 9002, Kind = NavigationKind.Settings
        });

        return targets.OrderBy(t => t.Order).ToList();
    }
}
