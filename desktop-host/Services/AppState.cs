using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Windows;
using WinTweakStudio.Models;
using WinTweakStudio.Themes;

namespace WinTweakStudio.Services;

public sealed class AppState : IDisposable
{
    public string MemoryPath { get; private set; }
    public DashboardPayload Payload { get; private set; } = new();
    public MiniAppManager MiniApps { get; } = new();
    public AchievementService Achievements { get; }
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
        Achievements = new AchievementService();
        WireAchievementToasts();
    }

    internal AppState(string memoryPath)
    {
        MemoryPath = memoryPath;
        var dir = Path.GetDirectoryName(memoryPath) ?? Path.GetTempPath();
        Achievements = new AchievementService(
            Path.Combine(dir, "achievements.json"),
            Path.Combine(dir, "signal_archive"));
        WireAchievementToasts();
    }

    private void WireAchievementToasts()
    {
        Achievements.AchievementUnlocked += (def, desc) =>
        {
            var title = Loc.IsEnglish ? def.TitleEn : def.TitleRu;
            var rarity = AchievementService.GetRarityLabel(def.Rarity);
            Notify($"★ [{rarity}] {title}: {desc}", false);
        };
    }

    public LocalAccount? ActiveAccount =>
        Payload.Memory.Accounts.FirstOrDefault(a => a.Id == Payload.Memory.ActiveAccountId);

    public async Task ReloadAsync(Window? window = null, bool forceTheme = false)
    {
        var path = MemoryPath;
        var payload = await Task.Run(() => CoreBridge.GetDashboard(path));
        payload.Memory.Customization.PortableMemory = string.Equals(path, CoreBridge.PortableMemoryPath, StringComparison.OrdinalIgnoreCase);
        Payload = payload;
        Loc.ApplySetting(payload.Memory.Customization.Language, notify: true);
        ThemeManager.Apply(payload.Memory.Customization, window, payload.Memory.Mods, forceTheme);
        Achievements.EvaluateMemoryState(
            payload.Memory.Baselines.Count,
            payload.Memory.CustomTweaks.Count,
            payload.Memory.Mods.Count(m => m.Enabled));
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

        var custom = JsonSerializer.Deserialize<AppCustomization>(JsonSerializer.Serialize(Payload.Memory.Customization))!;
        custom.EulaAccepted = true;
        return await SaveCustomizationAsync(custom, owner);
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
        if (res.Ok)
            Achievements.RecordTweakApplied(latest.Memory.Baselines.Count);
        return res;
    }

    public async Task<OpResult> RevertTweakAsync(string tweakId)
    {
        var res = await Task.Run(() => CoreBridge.RevertTweak(MemoryPath, tweakId));
        if (res.RestartExplorer) ExplorerRestartSuggested = true;
        if (res.RequiresReboot) RebootSuggested = true;
        await ReloadAsync();
        Notify(res.Message, !res.Ok);
        return res;
    }

    public async Task<SimpleResult> RevertAllAsync()
    {
        var res = await Task.Run(() => CoreBridge.RevertAll(MemoryPath));
        if (res.RestartExplorer) ExplorerRestartSuggested = true;
        if (res.RequiresReboot) RebootSuggested = true;
        await ReloadAsync();
        Notify(res.Message, !res.Ok);
        return res;
    }

    public async Task<RamOptimizeResult> OptimizeRamAsync()
    {
        var res = await Task.Run(() => CoreBridge.OptimizeRam(MemoryPath));
        await ReloadAsync();
        var freed = Math.Max(0, res.FreedMb);
        Notify(Loc.T($"RAM trimmed: {freed} MB freed ({res.ProcessesTrimmed} processes)",
            $"RAM оптимизирована: освобождено {freed} МБ (обработано {res.ProcessesTrimmed} процессов)"), false);
        Achievements.RecordRamTrim();
        return res;
    }

    public async Task<bool> SaveCustomizationAsync(AppCustomization custom, Window? window)
    {
        var res = await Task.Run(() => CoreBridge.SaveCustomization(MemoryPath, custom));
        if (!res.Ok) { Notify(res.Message, true); return false; }
        if (custom.PortableMemory && MemoryPath != CoreBridge.PortableMemoryPath)
        {
            var mig = await Task.Run(() => CoreBridge.MigrateMemory(MemoryPath, CoreBridge.PortableMemoryPath));
            if (mig.Ok)
            {
                try { File.Delete(MemoryPath); }
                catch (IOException ex) { Notify(ex.Message, true); return false; }
                catch (UnauthorizedAccessException ex) { Notify(ex.Message, true); return false; }
                MemoryPath = CoreBridge.PortableMemoryPath;
            }
            else { Notify(mig.Message, true); return false; }
        }
        else if (!custom.PortableMemory && MemoryPath != CoreBridge.DefaultMemoryPath)
        {
            var mig = await Task.Run(() => CoreBridge.MigrateMemory(MemoryPath, CoreBridge.DefaultMemoryPath));
            if (mig.Ok)
            {
                // Turning portable mode off must also disable the first-run marker.
                try
                {
                    File.Delete(Path.Combine(Path.GetDirectoryName(CoreBridge.PortableMemoryPath)!, "portable.flag"));
                    File.Delete(MemoryPath);
                }
                catch (IOException ex) { Notify(ex.Message, true); return false; }
                catch (UnauthorizedAccessException ex) { Notify(ex.Message, true); return false; }
                MemoryPath = CoreBridge.DefaultMemoryPath;
            }
            else { Notify(mig.Message, true); return false; }
        }
        var themeChanged = !string.Equals(Payload.Memory.Customization.ThemeId, custom.ThemeId, StringComparison.OrdinalIgnoreCase)
                           || !string.Equals(Payload.Memory.Customization.AccentHex, custom.AccentHex, StringComparison.OrdinalIgnoreCase);
        Payload.Memory.Customization = custom;
        ThemeManager.Apply(custom, window, Payload.Memory.Mods, force: true);
        Loc.ApplySetting(custom.Language, notify: true);
        if (themeChanged)
            Achievements.RecordThemeChanged();
        return true;
    }

    public static string HashPassword(string raw) =>
        CoreBridge.HashPassword(raw);

    public void Notify(string message, bool isError = false) =>
        ToastRequested?.Invoke(message, isError);

    public void Navigate(string page, string? category = null) =>
        NavigateRequested?.Invoke(page, category);

    public bool IsDisposedSafe { get; private set; }

    public void Dispose()
    {
        IsDisposedSafe = true;
        Achievements.StopArgAudio();
        MiniApps.Dispose();
    }
}
