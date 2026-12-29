// ============================================================================
//  Lambee Art · 羊仔本地 AI 创作台
//  Copyright (c) 2026 Cooku Black (https://github.com/CookuBlack). All rights reserved.
//  Licensed under the Lambee Art Source-Available License 1.0 — output commercial use allowed; software resale prohibited.
//  Author fingerprint: LA-0C43-89B9-3557  ·  CookuBlack  ·  Lambee Art
// ============================================================================
using SheepComfy.Core.ComfyUI;

namespace SheepComfy.Plugin.Moss.Services;

/// <summary>按用户指定尺寸改写工作流节点。</summary>
public static class WorkflowSizePatcher
{
    /// <summary>
    /// 把「按像素总量缩放」节点（ImageScaleToTotalPixels）原地改写为精确宽高的 ImageScale 节点：
    /// 保持节点 ID 不变，下游（get_size / 提示词编码 / 控制节点 / 中间图保存）引用无需改动，输出即为用户指定尺寸。
    /// </summary>
    public static void RewriteScaleToExactSize(PromptRequest request, string nodeId, int width, int height,
        string crop = "disabled")
    {
        if (!request.Prompt.TryGetValue(nodeId, out var node)) return;
        var image = node.Inputs.TryGetValue("image", out var img) ? img : null;
        request.Prompt[nodeId] = new PromptNode
        {
            ClassType = "ImageScale",
            Inputs = new Dictionary<string, object?>
            {
                ["image"] = image,
                ["upscale_method"] = "lanczos",
                ["width"] = width,
                ["height"] = height,
                ["crop"] = crop
            }
        };
    }

    /// <summary>
    /// 在解码节点之后追加最终放大节点，并改接保存节点，使用户得到的成品严格等于所选输出尺寸。
    /// 用于 MOSS 动漫转真人这类「参考图与生成画布必须同尺寸」的编辑模型：先在安全画布上生成，再放大到目标尺寸。
    /// </summary>
    public static void AppendFinalScale(PromptRequest request, string decodedNodeId, string saveNodeId,
        int width, int height)
    {
        if (!request.Prompt.ContainsKey(decodedNodeId)) return;
        const string finalScaleNodeId = "sheep_final_scale";
        request.Prompt[finalScaleNodeId] = new PromptNode
        {
            ClassType = "ImageScale",
            Inputs = new Dictionary<string, object?>
            {
                ["image"] = new object?[] { decodedNodeId, 0 },
                ["upscale_method"] = "lanczos",
                ["width"] = width,
                ["height"] = height,
                ["crop"] = "disabled"
            }
        };
        if (request.Prompt.TryGetValue(saveNodeId, out var save))
            save.Inputs["images"] = new object?[] { finalScaleNodeId, 0 };
    }

    /// <summary>
    /// 动漫转真人二段高清精修：把安全画布生成的图像在像素空间放大到目标输出尺寸，
    /// 重新编码后以低 denoise 再采样一次，补回 Lanczos 放大丢失的纹理与细节。
    /// 第二段使用纯文本条件（不带参考图 KV 缓存），避免显存随输出尺寸暴涨。
    /// </summary>
    public static void AppendAnimeHiresRefine(
        PromptRequest request,
        string decodedNodeId,
        string saveNodeId,
        int width,
        int height,
        int steps,
        double cfg,
        double denoise,
        string samplerName,
        string scheduler,
        long seed)
    {
        if (!request.Prompt.TryGetValue(decodedNodeId, out var decode)) return;
        if (!request.Prompt.ContainsKey("18:2") || !request.Prompt.ContainsKey("18:3")) return;
        if (!request.Prompt.TryGetValue("positive", out var posNode) ||
            !request.Prompt.TryGetValue("negative", out var negNode)) return;

        var vae = new object?[] { "18:3", 0 };
        var model = request.Prompt.TryGetValue("skip_layer", out _)
            ? new object?[] { "skip_layer", 0 }
            : new object?[] { "18:1", 0 };

        request.Prompt["hires_upscale"] = new PromptNode
        {
            ClassType = "ImageScale",
            Inputs = new Dictionary<string, object?>
            {
                ["image"] = new object?[] { decodedNodeId, 0 },
                ["upscale_method"] = "lanczos",
                ["width"] = width,
                ["height"] = height,
                ["crop"] = "disabled"
            }
        };
        request.Prompt["anime_hires_latent"] = new PromptNode
        {
            ClassType = "VAEEncode",
            Inputs = new Dictionary<string, object?> { ["pixels"] = new object?[] { "hires_upscale", 0 }, ["vae"] = vae }
        };
        request.Prompt["anime_hires_pos"] = new PromptNode
        {
            ClassType = "CLIPTextEncode",
            Inputs = new Dictionary<string, object?>
            {
                ["clip"] = new object?[] { "18:2", 0 },
                ["text"] = posNode.Inputs.TryGetValue("prompt", out var p) ? p : string.Empty
            }
        };
        request.Prompt["anime_hires_neg"] = new PromptNode
        {
            ClassType = "CLIPTextEncode",
            Inputs = new Dictionary<string, object?>
            {
                ["clip"] = new object?[] { "18:2", 0 },
                ["text"] = negNode.Inputs.TryGetValue("prompt", out var n) ? n : string.Empty
            }
        };
        request.Prompt["hires_sampler"] = new PromptNode
        {
            ClassType = "KSampler",
            Inputs = new Dictionary<string, object?>
            {
                ["seed"] = seed,
                ["steps"] = Math.Max(1, steps),
                ["cfg"] = cfg,
                ["sampler_name"] = samplerName,
                ["scheduler"] = scheduler,
                ["denoise"] = Math.Round(Math.Clamp(denoise, 0.05, 1.0), 2),
                ["model"] = model,
                ["positive"] = new object?[] { "anime_hires_pos", 0 },
                ["negative"] = new object?[] { "anime_hires_neg", 0 },
                ["latent_image"] = new object?[] { "anime_hires_latent", 0 }
            }
        };
        request.Prompt["anime_hires_decode"] = new PromptNode
        {
            ClassType = "VAEDecode",
            Inputs = new Dictionary<string, object?> { ["samples"] = new object?[] { "hires_sampler", 0 }, ["vae"] = vae }
        };
        if (request.Prompt.TryGetValue(saveNodeId, out var save))
            save.Inputs["images"] = new object?[] { "anime_hires_decode", 0 };
    }

