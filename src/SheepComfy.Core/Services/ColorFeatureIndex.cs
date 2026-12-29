// ============================================================================
//  Lambee Art · 羊仔本地 AI 创作台
//  Copyright (c) 2026 Cooku Black (https://github.com/CookuBlack). All rights reserved.
//  Licensed under the Lambee Art Source-Available License 1.0 — output commercial use allowed; software resale prohibited.
//  Author fingerprint: LA-2347-38F8-44F7  ·  CookuBlack  ·  Lambee Art
// ============================================================================
using System.Text.Json;
using SheepComfy.Core.Models;

namespace SheepComfy.Core.Services;

/// <summary>
/// 图像色彩特征索引：以完整路径为键持久化到数据目录的 color-features.json，
/// 校验文件长度与修改时间，文件变化后自动重新计算；后台写盘不阻塞界面。
/// </summary>
public sealed class ColorFeatureIndex
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = false,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    private readonly string _filePath;
    private readonly Dictionary<string, ImageColorFeature> _features = new(StringComparer.OrdinalIgnoreCase);
    private readonly object _gate = new();
    private readonly object _saveGate = new();
    private bool _dirty;

    public ColorFeatureIndex(string dataRoot)
    {
        _filePath = Path.Combine(dataRoot, "color-features.json");
        Load();
    }

    public int Count
    {
        get { lock (_gate) return _features.Count; }
    }

    private void Load()
    {
        try
        {
            if (!File.Exists(_filePath)) return;
            var json = File.ReadAllText(_filePath);
            var list = JsonSerializer.Deserialize<List<ImageColorFeature>>(json, JsonOptions);
            if (list is null) return;
            foreach (var item in list)
            {
                if (string.IsNullOrWhiteSpace(item.Path)) continue;
                _features[item.Path] = item;
            }
        }
        catch
        {
            // 索引文件损坏时视为空，后续按需重建
            _features.Clear();
        }
    }

    /// <summary>取缓存特征：只有文件长度与修改时间完全一致才视为有效。</summary>
    public bool TryGet(string path, long length, long writeTicks, out ImageColorFeature feature)
    {
        lock (_gate)
        {
            if (_features.TryGetValue(path, out var cached)
                && cached.Length == length
                && cached.WriteTicks == writeTicks
                && cached.Colors.Count > 0)
            {
                feature = cached;
                return true;
            }
        }
        feature = null!;
        return false;
    }

    public void Set(ImageColorFeature feature)
    {
        if (string.IsNullOrWhiteSpace(feature.Path)) return;
        lock (_gate)
        {
            _features[feature.Path] = feature;
            _dirty = true;
        }
    }

    /// <summary>把索引写入磁盘（先写临时文件再替换，避免中途退出留下半截 JSON）。</summary>
    public void Save()
    {
        lock (_saveGate)
        {
            List<ImageColorFeature> snapshot;
            lock (_gate)
            {
                if (!_dirty) return;
                _dirty = false;
                snapshot = _features.Values.ToList();
            }

            try
            {
                var dir = Path.GetDirectoryName(_filePath);
                if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
                var temp = _filePath + ".tmp";
                File.WriteAllText(temp, JsonSerializer.Serialize(snapshot, JsonOptions));
                File.Move(temp, _filePath, overwrite: true);
            }
            catch
            {
                // 写盘失败时保留脏标记，下次还有机会落盘；不影响当前会话内的色彩搜索
                lock (_gate) _dirty = true;
            }
        }
    }
}