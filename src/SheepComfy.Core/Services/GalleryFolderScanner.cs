// ============================================================================
//  Lambee Art · 羊仔本地 AI 创作台
//  Copyright (c) 2026 Cooku Black (https://github.com/CookuBlack). All rights reserved.
//  Licensed under the Lambee Art Source-Available License 1.0 — output commercial use allowed; software resale prohibited.
//  Author fingerprint: LA-E48C-C9FB-AACC  ·  CookuBlack  ·  Lambee Art
// ============================================================================
using System.Collections.Concurrent;
using System.Windows.Media.Imaging;
using SheepComfy.Core.Models;

namespace SheepComfy.Core.Services;

/// <summary>当前文件夹下的一个子文件夹摘要：包含图片总数与用于“一沓图片”卡片的最多 3 张预览路径。</summary>
public sealed class GallerySubfolderInfo
{
    public string Name { get; init; } = string.Empty;
    public string FolderPath { get; init; } = string.Empty;
    public int ImageCount { get; init; }
    public IReadOnlyList<string> PreviewPaths { get; init; } = Array.Empty<string>();
}

/// <summary>一次文件夹扫描的结果。</summary>
public sealed class GalleryFolderScanResult
{
    public bool Exists { get; init; }
    public string FolderPath { get; init; } = string.Empty;
    public IReadOnlyList<GalleryItem> Images { get; init; } = Array.Empty<GalleryItem>();
    public IReadOnlyList<GallerySubfolderInfo> Subfolders { get; init; } = Array.Empty<GallerySubfolderInfo>();
}

