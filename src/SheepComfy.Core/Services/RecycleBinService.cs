// ============================================================================
//  Lambee Art · 羊仔本地 AI 创作台
//  Copyright (c) 2026 Cooku Black (https://github.com/CookuBlack). All rights reserved.
//  Licensed under the Lambee Art Source-Available License 1.0 — output commercial use allowed; software resale prohibited.
//  Author fingerprint: LA-9D5E-E317-1A54  ·  CookuBlack  ·  Lambee Art
// ============================================================================
using System.Text.Json;
using System.Text.Json.Serialization;

namespace SheepComfy.Core.Services;

/// <summary>回收站中的一条记录：图片文件当前存放位置与删除前的原始位置、元信息。</summary>
public sealed class RecycleBinEntry
{
    public string Id { get; set; } = string.Empty;

    /// <summary>回收站目录中的文件名（唯一）。</summary>
    public string StoredFileName { get; set; } = string.Empty;

    /// <summary>删除前的完整路径，恢复时尽量回到原位置。</summary>
    public string OriginalPath { get; set; } = string.Empty;

    public string FileName { get; set; } = string.Empty;

    public DateTime DeletedAt { get; set; }

    /// <summary>到期时间：超过后自动彻底删除（最长保留 30 天）。</summary>
    public DateTime ExpiresAt { get; set; }

    /// <summary>删除前的图库元信息（提示词、插件、尺寸、创建时间等），恢复时一并还原。</summary>
    public GalleryItem? Metadata { get; set; }

    /// <summary>回收站内的完整路径（运行时由服务填充，不写入索引）。</summary>
    [JsonIgnore]
    public string StoredPath { get; set; } = string.Empty;
}

/// <summary>
/// 应用回收站：图库删除图片时不再直接永久删除，而是移动到 WorkData/RecycleBin。
/// 最长保留 30 天，到期自动彻底清理；支持恢复原位置与彻底删除。
/// </summary>
public sealed class RecycleBinService
{
    /// <summary>回收站最长保留天数。</summary>
    public const int RetentionDays = 30;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    private readonly object _gate = new();
    private readonly List<RecycleBinEntry> _entries = new();

    /// <summary>回收站目录（WorkData/RecycleBin）。</summary>
    public string Directory { get; }

    /// <summary>回收站内容变化（移入 / 恢复 / 彻底删除 / 到期清理）。</summary>
    public event EventHandler? Changed;

    public RecycleBinService(string dataRoot)
    {
        Directory = Path.Combine(dataRoot, "RecycleBin");
        try { System.IO.Directory.CreateDirectory(Directory); } catch { }
        LoadIndex();
        // 启动时立即清理已超过 30 天的条目，保证最长保留期限
        PurgeExpired(notify: false);
    }

    /// <summary>当前回收站快照（按删除时间倒序）。</summary>
    public IReadOnlyList<RecycleBinEntry> Entries
    {
        get { lock (_gate) return _entries.ToArray(); }
    }

    private string IndexPath => Path.Combine(Directory, "recyclebin.json");

