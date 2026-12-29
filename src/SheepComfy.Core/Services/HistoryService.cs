// ============================================================================
//  Lambee Art · 羊仔本地 AI 创作台
//  Copyright (c) 2026 Cooku Black (https://github.com/CookuBlack). All rights reserved.
//  Licensed under the Lambee Art Source-Available License 1.0 — output commercial use allowed; software resale prohibited.
//  Author fingerprint: LA-3D83-A9D5-BCCE  ·  CookuBlack  ·  Lambee Art
// ============================================================================
using SheepComfy.Core.Models;

namespace SheepComfy.Core.Services;

/// <summary>
/// 本次会话的生成历史（仅内存保存，退出应用即消失）。
/// 图片本体保存在图库（<see cref="IGalleryService"/>）中，清理历史不会删除本地文件。
/// </summary>
public interface IHistoryService
{
    IReadOnlyList<HistoryEntry> Entries { get; }
    /// <summary>当前会话记录条数（避免只为计数而复制整份快照数组）。</summary>
    int Count { get; }
    event EventHandler? EntriesChanged;

    /// <summary>记录一次生成：图片写入图库，历史条目加入当前会话列表。</summary>
    Task<HistoryEntry> AddAsync(HistoryEntry entry, byte[]? imageBytes, CancellationToken cancellationToken = default);

    Task<byte[]?> GetImageAsync(HistoryEntry entry, CancellationToken cancellationToken = default);

    /// <summary>从会话历史中移除（不删除本地文件）。</summary>
    void Remove(string id);

    /// <summary>从会话历史中批量移除（不删除本地文件）。</summary>
    void RemoveRange(IEnumerable<string> ids);

    /// <summary>清空当前会话历史（不删除本地文件）。</summary>
    void Clear();

    /// <summary>持久化图库：所有生成图片与元信息的真正归属处。</summary>
    IGalleryService Gallery { get; }
}

public sealed class HistoryService : IHistoryService
{
    private readonly List<HistoryEntry> _entries = new();
    private readonly object _lock = new();
    private readonly IGalleryService _gallery;

    public IGalleryService Gallery => _gallery;

    /// <summary>返回快照，避免调用方遍历时与其他线程写入 _entries 竞态。</summary>
    public IReadOnlyList<HistoryEntry> Entries
    {
        get { lock (_lock) return _entries.ToArray(); }
    }

    public int Count
    {
        get { lock (_lock) return _entries.Count; }
    }

    public event EventHandler? EntriesChanged;

    public HistoryService(IGalleryService gallery) => _gallery = gallery;

    public async Task<HistoryEntry> AddAsync(HistoryEntry entry, byte[]? imageBytes,
        CancellationToken cancellationToken = default)
    {
        entry.Id = string.IsNullOrEmpty(entry.Id) ? Guid.NewGuid().ToString("N") : entry.Id;
        if (imageBytes is not null && imageBytes.Length > 0)
        {
            var item = await _gallery.AddAsync(imageBytes, entry, cancellationToken).ConfigureAwait(false);
            entry.ImageFileName = item.FileName;
        }
        lock (_lock)
        {
            _entries.Insert(0, entry);
            if (_entries.Count > 500) _entries.RemoveRange(500, _entries.Count - 500);
        }
        EntriesChanged?.Invoke(this, EventArgs.Empty);
        return entry;
    }

    public async Task<byte[]?> GetImageAsync(HistoryEntry entry, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrEmpty(entry.ImageFileName)) return null;
        var path = _gallery.GetPath(new GalleryItem { FileName = entry.ImageFileName });
        if (!File.Exists(path)) return null;
        try
        {
            return await File.ReadAllBytesAsync(path, cancellationToken).ConfigureAwait(false);
        }
        catch
        {
            return null;
        }
    }

    public void Remove(string id) => RemoveRange(new[] { id });

    public void RemoveRange(IEnumerable<string> ids)
    {
        var idSet = new HashSet<string>(ids.Where(id => !string.IsNullOrWhiteSpace(id)));
        if (idSet.Count == 0) return;

        bool removed;
        lock (_lock)
        {
            removed = _entries.RemoveAll(e => idSet.Contains(e.Id)) > 0;
        }
        // 仅移除会话记录，图库里的本地文件保持不动
        if (removed) EntriesChanged?.Invoke(this, EventArgs.Empty);
    }

    public void Clear()
    {
        bool had;
        lock (_lock)
        {
            had = _entries.Count > 0;
            _entries.Clear();
        }
        if (had) EntriesChanged?.Invoke(this, EventArgs.Empty);
    }
}
