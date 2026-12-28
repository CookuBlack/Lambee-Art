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
