// ============================================================================
//  Lambee Art · 羊仔本地 AI 创作台
//  Copyright (c) 2026 Cooku Black (https://github.com/CookuBlack). All rights reserved.
//  Licensed under the Lambee Art Source-Available License 1.0 — output commercial use allowed; software resale prohibited.
//  Author fingerprint: LA-62E0-ADF6-49D5  ·  CookuBlack  ·  Lambee Art
// ============================================================================
using System.Text.Json;
using SheepComfy.Core.Models;

namespace SheepComfy.Core.Services;

public interface ISettingsService
{
    AppSettings Current { get; }
    string DataRoot { get; }
    event EventHandler? SettingsChanged;
    void Save();
    /// <summary>仅写入磁盘，不触发 SettingsChanged（用于导航顺序等无需全局刷新的事项）。</summary>
    void SaveQuiet();
    void Reload();
}

public sealed class SettingsService : ISettingsService
{
    private readonly string _settingsPath;
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    public AppSettings Current { get; private set; } = new();
    public string DataRoot { get; }
    public event EventHandler? SettingsChanged;

    public SettingsService()
    {
        DataRoot = Path.Combine(AppContext.BaseDirectory, "WorkData");
        Directory.CreateDirectory(DataRoot);
        _settingsPath = Path.Combine(DataRoot, "settings.json");
        Reload();
    }

    public void Reload()
    {
        var existed = File.Exists(_settingsPath);
        try
        {
            if (existed)
            {
                var json = File.ReadAllText(_settingsPath);
                Current = JsonSerializer.Deserialize<AppSettings>(json) ?? new AppSettings();
            }
            else
            {
                Current = new AppSettings();
            }
        }
        catch
        {
            Current = new AppSettings();
            existed = false;
        }

        if (NormalizeAndMigrate(Current) && existed)
            SaveQuiet();
    }

    /// <summary>修复手工编辑 / 旧版本留下的非法或缺失字段，并把旧品牌默认值迁移到 Lambee Art。</summary>
    private static bool NormalizeAndMigrate(AppSettings s)
    {
        var changed = false;

        if (s.Theme is not ("System" or "Dark" or "Light"))
        {
            s.Theme = "System";
            changed = true;
        }
        if (s.Language is null || !s.Language.StartsWith("en", StringComparison.OrdinalIgnoreCase))
        {
            if (s.Language != "zh-CN") { s.Language = "zh-CN"; changed = true; }
        }
        else if (s.Language != "en-US")
        {
            s.Language = "en-US";
            changed = true;
        }

        var mode = s.BackendStartMode;
        if (!s.AutoStartBackend || string.Equals(mode, "Manual", StringComparison.OrdinalIgnoreCase))
        {
            if (s.AutoStartBackend) { s.AutoStartBackend = false; changed = true; }
            if (s.BackendStartMode != "Manual") { s.BackendStartMode = "Manual"; changed = true; }
        }
        else if (!string.Equals(mode, "Auto", StringComparison.OrdinalIgnoreCase))
        {
            s.BackendStartMode = "Auto";
            changed = true;
        }

        if (s.ComfyUIPort is <= 0 or > 65535) { s.ComfyUIPort = 8188; changed = true; }
        if (s.ComfyUIPython is null) { s.ComfyUIPython = "python"; changed = true; }
        if (s.ComfyUIPath is null) { s.ComfyUIPath = string.Empty; changed = true; }
        if (s.ComfyUIArgs is null) { s.ComfyUIArgs = "--listen 127.0.0.1 --preview-method auto"; changed = true; }
        if (s.ModelsDirectory is null) { s.ModelsDirectory = string.Empty; changed = true; }
        if (s.ImageSaveFolder is null) { s.ImageSaveFolder = string.Empty; changed = true; }
        if (s.GallerySourcePath is null) { s.GallerySourcePath = string.Empty; changed = true; }
        if (s.Plugins is null) { s.Plugins = new(); changed = true; }
        for (var i = s.Plugins.Count - 1; i >= 0; i--)
        {
            var key = s.Plugins.ElementAt(i).Key;
            if (string.IsNullOrWhiteSpace(key) || s.Plugins[key] is null)
            {
                s.Plugins.Remove(key);
                changed = true;
            }
        }
        if (s.NavItemOrder is null) { s.NavItemOrder = new(); changed = true; }
        if (s.GalleryFolders is null) { s.GalleryFolders = new(); changed = true; }

        // 旧版默认前缀迁移；用户自定义过的前缀保持不变。
        if (string.IsNullOrWhiteSpace(s.ImageNamePrefix))
        {
            if (s.ImageNamePrefix != "LambeeArt") { s.ImageNamePrefix = "LambeeArt"; changed = true; }
        }
        else if (string.Equals(s.ImageNamePrefix.Trim(), "SheepComfy", StringComparison.OrdinalIgnoreCase))
        {
            s.ImageNamePrefix = "LambeeArt";
            changed = true;
        }

        if (double.IsNaN(s.GalleryImageSize) || double.IsInfinity(s.GalleryImageSize))
        {
            s.GalleryImageSize = 55;
            changed = true;
        }
        else
        {
            var size = Math.Clamp(s.GalleryImageSize, 10, 120);
            if (Math.Abs(size - s.GalleryImageSize) > 0.001) { s.GalleryImageSize = size; changed = true; }
        }

        if (double.IsNaN(s.TotalUsageSeconds) || double.IsInfinity(s.TotalUsageSeconds) || s.TotalUsageSeconds < 0)
        {
            s.TotalUsageSeconds = 0;
            changed = true;
        }
        if (double.IsNaN(s.ResourceBallOffsetX) || double.IsInfinity(s.ResourceBallOffsetX))
        {
            s.ResourceBallOffsetX = 0;
            changed = true;
        }
        if (double.IsNaN(s.ResourceBallOffsetY) || double.IsInfinity(s.ResourceBallOffsetY))
        {
            s.ResourceBallOffsetY = 0;
            changed = true;
        }
        return changed;
    }

    public void Save()
    {
        if (WriteAtomic())
            SettingsChanged?.Invoke(this, EventArgs.Empty);
    }

    public void SaveQuiet() => WriteAtomic();

    /// <summary>先写临时文件再原子替换，避免中途退出 / 磁盘异常把 settings.json 写坏。</summary>
    private bool WriteAtomic()
    {
        try
        {
            Directory.CreateDirectory(DataRoot);
            var temp = _settingsPath + ".tmp";
            File.WriteAllText(temp, JsonSerializer.Serialize(Current, JsonOptions));
            File.Move(temp, _settingsPath, overwrite: true);
            return true;
        }
        catch
        {
            try { File.Delete(_settingsPath + ".tmp"); } catch { }
            return false;
        }
    }
}
