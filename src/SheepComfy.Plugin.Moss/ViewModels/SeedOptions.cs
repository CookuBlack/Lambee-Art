// ============================================================================
//  Lambee Art · 羊仔本地 AI 创作台
//  Copyright (c) 2026 Cooku Black (https://github.com/CookuBlack). All rights reserved.
//  Licensed under the Lambee Art Source-Available License 1.0 — output commercial use allowed; software resale prohibited.
//  Author fingerprint: LA-7A08-071D-A7AA  ·  CookuBlack  ·  Lambee Art
// ============================================================================
using System.Collections.ObjectModel;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Input;
using SheepComfy.Core.Models;

namespace SheepComfy.Plugin.Moss;

/// <summary>种子的三种使用方式。</summary>
public enum SeedMode
{
    /// <summary>每次生成都随机。</summary>
    Random,

    /// <summary>每次生成在上一次基础上 +1。</summary>
    Increment,

    /// <summary>固定使用当前种子。</summary>
    Fixed
}

/// <summary>暴露统一种子面板所需状态的 ViewModel 契约。</summary>
public interface ISeedViewModel
{
    SeedOptions SeedOptions { get; }
}

/// <summary>
/// 所有生成模式共用的种子状态、历史随机数与种子模式。
/// 历史列表全局共享（WorkData/recent-seeds.json），各插件实时同步，兼容迁移 Moss 旧私有历史。
/// </summary>
public sealed class SeedOptions : ViewModelBase
{
    private static readonly object HistoryLock = new();
    private static readonly ObservableCollection<long> SharedRecentSeeds = new();
    private static string? _sharedHistoryPath;
    private static bool _historyLoaded;

    private long _seed;
    private string _seedText;
    private SeedMode _seedMode = SeedMode.Random;
    private bool _seedRefreshedManually;

    public SeedOptions(string pluginDataDirectory, long defaultSeed = 123456789)
    {
        _seed = defaultSeed;
        _seedText = defaultSeed.ToString();

        RandomSeedCommand = new RelayCommand(_ =>
        {
            // 点随机按钮只刷新输入框，不计入历史；真正生成时才记录
            _seedRefreshedManually = true;
            Seed = NewRandomSeed();
            IsSeedHistoryOpen = false;
        });
        SetSeedModeCommand = new RelayCommand(o =>
        {
            if (o is SeedMode mode) SeedMode = mode;
        });
        ApplyRecentSeedCommand = new RelayCommand(o =>
        {
            long? value = o switch
            {
                long l => l,
                string s when long.TryParse(s.Trim(), out var parsed) => parsed,
                _ => null
            };
            if (value is null) return;
            _seedRefreshedManually = true;
            Seed = value.Value;
            IsSeedHistoryOpen = false;
        });

        EnsureHistoryLoaded(pluginDataDirectory);
    }

    public long Seed
    {
        get => _seed;
        set
        {
            if (SetProperty(ref _seed, value))
            {
                _seedText = value.ToString();
                OnPropertyChanged(nameof(SeedText));
            }
        }
    }

    /// <summary>种子输入框文本：允许编辑过程中出现空串或非法字符，合法时同步到 <see cref="Seed"/>。</summary>
    public string SeedText
    {
        get => _seedText;
        set
        {
            var text = value ?? string.Empty;
            if (!SetProperty(ref _seedText, text)) return;
            if (long.TryParse(text.Trim(), out var parsed))
            {
                _seedRefreshedManually = true;
                _seed = parsed;
                OnPropertyChanged(nameof(Seed));
            }
        }
    }

    /// <summary>种子模式：随机 / 自动 +1 / 固定。</summary>
    public SeedMode SeedMode
    {
        get => _seedMode;
        set
        {
            if (SetProperty(ref _seedMode, value))
            {
                OnPropertyChanged(nameof(SeedModeText));
                OnPropertyChanged(nameof(IsSeedRandom));
                OnPropertyChanged(nameof(IsSeedIncrement));
                OnPropertyChanged(nameof(IsSeedFixed));
                IsSeedHistoryOpen = false;
            }
        }
    }

    public string SeedModeText => SeedMode switch
    {
        SeedMode.Random => "随机",
        SeedMode.Increment => "自动 +1",
        _ => "固定"
    };

    public bool IsSeedRandom
    {
        get => SeedMode == SeedMode.Random;
        set { if (value) SeedMode = SeedMode.Random; }
    }

    public bool IsSeedIncrement
    {
        get => SeedMode == SeedMode.Increment;
        set { if (value) SeedMode = SeedMode.Increment; }
    }

