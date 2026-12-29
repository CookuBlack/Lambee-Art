// ============================================================================
//  Lambee Art · 羊仔本地 AI 创作台
//  Copyright (c) 2026 Cooku Black (https://github.com/CookuBlack). All rights reserved.
//  Licensed under the Lambee Art Source-Available License 1.0 — output commercial use allowed; software resale prohibited.
//  Author fingerprint: LA-2DF9-C762-1576  ·  CookuBlack  ·  Lambee Art
// ============================================================================
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;

namespace SheepComfy.Core.ComfyUI;

/// <summary>真实 ComfyUI HTTP + WebSocket 客户端。</summary>
public sealed class ComfyApiClient : IComfyClient, IDisposable
{
    private readonly HttpClient _http;
    private readonly string _wsBase;
    private CancellationTokenSource? _listenCts;
    private Task? _listenTask;
    private readonly Dictionary<string, DateTime> _startedAt = new();
    private readonly Dictionary<string, (int Value, int Max)> _nodeProgress = new();
    private string _activePromptId = string.Empty;
    // 所有插件共用同一条 WebSocket 连接与同一个 clientId，
    // 否则后初始化的插件提交任务时后端不会把进度 / 预览推送到已建立的连接。
    private readonly string _clientId = Guid.NewGuid().ToString("N");
    private readonly object _lock = new();
    private volatile bool _disposed;

    public bool IsMock => false;
    private volatile bool _progressChannelConnected;
    public bool IsProgressChannelConnected
    {
        get => _progressChannelConnected;
        private set => _progressChannelConnected = value;
    }

    public event EventHandler<ProgressUpdate>? ProgressChanged;
    public event EventHandler<GenerationOutcome>? GenerationCompleted;
    public event EventHandler<string>? ErrorOccurred;

    /// <summary>采样过程的实时预览帧（每采样一步推送一张）。</summary>
    public event EventHandler<PreviewFrame>? PreviewFrameReceived;

    public ComfyApiClient(string host = "127.0.0.1", int port = 8188)
    {
        var baseUrl = $"http://{host}:{port}/";
        _http = new HttpClient { BaseAddress = new Uri(baseUrl), Timeout = TimeSpan.FromSeconds(30) };
        _wsBase = $"ws://{host}:{port}/ws";
    }

