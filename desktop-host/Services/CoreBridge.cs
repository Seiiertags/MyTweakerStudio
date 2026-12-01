using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.Json;
using WinTweakStudio.Models;

namespace WinTweakStudio.Services;

public static class CoreBridge
{
    private const string DllName = "mytweaker_core.dll";
    private static readonly JsonSerializerOptions JsonOpts = new() { PropertyNameCaseInsensitive = true };

    static CoreBridge()
    {
        NativeLibrary.SetDllImportResolver(typeof(CoreBridge).Assembly, ResolveNativeLibrary);
    }

    private static nint ResolveNativeLibrary(string libraryName, Assembly assembly, DllImportSearchPath? searchPath)
    {
        if (!string.Equals(libraryName, DllName, StringComparison.OrdinalIgnoreCase) &&
            !string.Equals(libraryName, "mytweaker_core", StringComparison.OrdinalIgnoreCase))
        {
            return nint.Zero;
        }

        using var stream = assembly.GetManifestResourceStream(DllName);
        if (stream != null)
        {
            using var ms = new MemoryStream();
            stream.CopyTo(ms);
            var bytes = ms.ToArray();
            var hash = Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant()[..16];
            var cacheDir = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "MyTweakerStudio", "core", hash);
            Directory.CreateDirectory(cacheDir);
            var dllPath = Path.Combine(cacheDir, DllName);
            if (!File.Exists(dllPath) || new FileInfo(dllPath).Length != bytes.Length)
            {
                File.WriteAllBytes(dllPath, bytes);
            }
            if (NativeLibrary.TryLoad(dllPath, out var handle))
            {
                return handle;
            }
        }

        var localPath = Path.Combine(AppContext.BaseDirectory, DllName);
        if (File.Exists(localPath) && NativeLibrary.TryLoad(localPath, out var localHandle))
        {
            return localHandle;
        }

