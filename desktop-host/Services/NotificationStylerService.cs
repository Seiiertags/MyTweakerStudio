using System.IO;
using System.Reflection;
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

/// <summary>
/// Thin UI facade over rust-core's notif_styler module.
/// Only handles extracting the embedded DLL resource stream from the single-file host assembly.
/// </summary>
public static class NotificationStylerService
{
    public const string ModId = "notification-center-styler";
    private static readonly object Sync = new();

    public static readonly IReadOnlyList<NotificationPresetInfo> Presets =
    [
        new("liquid-glass", "Liquid Glass", "Глубокое жидкое стекло с голубым контуром и высоким блюром", "#8C101626", "#FF70BFFF", "#68FFFFFF", 52, 16, 3),
        new("translucent-shell", "Translucent Shell", "Классический стиль Windhawk TranslucentShell с мягким матовым затемнением", "#7A0D111A", "#FFA58BFF", "#42FFFFFF", 48, 14, 3),
        new("frosty-glass", "Frosty Glass", "Морозный прозрачный ледяной эффект со светлой кромкой", "#70162234", "#FF7CE8FF", "#80D8F3FF", 44, 18, 3),
        new("matter-dark", "Matter Dark", "Строгий минималистичный матовый графит с тонкой рамкой", "#C8141417", "#FFE2E4EC", "#35FFFFFF", 78, 12, 2),
        new("midnight-rose", "Midnight Rose (Seiiertags)", "Фирменная сливово-розовая тема в стиле плагина Seiiertags", "#9A180D20", "#FFFF4FA3", "#72FF7BBF", 60, 16, 3),
        new("amber-acrylic", "Amber Glow", "Тёплое янтарное стекло с золотым свечением границы", "#961B150B", "#FFFBBF24", "#64FBBF24", 58, 14, 3),
    ];

    public static string GetInstalledDllPath() => CoreBridge.NotifGetDllPath();

    public static bool EnsureDllExtracted(out string dllPath)
    {
        lock (Sync)
        {
            dllPath = "";
            try
            {
                dllPath = GetInstalledDllPath();
                var asm = Assembly.GetExecutingAssembly();
                using var stream = asm.GetManifestResourceStream("mytweaker_notif_styler.dll");
                if (stream != null)
                {
                    using var bytes = new MemoryStream();
                    stream.CopyTo(bytes);
                    EmbeddedFile.Ensure(dllPath, bytes.ToArray());
                }
                else
                {
                    var sideBySide = Path.Combine(AppContext.BaseDirectory, "Assets", "mytweaker_notif_styler.dll");
                    if (!File.Exists(sideBySide)) return false;
                    EmbeddedFile.Ensure(dllPath, File.ReadAllBytes(sideBySide));
                }

                var prep = CoreBridge.NotifPrepareDll(dllPath);
                if (prep.Ok && !string.IsNullOrWhiteSpace(prep.Message))
                {
                    dllPath = prep.Message;
                    return true;
                }
            }
            catch { }
            return false;
        }
    }

    public static NotificationStylerSettings LoadConfig() => CoreBridge.NotifLoadConfig();

    public static void SaveConfig(NotificationStylerSettings cfg) => CoreBridge.NotifSaveConfig(cfg);

    public static bool IsRegistryFlagEnabled() => CoreBridge.NotifIsRegEnabled();

    public static bool IsStylerEnabledInMemoryOrRegistry(MemoryFile? mem)
    {
        if (mem != null)
            return mem.Mods.Any(m => m.Id == ModId && m.Enabled);
        return IsRegistryFlagEnabled();
    }

    public static void DisableAndPersist() => CoreBridge.NotifDisableAndPersist();

    public static NativeAttachResult ApplyNow(NotificationStylerSettings cfg, bool forceReattach = false)
    {
        if (cfg.Enabled)
        {
            if (!EnsureDllExtracted(out _))
                return new NativeAttachResult { Ok = false, Message = Loc.T("mytweaker_notif_styler.dll missing.", "Не найден встроенный модуль mytweaker_notif_styler.dll.") };
        }
        return CoreBridge.NotifApplyNow(cfg, forceReattach);
    }

    public static void CheckAndAttachNewShellProcesses(MemoryFile? mem)
    {
        if (!IsStylerEnabledInMemoryOrRegistry(mem)) return;
        EnsureDllExtracted(out _);
        CoreBridge.NotifWatchShell(CoreBridge.ResolveMemoryPath());
    }

    public static void Detach() => CoreBridge.NotifDetach();
}
