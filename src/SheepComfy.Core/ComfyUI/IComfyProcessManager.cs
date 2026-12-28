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
