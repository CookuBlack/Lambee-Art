// ============================================================================
//  Lambee Art · 羊仔本地 AI 创作台
//  Copyright (c) 2026 Cooku Black (https://github.com/CookuBlack). All rights reserved.
//  Licensed under the Lambee Art Source-Available License 1.0 — output commercial use allowed; software resale prohibited.
//  Author fingerprint: LA-E04B-CC37-17C5  ·  CookuBlack  ·  Lambee Art
// ============================================================================
namespace SheepComfy.Core.ComfyUI;

public interface IComfyProcessManager
{
    ComfyProcessState State { get; }
    event EventHandler<ComfyProcessState>? StateChanged;
    event EventHandler<string>? ErrorOccurred;

    Task StartAsync(string python, string comfyPath, string args, int port, CancellationToken cancellationToken = default);
    Task StopAsync(CancellationToken cancellationToken = default);
    Task<bool> HealthCheckAsync(int port, CancellationToken cancellationToken = default);
}
