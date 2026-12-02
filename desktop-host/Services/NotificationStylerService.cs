using System.Diagnostics;
using System.IO;
using System.Reflection;
using Microsoft.Win32;
using WinTweakStudio.Models;

namespace WinTweakStudio.Services;

public sealed record NotificationPresetInfo(
    string Id,
    string Name,
    string Description,
    string TintHex,
    string AccentHex,
    string BorderHex,
    int DefaultOpacity,
    int DefaultRadius,
    int BackdropType);

public static class NotificationStylerService
{
    public const string ModId = "notification-center-styler";
    private const string RegSubkey = @"Software\MyTweakerStudio\NotificationStyler";
    private static readonly string[] TargetProcesses = ["ShellHost.exe", "ShellExperienceHost.exe"];
    private static readonly HashSet<int> _seenShellPids = [];

    public static readonly IReadOnlyList<NotificationPresetInfo> Presets =
    [
        new("liquid-glass", "Liquid Glass", "Глубокое жидкое стекло с голубым контуром и высоким блюром", "#8C101626", "#FF70BFFF", "#68FFFFFF", 52, 16, 3),
        new("translucent-shell", "Translucent Shell", "Классический стиль Windhawk TranslucentShell с мягким матовым затемнением", "#7A0D111A", "#FFA58BFF", "#42FFFFFF", 48, 14, 3),
        new("frosty-glass", "Frosty Glass", "Морозный прозрачный ледяной эффект со светлой кромкой", "#70162234", "#FF7CE8FF", "#80D8F3FF", 44, 18, 3),
        new("matter-dark", "Matter Dark", "Строгий минималистичный матовый графит с тонкой рамкой", "#C8141417", "#FFE2E4EC", "#35FFFFFF", 78, 12, 2),
        new("midnight-rose", "Midnight Rose (Seiiertags)", "Фирменная сливово-розовая тема в стиле плагина Seiiertags", "#9A180D20", "#FFFF4FA3", "#72FF7BBF", 60, 16, 3),
        new("amber-acrylic", "Amber Glow", "Тёплое янтарное стекло с золотым свечением границы", "#961B150B", "#FFFBBF24", "#64FBBF24", 58, 14, 3),
    ];

