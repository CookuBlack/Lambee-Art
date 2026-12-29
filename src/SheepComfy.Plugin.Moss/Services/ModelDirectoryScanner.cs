// ============================================================================
//  Lambee Art · 羊仔本地 AI 创作台
//  Copyright (c) 2026 Cooku Black (https://github.com/CookuBlack). All rights reserved.
//  Licensed under the Lambee Art Source-Available License 1.0 — output commercial use allowed; software resale prohibited.
//  Author fingerprint: LA-7434-F217-5A4C  ·  CookuBlack  ·  Lambee Art
// ============================================================================
using System.Collections.Concurrent;

namespace SheepComfy.Plugin.Moss.Services;

/// <summary>
/// 从设置的 ComfyUI models 目录扫描模型文件，生成与 ComfyUI 模型名一致的相对路径。
/// 支持多个候选子目录（如 unet 与 diffusion_models、clip 与 text_encoders）。
/// </summary>
public static class ModelDirectoryScanner
{
    /// <summary>
    /// 读取 safetensors 模型头可能达数 MB，模型列表刷新 / 页面切换时反复解析同一文件很浪费；
    /// 用 路径 + 大小 + 修改时间 缓存判定结果，模型文件被替换后自动失效。
    /// </summary>
    private static readonly ConcurrentDictionary<string, (long Length, long Ticks, bool IsMoss)> UnetHeaderCache = new(StringComparer.OrdinalIgnoreCase);

    private static readonly string[] ModelExtensions =
    {
        ".safetensors", ".ckpt", ".pt", ".pth", ".bin", ".gguf"
    };

    public static IReadOnlyList<string> Scan(string? modelsRoot, params string[] subfolders)
    {
        var result = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (string.IsNullOrWhiteSpace(modelsRoot) || !Directory.Exists(modelsRoot))
            return result;

        foreach (var sub in subfolders)
        {
            var dir = Path.Combine(modelsRoot, sub);
            if (!Directory.Exists(dir)) continue;

            try
            {
                foreach (var file in Directory.EnumerateFiles(dir, "*", SearchOption.AllDirectories))
                {
                    if (!ModelExtensions.Contains(Path.GetExtension(file), StringComparer.OrdinalIgnoreCase))
                        continue;

                    // ComfyUI 的模型名是相对对应子目录的路径，Windows 下用反斜杠分隔。
                    var rel = Path.GetRelativePath(dir, file).Replace('/', '\\');
                    if (seen.Add(rel))
                        result.Add(rel);
                }
            }
            catch
            {
                // 单个子目录不可读时跳过，不影响其他目录
            }
        }

        result.Sort(StringComparer.OrdinalIgnoreCase);
        return result;
    }

    /// <summary>
    /// 只保留与 MOSS 工作流兼容的 UNet 模型（隐藏如超分 / 其它架构的模型，避免选了之后生成才报错）。
    /// 无法识别的格式（非 safetensors、文件头读取失败）一律保留。
    /// </summary>
    public static IReadOnlyList<string> FilterCompatibleUnets(string? modelsRoot, IReadOnlyList<string> candidates, out int hidden)
    {
        hidden = 0;
        var result = new List<string>(candidates.Count);
        foreach (var name in candidates)
        {
            if (IsMossUnet(modelsRoot, name)) result.Add(name);
            else hidden++;
        }
        return result;
    }

    /// <summary>读取 safetensors 头部 JSON，判断是否为 MOSS 架构的完整 UNet。</summary>
    public static bool IsMossUnet(string? modelsRoot, string relativeName)
    {
        if (string.IsNullOrWhiteSpace(modelsRoot) || string.IsNullOrWhiteSpace(relativeName)) return true;
        if (!relativeName.EndsWith(".safetensors", StringComparison.OrdinalIgnoreCase)) return true;

        foreach (var sub in new[] { "diffusion_models", "unet" })
        {
            var path = Path.Combine(modelsRoot, sub, relativeName);
            if (!File.Exists(path)) continue;

            FileInfo info;
            try { info = new FileInfo(path); } catch { continue; }
            if (UnetHeaderCache.TryGetValue(path, out var cached) &&
                cached.Length == info.Length && cached.Ticks == info.LastWriteTimeUtc.Ticks)
                return cached.IsMoss;

            try
            {
                using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
                Span<byte> lengthBytes = stackalloc byte[8];
                if (fs.Read(lengthBytes) < 8) return true;

                var length = BitConverter.ToInt64(lengthBytes);
                if (length <= 0 || length > 64 * 1024 * 1024) return true;

                var buffer = new byte[length];
                var read = 0;
                while (read < length)
                {
                    var n = fs.Read(buffer, read, (int)(length - read));
                    if (n <= 0) break;
                    read += n;
                }

                var header = System.Text.Encoding.UTF8.GetString(buffer, 0, read);
                // MOSS UNet 特征：layers.N.proj.* + text_embedder.*；LoRA 文件带 .lora_A. 不算完整模型
                var isMoss = header.Contains("\"layers.0.proj.", StringComparison.Ordinal)
                             && header.Contains("\"text_embedder.", StringComparison.Ordinal)
                             && !header.Contains(".lora_A.", StringComparison.Ordinal);
                if (UnetHeaderCache.Count > 4096) UnetHeaderCache.Clear();
                UnetHeaderCache[path] = (info.Length, info.LastWriteTimeUtc.Ticks, isMoss);
                return isMoss;
            }
            catch
            {
                return true;
            }
        }

        return true;
    }
}