    public async Task<ComfyStatus> GetStatusAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            cts.CancelAfter(TimeSpan.FromSeconds(5));
            var stats = await _http.GetFromJsonAsync<JsonElement>("system_stats", cts.Token);
            int running = 0, pending = 0;
            string? version = null;
            if (stats.ValueKind == JsonValueKind.Object)
            {
                if (stats.TryGetProperty("system", out var sys) && sys.TryGetProperty("comfyui_version", out var v))
                    version = v.GetString();
                if (stats.TryGetProperty("queue_running", out var qr) && qr.ValueKind == JsonValueKind.Array)
                    running = qr.GetArrayLength();
                if (stats.TryGetProperty("queue_pending", out var qp) && qp.ValueKind == JsonValueKind.Array)
                    pending = qp.GetArrayLength();
            }
            return new ComfyStatus { IsAvailable = true, Version = version, QueueRunning = running, QueuePending = pending };
        }
        catch (Exception ex)
        {
            return new ComfyStatus { IsAvailable = false, Message = ex.Message };
        }
    }

    public async Task<ObjectInfoResponse> GetObjectInfoAsync(CancellationToken cancellationToken = default)
    {
        var info = await _http.GetFromJsonAsync<ObjectInfoResponse>("object_info", cancellationToken)
                   ?? new ObjectInfoResponse();
        return info;
    }

    public async Task<PromptResponse> SubmitAsync(PromptRequest request, CancellationToken cancellationToken = default)
    {
        // 统一使用进度通道连接的 clientId，保证任何插件提交的任务都能收到进度与预览
        request.ClientId = _clientId;
        using var response = await _http.PostAsJsonAsync("prompt", request, cancellationToken);
        var body = await response.Content.ReadAsStringAsync(cancellationToken);
        if (!response.IsSuccessStatusCode)
            throw new InvalidOperationException($"ComfyUI 拒绝任务：{DescribePromptErrors(body)}");

        var result = JsonSerializer.Deserialize<PromptResponse>(body)
                     ?? throw new InvalidOperationException("ComfyUI 返回了空响应");
        if (result.NodeErrors is { Count: > 0 })
            throw new InvalidOperationException($"工作流参数错误：{DescribePromptErrors(body)}");
        if (string.IsNullOrWhiteSpace(result.PromptId))
            throw new InvalidOperationException("ComfyUI 未返回任务编号");

        var promptId = result.PromptId;
        lock (_lock)
        {
            _startedAt[promptId] = DateTime.UtcNow;
            _activePromptId = promptId;
        }

        // 兜底：即使 WebSocket 事件丢失或断开，也能通过轮询 /history 得到最终结果
        _ = Task.Run(() => PollHistoryLoopAsync(promptId));
        return result;
    }

    /// <summary>中断当前正在执行的任务。ComfyUI 的 /interrupt 会中止当前运行中的提示词，
    /// 随后通过 WebSocket 推送 execution_interrupted 事件，OnCompleted 走失败分支回到就绪态。</summary>
    public async Task InterruptAsync(CancellationToken cancellationToken = default)
    {
        using var response = await _http.PostAsync("interrupt", content: null, cancellationToken);
    }

    /// <summary>读取 /system_stats，解析 ComfyUI 看到的系统内存与设备显存，用于资源监视。</summary>
    public async Task<ComfyMemoryStats?> GetMemoryStatsAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            cts.CancelAfter(TimeSpan.FromSeconds(3));
            var root = await _http.GetFromJsonAsync<JsonElement>("system_stats", cts.Token);
            if (root.ValueKind != JsonValueKind.Object) return null;

            var stats = new ComfyMemoryStats();
            if (root.TryGetProperty("system", out var system) && system.ValueKind == JsonValueKind.Object)
            {
                stats.RamTotalBytes = ReadLong(system, "ram_total");
                stats.RamFreeBytes = ReadLong(system, "ram_free");
            }

            if (root.TryGetProperty("devices", out var devices) && devices.ValueKind == JsonValueKind.Array &&
                devices.GetArrayLength() > 0 && devices[0].ValueKind == JsonValueKind.Object)
            {
                var device = devices[0];
                stats.DeviceName = device.TryGetProperty("name", out var name) && name.ValueKind == JsonValueKind.String
                    ? name.GetString()
                    : null;
                stats.VramTotalBytes = ReadLong(device, "vram_total");
                stats.VramFreeBytes = ReadLong(device, "vram_free");
            }

            return stats;
        }
        catch
        {
            return null;
        }
    }

    /// <summary>
    /// 调用 ComfyUI 官方 POST /free 释放模型与显存缓存。
    /// 根据 ComfyUI 源码，free_memory 仅在 unload_models 同时为 true 时会生效；
    /// 接口只是给队列设置释放标记，不会终止进程或打断正在执行的任务。
    /// </summary>
    public async Task<bool> FreeMemoryAsync(bool unloadModels = true, bool freeMemory = true, CancellationToken cancellationToken = default)
    {
        if (freeMemory) unloadModels = true;
        if (!unloadModels) return true;

        try
        {
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            cts.CancelAfter(TimeSpan.FromSeconds(8));
            var payload = new { unload_models = unloadModels, free_memory = freeMemory };
            var json = JsonSerializer.Serialize(payload);
            using var content = new StringContent(json, Encoding.UTF8, "application/json");
            using var response = await _http.PostAsync("free", content, cts.Token);
            if (response.IsSuccessStatusCode) return true;

            // 兼容部分反向代理 / 旧版本把接口挂在 /api/free 下的情况
            if (response.StatusCode is System.Net.HttpStatusCode.NotFound or System.Net.HttpStatusCode.MethodNotAllowed)
            {
                using var fallbackContent = new StringContent(json, Encoding.UTF8, "application/json");
                using var fallback = await _http.PostAsync("api/free", fallbackContent, cts.Token);
                return fallback.IsSuccessStatusCode;
            }
            return false;
        }
        catch
        {
            return false;
        }
    }

    private static long ReadLong(JsonElement obj, string propertyName)
    {
        if (!obj.TryGetProperty(propertyName, out var value) || value.ValueKind != JsonValueKind.Number) return 0;
        if (value.TryGetInt64(out var l)) return l > 0 ? l : 0;
        return value.TryGetDouble(out var d) && d > 0 ? (long)d : 0;
    }

    public async Task<HistoryRecord?> GetHistoryAsync(string promptId, CancellationToken cancellationToken = default)
    {
        var dict = await _http.GetFromJsonAsync<Dictionary<string, HistoryRecord>>(
            $"history/{Uri.EscapeDataString(promptId)}", cancellationToken);
        return dict is null || dict.Count == 0 ? null : dict.Values.First();
    }

    public async Task<byte[]?> GetImageAsync(ImageFileInfo image, CancellationToken cancellationToken = default)
    {
        var url = $"view?filename={Uri.EscapeDataString(image.Filename)}" +
                  $"&type={Uri.EscapeDataString(image.Type)}" +
                  $"&subfolder={Uri.EscapeDataString(image.Subfolder)}";
        var bytes = await _http.GetByteArrayAsync(url, cancellationToken);
        return bytes.Length > 0 ? bytes : null;
    }

    public async Task<string> UploadImageAsync(byte[] imageBytes, string fileName, string subfolder = "",
        CancellationToken cancellationToken = default)
    {
        using var content = new MultipartFormDataContent();
        var fileContent = new ByteArrayContent(imageBytes);
        fileContent.Headers.ContentType = new MediaTypeHeaderValue("image/png");
        content.Add(fileContent, "image", fileName);
        content.Add(new StringContent("true"), "overwrite");
        content.Add(new StringContent("input"), "type");
        if (!string.IsNullOrWhiteSpace(subfolder))
            content.Add(new StringContent(subfolder), "subfolder");

        using var response = await _http.PostAsync("upload/image", content, cancellationToken);
        var body = await response.Content.ReadAsStringAsync(cancellationToken);
        if (!response.IsSuccessStatusCode)
            throw new InvalidOperationException($"上传图片失败：{DescribePromptErrors(body)}");

        string? name = null;
        string? sub = null;
        try
        {
            using var doc = JsonDocument.Parse(body);
            var root = doc.RootElement;
            if (root.TryGetProperty("name", out var n)) name = n.GetString();
            if (root.TryGetProperty("subfolder", out var s)) sub = s.GetString();
        }
        catch (JsonException) { /* 响应异常时退回本地文件名 */ }

        if (string.IsNullOrWhiteSpace(name)) name = fileName;
        if (string.IsNullOrWhiteSpace(sub)) sub = subfolder;
        return string.IsNullOrWhiteSpace(sub) ? name : $"{sub}/{name}";
    }

    public Task ConnectProgressChannelAsync(string clientId, CancellationToken cancellationToken = default)
    {
        if (_disposed) return Task.CompletedTask;
        if (_listenTask is { IsCompleted: false }) return Task.CompletedTask;
        // 上一次监听已自然结束，释放其取消源后再开启新通道
        try { _listenCts?.Dispose(); } catch { }
        var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        _listenCts = cts;
        _listenTask = Task.Run(() => ListenLoopAsync(_clientId, cts.Token));
        return Task.CompletedTask;
    }

    private async Task ListenLoopAsync(string clientId, CancellationToken ct)
    {
        var uri = new Uri($"{_wsBase}?clientId={Uri.EscapeDataString(clientId)}");
        while (!ct.IsCancellationRequested)
        {
            try
            {
                using var ws = new ClientWebSocket();
                await ws.ConnectAsync(uri, ct);
                IsProgressChannelConnected = true;

                // 首条消息协商特性：开启后后端会以「带元数据」的二进制帧推送采样预览
                var flags = Encoding.UTF8.GetBytes(
                    "{\"type\":\"feature_flags\",\"data\":{\"supports_preview_metadata\":true}}");
                await ws.SendAsync(flags, WebSocketMessageType.Text, true, ct);

                var buffer = new byte[64 * 1024];

                while (!ct.IsCancellationRequested && ws.State == WebSocketState.Open)
                {
                    using var ms = new MemoryStream();
                    WebSocketReceiveResult result;
                    do
                    {
                        result = await ws.ReceiveAsync(buffer, ct);
                        if (result.MessageType == WebSocketMessageType.Close) break;
                        ms.Write(buffer, 0, result.Count);
                    } while (!result.EndOfMessage);

                    if (result.MessageType == WebSocketMessageType.Close) break;

                    // 二进制帧是采样预览图：直接用 MemoryStream 内部缓冲 + 长度解析，避免多拷贝一份整帧字节
                    if (result.MessageType == WebSocketMessageType.Binary)
                    {
                        HandleBinaryFrame(ms.GetBuffer(), (int)ms.Length);
                        continue;
                    }

                    var json = Encoding.UTF8.GetString(ms.GetBuffer(), 0, (int)ms.Length);
                    HandleMessage(json);
                }
            }
            catch (OperationCanceledException) { break; }
            catch (Exception ex)
            {
                if (_disposed || ct.IsCancellationRequested) break;
                IsProgressChannelConnected = false;
                RaiseError($"进度通道断开：{ex.Message}");
                try { await Task.Delay(2000, ct); } catch (OperationCanceledException) { break; }
            }
        }
        IsProgressChannelConnected = false;
    }

    private void HandleMessage(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            if (!root.TryGetProperty("type", out var typeEl)) return;
            var type = typeEl.GetString();
            if (!root.TryGetProperty("data", out var data)) return;

            var promptId = data.TryGetProperty("prompt_id", out var p) ? p.GetString() ?? string.Empty : string.Empty;

            switch (type)
            {
                case "progress":
                    if (data.TryGetProperty("value", out var v) && data.TryGetProperty("max", out var m))
                    {
                        var nodeId = data.TryGetProperty("node", out var n) ? n.GetString() : null;
                        int value = ToInt(v), max = ToInt(m);
                        if (!string.IsNullOrEmpty(nodeId))
                        {
                            lock (_lock) _nodeProgress[nodeId] = (value, max);
                        }
                        RaiseProgress(new ProgressUpdate
                        {
                            PromptId = promptId,
                            Value = value,
                            Max = max,
                            NodeId = nodeId,
                            NodeStates = string.IsNullOrEmpty(nodeId)
                                ? null
                                : new Dictionary<string, (int, int)> { [nodeId] = (value, max) }
                        });
                    }
                    break;

                case "progress_state":
                    // 新版 ComfyUI 用 progress_state 汇总节点进度；取进度占比最高的节点作为整体进度
                    if (data.TryGetProperty("nodes", out var nodes) && nodes.ValueKind == JsonValueKind.Object)
                    {
                        int bestValue = 0, bestMax = 0;
                        double bestRatio = -1;
                        var states = new Dictionary<string, (int, int)>();
                        foreach (var node in nodes.EnumerateObject())
                        {
                            if (!node.Value.TryGetProperty("value", out var nv) || !node.Value.TryGetProperty("max", out var nm)) continue;
                            if (nv.ValueKind != JsonValueKind.Number || nm.ValueKind != JsonValueKind.Number) continue;
                            int nvI = ToInt(nv), nmI = ToInt(nm);
                            // 1/1 是 LoadImage、Cache 这类瞬时完成节点的状态，不代表采样进度，
                            // 直接参与“取最高占比”会在采样开始前就误报 100%。
                            if (nmI <= 1) continue;
                            double ratio = (double)nvI / nmI;
                            if (ratio > bestRatio) { bestRatio = ratio; bestValue = nvI; bestMax = nmI; }

                            lock (_lock) _nodeProgress[node.Name] = (nvI, nmI);
                            states[node.Name] = (nvI, nmI);
                        }
                        if (bestMax > 0)
                            RaiseProgress(new ProgressUpdate
                            {
                                PromptId = promptId,
                                Value = bestValue,
                                Max = bestMax,
                                NodeStates = states
                            });
                    }
                    break;

                case "execution_success":
                case "execution_complete":
                    if (promptId.Length > 0 && !_disposed)
                    {
                        _ = Task.Run(async () =>
                        {
                            try { await CompleteFromHistoryAsync(promptId).ConfigureAwait(false); }
                            catch (Exception ex) { RaiseError($"处理任务完成失败：{ex.Message}"); }
                        });
                    }
                    break;

                case "execution_error":
                    {
                        var nodeType = data.TryGetProperty("node_type", out var nt) ? nt.GetString() : null;
                        var nodeId = data.TryGetProperty("node_id", out var ni) ? ni.GetString() : null;
                        var raw = data.TryGetProperty("exception_message", out var e) ? e.GetString() : "执行失败";
                        FailPrompt(promptId, FormatNodeError(nodeType, nodeId, raw));
                        break;
                    }

                case "execution_interrupted":
                    FailPrompt(promptId, "任务已中断");
                    break;

                // 注意：executed 是逐节点的输出事件（PreviewAny 这类节点会在采样开始前就触发），不能当作任务完成。
            }
        }
        catch (JsonException) { /* 忽略非 JSON 消息 */ }
        catch (Exception ex)
        {
            // 单条异常消息不能拖垮整个监听循环
            RaiseError($"处理进度消息失败：{ex.Message}");
        }
    }

    /// <summary>解析二进制预览帧。
    /// 帧格式（ComfyUI protocol.py）：
    ///   1 PREVIEW_IMAGE              → 4 字节图像类型(1=JPEG,2=PNG) + 图像数据
    ///   2 UNENCODED_PREVIEW_IMAGE    → 原始图像数据
    ///   4 PREVIEW_IMAGE_WITH_METADATA→ 4 字节元数据长度 + 元数据 JSON + 图像数据
    /// </summary>
    private void HandleBinaryFrame(byte[] data, int length)
    {
        try
        {
            if (length < 8 || length > data.Length) return;

            int eventType = (data[0] << 24) | (data[1] << 16) | (data[2] << 8) | data[3];
            int offset = 4;
            string promptId = string.Empty;
            string? nodeId = null;

            if (eventType == 4)
            {
                int metaLength = (data[4] << 24) | (data[5] << 16) | (data[6] << 8) | data[7];
                offset = 8;
                if (metaLength <= 0 || length < offset + metaLength) return;

                var metaJson = Encoding.UTF8.GetString(data, offset, metaLength);
                offset += metaLength;
                try
                {
                    using var doc = JsonDocument.Parse(metaJson);
                    var root = doc.RootElement;
                    if (root.TryGetProperty("prompt_id", out var pid))
                        promptId = pid.GetString() ?? string.Empty;
                    if (root.TryGetProperty("node_id", out var nid))
                        nodeId = nid.GetString();
                }
                catch (JsonException) { /* 元数据解析失败不影响图像本身 */ }
            }
            else if (eventType == 1)
            {
                // 4 字节图像类型标记
                offset = 8;
            }
            // eventType == 2：原始图像数据

            if (offset >= length) return;
            var imageBytes = new byte[length - offset];
            Array.Copy(data, offset, imageBytes, 0, imageBytes.Length);
            if (imageBytes.Length == 0) return;

            lock (_lock)
            {
                if (promptId.Length == 0) promptId = _activePromptId;
                // 只转发当前活动任务的预览帧。队列切换后上一笔任务的迟到帧、
                // 或后端被外部客户端触发产生的预览一律丢弃，避免串到当前插件的预览舞台。
                if (string.IsNullOrEmpty(promptId) || !string.Equals(promptId, _activePromptId, StringComparison.Ordinal))
                    return;
            }

            int step = 0;
            if (nodeId is not null)
            {
                lock (_lock)
                {
                    if (_nodeProgress.TryGetValue(nodeId, out var p)) step = p.Value;
                }
            }

            RaisePreview(new PreviewFrame
            {
                PromptId = promptId,
                NodeId = nodeId,
                Bytes = imageBytes,
                Step = step
            });
        }
        catch (Exception ex)
        {
            RaiseError($"处理预览帧失败：{ex.Message}");
        }
    }

    /// <summary>进度字段可能是整数或浮点数，统一转成 int，避免 GetInt32 抛异常。</summary>
    private static int ToInt(JsonElement element)
    {
        if (element.ValueKind != JsonValueKind.Number) return 0;
        if (element.TryGetInt32(out var i)) return i;
        return element.TryGetDouble(out var d) ? (int)Math.Round(d) : 0;
    }

    private bool TryTakeStarted(string promptId, out DateTime start)
    {
        lock (_lock)
        {
            if (!_startedAt.Remove(promptId, out start)) return false;
            _nodeProgress.Clear();
            if (_activePromptId == promptId) _activePromptId = string.Empty;
            return true;
        }
    }

    /// <summary>
    /// 从 /history 读取最终结果并触发完成事件；同一任务只会生效一次。
    /// 返回 false 表示尚未拿到有效图片输出，调用方应保留任务交给兜底轮询处理。
    /// </summary>
    private async Task<bool> CompleteFromHistoryAsync(string promptId)
    {
        lock (_lock)
        {
            if (!_startedAt.ContainsKey(promptId)) return false;
        }

        HistoryRecord? record = null;
        for (int i = 0; i < 10 && record is null; i++)
        {
            try { record = await GetHistoryAsync(promptId); }
            catch { /* 历史记录尚未写入时重试 */ }
            if (record is null) await Task.Delay(300);
        }

        // 没有结果记录或没有输出图片时不能误报成功，保留 _startedAt 由轮询兜底判定。
        var files = record?.GetImageFiles();
        if (files is null || files.Count == 0) return false;
        if (!TryTakeStarted(promptId, out var start)) return false;
        if (_disposed) return false;

        RaiseCompleted(new GenerationOutcome
        {
            PromptId = promptId,
            ImageFiles = files,
            Duration = DateTime.UtcNow - start,
            Success = true
        });
        return true;
    }

    private void FailPrompt(string promptId, string message)
    {
        if (string.IsNullOrEmpty(promptId)) return;
        if (!TryTakeStarted(promptId, out var start)) return;
        if (_disposed) return;
        RaiseCompleted(new GenerationOutcome
        {
            PromptId = promptId,
            Success = false,
            ErrorMessage = message,
            Duration = DateTime.UtcNow - start
        });
    }

    /// <summary>兜底轮询：WebSocket 断开或事件丢失时，仍能从 /history 得到最终结果。</summary>
    private async Task PollHistoryLoopAsync(string promptId)
    {
        var deadline = DateTime.UtcNow.AddHours(1);
        int missing = 0;
        while (!_disposed && DateTime.UtcNow < deadline)
        {
            try { await Task.Delay(1500); } catch { return; }

            bool pending;
            lock (_lock) pending = _startedAt.ContainsKey(promptId);
            if (!pending) return;

            HistoryRecord? record = null;
            try { record = await GetHistoryAsync(promptId); } catch { }

            if (record is not null)
            {
                var (success, error) = ReadHistoryStatus(record);
                if (success == true)
                {
                    if (!await CompleteFromHistoryAsync(promptId))
                        FailPrompt(promptId, "后端未返回有效的图片输出");
                    return;
                }
                if (success == false) { FailPrompt(promptId, error ?? "执行失败"); return; }
                continue;
            }

            if (await IsInQueueAsync(promptId)) { missing = 0; continue; }
            if (++missing >= 4)
            {
                FailPrompt(promptId, "任务已从后端队列中消失（后端可能已重启或被中断）");
                return;
            }
        }

        if (!_disposed)
        {
            bool stillPending;
            lock (_lock) stillPending = _startedAt.ContainsKey(promptId);
            if (stillPending) FailPrompt(promptId, "任务超时（超过 1 小时仍未返回结果）");
        }
    }

    private async Task<bool> IsInQueueAsync(string promptId)
    {
        try
        {
            var queue = await _http.GetFromJsonAsync<JsonElement>("queue");
            foreach (var key in new[] { "queue_running", "queue_pending" })
            {
                if (!queue.TryGetProperty(key, out var arr) || arr.ValueKind != JsonValueKind.Array) continue;
                foreach (var item in arr.EnumerateArray())
                {
                    if (item.ValueKind == JsonValueKind.Array && item.GetArrayLength() > 1 &&
                        item[1].ValueKind == JsonValueKind.String &&
                        item[1].GetString() == promptId)
                        return true;
                }
            }
        }
        catch { /* 查询失败按不在队列处理，后续仍会继续轮询 */ }
        return false;
    }

    private static (bool? Success, string? Error) ReadHistoryStatus(HistoryRecord record)
    {
        var status = record.Status;
        if (status.ValueKind != JsonValueKind.Object) return (null, null);

        var statusStr = status.TryGetProperty("status_str", out var ss) && ss.ValueKind == JsonValueKind.String
            ? ss.GetString() : null;

        if (statusStr == "success") return (true, null);
        if (statusStr != "error") return (null, null);

        string? error = null;
        if (status.TryGetProperty("messages", out var messages) && messages.ValueKind == JsonValueKind.Array)
        {
            foreach (var msg in messages.EnumerateArray())
            {
                if (msg.ValueKind != JsonValueKind.Array || msg.GetArrayLength() < 2) continue;
                if (msg[0].ValueKind != JsonValueKind.String || msg[0].GetString() != "execution_error") continue;
                var d = msg[1];
                var nt = d.TryGetProperty("node_type", out var a) ? a.GetString() : null;
                var nid = d.TryGetProperty("node_id", out var b) ? b.GetString() : null;
                var em = d.TryGetProperty("exception_message", out var c) ? c.GetString() : null;
                error = FormatNodeError(nt, nid, em ?? "执行失败");
            }
        }
        return (false, error ?? "执行失败");
    }

    private static string FormatNodeError(string? nodeType, string? nodeId, string? message)
    {
        var text = (message ?? "执行失败").Replace("\r", " ").Replace("\n", " ").Trim();
        if (text.Contains("Errno 22", StringComparison.OrdinalIgnoreCase))
            text = "后端进程的输出流已失效（通常是旧的残留后端进程），请重启后端后重试";
        if (text.Length > 240) text = text[..240] + "…";
        var who = string.IsNullOrWhiteSpace(nodeType)
            ? nodeId ?? string.Empty
            : string.IsNullOrWhiteSpace(nodeId) ? nodeType! : $"{nodeType}（节点 {nodeId}）";
        return string.IsNullOrWhiteSpace(who) ? text : $"{who} 执行失败：{text}";
    }

    /// <summary>把 /prompt 的错误响应整理成可读信息（校验失败时 node_errors 里才有具体原因）。</summary>
    private static string DescribePromptErrors(string body)
    {
        try
        {
            using var doc = JsonDocument.Parse(body);
            var root = doc.RootElement;
            var parts = new List<string>();

            if (root.TryGetProperty("error", out var err))
            {
                if (err.ValueKind == JsonValueKind.Object)
                {
                    var message = err.TryGetProperty("message", out var mm) ? mm.GetString() : null;
                    var details = err.TryGetProperty("details", out var dd) ? dd.GetString() : null;
                    if (!string.IsNullOrWhiteSpace(message))
                        parts.Add(string.IsNullOrWhiteSpace(details) ? message : $"{message}（{details}）");
                }
                else if (err.ValueKind == JsonValueKind.String)
                {
                    parts.Add(err.GetString() ?? string.Empty);
                }
            }

            if (root.TryGetProperty("node_errors", out var nodeErrors) && nodeErrors.ValueKind == JsonValueKind.Object)
            {
                foreach (var node in nodeErrors.EnumerateObject())
                {
                    if (!node.Value.TryGetProperty("errors", out var errs) || errs.ValueKind != JsonValueKind.Array) continue;
                    foreach (var e in errs.EnumerateArray())
                    {
                        var message = e.TryGetProperty("message", out var em) ? em.GetString() : null;
                        var details = e.TryGetProperty("details", out var ed) ? ed.GetString() : null;
                        if (string.IsNullOrWhiteSpace(message)) continue;
                        parts.Add(string.IsNullOrWhiteSpace(details) ? $"{node.Name}: {message}" : $"{node.Name}: {message}（{details}）");
                    }
                }
            }

            return parts.Count > 0 ? string.Join("；", parts) : body;
        }
        catch
        {
            return body;
        }
    }

    private void RaiseError(string message)
    {
        try { ErrorOccurred?.Invoke(this, message); } catch { }
    }

    private void RaiseProgress(ProgressUpdate update)
    {
        try { ProgressChanged?.Invoke(this, update); }
        catch (Exception ex) { RaiseError($"处理进度回调失败：{ex.Message}"); }
    }

    private void RaisePreview(PreviewFrame frame)
    {
        try { PreviewFrameReceived?.Invoke(this, frame); } catch { }
    }

    private void RaiseCompleted(GenerationOutcome outcome)
    {
        try { GenerationCompleted?.Invoke(this, outcome); }
        catch (Exception ex) { RaiseError($"处理完成回调失败：{ex.Message}"); }
    }

    public void Dispose()
    {
        _disposed = true;
        _progressChannelConnected = false;
        // 不立即 Dispose _listenCts：监听循环仍在后台持有其 Token，
        // 提前释放会让取消中的异常变成 ObjectDisposedException 并误报错误。
        _listenCts?.Cancel();
        _http.Dispose();
    }
}