    public static string GetInstalledDllPath()
    {
        var progData = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
            "MyTweakerStudio",
            "mods");
        try
        {
            Directory.CreateDirectory(progData);
            return Path.Combine(progData, "mytweaker_notif_styler.dll");
        }
        catch
        {
            var local = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "MyTweakerStudio",
                "mods");
            Directory.CreateDirectory(local);
            return Path.Combine(local, "mytweaker_notif_styler.dll");
        }
    }

    public static bool EnsureDllExtracted(out string dllPath)
    {
        dllPath = GetInstalledDllPath();
        try
        {
            var asm = Assembly.GetExecutingAssembly();
            using var stream = asm.GetManifestResourceStream("mytweaker_notif_styler.dll");
            if (stream != null)
            {
                bool writeNeeded = !File.Exists(dllPath) || new FileInfo(dllPath).Length != stream.Length;
                if (writeNeeded)
                {
                    using var fs = File.Create(dllPath);
                    stream.CopyTo(fs);
                }
            }
            else if (!File.Exists(dllPath))
            {
                var sideBySide = Path.Combine(AppContext.BaseDirectory, "Assets", "mytweaker_notif_styler.dll");
                if (File.Exists(sideBySide))
                    File.Copy(sideBySide, dllPath, overwrite: true);
            }

            if (File.Exists(dllPath))
            {
                GrantAppContainerReadExecute(Path.GetDirectoryName(dllPath)!);
                return true;
            }
        }
        catch { }
        return File.Exists(dllPath);
    }

    private static void GrantAppContainerReadExecute(string dirPath)
    {
        try
        {
            // ShellExperienceHost.exe runs in an AppContainer requiring ALL APPLICATION PACKAGES (S-1-15-2-1) RX access
            var psi = new ProcessStartInfo("icacls.exe", $"\"{dirPath}\" /grant *S-1-15-2-1:(OI)(CI)(RX) /T /Q")
            {
                CreateNoWindow = true,
                UseShellExecute = false
            };
            using var p = Process.Start(psi);
            p?.WaitForExit(3000);
        }
        catch { }
    }

    public static NotificationStylerSettings LoadConfig()
    {
        var cfg = new NotificationStylerSettings();
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RegSubkey);
            if (key != null)
            {
                cfg.Enabled = (key.GetValue("Enabled") as int? ?? 1) != 0;
                cfg.PresetId = key.GetValue("PresetId") as string ?? "liquid-glass";
                cfg.OpacityPercent = Math.Clamp(key.GetValue("OpacityPercent") as int? ?? 52, 10, 98);
                cfg.CornerRadius = Math.Clamp(key.GetValue("CornerRadius") as int? ?? 16, 0, 28);
                cfg.BackdropType = key.GetValue("BackdropType") as int? ?? 3;
                cfg.TintHex = key.GetValue("TintHex") as string ?? "";
                cfg.AccentHex = key.GetValue("AccentHex") as string ?? "";
                cfg.BorderHex = key.GetValue("BorderHex") as string ?? "";
            }
        }
        catch { }
        return cfg;
    }

    public static void SaveConfig(NotificationStylerSettings cfg)
    {
        var preset = Presets.FirstOrDefault(p => p.Id == cfg.PresetId) ?? Presets[0];
        var tint = string.IsNullOrWhiteSpace(cfg.TintHex) ? preset.TintHex : cfg.TintHex;
        var accent = string.IsNullOrWhiteSpace(cfg.AccentHex) ? preset.AccentHex : cfg.AccentHex;
        var border = string.IsNullOrWhiteSpace(cfg.BorderHex) ? preset.BorderHex : cfg.BorderHex;

        using var key = Registry.CurrentUser.CreateSubKey(RegSubkey);
        key?.SetValue("Enabled", cfg.Enabled ? 1 : 0, RegistryValueKind.DWord);
        key?.SetValue("PresetId", preset.Id, RegistryValueKind.String);
        key?.SetValue("OpacityPercent", Math.Clamp(cfg.OpacityPercent, 10, 98), RegistryValueKind.DWord);
        key?.SetValue("CornerRadius", Math.Clamp(cfg.CornerRadius, 0, 28), RegistryValueKind.DWord);
        key?.SetValue("BackdropType", cfg.BackdropType > 0 ? cfg.BackdropType : preset.BackdropType, RegistryValueKind.DWord);
        key?.SetValue("TintHex", tint, RegistryValueKind.String);
        key?.SetValue("AccentHex", accent, RegistryValueKind.String);
        key?.SetValue("BorderHex", border, RegistryValueKind.String);
    }

    public static bool IsStylerEnabledInMemoryOrRegistry(MemoryFile? mem)
    {
        if (mem != null && mem.Mods.Any(m => m.Id == ModId))
            return mem.Mods.First(m => m.Id == ModId).Enabled;
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RegSubkey);
            return (key?.GetValue("Enabled") as int? ?? 0) != 0;
        }
        catch
        {
            return false;
        }
    }

    public static NativeAttachResult ApplyNow(NotificationStylerSettings cfg, bool forceReattach = false)
    {
        SaveConfig(cfg);
        if (!cfg.Enabled)
        {
            Detach();
            return new NativeAttachResult { Ok = true, Message = Loc.T("Notification Styler disabled and detached.", "Стилизация Центра уведомлений отключена.") };
        }

        // Enable Windows transparency automatically so Acrylic backdrop works immediately
        try
        {
            using var pers = Registry.CurrentUser.CreateSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            pers?.SetValue("EnableTransparency", 1, RegistryValueKind.DWord);
        }
        catch { }

        if (!EnsureDllExtracted(out var dllPath))
        {
            return new NativeAttachResult { Ok = false, Message = Loc.T("mytweaker_notif_styler.dll missing.", "Не найден встроенный модуль mytweaker_notif_styler.dll.") };
        }

        if (forceReattach)
        {
            WorkshopBridge.DetachNativeMod(dllPath);
            _seenShellPids.Clear();
        }

        var res = WorkshopBridge.AttachNativeMod(ModId, dllPath, [.. TargetProcesses], [], new Dictionary<string, string>());
        foreach (var pid in res.AttachedPids)
            _seenShellPids.Add((int)pid);
        return res;
    }

    public static void CheckAndAttachNewShellProcesses(MemoryFile? mem)
    {
        if (!IsStylerEnabledInMemoryOrRegistry(mem))
            return;

        if (!EnsureDllExtracted(out var dllPath))
            return;

        var currentPids = new List<int>();
        foreach (var name in new[] { "ShellHost", "ShellExperienceHost" })
        {
            try
            {
                foreach (var p in Process.GetProcessesByName(name))
                    currentPids.Add(p.Id);
            }
            catch { }
        }

        bool needsAttach = currentPids.Any(pid => !_seenShellPids.Contains(pid));
        if (!needsAttach) return;

        var res = WorkshopBridge.AttachNativeMod(ModId, dllPath, [.. TargetProcesses], [], new Dictionary<string, string>());
        foreach (var pid in res.AttachedPids)
            _seenShellPids.Add((int)pid);
    }

    public static void Detach()
    {
        _seenShellPids.Clear();
        var dll = GetInstalledDllPath();
        if (File.Exists(dll))
        {
            WorkshopBridge.DetachNativeMod(dll);
        }
    }
}