    public bool IsSeedFixed
    {
        get => SeedMode == SeedMode.Fixed;
        set { if (value) SeedMode = SeedMode.Fixed; }
    }

    private bool _historyOpen;
    public bool IsSeedHistoryOpen
    {
        get => _historyOpen;
        set => SetProperty(ref _historyOpen, value);
    }

    public ObservableCollection<long> RecentSeeds => SharedRecentSeeds;

    public ICommand RandomSeedCommand { get; }
    public ICommand SetSeedModeCommand { get; }
    public ICommand ApplyRecentSeedCommand { get; }

    /// <summary>
    /// 按种子模式决定本次生成使用的种子。
    /// <paramref name="queuedSeed"/> 为 true 表示该任务来自生成队列：自动 +1 已在入队时推进过，这里不再重复递增。
    /// </summary>
    public void ApplySeedMode(bool queuedSeed = false)
    {
        switch (SeedMode)
        {
            case SeedMode.Random:
                // 随机模式下若用户刚点过随机按钮或手动改过种子，则沿用输入框里的值，否则生成新的随机数
                if (!_seedRefreshedManually) Seed = NewRandomSeed();
                break;
            case SeedMode.Increment:
                if (!queuedSeed) Seed += 1;
                break;
        }
        _seedRefreshedManually = false;
    }

    /// <summary>清除「用户刚手动刷新过种子」标记（恢复默认时调用）。</summary>
    public void ClearManualSeedFlag() => _seedRefreshedManually = false;

    /// <summary>记录最近使用的种子（最多保留 5 条，跨插件共享并持久化）。</summary>
    public void RememberSeed(long seed)
    {
        var dispatcher = Application.Current?.Dispatcher;
        if (dispatcher is null || dispatcher.CheckAccess())
        {
            AddRecent(seed);
        }
        else
        {
            dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Background,
                new Action(() => AddRecent(seed)));
        }
    }

    private static void AddRecent(long seed)
    {
        lock (HistoryLock)
        {
            SharedRecentSeeds.Remove(seed);
            SharedRecentSeeds.Insert(0, seed);
            while (SharedRecentSeeds.Count > 5) SharedRecentSeeds.RemoveAt(SharedRecentSeeds.Count - 1);
            SaveHistory();
        }
    }

    public static long NewRandomSeed() => Random.Shared.NextInt64(1, 999_999_999_999_999);

    private static void EnsureHistoryLoaded(string pluginDataDirectory)
    {
        lock (HistoryLock)
        {
            if (_historyLoaded) return;
            _historyLoaded = true;

            // Plugins/{id} 向上两级即 WorkData；历史在所有插件间共享
            var sharedPath = Path.GetFullPath(Path.Combine(pluginDataDirectory, "..", "..", "recent-seeds.json"));
            _sharedHistoryPath = sharedPath;
            SharedRecentSeeds.CollectionChanged += (_, _) => SaveHistory();

            var candidates = new List<string> { sharedPath };
            // 兼容迁移旧版各插件私有目录下的 recent-seeds.json（如 Moss），与插件初始化顺序无关
            var pluginsRoot = Directory.GetParent(pluginDataDirectory)?.FullName;
            if (pluginsRoot is not null && Directory.Exists(pluginsRoot))
                candidates.AddRange(Directory.GetDirectories(pluginsRoot)
                    .Select(dir => Path.Combine(dir, "recent-seeds.json")));

            foreach (var path in candidates)
            {
                if (!File.Exists(path)) continue;
                try
                {
                    var list = JsonSerializer.Deserialize<List<long>>(File.ReadAllText(path));
                    if (list is null) continue;
                    foreach (var seed in list.Take(5))
                    {
                        if (SharedRecentSeeds.Contains(seed)) continue;
                        SharedRecentSeeds.Add(seed);
                        while (SharedRecentSeeds.Count > 5) SharedRecentSeeds.RemoveAt(SharedRecentSeeds.Count - 1);
                    }
                }
                catch
                {
                    // 忽略损坏的历史文件
                }
            }
            if (!File.Exists(sharedPath) && SharedRecentSeeds.Count > 0) SaveHistory();
        }
    }

    private static void SaveHistory()
    {
        if (_sharedHistoryPath is null) return;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_sharedHistoryPath)!);
            File.WriteAllText(_sharedHistoryPath,
                JsonSerializer.Serialize(SharedRecentSeeds.ToList(), new JsonSerializerOptions { WriteIndented = true }));
        }
        catch
        {
            // 忽略写入失败
        }
    }
}
