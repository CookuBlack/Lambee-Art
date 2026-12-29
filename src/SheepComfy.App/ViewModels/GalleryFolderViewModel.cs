// ============================================================================
//  Lambee Art · 羊仔本地 AI 创作台
//  Copyright (c) 2026 Cooku Black (https://github.com/CookuBlack). All rights reserved.
//  Licensed under the Lambee Art Source-Available License 1.0 — output commercial use allowed; software resale prohibited.
//  Author fingerprint: LA-0FEC-8189-E5AE  ·  CookuBlack  ·  Lambee Art
// ============================================================================
using System.Windows.Media.Imaging;
using SheepComfy.Core.Services;

namespace SheepComfy.App.ViewModels;

/// <summary>图库中的一个子文件夹卡片：展示文件夹名称、图片总数以及最多 3 张一沓预览图。</summary>
public sealed class GalleryFolderViewModel : GalleryTileViewModel
{
    public GalleryFolderViewModel(GallerySubfolderInfo info)
    {
        FolderPath = info.FolderPath;
        Name = info.Name;
        ImageCount = info.ImageCount;
        PreviewPaths = info.PreviewPaths;
    }

    public string FolderPath { get; }
    public string Name { get; }
    public int ImageCount { get; }
    public IReadOnlyList<string> PreviewPaths { get; }

    public string CountText => ImageCount > 0 ? $"{ImageCount} 张" : "空文件夹";
    public string Tooltip => string.IsNullOrEmpty(FolderPath)
        ? Name
        : $"{Name} · {CountText}\n{FolderPath}\n点击进入文件夹";

    private BitmapImage? _cover;
    public BitmapImage? Cover
    {
        get => _cover;
        private set => SetProperty(ref _cover, value);
    }

    private BitmapImage? _coverSecond;
    public BitmapImage? CoverSecond
    {
        get => _coverSecond;
        private set => SetProperty(ref _coverSecond, value);
    }

    private BitmapImage? _coverThird;
    public BitmapImage? CoverThird
    {
        get => _coverThird;
        private set => SetProperty(ref _coverThird, value);
    }

    public void SetCover(int index, BitmapImage image)
    {
        switch (index)
        {
            case 0: Cover = image; break;
            case 1: CoverSecond = image; break;
            case 2: CoverThird = image; break;
        }
    }
}