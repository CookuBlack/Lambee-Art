// ============================================================================
//  Lambee Art · 羊仔本地 AI 创作台
//  Copyright (c) 2026 Cooku Black (https://github.com/CookuBlack). All rights reserved.
//  Licensed under the Lambee Art Source-Available License 1.0 — output commercial use allowed; software resale prohibited.
//  Author fingerprint: LA-7D39-CCEE-D4C0  ·  CookuBlack  ·  Lambee Art
// ============================================================================
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using SheepComfy.Core.Models;

namespace SheepComfy.Core.Services;

/// <summary>图库中的一张本地图片及其生成信息（持久化于 WorkData/Gallery/gallery.json）。</summary>
public sealed class GalleryItem
{
    public string FileName { get; set; } = string.Empty;
    public string Prompt { get; set; } = string.Empty;
    public string PluginId { get; set; } = string.Empty;
    public string PluginName { get; set; } = string.Empty;
    /// <summary>生成模式（文生图 / 图生图 / 图像扩图 / 面部修复…）。</summary>
    public string Mode { get; set; } = string.Empty;
    public DateTime CreatedAt { get; set; }
    public int Width { get; set; }
    public int Height { get; set; }
    public double DurationSeconds { get; set; }
    public long SizeBytes { get; set; }

    /// <summary>用户为图片添加的标签（用于筛选与搜索；外部图库来源按完整路径单独持久化）。</summary>
    public List<string> Tags { get; set; } = new();

    /// <summary>生成 / 导入时图片实际落盘路径（持久化，支持用户自定义保存文件夹）。</summary>
    public string SavedPath { get; set; } = string.Empty;

    /// <summary>图片完整路径（外部文件夹或扫描得到的条目使用；为空时按图库目录 + FileName 解析）。</summary>
    [JsonIgnore]
    public string FullPath { get; set; } = string.Empty;

    /// <summary>相对当前根目录的子文件夹（仅用于展示 / 定位，不写入索引）。</summary>
    [JsonIgnore]
    public string RelativeDirectory { get; set; } = string.Empty;

    /// <summary>是否属于应用内置图库目录（内置图库支持元信息索引与生成自动入库）。</summary>
    [JsonIgnore]
    public bool IsAppGallery { get; set; }

    /// <summary>条目唯一键：优先使用完整路径，避免不同子文件夹中的同名图片互相覆盖。</summary>
    [JsonIgnore]
    public string Key => string.IsNullOrEmpty(FullPath) ? FileName : FullPath;

    [JsonIgnore]
    public string DisplayPlugin => string.IsNullOrWhiteSpace(PluginName) ? PluginId : PluginName;

    [JsonIgnore]
    public string DisplayTitle => string.IsNullOrWhiteSpace(Prompt) ? FileName : Prompt.Trim();

    [JsonIgnore]
    public double AspectRatio => Width > 0 && Height > 0 ? (double)Width / Height : 1.0;
}

/// <summary>本地图库：持久保存所有生成的图片与元信息，应用重启后仍在（与「历史」会话记录互不干扰）。</summary>
public interface IGalleryService
{
    /// <summary>内置图库目录（索引与默认保存位置）。</summary>
    string Directory { get; }

    /// <summary>当前生成 / 导入图片的保存目录（用户自定义或内置图库）。</summary>
    string SaveDirectory { get; }

    /// <summary>当前图库快照（按创建时间倒序）。</summary>
    IReadOnlyList<GalleryItem> Items { get; }

    /// <summary>图库内容变化（新增 / 删除 / 扫描到外部文件）。可能来自后台线程。</summary>
    event EventHandler? Changed;

    /// <summary>把生成结果写入图库并登记元信息。</summary>
    Task<GalleryItem> AddAsync(byte[] imageBytes, HistoryEntry meta, CancellationToken cancellationToken = default);

    /// <summary>把外部图片文件复制进图库；格式不支持时返回 null。</summary>
    Task<GalleryItem?> ImportAsync(string sourcePath, CancellationToken cancellationToken = default);

    /// <summary>删除图库中的一张图片：文件先移入应用回收站（最长保留 30 天），可恢复。</summary>
    bool Remove(GalleryItem item);

    /// <summary>把回收站中的条目恢复到原位置，并还原图库元信息。</summary>
    bool RestoreFromRecycle(RecycleBinEntry entry);

    /// <summary>重新扫描图库目录，吸纳外部直接放入的文件 / 清理已丢失的记录。</summary>
    void Refresh();

