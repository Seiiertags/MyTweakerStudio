using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Windows;
using WinTweakStudio.Models;
using WinTweakStudio.Themes;

namespace WinTweakStudio.Services;

public sealed class AppState : IDisposable
{
    public string MemoryPath { get; private set; }
    public DashboardPayload Payload { get; private set; } = new();
    public MiniAppManager MiniApps { get; } = new();
    public RecoveryStatusResult LastRecoveryStatus { get; private set; } = new();
    public bool ExplorerRestartSuggested { get; set; }
    public bool RebootSuggested { get; set; }

    public event Action? StateUpdated;
    public event Action<RamSnapshot>? RamUpdated;
    public event Action<string, int>? SingleTweakUpdated;
    public event Action<string, bool>? ToastRequested;
    public event Action<string, string?>? NavigateRequested;

    public AppState()
    {
        MemoryPath = CoreBridge.ResolveMemoryPath();
    }

    public LocalAccount? ActiveAccount =>
        Payload.Memory.Accounts.FirstOrDefault(a => a.Id == Payload.Memory.ActiveAccountId);

    public async Task ReloadAsync(Window? window = null, bool forceTheme = false)
    {
        var path = MemoryPath;
        var payload = await Task.Run(() => CoreBridge.GetDashboard(path));
        Payload = payload;
        Loc.ApplySetting(payload.Memory.Customization.Language, notify: true);
        ThemeManager.Apply(payload.Memory.Customization, window, payload.Memory.Mods, forceTheme);
        StateUpdated?.Invoke();
    }

    public async Task CheckEmergencyRecoveryOnStartupAsync()
    {
        var rec = await Task.Run(() => WorkshopBridge.CheckAndPrepareRecovery(MemoryPath));
        LastRecoveryStatus = rec;
        if (rec.Triggered)
        {
            Notify(rec.Message, !rec.Ok);
        }
    }

    public async Task<bool> EnsureSafetyConsentAsync(Window? owner = null)
    {
        if (Payload.Memory.Customization.EulaAccepted) return true;
        var res = owner != null
            ? MessageBox.Show(owner, Loc.EulaFullText(), Loc.T("consent_title"), MessageBoxButton.YesNo, MessageBoxImage.Information)
            : MessageBox.Show(Loc.EulaFullText(), Loc.T("consent_title"), MessageBoxButton.YesNo, MessageBoxImage.Information);
        if (res != MessageBoxResult.Yes) return false;

        Payload.Memory.Customization.EulaAccepted = true;
        await SaveCustomizationAsync(Payload.Memory.Customization, owner);
        return true;
    }

    public async Task RefreshRamOnlyAsync()
    {
        var ram = await Task.Run(CoreBridge.GetRamInfo);
        Payload.System.TotalRamMb = ram.TotalRamMb;
        Payload.System.AvailableRamMb = ram.AvailableRamMb;
        Payload.System.MemoryLoadPercent = ram.MemoryLoadPercent;
        Payload.System.TotalPagefileMb = ram.TotalPagefileMb;
        Payload.System.AvailablePagefileMb = ram.AvailablePagefileMb;
        RamUpdated?.Invoke(ram);
    }

    public async Task<OpResult> ApplyTweakAsync(string tweakId, bool enable)
    {
        var res = await Task.Run(() => CoreBridge.ApplyTweak(MemoryPath, tweakId, enable));
        if (res.RestartExplorer) ExplorerRestartSuggested = true;
        if (res.RequiresReboot) RebootSuggested = true;

        var latest = await Task.Run(() => CoreBridge.GetDashboard(MemoryPath));
        Payload = latest;
        SingleTweakUpdated?.Invoke(tweakId, res.NewState);
        Notify(res.Message, !res.Ok);
        return res;
    }

    public async Task<OpResult> RevertTweakAsync(string tweakId)
    {
        var res = await Task.Run(() => CoreBridge.RevertTweak(MemoryPath, tweakId));
        if (res.RestartExplorer) ExplorerRestartSuggested = true;
        await ReloadAsync();
        Notify(res.Message, !res.Ok);
        return res;
    }

    public async Task<SimpleResult> RevertAllAsync()
    {
        var res = await Task.Run(() => CoreBridge.RevertAll(MemoryPath));
        await ReloadAsync();
        Notify(res.Message, !res.Ok);
        return res;
    }

    public async Task<RamOptimizeResult> OptimizeRamAsync()
    {
        var res = await Task.Run(() => CoreBridge.OptimizeRam(MemoryPath));
        await ReloadAsync();
        var freed = Math.Max(0, res.FreedMb);
        Notify($"RAM оптимизирована: освобождено {freed} МБ (обработано {res.ProcessesTrimmed} процессов)", false);
        return res;
    }

    public async Task SaveCustomizationAsync(AppCustomization custom, Window? window)
    {
        Loc.ApplySetting(custom.Language, notify: true);
        ThemeManager.Apply(custom, window, Payload.Memory.Mods, force: true);
        var res = await Task.Run(() => CoreBridge.SaveCustomization(MemoryPath, custom));
        if (custom.PortableMemory && MemoryPath != CoreBridge.PortableMemoryPath)
        {
            var mig = await Task.Run(() => CoreBridge.MigrateMemory(MemoryPath, CoreBridge.PortableMemoryPath));
            if (mig.Ok)
            {
                if (File.Exists(MemoryPath)) try { File.Delete(MemoryPath); } catch { }
                MemoryPath = CoreBridge.PortableMemoryPath;
            }
        }
        else if (!custom.PortableMemory && MemoryPath != CoreBridge.DefaultMemoryPath)
        {
            var mig = await Task.Run(() => CoreBridge.MigrateMemory(MemoryPath, CoreBridge.DefaultMemoryPath));
            if (mig.Ok)
            {
                if (File.Exists(MemoryPath)) try { File.Delete(MemoryPath); } catch { }
                MemoryPath = CoreBridge.DefaultMemoryPath;
            }
        }
        if (!res.Ok) Notify(res.Message, true);
        Payload.Memory.Customization = custom;
    }

    public static string HashPassword(string raw)
    {
        if (string.IsNullOrEmpty(raw)) return "";
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes("MTS-SALT::" + raw));
        return Convert.ToHexString(bytes).ToLowerInvariant();
    }

    public void Notify(string message, bool isError = false) =>
        ToastRequested?.Invoke(message, isError);

    public void Navigate(string page, string? category = null) =>
        NavigateRequested?.Invoke(page, category);

    public bool IsDisposedSafe { get; private set; }

    public void Dispose()
    {
        IsDisposedSafe = true;
        MiniApps.Dispose();
    }
}
