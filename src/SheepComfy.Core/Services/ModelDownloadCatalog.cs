// ============================================================================
//  Lambee Art · 羊仔本地 AI 创作台
//  Copyright (c) 2026 Cooku Black (https://github.com/CookuBlack). All rights reserved.
//  Licensed under the Lambee Art Source-Available License 1.0 — output commercial use allowed; software resale prohibited.
//  Author fingerprint: LA-F63C-8FE3-3ACB  ·  CookuBlack  ·  Lambee Art
// ============================================================================
using System.IO;

namespace SheepComfy.Core.Services;

/// <summary>一个模型下载入口：标签 + 地址（ModelScope / HuggingFace 镜像 / 原站 / GGUF）。</summary>
public sealed record ModelDownloadLink(string Label, string Url, string Kind = "mirror");

/// <summary>
/// 一个可选的模型版本：文件名、大小、应放入的 ComfyUI 子目录及可选下载源。
/// Tag 用于在界面上标注「推荐 / 备选 / 低显存」等，同一分组内只需要安装其中一个版本。
/// </summary>
public sealed record ModelDownloadItem(
    string Name,
    string Role,
    string FileName,
    string SizeText,
    string TargetFolder,
    IReadOnlyList<ModelDownloadLink> Links,
    IReadOnlyList<string>? InstalledCandidates = null,
    string Tag = "");

/// <summary>
/// 一个必需的模型组件（主模型 / 文本编码器 / VAE）。组件内的 Options 是可选版本，任选其一安装即可。
/// </summary>
public sealed record ModelDownloadSlot(string Name, string Hint, IReadOnlyList<ModelDownloadItem> Options);

/// <summary>按工作流分组的基础模型下载清单：每组由若干「任选其一」的组件构成。</summary>
public sealed record ModelDownloadGroup(string Id, string Name, string Note, IReadOnlyList<ModelDownloadSlot> Slots)
{
    /// <summary>展开后的全部可选版本条目。</summary>
    public IEnumerable<ModelDownloadItem> Items => Slots.SelectMany(s => s.Options);
}

/// <summary>
/// 本地工作流的「基本模型」下载目录：只收录真实可达的官方 / 镜像页面与文件地址。
/// 优先提供 ModelScope 与 HuggingFace 镜像（hf-mirror.com），覆盖原版 BF16、INT8 与 GGUF 量化版本。
/// 每个组件下的多个版本是「任选其一」，不是全部都要下载。
/// </summary>
public static class ModelDownloadCatalog
{
    private const string HfMirror = "https://hf-mirror.com";
    private const string ModelScope = "https://www.modelscope.cn/models";

    private static string Ms(string repo, string path) => $"{ModelScope}/{repo}/resolve/master/{path}";
    private static string Mirror(string repo, string path) => $"{HfMirror}/{repo}/resolve/main/{path}";
    private static string MirrorRepo(string repo) => $"{HfMirror}/{repo}";
    private static string MsRepo(string repo) => $"{ModelScope}/{repo}";

    // hf-mirror 不支持 /tree/main 目录页（会返回 403），仓库页直接使用根路径；原站地址统一改写为镜像地址。
    private static ModelDownloadLink L(string label, string url, string kind = "mirror")
    {
        if (url.StartsWith("https://huggingface.co/", StringComparison.OrdinalIgnoreCase))
        {
            url = HfMirror + url["https://huggingface.co".Length..];
            if (kind == "huggingface") kind = "mirror";
            if (label.StartsWith("HF 原站", StringComparison.Ordinal)) label = "HF 镜像";
        }
        return new(label, url, kind);
    }

    private const string KreaRepo = "Comfy-Org/Krea-2";
    private static IReadOnlyList<ModelDownloadLink> KreaLinks(string folder, string fileName) => new[]
    {
        L("HF 镜像（推荐）", Mirror(KreaRepo, $"{folder}/{fileName}")),
        L("ModelScope 官方", Ms(KreaRepo, $"{folder}/{fileName}"), "modelscope")
    };

    private static IReadOnlyList<ModelDownloadGroup> DeduplicateLinks(IReadOnlyList<ModelDownloadGroup> groups) =>
        groups.Select(g => g with
        {
            Slots = g.Slots.Select(s => s with
            {
                Options = s.Options.Select(o => o with
                {
                    Links = o.Links
                        .GroupBy(l => l.Url, StringComparer.OrdinalIgnoreCase)
                        .Select(x => x.First())
                        .ToList()
                }).ToList()
            }).ToList()
        }).ToList();

    private static string[] Paths(string folder, string fileName) => folder switch
    {
        "diffusion_models" => new[] { $"diffusion_models/{fileName}", $"unet/{fileName}" },
        "text_encoders" => new[] { $"text_encoders/{fileName}", $"clip/{fileName}" },
        _ => new[] { $"{folder}/{fileName}" }
    };

    public static IReadOnlyList<ModelDownloadGroup> All { get; } =
        DeduplicateLinks(BuildAll().OrderBy(g => string.Equals(g.Id, "loras", StringComparison.OrdinalIgnoreCase) ? 0 : 1).ToList());

    public static ModelDownloadGroup? Find(string id) =>
        All.FirstOrDefault(g => string.Equals(g.Id, id, StringComparison.OrdinalIgnoreCase));

    /// <summary>判断某个模型条目是否已安装（支持通配符与多个候选相对路径）。</summary>
    public static bool IsInstalled(string? modelsRoot, ModelDownloadItem item)
    {
        if (string.IsNullOrWhiteSpace(modelsRoot) || !Directory.Exists(modelsRoot)) return false;

        var candidates = item.InstalledCandidates is { Count: > 0 }
            ? item.InstalledCandidates
            : Paths(item.TargetFolder, item.FileName);

        foreach (var candidate in candidates)
        {
            var rel = candidate.Replace('/', Path.DirectorySeparatorChar);
            var full = Path.Combine(modelsRoot, rel);
            var dir = Path.GetDirectoryName(full);
            if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir)) continue;

