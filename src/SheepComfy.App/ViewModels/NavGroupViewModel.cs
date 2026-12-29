// ============================================================================
//  Lambee Art · 羊仔本地 AI 创作台
//  Copyright (c) 2026 Cooku Black (https://github.com/CookuBlack). All rights reserved.
//  Licensed under the Lambee Art Source-Available License 1.0 — output commercial use allowed; software resale prohibited.
//  Author fingerprint: LA-89AF-E541-13EA  ·  CookuBlack  ·  Lambee Art
// ============================================================================
using System.Collections.ObjectModel;
using SheepComfy.Core.Models;

namespace SheepComfy.App.ViewModels;

/// <summary>导航分组：一组归属同一分组的导航磁贴（如「创作工具」「系统」）。</summary>
public sealed class NavGroupViewModel : ViewModelBase
{
    public string Title { get; init; } = string.Empty;

    /// <summary>是否在分组上方显示分割线（首组不显示）。</summary>
    public bool ShowDivider { get; init; }

    public ObservableCollection<NavItemViewModel> Items { get; } = new();
}
