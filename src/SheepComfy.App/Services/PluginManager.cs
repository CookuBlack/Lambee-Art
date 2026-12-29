// ============================================================================
//  Lambee Art · 羊仔本地 AI 创作台
//  Copyright (c) 2026 Cooku Black (https://github.com/CookuBlack). All rights reserved.
//  Licensed under the Lambee Art Source-Available License 1.0 — output commercial use allowed; software resale prohibited.
//  Author fingerprint: LA-157C-1640-B1F4  ·  CookuBlack  ·  Lambee Art
// ============================================================================
using System.Reflection;
using SheepComfy.Core.Models;
using SheepComfy.Core.Plugins;
using SheepComfy.Core.Services;

namespace SheepComfy.App.Services;

/// <summary>
/// 插件发现与生命周期管理。
/// 关键：只读取 manifest 列出插件，只有被启用的插件才加载程序集、创建实例。
/// </summary>
public sealed class PluginManager
{
    private readonly ISettingsService _settings;
    private readonly string _pluginsRoot;
    private readonly Dictionary<string, PluginMetadata> _all = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, ISheepPlugin> _loaded = new(StringComparer.OrdinalIgnoreCase);
    private readonly SemaphoreSlim _lifecycleGate = new(1, 1);

    public IReadOnlyList<PluginMetadata> All => _all.Values.OrderBy(GetOrder).ToList();

    public IReadOnlyList<PluginMetadata> Enabled => All.Where(m => GetState(m.Id).Enabled).ToList();

    public event EventHandler? PluginsChanged;

    public PluginManager(ISettingsService settings)
    {
        _settings = settings;
        _pluginsRoot = Path.Combine(AppContext.BaseDirectory, "plugins");
    }

    public void Discover()
    {
        _all.Clear();
        Directory.CreateDirectory(_pluginsRoot);
        var stateAdded = false;

        foreach (var dir in Directory.GetDirectories(_pluginsRoot))
        {
            var manifestPath = Path.Combine(dir, "plugin.manifest.json");
            if (!File.Exists(manifestPath)) continue;
            try
            {
                var m = JsonSerializer.Deserialize<PluginManifest>(File.ReadAllText(manifestPath));
                if (m is null || string.IsNullOrWhiteSpace(m.Id) || string.IsNullOrWhiteSpace(m.AssemblyFile)) continue;

                _all[m.Id] = new PluginMetadata
                {
                    Id = m.Id,
                    DisplayName = m.DisplayName,
                    Description = m.Description,
                    Group = m.Group,
                    DefaultOrder = m.DefaultOrder,
                    IconKey = m.IconKey,
                    ManifestPath = manifestPath,
                    PluginDirectory = dir,
                    AssemblyFile = m.AssemblyFile,
                    PluginType = m.PluginType
                };

                if (!_settings.Current.Plugins.ContainsKey(m.Id))
                {
                    _settings.Current.Plugins[m.Id] = new PluginState
                    {
                        Enabled = true,
                        Order = m.DefaultOrder
                    };
                    stateAdded = true;
                }
            }
            catch
            {
                // 单个 manifest 损坏不影响其他插件
            }
        }

        if (stateAdded) _settings.SaveQuiet();
        PluginsChanged?.Invoke(this, EventArgs.Empty);
    }

    public PluginState GetState(string id) =>
        _settings.Current.Plugins.TryGetValue(id, out var state) ? state : new PluginState();

    public void SetEnabled(string id, bool enabled)
    {
        GetState(id).Enabled = enabled;
        _settings.Save();
        PluginsChanged?.Invoke(this, EventArgs.Empty);
    }

    public void SetGroup(string id, string group)
    {
        GetState(id).Group = group;
        _settings.Save();
        PluginsChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>直接设置插件排序值（不保存、不发事件，由调用方统一持久化与通知）。</summary>
    public void SetOrder(string id, int order)
    {
        if (!_all.ContainsKey(id)) return;
        GetState(id).Order = order;
    }

    /// <summary>由调用方在批量修改插件状态后触发变更通知（刷新导航与设置页）。</summary>
    public void NotifyChanged() => PluginsChanged?.Invoke(this, EventArgs.Empty);

    public string GetGroup(PluginMetadata metadata) => GetState(metadata.Id).Group ?? metadata.Group;

    public int GetOrder(PluginMetadata metadata) => GetState(metadata.Id).Order;

    public async Task<ISheepPlugin> LoadAsync(PluginMetadata metadata, IPluginContext context)
    {
        await _lifecycleGate.WaitAsync().ConfigureAwait(false);
        try
        {
            if (_loaded.TryGetValue(metadata.Id, out var cached)) return cached;

            var assemblyPath = Path.Combine(metadata.PluginDirectory, metadata.AssemblyFile);
            if (!File.Exists(assemblyPath))
                throw new FileNotFoundException($"插件程序集不存在：{assemblyPath}");

            // 同一程序集可能被多个插件清单共享（如各插件目录都带同一份 SheepComfy.Plugin.Moss.dll），
            // 已加载过同名程序集时直接复用，避免 LoadFrom 抛 “Assembly with same name is already loaded”。
            var assemblyName = AssemblyName.GetAssemblyName(assemblyPath);
            var assembly = AppDomain.CurrentDomain.GetAssemblies()
                .FirstOrDefault(a => string.Equals(a.GetName().Name, assemblyName.Name, StringComparison.OrdinalIgnoreCase));
            if (assembly is null)
                assembly = Assembly.LoadFrom(assemblyPath);
            var type = assembly.GetType(metadata.PluginType)
                       ?? throw new InvalidOperationException($"找不到插件类型 {metadata.PluginType}");
            if (Activator.CreateInstance(type) is not ISheepPlugin plugin)
                throw new InvalidOperationException($"{metadata.PluginType} 未实现 ISheepPlugin");

            await plugin.InitializeAsync(context).ConfigureAwait(false);
            _loaded[metadata.Id] = plugin;
            return plugin;
        }
        finally
        {
            _lifecycleGate.Release();
        }
    }

    public ISheepPlugin? GetLoaded(string id) =>
        _loaded.TryGetValue(id, out var plugin) ? plugin : null;

    public async Task UnloadAsync(string id)
    {
        await _lifecycleGate.WaitAsync().ConfigureAwait(false);
        try
        {
            await UnloadCoreAsync(id).ConfigureAwait(false);
        }
        finally
        {
            _lifecycleGate.Release();
        }
    }

    private async Task UnloadCoreAsync(string id)
    {
        if (!_loaded.Remove(id, out var plugin)) return;
        try
        {
            await plugin.ShutdownAsync().ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            AppLog.Write($"插件卸载异常：{id}", ex);
        }
    }

    public async Task UnloadAllAsync()
    {
        await _lifecycleGate.WaitAsync().ConfigureAwait(false);
        try
        {
            foreach (var id in _loaded.Keys.ToList())
                await UnloadCoreAsync(id).ConfigureAwait(false);
        }
        finally
        {
            _lifecycleGate.Release();
        }
    }
}