    /// <summary>
    /// Anima 文生图二次采样（高清修复）：首遍解码出图后，用 Lanczos 放大到目标尺寸并重新编码进潜空间，
    /// 再以较低重绘幅度做第二遍 KSampler 补充细节，最后把保存节点改接到二次采样解码结果。
    /// 开启首遍导出时额外挂一个 SaveImage 保存首遍图（文件名带 _firstpass），供界面对比首遍 / 二次采样。
    /// 返回是否成功追加节点。
    /// </summary>
    public static bool AppendAnimaHiresFix(
        PromptRequest request,
        string samplerNodeId,
        string firstDecodeNodeId,
        string saveNodeId,
        int width,
        int height,
        int steps,
        double cfg,
        double denoise,
        bool exportFirstPass,
        string filenamePrefix,
        bool useTiledVae)
    {
        if (width <= 0 || height <= 0) return false;
        if (!request.Prompt.TryGetValue(samplerNodeId, out var firstSampler)) return false;
        if (!request.Prompt.TryGetValue(firstDecodeNodeId, out var firstDecode)) return false;

        var vae = firstDecode.Inputs.TryGetValue("vae", out var v) && v is not null
            ? v
            : new object?[] { "vae", 0 };
        var model = firstSampler.Inputs.TryGetValue("model", out var m) && m is not null
            ? m
            : new object?[] { "unet", 0 };
        var positive = firstSampler.Inputs.TryGetValue("positive", out var p) && p is not null
            ? p
            : new object?[] { "pos", 0 };
        var negative = firstSampler.Inputs.TryGetValue("negative", out var n) && n is not null
            ? n
            : new object?[] { "neg", 0 };
        var seed = firstSampler.Inputs.TryGetValue("seed", out var s) && s is not null ? s : 0L;
        var samplerName = firstSampler.Inputs.TryGetValue("sampler_name", out var sn) && sn is not null ? sn : "euler";
        var scheduler = firstSampler.Inputs.TryGetValue("scheduler", out var sc) && sc is not null ? sc : "simple";

        // 首遍图导出：首遍解码节点保持不变，另接一个 SaveImage（文件名带 _firstpass 便于完成时区分）
        if (exportFirstPass)
        {
            request.Prompt["hires_first_pass_save"] = new PromptNode
            {
                ClassType = "SaveImage",
                Inputs = new Dictionary<string, object?>
                {
                    ["images"] = new object?[] { firstDecodeNodeId, 0 },
                    ["filename_prefix"] = (string.IsNullOrWhiteSpace(filenamePrefix) ? "anima_turbo_t2i" : filenamePrefix) + "_firstpass"
                }
            };
        }
        else
        {
            request.Prompt.Remove("hires_first_pass_save");
        }

        // 像素空间放大到精确的 16 对齐目标尺寸（与界面 HiresTargetText 一致）
        request.Prompt["hires_upscale"] = new PromptNode
        {
            ClassType = "ImageScale",
            Inputs = new Dictionary<string, object?>
            {
                ["image"] = new object?[] { firstDecodeNodeId, 0 },
                ["upscale_method"] = "lanczos",
                ["width"] = width,
                ["height"] = height,
                ["crop"] = "disabled"
            }
        };

        // 放大后的像素重新编码回潜空间；开启分块 VAE 时使用 VAEEncodeTiled 降低显存峰值
        var encodeInputs = new Dictionary<string, object?>
        {
            ["pixels"] = new object?[] { "hires_upscale", 0 },
            ["vae"] = vae
        };
        if (useTiledVae)
        {
            encodeInputs["tile_size"] = 512;
            encodeInputs["overlap"] = 64;
            encodeInputs["temporal_size"] = 64;
            encodeInputs["temporal_overlap"] = 8;
        }
        request.Prompt["hires_encode"] = new PromptNode
        {
            ClassType = useTiledVae ? "VAEEncodeTiled" : "VAEEncode",
            Inputs = encodeInputs
        };

        request.Prompt["hires_sampler"] = new PromptNode
        {
            ClassType = "KSampler",
            Inputs = new Dictionary<string, object?>
            {
                ["seed"] = seed,
                ["steps"] = Math.Max(1, steps),
                ["cfg"] = cfg,
                ["sampler_name"] = samplerName,
                ["scheduler"] = scheduler,
                ["denoise"] = Math.Round(Math.Clamp(denoise, 0.05, 0.95), 2),
                ["model"] = model,
                ["positive"] = positive,
                ["negative"] = negative,
                ["latent_image"] = new object?[] { "hires_encode", 0 }
            }
        };

        var decodeInputs = new Dictionary<string, object?>
        {
            ["samples"] = new object?[] { "hires_sampler", 0 },
            ["vae"] = vae
        };
        if (useTiledVae)
        {
            decodeInputs["tile_size"] = 512;
            decodeInputs["overlap"] = 64;
            decodeInputs["temporal_size"] = 64;
            decodeInputs["temporal_overlap"] = 8;
        }
        request.Prompt["hires_decode"] = new PromptNode
        {
            ClassType = useTiledVae ? "VAEDecodeTiled" : "VAEDecode",
            Inputs = decodeInputs
        };

        if (request.Prompt.TryGetValue(saveNodeId, out var save))
            save.Inputs["images"] = new object?[] { "hires_decode", 0 };
        return true;
    }