        return nint.Zero;
    }

    public static string DefaultMemoryPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "MyTweakerStudio", "memory.mts");

    public static string PortableMemoryPath => Path.Combine(
        Path.GetDirectoryName(Environment.ProcessPath ?? AppContext.BaseDirectory) ?? AppContext.BaseDirectory,
        "memory.mts");

    public static string ResolveMemoryPath()
    {
        var portable = PortableMemoryPath;
        if (File.Exists(portable)) return portable;

        // Migrate legacy WinTweakStudio memory file once if present
        var legacy = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "WinTweakStudio", "memory.wts");
        if (!File.Exists(DefaultMemoryPath) && File.Exists(legacy))
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(DefaultMemoryPath)!);
                File.Copy(legacy, DefaultMemoryPath, overwrite: false);
            }
            catch { }
        }
        return DefaultMemoryPath;
    }

    [DllImport(DllName, CallingConvention = CallingConvention.StdCall)]
    private static extern void wts_free_cstr(nint ptr);

    [DllImport(DllName, CallingConvention = CallingConvention.StdCall)]
    private static extern nint wts_get_ram_info();

    [DllImport(DllName, CallingConvention = CallingConvention.StdCall)]
    private static extern nint wts_get_dashboard_json([MarshalAs(UnmanagedType.LPUTF8Str)] string memoryPath);

    [DllImport(DllName, CallingConvention = CallingConvention.StdCall)]
    private static extern nint wts_apply_tweak(
        [MarshalAs(UnmanagedType.LPUTF8Str)] string memoryPath,
        [MarshalAs(UnmanagedType.LPUTF8Str)] string tweakId,
        int enable);

    [DllImport(DllName, CallingConvention = CallingConvention.StdCall)]
    private static extern nint wts_apply_batch(
        [MarshalAs(UnmanagedType.LPUTF8Str)] string memoryPath,
        [MarshalAs(UnmanagedType.LPUTF8Str)] string idsJson,
        int enable,
        [MarshalAs(UnmanagedType.LPUTF8Str)] string profileName);

    [DllImport(DllName, CallingConvention = CallingConvention.StdCall)]
    private static extern nint wts_revert_tweak(
        [MarshalAs(UnmanagedType.LPUTF8Str)] string memoryPath,
        [MarshalAs(UnmanagedType.LPUTF8Str)] string tweakId);

    [DllImport(DllName, CallingConvention = CallingConvention.StdCall)]
    private static extern nint wts_revert_all([MarshalAs(UnmanagedType.LPUTF8Str)] string memoryPath);

    [DllImport(DllName, CallingConvention = CallingConvention.StdCall)]
    private static extern nint wts_save_customization(
        [MarshalAs(UnmanagedType.LPUTF8Str)] string memoryPath,
        [MarshalAs(UnmanagedType.LPUTF8Str)] string customizationJson);

    [DllImport(DllName, CallingConvention = CallingConvention.StdCall)]
    private static extern nint wts_save_custom_profile(
        [MarshalAs(UnmanagedType.LPUTF8Str)] string memoryPath,
        [MarshalAs(UnmanagedType.LPUTF8Str)] string profileJson);

    [DllImport(DllName, CallingConvention = CallingConvention.StdCall)]
    private static extern nint wts_delete_custom_profile(
        [MarshalAs(UnmanagedType.LPUTF8Str)] string memoryPath,
        [MarshalAs(UnmanagedType.LPUTF8Str)] string profileId);

    [DllImport(DllName, CallingConvention = CallingConvention.StdCall)]
    private static extern nint wts_toggle_favorite(
        [MarshalAs(UnmanagedType.LPUTF8Str)] string memoryPath,
        [MarshalAs(UnmanagedType.LPUTF8Str)] string tweakId);

    [DllImport(DllName, CallingConvention = CallingConvention.StdCall)]
    private static extern nint wts_clear_history([MarshalAs(UnmanagedType.LPUTF8Str)] string memoryPath);

    [DllImport(DllName, CallingConvention = CallingConvention.StdCall)]
    private static extern nint wts_optimize_ram([MarshalAs(UnmanagedType.LPUTF8Str)] string memoryPath);

    [DllImport(DllName, CallingConvention = CallingConvention.StdCall)]
    private static extern nint wts_restart_explorer();

    [DllImport(DllName, CallingConvention = CallingConvention.StdCall)]
    private static extern nint wts_migrate_memory(
        [MarshalAs(UnmanagedType.LPUTF8Str)] string oldPath,
        [MarshalAs(UnmanagedType.LPUTF8Str)] string newPath);

    [DllImport(DllName, CallingConvention = CallingConvention.StdCall)]
    private static extern nint wts_save_account(
        [MarshalAs(UnmanagedType.LPUTF8Str)] string memoryPath,
        [MarshalAs(UnmanagedType.LPUTF8Str)] string accountJson,
        int activate);

    [DllImport(DllName, CallingConvention = CallingConvention.StdCall)]
    private static extern nint wts_set_active_account(
        [MarshalAs(UnmanagedType.LPUTF8Str)] string memoryPath,
        [MarshalAs(UnmanagedType.LPUTF8Str)] string accountId);

    [DllImport(DllName, CallingConvention = CallingConvention.StdCall)]
    private static extern nint wts_save_custom_tweak(
        [MarshalAs(UnmanagedType.LPUTF8Str)] string memoryPath,
        [MarshalAs(UnmanagedType.LPUTF8Str)] string tweakJson);

    [DllImport(DllName, CallingConvention = CallingConvention.StdCall)]
    private static extern nint wts_delete_custom_tweak(
        [MarshalAs(UnmanagedType.LPUTF8Str)] string memoryPath,
        [MarshalAs(UnmanagedType.LPUTF8Str)] string tweakId);

    [DllImport(DllName, CallingConvention = CallingConvention.StdCall)]
    private static extern nint wts_save_mod(
        [MarshalAs(UnmanagedType.LPUTF8Str)] string memoryPath,
        [MarshalAs(UnmanagedType.LPUTF8Str)] string modJson);

    [DllImport(DllName, CallingConvention = CallingConvention.StdCall)]
    private static extern nint wts_toggle_mod(
        [MarshalAs(UnmanagedType.LPUTF8Str)] string memoryPath,
        [MarshalAs(UnmanagedType.LPUTF8Str)] string modId,
        int enable);

    [DllImport(DllName, CallingConvention = CallingConvention.StdCall)]
    private static extern nint wts_delete_mod(
        [MarshalAs(UnmanagedType.LPUTF8Str)] string memoryPath,
        [MarshalAs(UnmanagedType.LPUTF8Str)] string modId);

    private static T Consume<T>(nint ptr) where T : new()
    {
        if (ptr == nint.Zero) return new T();
        try
        {
            var json = Marshal.PtrToStringUTF8(ptr);
            if (string.IsNullOrWhiteSpace(json)) return new T();
            return JsonSerializer.Deserialize<T>(json, JsonOpts) ?? new T();
        }
        finally
        {
            wts_free_cstr(ptr);
        }
    }

    public static RamSnapshot GetRamInfo() =>
        Consume<RamSnapshot>(wts_get_ram_info());

    public static DashboardPayload GetDashboard(string memoryPath) =>
        Consume<DashboardPayload>(wts_get_dashboard_json(memoryPath));

    public static OpResult ApplyTweak(string memoryPath, string tweakId, bool enable) =>
        Consume<OpResult>(wts_apply_tweak(memoryPath, tweakId, enable ? 1 : 0));

    public static BatchResult ApplyBatch(string memoryPath, IEnumerable<string> ids, bool enable, string profileName) =>
        Consume<BatchResult>(wts_apply_batch(memoryPath, JsonSerializer.Serialize(ids), enable ? 1 : 0, profileName));

    public static OpResult RevertTweak(string memoryPath, string tweakId) =>
        Consume<OpResult>(wts_revert_tweak(memoryPath, tweakId));

    public static SimpleResult RevertAll(string memoryPath) =>
        Consume<SimpleResult>(wts_revert_all(memoryPath));

    public static SimpleResult SaveCustomization(string memoryPath, AppCustomization customization) =>
        Consume<SimpleResult>(wts_save_customization(memoryPath, JsonSerializer.Serialize(customization)));

    public static SimpleResult SaveCustomProfile(string memoryPath, CustomProfile profile) =>
        Consume<SimpleResult>(wts_save_custom_profile(memoryPath, JsonSerializer.Serialize(profile)));

    public static SimpleResult DeleteCustomProfile(string memoryPath, string profileId) =>
        Consume<SimpleResult>(wts_delete_custom_profile(memoryPath, profileId));

    public static SimpleResult ToggleFavorite(string memoryPath, string tweakId) =>
        Consume<SimpleResult>(wts_toggle_favorite(memoryPath, tweakId));

    public static SimpleResult ClearHistory(string memoryPath) =>
        Consume<SimpleResult>(wts_clear_history(memoryPath));

    public static RamOptimizeResult OptimizeRam(string memoryPath) =>
        Consume<RamOptimizeResult>(wts_optimize_ram(memoryPath));

    public static SimpleResult RestartExplorer() =>
        Consume<SimpleResult>(wts_restart_explorer());

    public static SimpleResult MigrateMemory(string oldPath, string newPath) =>
        Consume<SimpleResult>(wts_migrate_memory(oldPath, newPath));

    public static SimpleResult SaveAccount(string memoryPath, LocalAccount account, bool activate = true) =>
        Consume<SimpleResult>(wts_save_account(memoryPath, JsonSerializer.Serialize(account), activate ? 1 : 0));

    public static SimpleResult SetActiveAccount(string memoryPath, string accountId) =>
        Consume<SimpleResult>(wts_set_active_account(memoryPath, accountId));

    public static SimpleResult SaveCustomTweak(string memoryPath, CustomTweakSnapshot tweak) =>
        Consume<SimpleResult>(wts_save_custom_tweak(memoryPath, JsonSerializer.Serialize(tweak)));

    public static SimpleResult DeleteCustomTweak(string memoryPath, string tweakId) =>
        Consume<SimpleResult>(wts_delete_custom_tweak(memoryPath, tweakId));

    public static SimpleResult SaveMod(string memoryPath, WorkshopMod mod) =>
        Consume<SimpleResult>(wts_save_mod(memoryPath, JsonSerializer.Serialize(mod)));

    public static OpResult ToggleMod(string memoryPath, string modId, bool enable) =>
        Consume<OpResult>(wts_toggle_mod(memoryPath, modId, enable ? 1 : 0));

    public static SimpleResult DeleteMod(string memoryPath, string modId) =>
        Consume<SimpleResult>(wts_delete_mod(memoryPath, modId));
}