            var pattern = Path.GetFileName(full);
            try
            {
                if (pattern.Contains('*') || pattern.Contains('?'))
                {
                    if (Directory.EnumerateFiles(dir, pattern).Any()) return true;
                }
                else if (File.Exists(full))
                {
                    return true;
                }
            }
            catch
            {
                // 单个目录不可读时跳过
            }
        }
        return false;
    }

    /// <summary>返回一个组件下已经安装的所有版本（任意一个即代表该组件已就绪）。</summary>
    public static IReadOnlyList<ModelDownloadItem> GetInstalledOptions(string? modelsRoot, ModelDownloadSlot slot) =>
        slot.Options.Where(o => IsInstalled(modelsRoot, o)).ToList();

    public static bool IsSlotReady(string? modelsRoot, ModelDownloadSlot slot) =>
        slot.Options.Any(o => IsInstalled(modelsRoot, o));

    private static IReadOnlyList<ModelDownloadGroup> BuildAll() => new List<ModelDownloadGroup>
    {
        new("anima", "Anima Turbo v1.2（动漫插画 · 文生图 / 图生图）",
            "主模型、文本编码器各「任选 1 个版本」即可，再配 VAE 就能使用；官方原版为 BF16，低显存可选 GGUF。推荐 8 步 · CFG 1.0 · euler · simple。",
            new List<ModelDownloadSlot>
            {
                new("主模型", "任选 1 个版本；推荐 v1.2 原版 BF16，低显存可选 GGUF（需 ComfyUI-GGUF）",
                    new List<ModelDownloadItem>
                    {
                        new("v1.2 原版 BF16", "官方主推 · 4.18 GB", "anima-turbo-v1.2.safetensors", "4.18 GB", "diffusion_models",
                            new[]
                            {
                                L("ModelScope 官方", Ms("circlestone-labs/Anima", "split_files/diffusion_models/anima-turbo-v1.2.safetensors"), "modelscope"),
                                L("HF 镜像", Mirror("circlestone-labs/Anima", "split_files/diffusion_models/anima-turbo-v1.2.safetensors")),
                                L("HF 原站", "https://huggingface.co/circlestone-labs/Anima/resolve/main/split_files/diffusion_models/anima-turbo-v1.2.safetensors", "huggingface")
                            }, null, "推荐"),
                        new("v1.2b 原版 BF16", "官方另一版 · 4.18 GB", "anima-turbo-v1.2b.safetensors", "4.18 GB", "diffusion_models",
                            new[]
                            {
                                L("ModelScope 官方", Ms("circlestone-labs/Anima", "split_files/diffusion_models/anima-turbo-v1.2b.safetensors"), "modelscope"),
                                L("HF 镜像", Mirror("circlestone-labs/Anima", "split_files/diffusion_models/anima-turbo-v1.2b.safetensors"))
                            }, null, "备选"),
                        new("GGUF 量化版", "1.38–2.26 GB · 需 ComfyUI-GGUF，选一个量化档即可",
                            "anima-turbo-v1.2-Q4_K.gguf", "1.38–2.26 GB", "diffusion_models",
                            new[]
                            {
                                L("GGUF Q4_K · 1.4 GB", Mirror("Pentium95/Anima-Turbo-v1.2-GGUF", "anima-turbo-v1.2-Q4_K.gguf"), "gguf"),
                                L("Q5_K · 1.6 GB", Mirror("Pentium95/Anima-Turbo-v1.2-GGUF", "anima-turbo-v1.2-Q5_K.gguf"), "gguf"),
                                L("Q6_K · 1.8 GB", Mirror("Pentium95/Anima-Turbo-v1.2-GGUF", "anima-turbo-v1.2-Q6_K.gguf"), "gguf"),
                                L("Q8_0 · 2.3 GB", Mirror("Pentium95/Anima-Turbo-v1.2-GGUF", "anima-turbo-v1.2-Q8_0.gguf"), "gguf")
                            },
                            new[] { "diffusion_models/anima-turbo-v1.2*.gguf", "unet/anima-turbo-v1.2*.gguf" }, "低显存")
                    }),
                new("文本编码器", "任选 1 个版本；原版 BF16 即可，低显存可选 GGUF（需 ComfyUI-GGUF）",
                    new List<ModelDownloadItem>
                    {
                        new("Qwen3-0.6B 原版 BF16", "官方原版 · 1.14 GB", "qwen_3_06b_base.safetensors", "1.14 GB", "text_encoders",
                            new[]
                            {
                                L("ModelScope 官方", Ms("circlestone-labs/Anima", "split_files/text_encoders/qwen_3_06b_base.safetensors"), "modelscope"),
                                L("HF 镜像", Mirror("circlestone-labs/Anima", "split_files/text_encoders/qwen_3_06b_base.safetensors"))
                            }, null, "推荐"),
                        new("Qwen3-0.6B GGUF 量化版", "378–610 MB · 需 ComfyUI-GGUF，选一个量化档即可",
                            "Qwen3-0.6B-Base.Q8_0.gguf", "378–610 MB", "text_encoders",
                            new[]
                            {
                                L("GGUF Q8_0 · 610 MB", Mirror("mradermacher/Qwen3-0.6B-Base-GGUF", "Qwen3-0.6B-Base.Q8_0.gguf"), "gguf"),
                                L("Q4_K_M · 378 MB", Mirror("mradermacher/Qwen3-0.6B-Base-GGUF", "Qwen3-0.6B-Base.Q4_K_M.gguf"), "gguf"),
                                L("仓库列表", MirrorRepo("mradermacher/Qwen3-0.6B-Base-GGUF"), "gguf")
                            },
                            new[] { "text_encoders/Qwen3-0.6B-Base*.gguf", "clip/Qwen3-0.6B-Base*.gguf" }, "低显存")
                    }),
                new("VAE", "必需组件，仅 1 个版本",
                    new List<ModelDownloadItem>
                    {
                        new("Qwen-Image VAE", "官方原版 · 242 MB", "qwen_image_vae.safetensors", "242 MB", "vae",
                            new[]
                            {
                                L("ModelScope 官方", Ms("circlestone-labs/Anima", "split_files/vae/qwen_image_vae.safetensors"), "modelscope"),
                                L("HF 镜像", Mirror("circlestone-labs/Anima", "split_files/vae/qwen_image_vae.safetensors"))
                            })
                    })
            }),

        new("zimage", "Z-Image Turbo（文生图 / 图生图 / 边缘控制 / 局部修复）",
            "主模型、文本编码器各「任选 1 个版本」，再配 VAE 即可；当前工作流默认 INT8 + FP8 Mixed，显存有限可选低显存版本。",
            new List<ModelDownloadSlot>
            {
                new("主模型", "任选 1 个版本；推荐 INT8 ConvRot（当前工作流默认），显存充足可选原版 BF16",
                    new List<ModelDownloadItem>
                    {
                        new("INT8 ConvRot", "5.91 GB", "z_image_turbo_int8_convrot.safetensors", "5.91 GB", "diffusion_models",
                            new[]
                            {
                                L("HF 镜像", Mirror("Comfy-Org/Z-Image-Turbo", "split_files/diffusion_models/z_image_turbo_int8_convrot.safetensors")),
                                L("ModelScope 官方", MsRepo("Tongyi-MAI/Z-Image-Turbo"), "modelscope")
                            },
                            new[]
                            {
                                "diffusion_models/z_image_turbo_int8_convrot.safetensors",
                                "diffusion_models/z-image-tubro-int8Convrot/z_image_turbo_int8_convrot.safetensors",
                                "unet/z_image_turbo_int8_convrot.safetensors"
                            }, "推荐"),
                        new("BF16 原版", "11.74 GB", "z_image_turbo_bf16.safetensors", "11.74 GB", "diffusion_models",
                            new[]
                            {
                                L("HF 镜像", Mirror("Comfy-Org/Z-Image-Turbo", "split_files/diffusion_models/z_image_turbo_bf16.safetensors")),
                                L("ModelScope 官方", MsRepo("Tongyi-MAI/Z-Image-Turbo"), "modelscope")
                            }, null, "原版"),
                        new("NVFP4 / GGUF", "4.30 GB 起", "z_image_turbo_nvfp4.safetensors", "4.30 GB 起", "diffusion_models",
                            new[]
                            {
                                L("NVFP4 · 4.3 GB", Mirror("Comfy-Org/Z-Image-Turbo", "split_files/diffusion_models/z_image_turbo_nvfp4.safetensors")),
                                L("GGUF 仓库（unsloth）", MirrorRepo("unsloth/Z-Image-Turbo-GGUF"), "gguf")
                            },
                            new[]
                            {
                                "diffusion_models/z_image_turbo_nvfp4.safetensors",
                                "diffusion_models/*z*image*turbo*.gguf",
                                "unet/*z*image*turbo*.gguf"
                            }, "低显存")
                    }),
                new("文本编码器", "任选 1 个版本；推荐 FP8 Mixed（当前工作流默认），省显存可选 FP4 Mixed",
                    new List<ModelDownloadItem>
                    {
                        new("Qwen3-4B FP8 Mixed", "5.37 GB", "qwen_3_4b_fp8_mixed.safetensors", "5.37 GB", "text_encoders",
                            new[]
                            {
                                L("HF 镜像", Mirror("Comfy-Org/Z-Image-Turbo", "split_files/text_encoders/qwen_3_4b_fp8_mixed.safetensors"))
                            },
                            new[]
                            {
                                "text_encoders/qwen_3_4b_fp8_mixed.safetensors",
                                "text_encoders/qwen_3_4b_fp8_mixed_Zimage.safetensors",
                                "clip/qwen_3_4b_fp8_mixed.safetensors",
                                "clip/qwen_3_4b_fp8_mixed_Zimage.safetensors"
                            }, "推荐"),
                        new("Qwen3-4B BF16", "7.67 GB", "qwen_3_4b.safetensors", "7.67 GB", "text_encoders",
                            new[]
                            {
                                L("BF16 · 7.67 GB", Mirror("Comfy-Org/Z-Image-Turbo", "split_files/text_encoders/qwen_3_4b.safetensors"))
                            },
                            new[] { "text_encoders/qwen_3_4b.safetensors", "clip/qwen_3_4b.safetensors" }, "原版"),
                        new("Qwen3-4B FP4 Mixed", "3.32 GB", "qwen_3_4b_fp4_mixed.safetensors", "3.32 GB", "text_encoders",
                            new[]
                            {
                                L("FP4 Mixed · 3.32 GB", Mirror("Comfy-Org/Z-Image-Turbo", "split_files/text_encoders/qwen_3_4b_fp4_mixed.safetensors"))
                            },
                            new[] { "text_encoders/qwen_3_4b_fp4_mixed.safetensors", "clip/qwen_3_4b_fp4_mixed.safetensors" }, "省显存")
                    }),
                new("VAE", "必需组件，与图像放大共用同一个 VAE",
                    new List<ModelDownloadItem>
                    {
                        new("ae.safetensors", "320 MB", "ae.safetensors", "320 MB", "vae",
                            new[]
                            {
                                L("HF 镜像", Mirror("Comfy-Org/Z-Image-Turbo", "split_files/vae/ae.safetensors"))
                            })
                    })
            }),

        new("qwen", "Qwen Image 2.1 Turbo（文生图 / 图像编辑 / 扩图 / 重绘 / 移除）",
            "主模型、文本编码器各「任选 1 个版本」，再配 VAE 即可；官方原版为 BF16，ComfyUI 推荐使用拆分好的 INT8 / BF16 / W4A8 单文件。",
            new List<ModelDownloadSlot>
            {
                new("主模型", "任选 1 个版本；推荐 Turbo INT8（当前工作流默认），显存充足可选 BF16",
                    new List<ModelDownloadItem>
                    {
                        new("Turbo INT8 ConvRot", "6.92 GB", "qwen_image_2.1_turbo_int8_convrot.safetensors", "6.92 GB", "diffusion_models",
                            new[]
                            {
                                L("HF 镜像", Mirror("Comfy-Org/Qwen-Image-2.1", "diffusion_models/qwen_image_2.1_turbo_int8_convrot.safetensors")),
                                L("ModelScope 官方", MsRepo("Qwen/Qwen-Image-2.1-Turbo"), "modelscope")
                            },
                            new[]
                            {
                                "diffusion_models/qwen_image_2.1_turbo_int8_convrot.safetensors",
                                "diffusion_models/Qwen image-2.1-Tubro/qwen_image_2.1_turbo_int8_convrot.safetensors",
                                "unet/qwen_image_2.1_turbo_int8_convrot.safetensors"
                            }, "推荐"),
                        new("Turbo BF16 原版", "13.57 GB", "qwen_image_2.1_turbo_bf16.safetensors", "13.57 GB", "diffusion_models",
                            new[]
                            {
                                L("HF 镜像", Mirror("Comfy-Org/Qwen-Image-2.1", "diffusion_models/qwen_image_2.1_turbo_bf16.safetensors")),
                                L("ModelScope 官方", MsRepo("Qwen/Qwen-Image-2.1-Turbo"), "modelscope")
                            }, null, "原版"),
                        new("GGUF 量化版", "按量化等级", "qwen_image_2.1_turbo*.gguf", "按量化等级", "diffusion_models",
                            new[]
                            {
                                L("GGUF 仓库（unsloth）", MirrorRepo("unsloth/Qwen-Image-2.1-Turbo-GGUF"), "gguf")
                            },
                            new[]
                            {
                                "diffusion_models/*qwen*2.1*turbo*.gguf",
                                "unet/*qwen*2.1*turbo*.gguf"
                            }, "低显存")
                    }),
                new("文本编码器", "任选 1 个版本；推荐 Qwen3-VL 8B INT8（当前工作流默认），省显存可选 W4A8",
                    new List<ModelDownloadItem>
                    {
                        new("Qwen3-VL 8B INT8", "8.92 GB", "qwen3vl_8b_int8_convrot.safetensors", "8.92 GB", "text_encoders",
                            new[]
                            {
                                L("HF 镜像", Mirror("Comfy-Org/Qwen-Image-2.1", "text_encoders/qwen3vl_8b_int8_convrot.safetensors"))
                            }, null, "推荐"),
                        new("Qwen3-VL 8B BF16 原版", "16.72 GB", "qwen3vl_8b_bf16.safetensors", "16.72 GB", "text_encoders",
                            new[]
                            {
                                L("BF16 · 16.72 GB", Mirror("Comfy-Org/Qwen-Image-2.1", "text_encoders/qwen3vl_8b_bf16.safetensors"))
                            },
                            new[] { "text_encoders/qwen3vl_8b_bf16.safetensors", "clip/qwen3vl_8b_bf16.safetensors" }, "原版"),
                        new("Qwen3-VL 8B W4A8", "6.02 GB", "qwen3vl_8b_w4a8.safetensors", "6.02 GB", "text_encoders",
                            new[]
                            {
                                L("W4A8 · 6.02 GB", Mirror("Comfy-Org/Qwen-Image-2.1", "text_encoders/qwen3vl_8b_w4a8.safetensors"))
                            },
                            new[] { "text_encoders/qwen3vl_8b_w4a8.safetensors", "clip/qwen3vl_8b_w4a8.safetensors" }, "省显存")
                    }),
                new("VAE", "必需组件，仅 1 个版本",
                    new List<ModelDownloadItem>
                    {
                        new("Qwen Image 2.1 VAE", "BF16 · 644 MB", "qwen_image_2.1_vae_bf16.safetensors", "644 MB", "vae",
                            new[]
                            {
                                L("HF 镜像", Mirror("Comfy-Org/Qwen-Image-2.1", "vae/qwen_image_2.1_vae_bf16.safetensors"))
                            })
                    })
            }),

        new("moss", "Moss Image（文生图 / 图生图 / 动漫转真人 / 深度与边缘控制）",
            "主模型、文本编码器各「任选 1 个版本」，再配 VAE 即可；推荐 SFT INT8 + Qwen3.5 9B INT8，GGUF 版需安装 ComfyUI-GGUF 节点。",
            new List<ModelDownloadSlot>
            {
                new("主模型", "任选 1 个版本；推荐 SFT INT8（当前工作流默认），原版/基础版/GGUF 按需选一个",
                    new List<ModelDownloadItem>
                    {
                        new("SFT INT8 ConvRot", "5.16 GB", "moss_image_sft_int8_convrot.safetensors", "5.16 GB", "diffusion_models",
                            new[]
                            {
                                L("ModelScope 官方", Ms("Comfy-Org/MOSS-Image", "diffusion_models/moss_image_sft_int8_convrot.safetensors"), "modelscope"),
                                L("HF 镜像", Mirror("Comfy-Org/MOSS-Image", "diffusion_models/moss_image_sft_int8_convrot.safetensors"))
                            },
                            new[]
                            {
                                "diffusion_models/moss_image_sft_int8_convrot.safetensors",
                                "diffusion_models/MossImage-sft/moss_image_sft_int8_convrot.safetensors",
                                "unet/moss_image_sft_int8_convrot.safetensors"
                            }, "推荐"),
                        new("SFT BF16 原版", "9.69 GB", "moss_image_sft_bf16.safetensors", "9.69 GB", "diffusion_models",
                            new[]
                            {
                                L("ModelScope 官方", Ms("Comfy-Org/MOSS-Image", "diffusion_models/moss_image_sft_bf16.safetensors"), "modelscope"),
                                L("HF 镜像", Mirror("Comfy-Org/MOSS-Image", "diffusion_models/moss_image_sft_bf16.safetensors"))
                            }, null, "原版"),
                        new("Base INT8 ConvRot", "5.16 GB", "moss_image_base_int8_convrot.safetensors", "5.16 GB", "diffusion_models",
                            new[]
                            {
                                L("INT8 · ModelScope", Ms("Comfy-Org/MOSS-Image", "diffusion_models/moss_image_base_int8_convrot.safetensors"), "modelscope"),
                                L("INT8 · HF 镜像", Mirror("Comfy-Org/MOSS-Image", "diffusion_models/moss_image_base_int8_convrot.safetensors"))
                            }, null, "基础版"),
                        new("Base BF16 原版", "9.69 GB", "moss_image_base_bf16.safetensors", "9.69 GB", "diffusion_models",
                            new[]
                            {
                                L("BF16 · HF 镜像", Mirror("Comfy-Org/MOSS-Image", "diffusion_models/moss_image_base_bf16.safetensors"))
                            }, null, "基础版"),
                        new("GGUF 量化版", "按量化等级", "moss_image_sft*.gguf", "按量化等级", "diffusion_models",
                            new[]
                            {
                                L("SFT GGUF 仓库", MirrorRepo("axiomofmind/Moss-Image-SFT-GGUF"), "gguf"),
                                L("Base GGUF 仓库", MirrorRepo("unsloth/MOSS-Image-Base-GGUF"), "gguf")
                            },
                            new[] { "diffusion_models/*moss*.gguf", "unet/*moss*.gguf" }, "低显存")
                    }),
                new("文本编码器", "任选 1 个版本；推荐 Qwen3.5 9B INT8（当前工作流默认），省显存可选 W4A8",
                    new List<ModelDownloadItem>
                    {
                        new("Qwen3.5 9B INT8", "9.30 GB", "qwen3.5_9b_int8_convrot.safetensors", "9.30 GB", "text_encoders",
                            new[]
                            {
                                L("ModelScope 官方", Ms("Comfy-Org/MOSS-Image", "text_encoders/qwen3.5_9b_int8_convrot.safetensors"), "modelscope"),
                                L("HF 镜像", Mirror("Comfy-Org/MOSS-Image", "text_encoders/qwen3.5_9b_int8_convrot.safetensors"))
                            }, null, "推荐"),
                        new("Qwen3.5 9B BF16 原版", "18.41 GB", "qwen3.5_9b_bf16.safetensors", "18.41 GB", "text_encoders",
                            new[]
                            {
                                L("BF16 · ModelScope", Ms("Comfy-Org/MOSS-Image", "text_encoders/qwen3.5_9b_bf16.safetensors"), "modelscope"),
                                L("BF16 · HF 镜像", Mirror("Comfy-Org/MOSS-Image", "text_encoders/qwen3.5_9b_bf16.safetensors"))
                            },
                            new[] { "text_encoders/qwen3.5_9b_bf16.safetensors", "clip/qwen3.5_9b_bf16.safetensors" }, "原版"),
                        new("Qwen3.5 9B W4A8", "7.00 GB", "qwen3.5_9b_w4a8_gptq.safetensors", "7.00 GB", "text_encoders",
                            new[]
                            {
                                L("W4A8 · HF 镜像", Mirror("Comfy-Org/MOSS-Image", "text_encoders/qwen3.5_9b_w4a8_gptq.safetensors"))
                            },
                            new[] { "text_encoders/qwen3.5_9b_w4a8_gptq.safetensors", "clip/qwen3.5_9b_w4a8_gptq.safetensors" }, "省显存")
                    }),
                new("VAE", "必需组件，仅 1 个版本",
                    new List<ModelDownloadItem>
                    {
                        new("Flux2 VAE", "官方原版 · 321 MB", "flux2-vae.safetensors", "321 MB", "vae",
                            new[]
                            {
                                L("ModelScope 官方", Ms("Comfy-Org/MOSS-Image", "vae/flux2-vae.safetensors"), "modelscope"),
                                L("HF 镜像", Mirror("Comfy-Org/MOSS-Image", "vae/flux2-vae.safetensors"))
                            })
                    })
            }),

        new("loras", "必要 LoRA 下载（MOSS 结构控制 / 4 步加速 · Qwen 扩图 / 重绘 / 移除）",
            "MOSS 结构与 4 步加速 LoRA 为对应工作流的必要 / 推荐组件，动漫转真人风格 LoRA 为可选（未安装时工作流会跳过）；Qwen 的扩图、重绘、移除 LoRA 会优先识别本地已有的工作流原版文件，也可下载下面的社区通用版本自动替代；暂无公开直链的原版文件已有会自动识别，未安装功能 LoRA 时工作流仍会运行。下载后放在 loras 目录（子目录也会自动识别）。",
            new List<ModelDownloadSlot>
            {
                new("MOSS 深度 / 边缘控制 LoRA", "深度控制、边缘控制工作流必需；放入 loras 根目录",
                    new List<ModelDownloadItem>
                    {
                        new("官方结构控制 LoRA", "约 299 MB · 官方原版", "moss_image_color_depth_control.safetensors", "299 MB", "loras",
                            new[]
                            {
                                L("ModelScope 官方", Ms("Comfy-Org/MOSS-Image", "loras/moss_image_color_depth_control.safetensors"), "modelscope"),
                                L("HF 镜像", Mirror("Comfy-Org/MOSS-Image", "loras/moss_image_color_depth_control.safetensors"))
                            },
                            new[]
                            {
                                "loras/moss_image_color_depth_control.safetensors",
                                "loras/moss_image_Stylized_lora/moss_image_color_depth_control.safetensors"
                            }, "推荐")
                    }),
                new("MOSS 4 步加速 LoRA", "开启顶部「4 步加速」或动漫转真人加速时使用；放入 loras 根目录",
                    new List<ModelDownloadItem>
                    {
                        new("4-step v2.0 原版", "约 1.11 GB · 官方 4 步加速权重", "moss_image_sft_4step_v2.0.safetensors", "1.11 GB", "loras",
                            new[]
                            {
                                L("HF 镜像", Mirror("akhaliq/MOSS-Image-SFT-4-steps", "moss_image_sft_4step_v2.0.safetensors")),
                                L("HF 镜像仓库", MirrorRepo("akhaliq/MOSS-Image-SFT-4-steps"))
                            },
                            new[]
                            {
                                "loras/moss_image_sft_4step_v2.0.safetensors",
                                "loras/moss_image_Stylized_lora/moss_image_sft_4step_v2.0.safetensors"
                            }, "推荐")
                    }),
                new("Qwen 扩图 LoRA", "Qwen 扩图模式需要；工作流原版 GH_3750 已有会自动识别，否则下载社区通用版即可自动替代",
                    new List<ModelDownloadItem>
                    {
                        new("工作流原版 GH_3750", "工作流内置文件名 · 无公开直链，本地已有会自动识别", "Qwen2.1_扩图_GH_3750.safetensors", "约 152 MB", "loras/Qwen_Image2.1_lora",
                            Array.Empty<ModelDownloadLink>(), null, "原版"),
                        new("Qwen 2.1 Outpaint 通用版", "约 152 MB · 下载后自动替代工作流原版", "qwen-image-2.1-outpaint-v2.safetensors", "152 MB", "loras",
                            new[]
                            {
                                L("ModelScope 社区版", Ms("ausboss/Qwen-Image-2.1-Outpaint-LoRA", "qwen-image-2.1-outpaint-v2.safetensors"), "modelscope"),
                                L("HF 镜像", Mirror("ausboss/Qwen-Image-2.1-Outpaint-LoRA", "qwen-image-2.1-outpaint-v2.safetensors")),
                                L("ModelScope 仓库", MsRepo("ausboss/Qwen-Image-2.1-Outpaint-LoRA"), "modelscope")
                            },
                            new[]
                            {
                                "loras/qwen-image-2.1-outpaint-v2.safetensors",
                                "loras/Qwen_Image2.1_lora/qwen-image-2.1-outpaint-v2.safetensors"
                            }, "推荐")
                    }),
                new("Qwen 重绘 / 一致性 LoRA", "Qwen 重绘模式需要；工作流原版一致性无偏移已有会自动识别，否则下载社区通用版即可自动替代",
                    new List<ModelDownloadItem>
                    {
                        new("工作流原版一致性无偏移", "工作流内置文件名 · 无公开直链，本地已有会自动识别", "Qwen2.1 一致性无偏移_GH_V1.0.safetensors", "约 152 MB", "loras/Qwen_Image2.1_lora",
                            Array.Empty<ModelDownloadLink>(), null, "原版"),
                        new("Qwen 2.1 Consistency 通用版", "约 152 MB · 下载后自动替代工作流原版", "qwen-image-2.1-consistency.safetensors", "152 MB", "loras",
                            new[]
                            {
                                L("ModelScope 社区版", Ms("ausboss/Qwen-Image-2.1-Consistency-LoRA", "qwen-image-2.1-consistency.safetensors"), "modelscope"),
                                L("HF 镜像", Mirror("ausboss/Qwen-Image-2.1-Consistency-LoRA", "qwen-image-2.1-consistency.safetensors")),
                                L("ModelScope 仓库", MsRepo("ausboss/Qwen-Image-2.1-Consistency-LoRA"), "modelscope")
                            },
                            new[]
                            {
                                "loras/qwen-image-2.1-consistency.safetensors",
                                "loras/Qwen_Image2.1_lora/qwen-image-2.1-consistency.safetensors"
                            }, "推荐")
                    }),
                new("Qwen 万物移除 LoRA", "Qwen 物品移除模式需要；工作流原版 Remove_GH 已有会自动识别，否则下载社区通用版即可自动替代",
                    new List<ModelDownloadItem>
                    {
                        new("工作流原版 Remove_GH", "工作流内置文件名 · 无公开直链，本地已有会自动识别", "Qwen2.1_万物移除Remove_GH.safetensors", "约 152 MB", "loras/Qwen_Image2.1_lora",
                            Array.Empty<ModelDownloadLink>(), null, "原版"),
                        new("Qwen 2.1 Remove v2 通用版", "约 152 MB · 下载后自动替代工作流原版", "qwen21_remove_v2_s1250.safetensors", "152 MB", "loras",
                            new[]
                            {
                                L("ModelScope 社区版", Ms("tigermkiii/qwen21-remove-v2-s1250", "qwen21_remove_v2_s1250.safetensors"), "modelscope"),
                                L("ModelScope 仓库", MsRepo("tigermkiii/qwen21-remove-v2-s1250"), "modelscope")
                            },
                            new[]
                            {
                                "loras/qwen21_remove_v2_s1250.safetensors",
                                "loras/Qwen_Image2.1_lora/qwen21_remove_v2_s1250.safetensors"
                            }, "推荐")
                    })
            }),
        new("upscale", "Kandinsky ImageSR 2.0（图像放大）",
            "主模型「任选 1 个版本」即可；推荐 INT8 ConvRot，低显存可选 GGUF。VAE 与 Z-Image 共用 ae.safetensors。",
            new List<ModelDownloadSlot>
            {
                new("主模型", "任选 1 个版本；推荐 INT8 ConvRot（当前工作流默认），低显存可选 GGUF",
                    new List<ModelDownloadItem>
                    {
                        new("INT8 ConvRot", "3.82 GB", "Kandinsky-ImageSR-2.0-INT8-ConvRot.safetensors", "3.82 GB", "diffusion_models",
                            new[]
                            {
                                L("HF 镜像", Mirror("kandinskylab/Kandinsky-ImageSR-2.0-INT8-ConvRot", "Kandinsky-ImageSR-2.0-INT8-ConvRot.safetensors")),
                                L("ModelScope 官方", MsRepo("kandinskylab/Kandinsky-ImageSR-2.0"), "modelscope")
                            },
                            new[]
                            {
                                "diffusion_models/Kandinsky-ImageSR-2.0-INT8-ConvRot.safetensors",
                                "upscale_models/Kandinsky-ImageSR-2.0-INT8-ConvRot.safetensors",
                                "unet/Kandinsky-ImageSR-2.0-INT8-ConvRot.safetensors"
                            }, "推荐"),
                        new("GGUF（Q8_0）", "4.05 GB · 需 ComfyUI-GGUF", "Kandinsky-ImageSR-2.0-x1-Q8_0.gguf", "4.05 GB", "diffusion_models",
                            new[]
                            {
                                L("GGUF Q8_0", Mirror("kandinskylab/Kandinsky-ImageSR-2.0-GGUF", "Kandinsky-ImageSR-2.0-x1-Q8_0.gguf"), "gguf"),
                                L("GGUF 仓库", MirrorRepo("kandinskylab/Kandinsky-ImageSR-2.0-GGUF"), "gguf")
                            },
                            new[]
                            {
                                "diffusion_models/Kandinsky-ImageSR-2.0-x1-Q8_0.gguf",
                                "upscale_models/Kandinsky-ImageSR-2.0-x1-Q8_0.gguf",
                                "unet/Kandinsky-ImageSR-2.0-x1-Q8_0.gguf"
                            }, "低显存"),
                        new("BF16 原版（Diffusers 原始权重）", "7.56 GB · 需自行转换为 ComfyUI 单文件", "transformer/diffusion_pytorch_model.safetensors", "7.56 GB", "diffusion_models",
                            new[]
                            {
                                L("ModelScope 官方", MsRepo("kandinskylab/Kandinsky-ImageSR-2.0"), "modelscope"),
                                L("HF 镜像仓库", MirrorRepo("kandinskylab/Kandinsky-ImageSR-2.0"))
                            },
                            new[] { "diffusion_models/Kandinsky-ImageSR-2.0-BF16.safetensors", "unet/Kandinsky-ImageSR-2.0-BF16.safetensors" }, "原版")
                    })
            }),

        new("seedvr2", "SeedVR2（字节 Seed · 图像修复与超分辨率放大）",
            "主模型「任选 1 个版本」再配共用 VAE 即可：3B 显存更友好、7B 画质更高；INT8 / FP8 / NVFP4 更适合本地显存。主模型放 models/diffusion_models，VAE 放 models/vae。官方一步推理（1 step · CFG 1），支持 1–4× 放大。",
            new List<ModelDownloadSlot>
            {
                new("主模型", "任选 1 个版本；推荐 3B INT8 ConvRot（当前工作流默认），显存充足可选 7B",
                    new List<ModelDownloadItem>
                    {
                        new("3B INT8 ConvRot", "3.5 GB · 官方 3B 模板默认", "seedvr2_3b_int8_convrot.safetensors", "3.5 GB", "diffusion_models",
                            new[]
                            {
                                L("HF 镜像", Mirror("Comfy-Org/SeedVR2", "diffusion_models/seedvr2_3b_int8_convrot.safetensors")),
                                L("HF 原站", "https://huggingface.co/Comfy-Org/SeedVR2/resolve/main/diffusion_models/seedvr2_3b_int8_convrot.safetensors", "huggingface"),
                                L("HF 镜像仓库", MirrorRepo("Comfy-Org/SeedVR2"))
                            },
                            new[]
                            {
                                "diffusion_models/seedvr2_3b_int8_convrot.safetensors",
                                "unet/seedvr2_3b_int8_convrot.safetensors"
                            }, "推荐"),
                        new("3B FP8 E4M3FN", "3.4 GB · INT8 异常时可替代", "seedvr2_3b_fp8_e4m3fn.safetensors", "3.4 GB", "diffusion_models",
                            new[]
                            {
                                L("HF 镜像", Mirror("Comfy-Org/SeedVR2", "diffusion_models/seedvr2_3b_fp8_e4m3fn.safetensors")),
                                L("HF 原站", "https://huggingface.co/Comfy-Org/SeedVR2/resolve/main/diffusion_models/seedvr2_3b_fp8_e4m3fn.safetensors", "huggingface")
                            },
                            new[]
                            {
                                "diffusion_models/seedvr2_3b_fp8_e4m3fn.safetensors",
                                "unet/seedvr2_3b_fp8_e4m3fn.safetensors"
                            }, "备选"),
                        new("3B FP16 原版", "6.8 GB · 全精度", "seedvr2_3b_fp16.safetensors", "6.8 GB", "diffusion_models",
                            new[]
                            {
                                L("HF 镜像", Mirror("Comfy-Org/SeedVR2", "diffusion_models/seedvr2_3b_fp16.safetensors")),
                                L("HF 原站", "https://huggingface.co/Comfy-Org/SeedVR2/resolve/main/diffusion_models/seedvr2_3b_fp16.safetensors", "huggingface")
                            },
                            new[]
                            {
                                "diffusion_models/seedvr2_3b_fp16.safetensors",
                                "unet/seedvr2_3b_fp16.safetensors"
                            }, "原版"),
                        new("3B NVFP4", "2.0 GB · 体积最小", "seedvr2_3b_nvfp4.safetensors", "2.0 GB", "diffusion_models",
                            new[]
                            {
                                L("HF 镜像", Mirror("Comfy-Org/SeedVR2", "diffusion_models/seedvr2_3b_nvfp4.safetensors")),
                                L("HF 原站", "https://huggingface.co/Comfy-Org/SeedVR2/resolve/main/diffusion_models/seedvr2_3b_nvfp4.safetensors", "huggingface")
                            },
                            new[]
                            {
                                "diffusion_models/seedvr2_3b_nvfp4.safetensors",
                                "unet/seedvr2_3b_nvfp4.safetensors"
                            }, "低显存"),
                        new("3B 早期 INT8", "3.5 GB · 早期权重，输出更平滑", "seedvr2_3b_old_int8_convrot.safetensors", "3.5 GB", "diffusion_models",
                            new[]
                            {
                                L("HF 镜像", Mirror("Comfy-Org/SeedVR2", "diffusion_models/seedvr2_3b_old_int8_convrot.safetensors")),
                                L("HF 原站", "https://huggingface.co/Comfy-Org/SeedVR2/resolve/main/diffusion_models/seedvr2_3b_old_int8_convrot.safetensors", "huggingface")
                            },
                            new[]
                            {
                                "diffusion_models/seedvr2_3b_old_int8_convrot.safetensors",
                                "unet/seedvr2_3b_old_int8_convrot.safetensors"
                            }, "备选"),
                        new("7B INT8 ConvRot", "8.3 GB · 官方 7B 模板默认", "seedvr2_7b_int8_convrot.safetensors", "8.3 GB", "diffusion_models",
                            new[]
                            {
                                L("HF 镜像", Mirror("Comfy-Org/SeedVR2", "diffusion_models/seedvr2_7b_int8_convrot.safetensors")),
                                L("HF 原站", "https://huggingface.co/Comfy-Org/SeedVR2/resolve/main/diffusion_models/seedvr2_7b_int8_convrot.safetensors", "huggingface")
                            },
                            new[]
                            {
                                "diffusion_models/seedvr2_7b_int8_convrot.safetensors",
                                "unet/seedvr2_7b_int8_convrot.safetensors"
                            }, "7B 推荐"),
                        new("7B FP8 E4M3FN", "8.2 GB · 7B 备选", "seedvr2_7b_fp8_e4m3fn.safetensors", "8.2 GB", "diffusion_models",
                            new[]
                            {
                                L("HF 镜像", Mirror("Comfy-Org/SeedVR2", "diffusion_models/seedvr2_7b_fp8_e4m3fn.safetensors")),
                                L("HF 原站", "https://huggingface.co/Comfy-Org/SeedVR2/resolve/main/diffusion_models/seedvr2_7b_fp8_e4m3fn.safetensors", "huggingface")
                            },
                            new[]
                            {
                                "diffusion_models/seedvr2_7b_fp8_e4m3fn.safetensors",
                                "unet/seedvr2_7b_fp8_e4m3fn.safetensors"
                            }, "备选"),
                        new("7B FP16 原版", "16.5 GB · 全精度", "seedvr2_7b_fp16.safetensors", "16.5 GB", "diffusion_models",
                            new[]
                            {
                                L("HF 镜像", Mirror("Comfy-Org/SeedVR2", "diffusion_models/seedvr2_7b_fp16.safetensors")),
                                L("HF 原站", "https://huggingface.co/Comfy-Org/SeedVR2/resolve/main/diffusion_models/seedvr2_7b_fp16.safetensors", "huggingface")
                            },
                            new[]
                            {
                                "diffusion_models/seedvr2_7b_fp16.safetensors",
                                "unet/seedvr2_7b_fp16.safetensors"
                            }, "原版"),
                        new("7B NVFP4", "4.8 GB · 7B 低显存", "seedvr2_7b_nvfp4.safetensors", "4.8 GB", "diffusion_models",
                            new[]
                            {
                                L("HF 镜像", Mirror("Comfy-Org/SeedVR2", "diffusion_models/seedvr2_7b_nvfp4.safetensors")),
                                L("HF 原站", "https://huggingface.co/Comfy-Org/SeedVR2/resolve/main/diffusion_models/seedvr2_7b_nvfp4.safetensors", "huggingface")
                            },
                            new[]
                            {
                                "diffusion_models/seedvr2_7b_nvfp4.safetensors",
                                "unet/seedvr2_7b_nvfp4.safetensors"
                            }, "低显存"),
                        new("7B Sharp INT8", "8.3 GB · 锐化变体，细节更多", "seedvr2_7b_sharp_int8_convrot.safetensors", "8.3 GB", "diffusion_models",
                            new[]
                            {
                                L("HF 镜像", Mirror("Comfy-Org/SeedVR2", "diffusion_models/seedvr2_7b_sharp_int8_convrot.safetensors")),
                                L("HF 原站", "https://huggingface.co/Comfy-Org/SeedVR2/resolve/main/diffusion_models/seedvr2_7b_sharp_int8_convrot.safetensors", "huggingface")
                            },
                            new[]
                            {
                                "diffusion_models/seedvr2_7b_sharp_int8_convrot.safetensors",
                                "unet/seedvr2_7b_sharp_int8_convrot.safetensors"
                            }, "锐化")
                    }),
                new("VAE", "必需组件，3B / 7B 共用，仅 1 个版本；放 models/vae（别名 ema_vae_fp16.safetensors 为同一文件）",
                    new List<ModelDownloadItem>
                    {
                        new("SeedVR2 EMA VAE FP16", "0.5 GB · 所有检查点共用", "seedvr2_ema_vae_fp16.safetensors", "0.5 GB", "vae",
                            new[]
                            {
                                L("HF 镜像", Mirror("Comfy-Org/SeedVR2", "vae/seedvr2_ema_vae_fp16.safetensors")),
                                L("HF 原站", "https://huggingface.co/Comfy-Org/SeedVR2/resolve/main/vae/seedvr2_ema_vae_fp16.safetensors", "huggingface")
                            },
                            new[]
                            {
                                "vae/seedvr2_ema_vae_fp16.safetensors",
                                "vae/ema_vae_fp16.safetensors"
                            })
                    })
            }),

        new("ideogram46", "Ideogram 4.6（文生图 / 图像编辑 · Magic Prompt）",
            "主模型、文本编码器各「任选 1 个版本」，再配 Magic Prompt LoRA 与 FLUX.2 VAE 即可。INT8 套装约 20.1 GB，适合 24 GB 显存；BF16 更高精度但更占显存。权重采用 Ideogram 4.6 Non-Commercial 许可（禁止商用）；已提供国内可直连的 ModelScope 镜像，无需登录即可下载。主模型放 diffusion_models，文本编码器放 text_encoders，LoRA 放 loras，VAE 放 vae。",
            new List<ModelDownloadSlot>
            {
                new("主模型", "任选 1 个版本；推荐 INT8 ConvRot（当前工作流默认），显存充足可选 BF16",
                    new List<ModelDownloadItem>
                    {
                        new("INT8 ConvRot", "9.59 GB · 24 GB 显存推荐", "ideogram_4.6_int8_convrot.safetensors", "9.59 GB", "diffusion_models",
                            new[]
                            {
                                L("ModelScope 镜像（推荐）", Ms("ideogram-ai/Ideogram-4.6-dev-Comfy", "diffusion_models/ideogram_4.6_int8_convrot.safetensors"), "modelscope"),
                                L("ModelScope 仓库", MsRepo("ideogram-ai/Ideogram-4.6-dev-Comfy"), "modelscope")
                            },
                            new[]
                            {
                                "diffusion_models/ideogram_4.6_int8_convrot.safetensors",
                                "unet/ideogram_4.6_int8_convrot.safetensors"
                            }, "推荐"),
                        new("BF16 原版", "18.6 GB · 高显存 / 高精度", "ideogram_4.6_bf16.safetensors", "18.6 GB", "diffusion_models",
                            new[]
                            {
                                L("ModelScope 镜像（推荐）", Ms("ideogram-ai/Ideogram-4.6-dev-Comfy", "diffusion_models/ideogram_4.6_bf16.safetensors"), "modelscope"),
                                L("ModelScope 仓库", MsRepo("ideogram-ai/Ideogram-4.6-dev-Comfy"), "modelscope")
                            },
                            new[]
                            {
                                "diffusion_models/ideogram_4.6_bf16.safetensors",
                                "unet/ideogram_4.6_bf16.safetensors"
                            }, "原版")
                    }),
                new("文本编码器", "任选 1 个版本；推荐 Qwen3-VL 8B INT8（当前工作流默认），显存充足可选 BF16",
                    new List<ModelDownloadItem>
                    {
                        new("Qwen3-VL 8B INT8 ConvRot", "9.35 GB · 24 GB 显存推荐", "qwen3vl_8b_int8_convrot.safetensors", "9.35 GB", "text_encoders",
                            new[]
                            {
                                L("ModelScope 镜像（推荐）", Ms("ideogram-ai/Ideogram-4.6-dev-Comfy", "text_encoders/qwen3vl_8b_int8_convrot.safetensors"), "modelscope"),
                                L("Comfy-Org 仓库", MirrorRepo("Comfy-Org/Qwen3-VL"))
                            },
                            new[]
                            {
                                "text_encoders/qwen3vl_8b_int8_convrot.safetensors",
                                "clip/qwen3vl_8b_int8_convrot.safetensors"
                            }, "推荐"),
                        new("Qwen3-VL 8B BF16 原版", "17.5 GB · 高精度", "qwen3vl_8b_bf16.safetensors", "17.5 GB", "text_encoders",
                            new[]
                            {
                                L("ModelScope 镜像（推荐）", Ms("ideogram-ai/Ideogram-4.6-dev-Comfy", "text_encoders/qwen3vl_8b_bf16.safetensors"), "modelscope"),
                                L("Comfy-Org 仓库", MirrorRepo("Comfy-Org/Qwen3-VL"))
                            },
                            new[]
                            {
                                "text_encoders/qwen3vl_8b_bf16.safetensors",
                                "clip/qwen3vl_8b_bf16.safetensors"
                            }, "原版")
                    }),
                new("Magic Prompt LoRA", "开启「Magic Prompt」时必需，仅 1 个版本；放 models/loras，关闭 Magic Prompt 时可跳过",
                    new List<ModelDownloadItem>
                    {
                        new("Ideogram 4.6 Magic Prompt LoRA", "0.84 GB · BF16", "qwen3vl_8b_ideogram_4.6_magic_prompt_lora_bf16.safetensors", "0.84 GB", "loras",
                            new[]
                            {
                                L("ModelScope 镜像（推荐）", Ms("ideogram-ai/Ideogram-4.6-dev-Comfy", "loras/qwen3vl_8b_ideogram_4.6_magic_prompt_lora_bf16.safetensors"), "modelscope"),
                                L("ModelScope 仓库", MsRepo("ideogram-ai/Ideogram-4.6-dev-Comfy"), "modelscope")
                            },
                            new[]
                            {
                                "loras/qwen3vl_8b_ideogram_4.6_magic_prompt_lora_bf16.safetensors"
                            })
                    }),
                new("VAE", "必需组件，FLUX.2 VAE，仅 1 个版本；放 models/vae",
                    new List<ModelDownloadItem>
                    {
                        new("FLUX.2 VAE", "0.34 GB · 与 Ideogram 4.0 共用", "flux2-vae.safetensors", "0.34 GB", "vae",
                            new[]
                            {
                                L("ModelScope 镜像（推荐）", Ms("ideogram-ai/Ideogram-4.6-dev-Comfy", "vae/flux2-vae.safetensors"), "modelscope"),
                                L("Comfy-Org Ideogram-4 仓库", MirrorRepo("Comfy-Org/Ideogram-4"))
                            },
                            new[]
                            {
                                "vae/flux2-vae.safetensors"
                            })
                    })
            }),

        new("krea2", "Krea 2（文生图 / 图生图 · Turbo / RAW · 多 LoRA）",
            "主模型、文本编码器各「任选 1 个版本」，再配 Qwen-Image VAE 即可；支持文生图与图生图（参考图重绘）。Turbo 推荐 8 步 · CFG 1.0（单边 1024–2048 px），RAW 原版推荐 52 步 · CFG 3.5（单边 ≤ 1024 px）。主模型放 diffusion_models，文本编码器放 text_encoders，VAE 放 vae，LoRA 放 loras（可叠加多个，官方风格 LoRA 会自动追加触发词）。INT8 Turbo 套装约 17.7 GB，社区 INT8 ConvRot Compact+ 约 8.9 GB。",
            new List<ModelDownloadSlot>
            {
                new("主模型", "任选 1 个版本；推荐 Turbo INT8 ConvRot（当前工作流默认，12.57 GB），显存有限可选约 9 GB 的 INT8 ConvRot Compact+ 或 NVFP4，需要非蒸馏原版或高精度可选 RAW / BF16",
                    new List<ModelDownloadItem>
                    {
                        new("Turbo INT8 ConvRot", "12.57 GB · Turbo 默认，8 步 · CFG 1.0", "krea2_turbo_int8_convrot.safetensors", "12.57 GB", "diffusion_models",
                            KreaLinks("diffusion_models", "krea2_turbo_int8_convrot.safetensors"), null, "Turbo 推荐"),
                        new("Turbo INT8 ConvRot Compact+（约 9 GB）", "8.90 GB · 社区 INT8 / ConvRot 混合量化，画质接近 BF16，需较新的 ComfyUI（comfy-kitchen）", "krea2_turbo-int-compact_plus.safetensors", "8.90 GB", "diffusion_models",
                            new[]
                            {
                                L("HF 镜像（推荐）", "https://hf-mirror.com/NekoPatsu/Krea-2-Dynamic-Quant/resolve/main/krea2_turbo-int-compact_plus.safetensors"),
                                L("HF 社区仓库", "https://hf-mirror.com/NekoPatsu/Krea-2-Dynamic-Quant")
                            }, null, "约 9GB 低显存"),
                        new("Turbo NVFP4", "7.15 GB · 体积最小，适合显存有限", "krea2_turbo_nvfp4.safetensors", "7.15 GB", "diffusion_models",
                            KreaLinks("diffusion_models", "krea2_turbo_nvfp4.safetensors"), null, "低显存"),
                        new("Turbo FP8 Scaled", "12.24 GB · Turbo 备选", "krea2_turbo_fp8_scaled.safetensors", "12.24 GB", "diffusion_models",
                            KreaLinks("diffusion_models", "krea2_turbo_fp8_scaled.safetensors"), null, "备选"),
                        new("Turbo BF16 原版", "24.48 GB · Turbo 全精度原版", "krea2_turbo_bf16.safetensors", "24.48 GB", "diffusion_models",
                            KreaLinks("diffusion_models", "krea2_turbo_bf16.safetensors"), null, "原版"),
                        new("RAW FP8 Scaled", "12.24 GB · RAW 默认，52 步 · CFG 3.5", "krea2_raw_fp8_scaled.safetensors", "12.24 GB", "diffusion_models",
                            KreaLinks("diffusion_models", "krea2_raw_fp8_scaled.safetensors"), null, "RAW 推荐"),
                        new("RAW INT8 ConvRot", "12.57 GB · RAW 备选", "krea2_raw_int8_convrot.safetensors", "12.57 GB", "diffusion_models",
                            KreaLinks("diffusion_models", "krea2_raw_int8_convrot.safetensors"), null, "RAW"),
                        new("RAW BF16 原版", "24.48 GB · RAW 全精度原版", "krea2_raw_bf16.safetensors", "24.48 GB", "diffusion_models",
                            KreaLinks("diffusion_models", "krea2_raw_bf16.safetensors"), null, "原版")
                    }),
                new("文本编码器", "任选 1 个版本；推荐 Qwen3-VL 4B FP8 Scaled（当前工作流默认），显存有限可选 INT8 ConvRot，显存充足可选 BF16",
                    new List<ModelDownloadItem>
                    {
                        new("Qwen3-VL 4B FP8 Scaled", "4.88 GB · 当前工作流默认", "qwen3vl_4b_fp8_scaled.safetensors", "4.88 GB", "text_encoders",
                            KreaLinks("text_encoders", "qwen3vl_4b_fp8_scaled.safetensors"), null, "推荐"),
                        new("Qwen3-VL 4B INT8 ConvRot", "4.52 GB · 省显存", "qwen3vl_4b_int8_convrot.safetensors", "4.52 GB", "text_encoders",
                            KreaLinks("text_encoders", "qwen3vl_4b_int8_convrot.safetensors"), null, "低显存"),
                        new("Qwen3-VL 4B BF16 原版", "8.27 GB · 高精度", "qwen3vl_4b_bf16.safetensors", "8.27 GB", "text_encoders",
                            KreaLinks("text_encoders", "qwen3vl_4b_bf16.safetensors"), null, "原版")
                    }),
                new("VAE", "必需组件，Qwen-Image VAE，仅 1 个版本；放 models/vae（可与 Qwen / MOSS 工作流共用）",
                    new List<ModelDownloadItem>
                    {
                        new("Qwen Image VAE", "0.24 GB · 242 MB，Krea 2 / Qwen 系列共用", "qwen_image_vae.safetensors", "0.24 GB", "vae",
                            KreaLinks("vae", "qwen_image_vae.safetensors"))
                    }),
                new("风格 LoRA（可选）", "官方 9 种风格 LoRA，按需任选、不限数量；放 models/loras。选中后工作流自动追加触发词，推荐强度 1.0",
                    new List<ModelDownloadItem>
                    {
                        new("Darkbrush 墨色水墨", "0.44 GB · 触发词 monochrome ink wash style", "krea2_darkbrush.safetensors", "0.44 GB", "loras",
                            KreaLinks("loras", "krea2_darkbrush.safetensors"), null, "官方"),
                        new("Dot Matrix 单色点阵", "0.44 GB · 触发词 monochrome stippling style", "krea2_dotmatrix.safetensors", "0.44 GB", "loras",
                            KreaLinks("loras", "krea2_dotmatrix.safetensors"), null, "官方"),
                        new("Kids Drawing 童趣手绘", "0.44 GB · 触发词 naive expressive sketch style", "krea2_kidsdrawing.safetensors", "0.44 GB", "loras",
                            KreaLinks("loras", "krea2_kidsdrawing.safetensors"), null, "官方"),
                        new("Neon Drip 霓虹抽象", "0.44 GB · 触发词 textured abstract style", "krea2_neondrip.safetensors", "0.44 GB", "loras",
                            KreaLinks("loras", "krea2_neondrip.safetensors"), null, "官方"),
                        new("Rainy Window 雨窗氛围", "0.44 GB · 触发词 rainy window style", "krea2_rainywindow.safetensors", "0.44 GB", "loras",
                            KreaLinks("loras", "krea2_rainywindow.safetensors"), null, "官方"),
                        new("Retro Anime 紫色复古动漫", "0.44 GB · 触发词 purple retro anime style", "krea2_retroanime.safetensors", "0.44 GB", "loras",
                            KreaLinks("loras", "krea2_retroanime.safetensors"), null, "官方"),
                        new("Soft Watercolor 艺术水彩", "0.44 GB · 触发词 art deco watercolor style", "krea2_softwatercolor.safetensors", "0.44 GB", "loras",
                            KreaLinks("loras", "krea2_softwatercolor.safetensors"), null, "官方"),
                        new("Sunset Blur 日落动感模糊", "0.44 GB · 触发词 ethereal motion blur style", "krea2_sunsetblur.safetensors", "0.44 GB", "loras",
                            KreaLinks("loras", "krea2_sunsetblur.safetensors"), null, "官方"),
                        new("Vintage Tarot 复古塔罗", "0.44 GB · 触发词 vintage tarot style", "krea2_vintagetarot.safetensors", "0.44 GB", "loras",
                            KreaLinks("loras", "krea2_vintagetarot.safetensors"), null, "官方")
                    })
            })
    };
}