    /// <summary>
    /// 把工作流里所有标准 VAEDecode 节点原地替换为 VAEDecodeTiled（512 / 64 分块）。
    /// 只降低大尺寸输出的解码显存峰值，不改变输出分辨率；节点 ID 保持不变，下游保存节点引用无需改动。
    /// </summary>
    public static void UseTiledVaeDecode(PromptRequest request)
    {
        var ids = request.Prompt
            .Where(kv => string.Equals(kv.Value.ClassType, "VAEDecode", StringComparison.OrdinalIgnoreCase))
            .Select(kv => kv.Key)
            .ToList();
        foreach (var id in ids)
        {
            var node = request.Prompt[id];
            var samples = node.Inputs.TryGetValue("samples", out var s) ? s : null;
            var vae = node.Inputs.TryGetValue("vae", out var v) ? v : null;
            request.Prompt[id] = new PromptNode
            {
                ClassType = "VAEDecodeTiled",
                Inputs = new Dictionary<string, object?>
                {
                    ["samples"] = samples,
                    ["vae"] = vae,
                    ["tile_size"] = 512,
                    ["overlap"] = 64,
                    ["temporal_size"] = 64,
                    ["temporal_overlap"] = 8
                }
            };
        }
    }

    /// <summary>
    /// 在保存节点前插入轻度锐化（ImageSharpen），补偿放大与 VAE 解码后边缘发软。
    /// 默认半径 1、sigma 0.6，仅按 alpha 控制强度；alpha ≤ 0 时不做任何改动。
    /// </summary>
    public static void AppendSharpen(PromptRequest request, string saveNodeId, double alpha,
        int radius = 1, double sigma = 0.6)
    {
        if (alpha <= 0.01) return;
        if (!request.Prompt.TryGetValue(saveNodeId, out var save)) return;
        if (!save.Inputs.TryGetValue("images", out var link) || link is null) return;
        // 模板反序列化出来的连线是 JsonElement，运行期改写后的连线是 object?[]，两种都要兼容
        object?[] src;
        if (link is object?[] arr && arr.Length > 0)
            src = arr;
        else if (link is System.Text.Json.JsonElement { ValueKind: System.Text.Json.JsonValueKind.Array } je
                 && je.GetArrayLength() == 2)
            src = new object?[] { je[0].GetString(), je[1].GetInt32() };
        else
            return;
        const string sharpenNodeId = "sheep_sharpen";
        request.Prompt[sharpenNodeId] = new PromptNode
        {
            ClassType = "ImageSharpen",
            Inputs = new Dictionary<string, object?>
            {
                ["image"] = src,
                ["sharpen_radius"] = Math.Clamp(radius, 1, 31),
                ["sigma"] = Math.Round(Math.Clamp(sigma, 0.1, 10.0), 2),
                ["alpha"] = Math.Round(Math.Clamp(alpha, 0.0, 5.0), 2)
            }
        };
        save.Inputs["images"] = new object?[] { sharpenNodeId, 0 };
    }
}
