// ============================================================================
//  Lambee Art · 羊仔本地 AI 创作台
//  Copyright (c) 2026 Cooku Black (https://github.com/CookuBlack). All rights reserved.
//  Licensed under the Lambee Art Source-Available License 1.0 — output commercial use allowed; software resale prohibited.
//  Author fingerprint: LA-BDBC-B3AA-C8B6  ·  CookuBlack  ·  Lambee Art
// ============================================================================
using System.Text.Json;
using SheepComfy.Core.Plugins;

namespace SheepComfy.Core.ComfyUI;

/// <summary>工作流模板：JSON 中的输入槽位用参数 Key 占位，生成时注入实际取值。</summary>
public sealed class WorkflowTemplate
{
    private readonly Dictionary<string, PromptNode> _nodes;

    public IReadOnlyDictionary<string, PromptNode> Nodes => _nodes;

    private WorkflowTemplate(Dictionary<string, PromptNode> nodes) => _nodes = nodes;

    public static WorkflowTemplate Load(string path)
    {
        var json = File.ReadAllText(path);
        var nodes = JsonSerializer.Deserialize<Dictionary<string, PromptNode>>(json)
                    ?? throw new InvalidOperationException($"工作流模板为空：{path}");
        return new WorkflowTemplate(nodes);
    }

    public PromptRequest BuildRequest(IReadOnlyDictionary<string, object?> values,
        IReadOnlyList<ParameterDefinition> definitions, string clientId)
    {
        var built = new Dictionary<string, PromptNode>();
        foreach (var (id, node) in _nodes)
        {
            built[id] = new PromptNode
            {
                ClassType = node.ClassType,
                Inputs = new Dictionary<string, object?>(node.Inputs)
            };
        }

        foreach (var def in definitions)
        {
            var value = values.TryGetValue(def.Key, out var v) ? v : def.DefaultValue;
            foreach (var binding in def.Bindings)
            {
                if (built.TryGetValue(binding.NodeId, out var node) && value is not null)
                    node.Inputs[binding.InputKey] = value;
            }
        }

        return new PromptRequest { Prompt = built, ClientId = clientId };
    }

    /// <summary>
    /// 在指定模型节点之后插入一条 LoRA 链（LoraLoaderModelOnly），
    /// 并把所有原本引用该节点输出的输入改接到链尾。LoRA 数量不限，按顺序依次串联。
    /// </summary>
    /// <param name="request">由 <see cref="BuildRequest"/> 生成的请求。</param>
    /// <param name="sourceNodeId">输出 MODEL 的节点 ID（如 UNETLoader）。</param>
    /// <param name="loras">要应用的 LoRA 列表（名称 + 强度），为空时不做任何改动。</param>
    /// <param name="nodeIdPrefix">新增节点的 ID 前缀。</param>
    public void InsertLoraChain(PromptRequest request, string sourceNodeId,
        IReadOnlyList<LoraSelection> loras, string nodeIdPrefix = "lora_")
    {
        if (loras.Count == 0) return;

        // 先把原有节点中对 sourceNodeId 的引用收集出来，避免把新插入节点的输入也改掉
        var rewired = new List<(PromptNode Node, string InputKey)>();
        foreach (var node in request.Prompt.Values)
        {
            foreach (var key in node.Inputs.Keys.ToList())
            {
                if (IsLinkTo(node.Inputs[key], sourceNodeId))
                    rewired.Add((node, key));
            }
        }

        string prev = sourceNodeId;
        for (int i = 0; i < loras.Count; i++)
        {
            string id = $"{nodeIdPrefix}{i + 1}";
            request.Prompt[id] = new PromptNode
            {
                ClassType = "LoraLoaderModelOnly",
                Inputs = new Dictionary<string, object?>
                {
                    ["model"] = new object?[] { prev, 0 },
                    ["lora_name"] = loras[i].Name,
                    ["strength_model"] = loras[i].Strength
                }
            };
            prev = id;
        }

        foreach (var (node, key) in rewired)
            node.Inputs[key] = new object?[] { prev, 0 };
    }

    /// <summary>判断一个输入值是否为指向指定节点的连线（形如 ["nodeId", 0]）。</summary>
    private static bool IsLinkTo(object? value, string nodeId)
    {
        switch (value)
        {
            case JsonElement { ValueKind: JsonValueKind.Array } je when je.GetArrayLength() == 2:
                return je[0].ValueKind == JsonValueKind.String && je[0].GetString() == nodeId;
            case object?[] arr when arr.Length == 2:
                return arr[0] is string s && s == nodeId;
            default:
                return false;
        }
    }
}

/// <summary>一条待应用的 LoRA 设置。</summary>
public sealed record LoraSelection(string Name, double Strength);
