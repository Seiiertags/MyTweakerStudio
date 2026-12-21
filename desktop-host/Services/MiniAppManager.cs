using WinTweakStudio.Models;

namespace WinTweakStudio.Services;

/// <summary>
/// Thin UI facade over rust-core's workshop mini-app process manager.
/// </summary>
public sealed class MiniAppManager : IDisposable
{
    public event Action<string>? StateChanged;

    public bool IsRunning(string appId) =>
        CoreBridge.MiniAppStatus(appId).Running;

    public int? GetPid(string appId)
    {
        var pid = CoreBridge.MiniAppStatus(appId).Pid;
        return pid.HasValue ? (int)pid.Value : null;
    }

    public IReadOnlyList<string> GetLogs(string appId) =>
        CoreBridge.MiniAppStatus(appId).Logs;

    public (bool Ok, string Message) Start(MiniAppConfig cfg)
    {
        var res = CoreBridge.MiniAppStart(cfg);
        if (res.Ok) StateChanged?.Invoke(cfg.Id);
        return (res.Ok, res.Message);
    }

    public (bool Ok, string Message) Stop(string appId)
    {
        var res = CoreBridge.MiniAppStop(appId);
        StateChanged?.Invoke(appId);
        return (res.Ok, res.Message);
    }

    public void Dispose() => CoreBridge.MiniAppStopAll();
}
