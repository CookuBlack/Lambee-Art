using System.IO;
using SheepComfy.Core.Models;

namespace SheepComfy.App.ViewModels;

/// <summary>图库的图片来源：内置应用图库或用户添加的本地文件夹。</summary>
public sealed class GallerySourceItem : ViewModelBase
{
    private string _displayName = string.Empty;
    public string DisplayName { get => _displayName; set => SetProperty(ref _displayName, value); }
    public string Path { get; init; } = string.Empty;
    public bool IsAppGallery { get; init; }
    /// <summary>固定来源（如用户自选的保存目录），不参与手动增删与持久化。</summary>
    public bool IsPinned { get; init; }
    public bool IsExternal => !IsAppGallery;
    public bool Exists => !string.IsNullOrWhiteSpace(Path) && Directory.Exists(Path);

    public string PathTooltip => Exists ? Path : $"{Path}\n（文件夹不存在或无法访问）";
    public override string ToString() => DisplayName;
}

/// <summary>面包屑导航中的一级路径。</summary>
public sealed class GalleryBreadcrumbItem : ViewModelBase
{
    public string Name { get; init; } = string.Empty;
    public string Path { get; init; } = string.Empty;
    public bool IsLast { get; init; }
}