/// <summary>
/// 图库文件夹扫描器：支持当前文件夹 / 递归全部展开两种模式。
/// 扫描只发生在后台线程；图片尺寸按“路径 + 修改时间 + 大小”缓存，避免每次切换都重新读文件头。
/// </summary>
public sealed class GalleryFolderScanner
{
    private static readonly HashSet<string> SupportedExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".png", ".jpg", ".jpeg", ".webp", ".bmp"
    };

    private static readonly ConcurrentDictionary<string, CachedSize> SizeCache = new(StringComparer.OrdinalIgnoreCase);

    private readonly record struct CachedSize(long Length, long WriteTicks, int Width, int Height);
    private readonly record struct CachedFolderSummary(DateTime CachedAt, int Count, IReadOnlyList<string> Previews);
    private static readonly TimeSpan FolderSummaryTtl = TimeSpan.FromSeconds(20);
    private readonly ConcurrentDictionary<string, CachedFolderSummary> _folderSummaryCache = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>清空子文件夹摘要缓存（用户手动刷新图库时调用，确保统计与预览更新）。</summary>
    public void InvalidateFolderSummaries() => _folderSummaryCache.Clear();

    /// <summary>扫描指定文件夹。metadata 以完整路径为键，可为应用图库条目提供提示词 / 插件 / 模式等元信息。</summary>
    public GalleryFolderScanResult Scan(
        string currentFolder,
        bool includeSubfolders,
        IReadOnlyDictionary<string, GalleryItem>? metadata,
        string? appGalleryDirectory,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(currentFolder) || !Directory.Exists(currentFolder))
        {
            return new GalleryFolderScanResult
            {
                Exists = false,
                FolderPath = currentFolder ?? string.Empty
            };
        }

        string fullFolder;
        string appFull;
        try
        {
            fullFolder = Path.TrimEndingDirectorySeparator(Path.GetFullPath(currentFolder));
            appFull = string.IsNullOrWhiteSpace(appGalleryDirectory)
                ? string.Empty
                : Path.TrimEndingDirectorySeparator(Path.GetFullPath(appGalleryDirectory));
        }
        catch
        {
            return new GalleryFolderScanResult { Exists = false, FolderPath = currentFolder };
        }

        var images = new List<GalleryItem>();
        var folders = new List<GallerySubfolderInfo>();

        var fileOptions = new EnumerationOptions
        {
            IgnoreInaccessible = true,
            RecurseSubdirectories = includeSubfolders,
            AttributesToSkip = FileAttributes.Hidden | FileAttributes.System,
            MatchCasing = MatchCasing.CaseInsensitive
        };

        try
        {
            foreach (var path in Directory.EnumerateFiles(fullFolder, "*", fileOptions))
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (!SupportedExtensions.Contains(Path.GetExtension(path))) continue;
                var item = BuildItem(path, fullFolder, metadata, appFull, cancellationToken);
                if (item is not null) images.Add(item);
            }
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch
        {
            // 无法访问的目录返回已读取部分
        }

        if (!includeSubfolders)
        {
            try
            {
                foreach (var dir in Directory.EnumerateDirectories(fullFolder, "*", SearchOption.TopDirectoryOnly))
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    try
                    {
                        var info = new DirectoryInfo(dir);
                        if ((info.Attributes & (FileAttributes.Hidden | FileAttributes.System)) != 0) continue;
                        var summary = SummarizeFolder(info.FullName, cancellationToken);
                        folders.Add(new GallerySubfolderInfo
                        {
                            Name = info.Name,
                            FolderPath = info.FullName,
                            ImageCount = summary.Count,
                            PreviewPaths = summary.Previews
                        });
                    }
                    catch (OperationCanceledException)
                    {
                        throw;
                    }
                    catch
                    {
                        // 单个子文件夹无法访问时跳过
                    }
                }
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch
            {
                // 子文件夹枚举失败时忽略
            }
            folders.Sort((a, b) => string.Compare(a.Name, b.Name, StringComparison.CurrentCultureIgnoreCase));
        }

        images.Sort((a, b) =>
        {
            var byTime = b.CreatedAt.CompareTo(a.CreatedAt);
            return byTime != 0 ? byTime : string.Compare(a.FileName, b.FileName, StringComparison.OrdinalIgnoreCase);
        });

        return new GalleryFolderScanResult
        {
            Exists = true,
            FolderPath = fullFolder,
            Images = images,
            Subfolders = folders
        };
    }

    private static GalleryItem? BuildItem(
        string path,
        string rootFolder,
        IReadOnlyDictionary<string, GalleryItem>? metadata,
        string appFull,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        FileInfo info;
        try
        {
            info = new FileInfo(path);
            if (!info.Exists) return null;
        }
        catch
        {
            return null;
        }

        GalleryItem? meta = null;
        metadata?.TryGetValue(path, out meta);

        var relativeDir = string.Empty;
        try
        {
            var rel = Path.GetRelativePath(rootFolder, path);
            var dir = Path.GetDirectoryName(rel);
            if (!string.IsNullOrEmpty(dir) && dir != ".") relativeDir = dir;
        }
        catch
        {
            // 忽略相对路径计算失败
        }

        var item = meta is not null
            ? new GalleryItem
            {
                FileName = Path.GetFileName(path),
                Prompt = meta.Prompt,
                PluginId = meta.PluginId,
                PluginName = meta.PluginName,
                Mode = meta.Mode,
                CreatedAt = meta.CreatedAt == default ? info.LastWriteTime : meta.CreatedAt,
                Width = meta.Width,
                Height = meta.Height,
                DurationSeconds = meta.DurationSeconds,
                SizeBytes = meta.SizeBytes > 0 ? meta.SizeBytes : info.Length,
                Tags = meta.Tags is { Count: > 0 } ? meta.Tags.ToList() : new List<string>()
            }
            : new GalleryItem
            {
                FileName = Path.GetFileName(path),
                Mode = "本地文件",
                CreatedAt = info.LastWriteTime,
                SizeBytes = info.Length
            };

        if (item.Width <= 0 || item.Height <= 0)
        {
            var (w, h) = ReadDimensionsCached(path, info);
            item.Width = w;
            item.Height = h;
        }

        item.FullPath = path;
        item.RelativeDirectory = relativeDir;
        item.IsAppGallery = IsInsideDirectory(path, appFull);
        return item;
    }

    private (int Count, IReadOnlyList<string> Previews) SummarizeFolder(string folder, CancellationToken cancellationToken)
    {
        // 20 秒内复用子文件夹的“图片总数 + 前 3 张预览”，在来源 / 文件夹之间来回切换时无需递归重扫整棵目录树
        if (_folderSummaryCache.TryGetValue(folder, out var cached)
            && DateTime.UtcNow - cached.CachedAt < FolderSummaryTtl)
            return (cached.Count, cached.Previews);

        var previews = new List<string>(3);
        var count = 0;
        var options = new EnumerationOptions
        {
            IgnoreInaccessible = true,
            RecurseSubdirectories = true,
            AttributesToSkip = FileAttributes.Hidden | FileAttributes.System,
            MatchCasing = MatchCasing.CaseInsensitive
        };
        try
        {
            foreach (var path in Directory.EnumerateFiles(folder, "*", options))
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (!SupportedExtensions.Contains(Path.GetExtension(path))) continue;
                count++;
                if (previews.Count < 3) previews.Add(path);
            }
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch
        {
            // 无法访问时返回已统计部分
        }
        if (_folderSummaryCache.Count > 512) _folderSummaryCache.Clear();
        _folderSummaryCache[folder] = new CachedFolderSummary(DateTime.UtcNow, count, previews);
        return (count, previews);
    }

    private static (int Width, int Height) ReadDimensionsCached(string path, FileInfo info)
    {
        if (SizeCache.TryGetValue(path, out var cached)
            && cached.Length == info.Length
            && cached.WriteTicks == info.LastWriteTimeUtc.Ticks)
            return (cached.Width, cached.Height);

        var (width, height) = ReadDimensions(path);
        // 静态尺寸缓存跨会话累积，设上限防止长期浏览大量文件夹时无限增长
        if (SizeCache.Count > 20000) SizeCache.Clear();
        SizeCache[path] = new CachedSize(info.Length, info.LastWriteTimeUtc.Ticks, width, height);
        return (width, height);
    }

    private static (int Width, int Height) ReadDimensions(string path)
    {
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite, 4096, FileOptions.SequentialScan);
            var decoder = BitmapDecoder.Create(stream, BitmapCreateOptions.DelayCreation, BitmapCacheOption.None);
            if (decoder.Frames.Count == 0) return (0, 0);
            var frame = decoder.Frames[0];
            return (frame.PixelWidth, frame.PixelHeight);
        }
        catch
        {
            return (0, 0);
        }
    }

    private static bool IsInsideDirectory(string path, string fullDirectory)
    {
        if (string.IsNullOrWhiteSpace(fullDirectory)) return false;
        try
        {
            var fullPath = Path.GetFullPath(path);
            var prefix = Path.TrimEndingDirectorySeparator(fullDirectory) + Path.DirectorySeparatorChar;
            return fullPath.StartsWith(prefix, StringComparison.OrdinalIgnoreCase);
        }
        catch
        {
            return false;
        }
    }
}