    /// <summary>把文件移动到回收站并记录原始路径与元信息；失败时原文件保持不动。</summary>
    public bool TryMoveToRecycleBin(string originalPath, GalleryItem? metadata, out RecycleBinEntry? entry)
    {
        entry = null;
        if (string.IsNullOrWhiteSpace(originalPath)) return false;
        try
        {
            var fullPath = Path.GetFullPath(originalPath);
            if (!File.Exists(fullPath)) return false;

            var now = DateTime.Now;
            var id = Guid.NewGuid().ToString("N");
            var ext = Path.GetExtension(fullPath);
            var storedName = $"{now:yyyyMMdd-HHmmss}-{id[..8]}{ext}";
            var storedPath = Path.Combine(Directory, storedName);
            System.IO.Directory.CreateDirectory(Directory);
            MoveFile(fullPath, storedPath);

            var item = new RecycleBinEntry
            {
                Id = id,
                StoredFileName = storedName,
                StoredPath = storedPath,
                OriginalPath = fullPath,
                FileName = Path.GetFileName(fullPath),
                DeletedAt = now,
                ExpiresAt = now.AddDays(RetentionDays),
                Metadata = metadata
            };
            lock (_gate)
            {
                PurgeExpiredLocked(now);
                _entries.Insert(0, item);
                SaveIndexLocked();
            }
            entry = item;
            RaiseChanged();
            return true;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>把回收站条目恢复到原位置（原位置已有同名文件时自动加序号）；成功后从回收站移除该条目。</summary>
    public bool TryRestore(RecycleBinEntry entry, out string restoredPath)
    {
        restoredPath = string.Empty;
        if (entry is null || string.IsNullOrWhiteSpace(entry.Id)) return false;

        lock (_gate)
        {
            var stored = _entries.FirstOrDefault(e => string.Equals(e.Id, entry.Id, StringComparison.OrdinalIgnoreCase));
            if (stored is null) return false;
            try
            {
                var source = GetStoredPath(stored);
                if (!File.Exists(source)) return false;

                var target = string.IsNullOrWhiteSpace(stored.OriginalPath)
                    ? Path.Combine(Directory, stored.FileName)
                    : stored.OriginalPath;
                if (string.IsNullOrWhiteSpace(target) || !Path.IsPathRooted(target)) return false;
                target = Path.GetFullPath(target);
                var folder = Path.GetDirectoryName(target);
                if (!string.IsNullOrWhiteSpace(folder)) System.IO.Directory.CreateDirectory(folder);
                target = GetUniqueRestorePath(target);

                MoveFile(source, target);
                stored.OriginalPath = target;
                _entries.Remove(stored);
                SaveIndexLocked();
                restoredPath = target;
            }
            catch
            {
                return false;
            }
        }

        RaiseChanged();
        return true;
    }

    /// <summary>彻底删除单条回收站记录（无法恢复）；文件被占用导致删除失败时保留记录。</summary>
    public bool DeletePermanently(RecycleBinEntry entry)
    {
        if (entry is null || string.IsNullOrWhiteSpace(entry.Id)) return false;
        bool removed = false;
        lock (_gate)
        {
            var stored = _entries.FirstOrDefault(e => string.Equals(e.Id, entry.Id, StringComparison.OrdinalIgnoreCase));
            if (stored is null) return false;
            try
            {
                var path = GetStoredPath(stored);
                if (File.Exists(path)) File.Delete(path);
                _entries.Remove(stored);
                SaveIndexLocked();
                removed = true;
            }
            catch
            {
                return false;
            }
        }
        if (removed) RaiseChanged();
        return removed;
    }

    /// <summary>清空回收站中当前可删除的全部条目，返回成功删除的数量。</summary>
    public int Empty()
    {
        var removed = 0;
        lock (_gate)
        {
            foreach (var item in _entries.ToList())
            {
                try
                {
                    var path = GetStoredPath(item);
                    if (File.Exists(path)) File.Delete(path);
                    _entries.Remove(item);
                    removed++;
                }
                catch
                {
                    // 文件被占用时保留该条目，下次可继续删除
                }
            }
            if (removed > 0) SaveIndexLocked();
        }
        if (removed > 0) RaiseChanged();
        return removed;
    }

    /// <summary>清理超过 30 天的条目；返回清理数量。</summary>
    public int PurgeExpired(bool notify = true)
    {
        var removed = 0;
        lock (_gate)
        {
            removed = PurgeExpiredLocked(DateTime.Now);
        }
        if (removed > 0 && notify) RaiseChanged();
        return removed;
    }

    // ===== 内部实现 =====

    private int PurgeExpiredLocked(DateTime now)
    {
        var removed = 0;
        for (var i = _entries.Count - 1; i >= 0; i--)
        {
            var item = _entries[i];
            var deletedAt = item.DeletedAt == default ? DateTime.MinValue : item.DeletedAt;
            // 以删除时间 + 30 天为硬上限，即使索引中的 ExpiresAt 异常也不会超过最长保留期
            var hardExpiry = deletedAt == DateTime.MinValue ? DateTime.MinValue : deletedAt.AddDays(RetentionDays);
            var expiry = item.ExpiresAt != default && item.ExpiresAt < hardExpiry ? item.ExpiresAt : hardExpiry;
            if (now < expiry) continue;
            try
            {
                var path = GetStoredPath(item);
                if (File.Exists(path)) File.Delete(path);
                _entries.RemoveAt(i);
                removed++;
            }
            catch
            {
                // 被占用的过期文件下次启动 / 清理时继续尝试
            }
        }
        if (removed > 0) SaveIndexLocked();
        return removed;
    }

    private string GetStoredPath(RecycleBinEntry entry)
    {
        var name = Path.GetFileName(entry.StoredFileName ?? string.Empty);
        return string.IsNullOrWhiteSpace(name) ? string.Empty : Path.Combine(Directory, name);
    }

    private static string GetUniqueRestorePath(string target)
    {
        if (!File.Exists(target)) return target;
        var folder = Path.GetDirectoryName(target) ?? string.Empty;
        var name = Path.GetFileNameWithoutExtension(target);
        var ext = Path.GetExtension(target);
        for (var i = 2; i < 1000; i++)
        {
            var candidate = Path.Combine(folder, $"{name} ({i}){ext}");
            if (!File.Exists(candidate)) return candidate;
        }
        return Path.Combine(folder, $"{name}-{Guid.NewGuid().ToString("N")[..6]}{ext}");
    }

    /// <summary>移动文件；跨磁盘（保存目录与程序目录不在同一盘）时退化为复制后删除源文件。</summary>
    private static void MoveFile(string source, string target)
    {
        try
        {
            File.Move(source, target);
            return;
        }
        catch (IOException)
        {
            // 跨卷或目标已存在时尝试复制
        }

        File.Copy(source, target, overwrite: false);
        try
        {
            File.Delete(source);
        }
        catch
        {
            // 源文件无法删除时回滚副本，避免同一张图片出现两份
            try { File.Delete(target); } catch { }
            throw;
        }
    }

    private void LoadIndex()
    {
        try
        {
            if (!File.Exists(IndexPath)) return;
            var list = JsonSerializer.Deserialize<List<RecycleBinEntry>>(File.ReadAllText(IndexPath));
            if (list is null) return;
            lock (_gate)
            {
                _entries.Clear();
                foreach (var item in list)
                {
                    if (item is null || string.IsNullOrWhiteSpace(item.Id)) continue;
                    var storedName = Path.GetFileName(item.StoredFileName ?? string.Empty);
                    if (string.IsNullOrWhiteSpace(storedName)) continue;
                    item.StoredFileName = storedName;
                    item.StoredPath = Path.Combine(Directory, storedName);
                    if (string.IsNullOrWhiteSpace(item.FileName))
                        item.FileName = Path.GetFileName(item.OriginalPath);
                    if (item.ExpiresAt == default && item.DeletedAt != default)
                        item.ExpiresAt = item.DeletedAt.AddDays(RetentionDays);
                    if (!File.Exists(item.StoredPath))
                    {
                        // 文件已丢失（被手动删掉等），丢弃这条记录
                        continue;
                    }
                    _entries.Add(item);
                }
                _entries.Sort((a, b) => b.DeletedAt.CompareTo(a.DeletedAt));
            }
        }
        catch
        {
            // 索引损坏时从空回收站开始，避免阻断启动
        }
    }

    private void SaveIndexLocked()
    {
        try
        {
            System.IO.Directory.CreateDirectory(Directory);
            var tempPath = IndexPath + ".tmp";
            File.WriteAllText(tempPath, JsonSerializer.Serialize(_entries, JsonOptions));
            File.Move(tempPath, IndexPath, overwrite: true);
        }
        catch
        {
            // 索引写入失败不影响回收站内的图片文件本身
        }
    }

    private void RaiseChanged() => Changed?.Invoke(this, EventArgs.Empty);
}