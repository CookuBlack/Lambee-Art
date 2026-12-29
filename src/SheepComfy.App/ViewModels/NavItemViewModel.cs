// ============================================================================
//  Lambee Art · 羊仔本地 AI 创作台
//  Copyright (c) 2026 Cooku Black (https://github.com/CookuBlack). All rights reserved.
//  Licensed under the Lambee Art Source-Available License 1.0 — output commercial use allowed; software resale prohibited.
//  Author fingerprint: LA-A844-79EF-D0A7  ·  CookuBlack  ·  Lambee Art
// ============================================================================
using System.Windows.Media;
using SheepComfy.App.Services;
using SheepComfy.Core.Models;

namespace SheepComfy.App.ViewModels;

public sealed class NavItemViewModel : ViewModelBase
{
    public string Id { get; init; } = string.Empty;
    public string DisplayName { get; init; } = string.Empty;
    public string IconGlyph { get; init; } = "\uE7C3";
    public Geometry IconGeometry { get; init; } = NavIcons.Get("Sparkles");
    public NavigationKind Kind { get; init; }
    public bool IsSeparator { get; init; }

    private bool _isActive;
    public bool IsActive
    {
        get => _isActive;
        set => SetProperty(ref _isActive, value);
    }
}
