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