    /// <summary>图片的绝对路径。</summary>
    string GetPath(GalleryItem item);
}

public sealed class GalleryService : IGalleryService
{
    private static readonly HashSet<string> SupportedExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".png", ".jpg", ".jpeg", ".webp", ".bmp"
    };

    public const string DefaultFileNamePrefix = "LambeeArt";
    private readonly object _gate = new();
    private readonly List<GalleryItem> _items = new();
    private readonly Func<string?>? _fileNamePrefixProvider;
    private readonly Func<string?>? _saveDirectoryProvider;
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    /// <summary>内置图库目录（索引与默认保存位置）。</summary>
    public string Directory { get; }

    /// <summary>当前生成 / 导入图片的保存目录（用户自定义或内置图库）。</summary>
    public string SaveDirectory => ResolveSaveDirectory();

    public event EventHandler? Changed;

    /// <summary>应用回收站：删除的图片先移到这里，最长保留 30 天。</summary>
    public RecycleBinService Recycle { get; }

    public GalleryService(string dataRoot, Func<string?>? fileNamePrefixProvider = null,
        Func<string?>? saveDirectoryProvider = null, RecycleBinService? recycle = null)
    {
        _fileNamePrefixProvider = fileNamePrefixProvider;
        _saveDirectoryProvider = saveDirectoryProvider;
        Recycle = recycle ?? new RecycleBinService(dataRoot);
        Directory = Path.Combine(dataRoot, "Gallery");
        System.IO.Directory.CreateDirectory(Directory);
        MigrateLegacyImages(Path.Combine(dataRoot, "History"));
        LoadIndex();
        // LoadIndex 已过滤丢失文件，这里无需再次逐个 File.Exists
        ScanExternalFiles(saveWhenChanged: true, removeMissing: false);
    }

    private string ResolveSaveDirectory()
    {
        try
        {
            var raw = _saveDirectoryProvider?.Invoke();
            if (!string.IsNullOrWhiteSpace(raw) && Path.IsPathRooted(raw))
            {
                var full = Path.GetFullPath(raw);
                if (!string.Equals(Path.TrimEndingDirectorySeparator(full),
                        Path.TrimEndingDirectorySeparator(Path.GetFullPath(Directory)),
                        StringComparison.OrdinalIgnoreCase))
                {
                    System.IO.Directory.CreateDirectory(full);
                    return full;
                }
            }
        }
        catch
        {
            // 路径无效时回退到内置图库
        }
        return Directory;
    }

    public IReadOnlyList<GalleryItem> Items
    {
        get { lock (_gate) return _items.ToArray(); }
    }

    public string GetPath(GalleryItem item) =>
        !string.IsNullOrWhiteSpace(item.FullPath) ? item.FullPath
        : !string.IsNullOrWhiteSpace(item.SavedPath) ? item.SavedPath
        : Path.Combine(Directory, item.FileName);

    /// <summary>生成图像文件名前缀：去除非法文件名字符并限制长度，空值回退到默认前缀。</summary>
    public static string SanitizeFileNamePrefix(string? raw)
    {
        var text = (raw ?? string.Empty).Trim();
        if (text.Length == 0) return DefaultFileNamePrefix;
        var invalid = Path.GetInvalidFileNameChars();
        var builder = new System.Text.StringBuilder(text.Length);
        foreach (var ch in text) builder.Append(invalid.Contains(ch) ? '_' : ch);
        text = builder.ToString().Trim().TrimEnd('.', ' ');
        if (text.Length > 48) text = text[..48].TrimEnd('.', ' ');
        return text.Length == 0 ? DefaultFileNamePrefix : text;
    }

    public async Task<GalleryItem> AddAsync(byte[] imageBytes, HistoryEntry meta, CancellationToken cancellationToken = default)
    {
        var ext = DetectExtension(imageBytes);
        var createdAt = meta.CreatedAt == default ? DateTime.Now : meta.CreatedAt;
        var prefix = SanitizeFileNamePrefix(_fileNamePrefixProvider?.Invoke());
        var fileName = $"{prefix}-{createdAt:yyyyMMdd-HHmmss}-{Guid.NewGuid().ToString("N")[..8]}{ext}";
        var fullPath = Path.Combine(SaveDirectory, fileName);

        await File.WriteAllBytesAsync(fullPath, imageBytes, cancellationToken).ConfigureAwait(false);
        var (width, height) = ImageLoader.GetPixelSize(imageBytes);

        meta.Parameters.TryGetValue("mode", out var modeRaw);
        var item = new GalleryItem
        {
            FileName = fileName,
            SavedPath = fullPath,
            FullPath = fullPath,
            Prompt = meta.Prompt ?? string.Empty,
            PluginId = meta.PluginId ?? string.Empty,
            PluginName = meta.PluginName ?? string.Empty,
            Mode = modeRaw?.ToString() ?? string.Empty,
            CreatedAt = createdAt,
            Width = width,
            Height = height,
            DurationSeconds = meta.Duration.TotalSeconds,
            SizeBytes = imageBytes.LongLength
        };

        lock (_gate)
        {
            _items.Insert(0, item);
            SaveIndexLocked();
        }
        RaiseChanged();
        return item;
    }

    public async Task<GalleryItem?> ImportAsync(string sourcePath, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(sourcePath) || !File.Exists(sourcePath)) return null;
        var ext = Path.GetExtension(sourcePath);
        if (string.IsNullOrWhiteSpace(ext) || !SupportedExtensions.Contains(ext)) return null;

        var bytes = await File.ReadAllBytesAsync(sourcePath, cancellationToken).ConfigureAwait(false);
        if (bytes.Length == 0) return null;
        var (width, height) = ImageLoader.GetPixelSize(bytes);
        if (width <= 0 || height <= 0) return null;

        var createdAt = File.GetLastWriteTime(sourcePath);
        var fileName = $"import-{createdAt:yyyyMMdd-HHmmss}-{Guid.NewGuid().ToString("N")[..6]}{ext.ToLowerInvariant()}";
        var fullPath = Path.Combine(SaveDirectory, fileName);
        await File.WriteAllBytesAsync(fullPath, bytes, cancellationToken).ConfigureAwait(false);

        var item = new GalleryItem
        {
            FileName = fileName,
            SavedPath = fullPath,
            FullPath = fullPath,
            Prompt = string.Empty,
            Mode = "本地导入",
            CreatedAt = createdAt,
            Width = width,
            Height = height,
            SizeBytes = bytes.LongLength
        };

        lock (_gate)
        {
            _items.Insert(0, item);
            SaveIndexLocked();
        }
        RaiseChanged();
        return item;
    }

    public bool Remove(GalleryItem item)
    {
        if (item is null) return false;
        var path = GetPath(item);
        var isManaged = IsInsideDirectory(path, Directory) || IsInsideDirectory(path, SaveDirectory);
        var movedToRecycle = false;
        // 先移动文件到回收站再更新索引：移动失败（文件被占用等）时保留图库记录，避免出现“删一半”的状态。
        // 移入回收站后原目录不再有该文件，下次扫描不会把它重新登记回来，但可在设置 › 回收站中恢复。
        if (File.Exists(path))
        {
            if (!Recycle.TryMoveToRecycleBin(path, item, out _)) return false;
            movedToRecycle = true;
        }

        var removedFromIndex = false;
        if (isManaged)
        {
            lock (_gate)
            {
                removedFromIndex = _items.RemoveAll(i =>
                    string.Equals(GetPath(i), path, StringComparison.OrdinalIgnoreCase)
                    || string.Equals(i.FileName, Path.GetFileName(path), StringComparison.OrdinalIgnoreCase)) > 0;
                if (removedFromIndex) SaveIndexLocked();
            }
        }
        if (removedFromIndex || movedToRecycle) RaiseChanged();
        return removedFromIndex || movedToRecycle || !File.Exists(path);
    }

    public bool RestoreFromRecycle(RecycleBinEntry entry)
    {
        if (entry is null) return false;
        if (!Recycle.TryRestore(entry, out var restoredPath)) return false;

        // 内置图库 / 自定义保存目录里的图片重新登记元信息；外部文件夹图片由图库扫描重新发现
        var isManaged = IsInsideDirectory(restoredPath, Directory) || IsInsideDirectory(restoredPath, SaveDirectory);
        if (isManaged)
        {
            var meta = entry.Metadata ?? new GalleryItem
            {
                CreatedAt = DateTime.Now
            };
            lock (_gate)
            {
                var full = Path.GetFullPath(restoredPath);
                _items.RemoveAll(i => string.Equals(GetPath(i), full, StringComparison.OrdinalIgnoreCase));
                meta.FileName = Path.GetFileName(restoredPath);
                meta.SavedPath = restoredPath;
                meta.FullPath = restoredPath;
                meta.IsAppGallery = IsInsideDirectory(restoredPath, Directory);
                if (meta.CreatedAt == default) meta.CreatedAt = File.GetLastWriteTime(restoredPath);
                try
                {
                    var info = new FileInfo(restoredPath);
                    if (info.Exists) meta.SizeBytes = info.Length;
                }
                catch
                {
                    // 大小读取失败不影响恢复
                }
                _items.Insert(0, meta);
                SortLocked();
                SaveIndexLocked();
            }
        }
        RaiseChanged();
        return true;
    }

    private static bool IsInsideDirectory(string path, string directory)
    {
        try
        {
            var fullPath = Path.GetFullPath(path);
            var fullDir = Path.TrimEndingDirectorySeparator(Path.GetFullPath(directory)) + Path.DirectorySeparatorChar;
            return fullPath.StartsWith(fullDir, StringComparison.OrdinalIgnoreCase);
        }
        catch
        {
            return false;
        }
    }

    public void Refresh()
    {
        var changed = ScanExternalFiles(saveWhenChanged: false);
        if (changed) RaiseChanged();
    }

    // ===== 内部实现 =====

    private void LoadIndex()
    {
        var indexPath = Path.Combine(Directory, "gallery.json");
        try
        {
            if (!File.Exists(indexPath)) return;
            var list = JsonSerializer.Deserialize<List<GalleryItem>>(File.ReadAllText(indexPath));
            if (list is null) return;
            // 目录文件集合一次枚举完成，避免对每张图重复发起 File.Exists 磁盘查询
            var dirFull = Path.TrimEndingDirectorySeparator(Path.GetFullPath(Directory));
            HashSet<string>? dirFiles = null;
            try
            {
                dirFiles = new HashSet<string>(
                    System.IO.Directory.EnumerateFiles(Directory).Select(Path.GetFileName)!,
                    StringComparer.OrdinalIgnoreCase);
            }
            catch
            {
                // 目录枚举失败时退回逐个 File.Exists
            }
            lock (_gate)
            {
                _items.Clear();
                foreach (var item in list)
                {
                    if (string.IsNullOrWhiteSpace(item.FileName)) continue;
                    var itemPath = string.IsNullOrWhiteSpace(item.SavedPath)
                        ? Path.Combine(Directory, item.FileName)
                        : item.SavedPath;
                    bool exists;
                    if (dirFiles is not null)
                    {
                        try
                        {
                            var fullPath = Path.GetFullPath(itemPath);
                            if (string.Equals(Path.GetDirectoryName(fullPath), dirFull, StringComparison.OrdinalIgnoreCase))
                            {
                                exists = dirFiles.Contains(Path.GetFileName(fullPath));
                                itemPath = fullPath;
                            }
                            else
                            {
                                exists = File.Exists(fullPath);
                                if (exists) itemPath = fullPath;
                            }
                        }
                        catch
                        {
                            exists = false;
                        }
                    }
                    else
                    {
                        exists = File.Exists(itemPath);
                    }
                    if (!exists) continue;
                    item.FileName = Path.GetFileName(item.FileName);
                    item.FullPath = itemPath;
                    _items.Add(item);
                }
                SortLocked();
            }
        }
        catch
        {
            // 索引损坏时走目录扫描重建
        }
    }

    /// <summary>扫描图库目录：吸纳未登记的外部图片，剔除已丢失的记录。</summary>
    private bool ScanExternalFiles(bool saveWhenChanged, bool removeMissing = true)
    {
        bool changed = false;
        try
        {
            lock (_gate)
            {
                var known = new HashSet<string>(_items.Select(i => i.FileName), StringComparer.OrdinalIgnoreCase);
                var knownPaths = new HashSet<string>(_items.Select(GetPath), StringComparer.OrdinalIgnoreCase);
                if (removeMissing)
                {
                    // 移除文件已不存在的记录（含自定义保存目录中的文件）
                    var removed = _items.RemoveAll(i => !File.Exists(GetPath(i)));
                    if (removed > 0) changed = true;
                }

                foreach (var path in System.IO.Directory.EnumerateFiles(Directory))
                {
                    var ext = Path.GetExtension(path);
                    if (!SupportedExtensions.Contains(ext)) continue;
                    var name = Path.GetFileName(path);
                    if (known.Contains(name) || knownPaths.Contains(path)) continue;
                    try
                    {
                        var info = new FileInfo(path);
                        var (w, h) = ReadDimensions(path);
                        _items.Add(new GalleryItem
                        {
                            FileName = name,
                            FullPath = path,
                            Mode = "本地文件",
                            CreatedAt = info.LastWriteTime,
                            Width = w,
                            Height = h,
                            SizeBytes = info.Length
                        });
                        changed = true;
                    }
                    catch
                    {
                        // 单个损坏文件跳过
                    }
                }
                if (changed)
                {
                    SortLocked();
                    if (saveWhenChanged) SaveIndexLocked();
                }
            }
        }
        catch
        {
            // 目录不可访问时保持现状
        }
        return changed;
    }

    private (int Width, int Height) ReadDimensions(string path)
    {
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite, 4096, FileOptions.SequentialScan);
            var decoder = System.Windows.Media.Imaging.BitmapDecoder.Create(stream,
                System.Windows.Media.Imaging.BitmapCreateOptions.DelayCreation,
                System.Windows.Media.Imaging.BitmapCacheOption.None);
            if (decoder.Frames.Count == 0) return (0, 0);
            var frame = decoder.Frames[0];
            return (frame.PixelWidth, frame.PixelHeight);
        }
        catch
        {
            return (0, 0);
        }
    }

    private void SortLocked() => _items.Sort((a, b) => b.CreatedAt.CompareTo(a.CreatedAt));

    private void SaveIndexLocked()
    {
        try
        {
            var indexPath = Path.Combine(Directory, "gallery.json");
            var tempPath = indexPath + ".tmp";
            File.WriteAllText(tempPath, JsonSerializer.Serialize(_items, JsonOptions));
            File.Move(tempPath, indexPath, overwrite: true);
        }
        catch
        {
            // 索引写入失败不影响图片文件本身
        }
    }

    /// <summary>
    /// 把旧版 WorkData/History 里的图片迁入图库：图片文件移动过去，
    /// 同时把旧索引里的提示词 / 插件 / 模式 / 时间等元信息转换为图库记录，避免首启丢失上下文。
    /// </summary>
    private void MigrateLegacyImages(string legacyDir)
    {
        try
        {
            if (!System.IO.Directory.Exists(legacyDir)) return;
            var oldIndex = Path.Combine(legacyDir, "index.json");
            var legacyMeta = ReadLegacyIndex(oldIndex);
            var migrated = new List<GalleryItem>();
            var remaining = 0;

            foreach (var source in System.IO.Directory.EnumerateFiles(legacyDir))
            {
                var ext = Path.GetExtension(source);
                if (!SupportedExtensions.Contains(ext)) continue;
                var name = Path.GetFileName(source);
                var target = Path.Combine(Directory, name);
                if (File.Exists(target))
                {
                    // 同名文件已在图库中：保留图库里的记录，清理旧文件
                    try { File.Delete(source); } catch { remaining++; }
                    continue;
                }
                try
                {
                    File.Move(source, target);
                }
                catch
                {
                    remaining++;
                    continue;
                }
                if (legacyMeta.TryGetValue(name, out var meta)) migrated.Add(meta);
                else migrated.Add(new GalleryItem { FileName = name });
            }

            if (migrated.Count > 0) MergeMigratedIntoIndex(migrated);

            // 只有旧图片全部迁走后才清理旧索引与空目录
            if (remaining == 0)
            {
                if (File.Exists(oldIndex))
                {
                    try { File.Delete(oldIndex); } catch { }
                }
                if (!System.IO.Directory.EnumerateFileSystemEntries(legacyDir).Any())
                {
                    try { System.IO.Directory.Delete(legacyDir); } catch { }
                }
            }
        }
        catch
        {
            // 迁移失败不阻断启动
        }
    }

    /// <summary>解析旧版 History/index.json，返回「文件名 → 图库记录」映射。</summary>
    private static Dictionary<string, GalleryItem> ReadLegacyIndex(string indexPath)
    {
        var map = new Dictionary<string, GalleryItem>(StringComparer.OrdinalIgnoreCase);
        try
        {
            if (!File.Exists(indexPath)) return map;
            using var doc = JsonDocument.Parse(File.ReadAllText(indexPath));
            if (doc.RootElement.ValueKind != JsonValueKind.Array) return map;
            foreach (var el in doc.RootElement.EnumerateArray())
            {
                if (el.ValueKind != JsonValueKind.Object) continue;
                var fileName = Path.GetFileName(GetJsonString(el, "ImageFileName") ?? string.Empty);
                if (string.IsNullOrWhiteSpace(fileName)) continue;

                var item = new GalleryItem
                {
                    FileName = fileName,
                    Prompt = GetJsonString(el, "Prompt") ?? string.Empty,
                    PluginId = GetJsonString(el, "PluginId") ?? string.Empty,
                    PluginName = GetJsonString(el, "PluginName") ?? string.Empty
                };
                if (DateTime.TryParse(GetJsonString(el, "CreatedAt"), CultureInfo.InvariantCulture,
                        DateTimeStyles.RoundtripKind, out var created))
                    item.CreatedAt = created;
                if (TimeSpan.TryParse(GetJsonString(el, "Duration"), CultureInfo.InvariantCulture, out var duration))
                    item.DurationSeconds = duration.TotalSeconds;
                if (el.TryGetProperty("Parameters", out var parameters) && parameters.ValueKind == JsonValueKind.Object
                    && parameters.TryGetProperty("mode", out var mode) && mode.ValueKind == JsonValueKind.String)
                    item.Mode = mode.GetString() ?? string.Empty;
                map[fileName] = item;
            }
        }
        catch
        {
            // 旧索引损坏时退化为按文件名扫描（元信息为空）
        }
        return map;
    }

    private static string? GetJsonString(JsonElement element, string propertyName)
    {
        if (!element.TryGetProperty(propertyName, out var value)) return null;
        return value.ValueKind switch
        {
            JsonValueKind.String => value.GetString(),
            JsonValueKind.Number => value.ToString(),
            _ => null
        };
    }

    /// <summary>把迁移过来的记录并入 gallery.json（保留图库已有记录，补齐尺寸与文件大小）。</summary>
    private void MergeMigratedIntoIndex(List<GalleryItem> migrated)
    {
        var indexPath = Path.Combine(Directory, "gallery.json");
        var list = new List<GalleryItem>();
        try
        {
            if (File.Exists(indexPath))
                list = JsonSerializer.Deserialize<List<GalleryItem>>(File.ReadAllText(indexPath)) ?? new List<GalleryItem>();
        }
        catch
        {
            // 索引损坏时以迁移记录重建
        }

        var known = new HashSet<string>(list.Select(i => Path.GetFileName(i.FileName)), StringComparer.OrdinalIgnoreCase);
        foreach (var item in migrated)
        {
            var path = Path.Combine(Directory, item.FileName);
            if (!File.Exists(path)) continue;
            try
            {
                var info = new FileInfo(path);
                item.SizeBytes = info.Length;
                if (item.CreatedAt == default) item.CreatedAt = info.LastWriteTime;
                var (w, h) = ReadDimensions(path);
                item.Width = w;
                item.Height = h;
            }
            catch
            {
                // 单张元信息读取失败不影响迁移
            }
            if (string.IsNullOrWhiteSpace(item.Prompt) && string.IsNullOrWhiteSpace(item.PluginName)
                && string.IsNullOrWhiteSpace(item.Mode))
                item.Mode = "本地文件";
            if (known.Add(item.FileName)) list.Add(item);
        }

        list.Sort((a, b) => b.CreatedAt.CompareTo(a.CreatedAt));
        try
        {
            var tempPath = indexPath + ".tmp";
            File.WriteAllText(tempPath, JsonSerializer.Serialize(list, JsonOptions));
            File.Move(tempPath, indexPath, overwrite: true);
        }
        catch
        {
            // 索引写入失败时 LoadIndex 之后的扫描会重新登记图片文件
        }
    }

    private static string DetectExtension(byte[] bytes)
    {
        if (bytes.Length > 2 && bytes[0] == (byte)'B' && bytes[1] == (byte)'M') return ".bmp";
        if (bytes.Length > 12 && bytes[0] == 0x52 && bytes[1] == 0x49 && bytes[2] == 0x46 && bytes[3] == 0x46
            && bytes[8] == 0x57 && bytes[9] == 0x45 && bytes[10] == 0x42 && bytes[11] == 0x50) return ".webp";
        if (bytes.Length > 3 && bytes[0] == 0xFF && bytes[1] == 0xD8) return ".jpg";
        return ".png";
    }

    private void RaiseChanged() => Changed?.Invoke(this, EventArgs.Empty);
}
