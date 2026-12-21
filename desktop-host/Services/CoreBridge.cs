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
            EmbeddedFile.Ensure(dllPath, bytes);
            if (NativeLibrary.TryLoad(dllPath, out var handle))
            {
                return handle;
            }
            throw new DllNotFoundException("Failed to load the verified embedded native core.");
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
        if (UsesPortableMemory(Path.GetDirectoryName(portable)!)) return portable;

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

    internal static bool UsesPortableMemory(string directory) =>
        File.Exists(Path.Combine(directory, "portable.flag")) || File.Exists(Path.Combine(directory, "memory.mts"));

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

    [DllImport(DllName, CallingConvention = CallingConvention.StdCall)]
    private static extern nint wts_measure_latency();

    [DllImport(DllName, CallingConvention = CallingConvention.StdCall)]
    private static extern nint wts_save_latency_before(
        [MarshalAs(UnmanagedType.LPUTF8Str)] string memoryPath,
        [MarshalAs(UnmanagedType.LPUTF8Str)] string snapshotJson);

    [DllImport(DllName, CallingConvention = CallingConvention.StdCall)]
    private static extern nint wts_set_auto_reapply(
        [MarshalAs(UnmanagedType.LPUTF8Str)] string memoryPath,
        int enabled);

    [DllImport(DllName, CallingConvention = CallingConvention.StdCall)]
    private static extern nint wts_check_and_reapply_guard(
        [MarshalAs(UnmanagedType.LPUTF8Str)] string memoryPath);

    [DllImport(DllName, CallingConvention = CallingConvention.StdCall)]
    private static extern nint wts_run_trusted_installer(
        [MarshalAs(UnmanagedType.LPUTF8Str)] string action,
        [MarshalAs(UnmanagedType.LPUTF8Str)] string target);

    private static T Consume<T>(nint ptr) where T : new()
    {
        if (ptr == nint.Zero) throw new InvalidDataException("Native core returned a null pointer.");
        try
        {
            var json = Marshal.PtrToStringUTF8(ptr);
            return NativeJson.Deserialize<T>(json);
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

    public static RevertAllResult RevertAll(string memoryPath) =>
        Consume<RevertAllResult>(wts_revert_all(memoryPath));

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

    public static LatencySnapshot MeasureLatency() =>
        Consume<LatencySnapshot>(wts_measure_latency());

    public static SimpleResult SaveLatencyBefore(string memoryPath, LatencySnapshot snap) =>
        Consume<SimpleResult>(wts_save_latency_before(memoryPath, JsonSerializer.Serialize(snap)));

    public static SimpleResult SetAutoReapply(string memoryPath, bool enabled) =>
        Consume<SimpleResult>(wts_set_auto_reapply(memoryPath, enabled ? 1 : 0));

    public static ReapplyGuardResult CheckAndReapplyGuard(string memoryPath) =>
        Consume<ReapplyGuardResult>(wts_check_and_reapply_guard(memoryPath));

    public static TrustedInstallerResult RunTrustedInstaller(string action, string target) =>
        Consume<TrustedInstallerResult>(wts_run_trusted_installer(action, target));

    // ---- v2.0.0 Rust-Core Delegated Services ----

    [DllImport(DllName, CallingConvention = CallingConvention.StdCall)]
    private static extern nint wts_hash_password([MarshalAs(UnmanagedType.LPUTF8Str)] string raw);

    [DllImport(DllName, CallingConvention = CallingConvention.StdCall)]
    private static extern nint wts_parse_windhawk_header([MarshalAs(UnmanagedType.LPUTF8Str)] string source);

    [DllImport(DllName, CallingConvention = CallingConvention.StdCall)]
    private static extern nint wts_parse_yaml_settings([MarshalAs(UnmanagedType.LPUTF8Str)] string yaml);

    [DllImport(DllName, CallingConvention = CallingConvention.StdCall)]
    private static extern int wts_is_managed_dll_path([MarshalAs(UnmanagedType.LPUTF8Str)] string path);

    [DllImport(DllName, CallingConvention = CallingConvention.StdCall)]
    private static extern nint wts_compile_mod_source(
        [MarshalAs(UnmanagedType.LPUTF8Str)] string modId,
        [MarshalAs(UnmanagedType.LPUTF8Str)] string sourceCode,
        [MarshalAs(UnmanagedType.LPUTF8Str)] string compilerOpts);

    [DllImport(DllName, CallingConvention = CallingConvention.StdCall)]
    private static extern nint wts_notif_get_presets();

    [DllImport(DllName, CallingConvention = CallingConvention.StdCall)]
    private static extern nint wts_notif_get_dll_path();

    [DllImport(DllName, CallingConvention = CallingConvention.StdCall)]
    private static extern nint wts_notif_load_config();

    [DllImport(DllName, CallingConvention = CallingConvention.StdCall)]
    private static extern nint wts_notif_save_config([MarshalAs(UnmanagedType.LPUTF8Str)] string cfgJson);

    [DllImport(DllName, CallingConvention = CallingConvention.StdCall)]
    private static extern int wts_notif_is_reg_enabled();

    [DllImport(DllName, CallingConvention = CallingConvention.StdCall)]
    private static extern nint wts_notif_apply_now(
        [MarshalAs(UnmanagedType.LPUTF8Str)] string cfgJson,
        int forceReattach);

    [DllImport(DllName, CallingConvention = CallingConvention.StdCall)]
    private static extern void wts_notif_detach();

    [DllImport(DllName, CallingConvention = CallingConvention.StdCall)]
    private static extern void wts_notif_disable_and_persist();

    [DllImport(DllName, CallingConvention = CallingConvention.StdCall)]
    private static extern nint wts_notif_prepare_dll([MarshalAs(UnmanagedType.LPUTF8Str)] string srcPath);

    [DllImport(DllName, CallingConvention = CallingConvention.StdCall)]
    private static extern int wts_notif_watch_shell([MarshalAs(UnmanagedType.LPUTF8Str)] string memoryPath);

    [DllImport(DllName, CallingConvention = CallingConvention.StdCall)]
    private static extern nint wts_inspect_package_security([MarshalAs(UnmanagedType.LPUTF8Str)] string filePath);

    [DllImport(DllName, CallingConvention = CallingConvention.StdCall)]
    private static extern nint wts_get_workshop_templates();

    [DllImport(DllName, CallingConvention = CallingConvention.StdCall)]
    private static extern nint wts_mini_app_start([MarshalAs(UnmanagedType.LPUTF8Str)] string cfgJson);

    [DllImport(DllName, CallingConvention = CallingConvention.StdCall)]
    private static extern nint wts_mini_app_stop([MarshalAs(UnmanagedType.LPUTF8Str)] string appId);

    [DllImport(DllName, CallingConvention = CallingConvention.StdCall)]
    private static extern void wts_mini_app_stop_all();

    [DllImport(DllName, CallingConvention = CallingConvention.StdCall)]
    private static extern nint wts_mini_app_status([MarshalAs(UnmanagedType.LPUTF8Str)] string appId);

    [DllImport(DllName, CallingConvention = CallingConvention.StdCall)]
    private static extern nint wts_mtp_get_key_status(
        [MarshalAs(UnmanagedType.LPUTF8Str)] string keyDir,
        [MarshalAs(UnmanagedType.LPUTF8Str)] string officialOverride);

    [DllImport(DllName, CallingConvention = CallingConvention.StdCall)]
    private static extern nint wts_mtp_fingerprint([MarshalAs(UnmanagedType.LPUTF8Str)] string spkiB64);

    [DllImport(DllName, CallingConvention = CallingConvention.StdCall)]
    private static extern nint wts_mtp_generate_keypair(
        [MarshalAs(UnmanagedType.LPUTF8Str)] string keyDir,
        int overwrite);

    [DllImport(DllName, CallingConvention = CallingConvention.StdCall)]
    private static extern nint wts_mtp_export_backup(
        [MarshalAs(UnmanagedType.LPUTF8Str)] string outPath,
        [MarshalAs(UnmanagedType.LPUTF8Str)] string password,
        [MarshalAs(UnmanagedType.LPUTF8Str)] string keyDir);

    [DllImport(DllName, CallingConvention = CallingConvention.StdCall)]
    private static extern nint wts_mtp_import_backup(
        [MarshalAs(UnmanagedType.LPUTF8Str)] string mtkeyPath,
        [MarshalAs(UnmanagedType.LPUTF8Str)] string password,
        [MarshalAs(UnmanagedType.LPUTF8Str)] string keyDir);

    [DllImport(DllName, CallingConvention = CallingConvention.StdCall)]
    private static extern nint wts_mtp_create_signed_package([MarshalAs(UnmanagedType.LPUTF8Str)] string reqJson);

    [DllImport(DllName, CallingConvention = CallingConvention.StdCall)]
    private static extern nint wts_mtp_verify_file(
        [MarshalAs(UnmanagedType.LPUTF8Str)] string path,
        [MarshalAs(UnmanagedType.LPUTF8Str)] string officialOverride,
        [MarshalAs(UnmanagedType.LPUTF8Str)] string lang);

    [DllImport(DllName, CallingConvention = CallingConvention.StdCall)]
    private static extern nint wts_mtp_verify_package(
        [MarshalAs(UnmanagedType.LPUTF8Str)] string pkgJson,
        [MarshalAs(UnmanagedType.LPUTF8Str)] string officialOverride,
        [MarshalAs(UnmanagedType.LPUTF8Str)] string lang);

    [DllImport(DllName, CallingConvention = CallingConvention.StdCall)]
    private static extern nint wts_mtp_audit_security(
        [MarshalAs(UnmanagedType.LPUTF8Str)] string pkgJson,
        [MarshalAs(UnmanagedType.LPUTF8Str)] string officialOverride,
        [MarshalAs(UnmanagedType.LPUTF8Str)] string lang);

    [DllImport(DllName, CallingConvention = CallingConvention.StdCall)]
    private static extern nint wts_mtp_install_package(
        [MarshalAs(UnmanagedType.LPUTF8Str)] string memoryPath,
        [MarshalAs(UnmanagedType.LPUTF8Str)] string pkgJson,
        int allowThirdParty,
        [MarshalAs(UnmanagedType.LPUTF8Str)] string officialOverride,
        int allowSystemChanges,
        [MarshalAs(UnmanagedType.LPUTF8Str)] string lang);

    [DllImport(DllName, CallingConvention = CallingConvention.StdCall)]
    private static extern int wts_mtp_register_assoc([MarshalAs(UnmanagedType.LPUTF8Str)] string exePath);

    [DllImport(DllName, CallingConvention = CallingConvention.StdCall)]
    private static extern int wts_mtp_is_assoc_registered();

    [DllImport(DllName, CallingConvention = CallingConvention.StdCall)]
    private static extern int wts_mtp_compare_semver(
        [MarshalAs(UnmanagedType.LPUTF8Str)] string a,
        [MarshalAs(UnmanagedType.LPUTF8Str)] string b);

    [DllImport(DllName, CallingConvention = CallingConvention.StdCall)]
    private static extern int wts_mtp_is_safe_id([MarshalAs(UnmanagedType.LPUTF8Str)] string id);

    private static string ConsumeString(nint ptr)
    {
        if (ptr == nint.Zero) return "";
        try
        {
            var json = Marshal.PtrToStringUTF8(ptr);
            return string.IsNullOrEmpty(json) ? "" : (JsonSerializer.Deserialize<string>(json) ?? "");
        }
        finally
        {
            wts_free_cstr(ptr);
        }
    }

    public static string HashPassword(string raw) => ConsumeString(wts_hash_password(raw ?? ""));
    public static WindhawkModHeaderDto ParseWindhawkHeader(string source) => Consume<WindhawkModHeaderDto>(wts_parse_windhawk_header(source ?? ""));
    public static List<YamlSettingFieldDto> ParseYamlSettings(string yaml) => Consume<List<YamlSettingFieldDto>>(wts_parse_yaml_settings(yaml ?? ""));
    public static bool IsManagedDllPath(string path) => wts_is_managed_dll_path(path ?? "") != 0;
    public static CompileModResult CompileModSource(string modId, string sourceCode, string compilerOpts = "") =>
        Consume<CompileModResult>(wts_compile_mod_source(modId ?? "", sourceCode ?? "", compilerOpts ?? ""));

    public static string NotifGetDllPath() => ConsumeString(wts_notif_get_dll_path());
    public static NotificationStylerSettings NotifLoadConfig() => Consume<NotificationStylerSettings>(wts_notif_load_config());
    public static SimpleResult NotifSaveConfig(NotificationStylerSettings cfg) => Consume<SimpleResult>(wts_notif_save_config(JsonSerializer.Serialize(cfg)));
    public static bool NotifIsRegEnabled() => wts_notif_is_reg_enabled() != 0;
    public static NativeAttachResult NotifApplyNow(NotificationStylerSettings cfg, bool forceReattach = false) =>
        Consume<NativeAttachResult>(wts_notif_apply_now(JsonSerializer.Serialize(cfg), forceReattach ? 1 : 0));
    public static void NotifDetach() => wts_notif_detach();
    public static void NotifDisableAndPersist() => wts_notif_disable_and_persist();
    public static SimpleResult NotifPrepareDll(string srcPath) => Consume<SimpleResult>(wts_notif_prepare_dll(srcPath ?? ""));
    public static bool NotifWatchShell(string memoryPath) => wts_notif_watch_shell(memoryPath ?? "") != 0;

    public static FileSecurityReport InspectPackageSecurity(string filePath) =>
        Consume<FileSecurityReport>(wts_inspect_package_security(filePath ?? ""));
    public static List<WorkshopTemplateDto> GetWorkshopTemplates() =>
        Consume<List<WorkshopTemplateDto>>(wts_get_workshop_templates());

    public static MiniAppOpResultDto MiniAppStart(MiniAppConfig cfg) =>
        Consume<MiniAppOpResultDto>(wts_mini_app_start(JsonSerializer.Serialize(cfg)));
    public static MiniAppOpResultDto MiniAppStop(string appId) =>
        Consume<MiniAppOpResultDto>(wts_mini_app_stop(appId ?? ""));
    public static void MiniAppStopAll() => wts_mini_app_stop_all();
    public static MiniAppStatusDto MiniAppStatus(string appId) =>
        Consume<MiniAppStatusDto>(wts_mini_app_status(appId ?? ""));

    public static MtpKeyStatus MtpGetKeyStatus(string? keyDir = null, string? officialOverride = null) =>
        Consume<MtpKeyStatus>(wts_mtp_get_key_status(keyDir ?? "", officialOverride ?? ""));
    public static string MtpFingerprint(string spkiB64) => ConsumeString(wts_mtp_fingerprint(spkiB64 ?? ""));
    public static MtpKeyPairResult MtpGenerateKeyPair(string? keyDir = null, bool overwrite = false) =>
        Consume<MtpKeyPairResult>(wts_mtp_generate_keypair(keyDir ?? "", overwrite ? 1 : 0));
    public static SimpleResult MtpExportBackup(string outPath, string password, string? keyDir = null) =>
        Consume<SimpleResult>(wts_mtp_export_backup(outPath ?? "", password ?? "", keyDir ?? ""));
    public static SimpleResult MtpImportBackup(string mtkeyPath, string password, string? keyDir = null) =>
        Consume<SimpleResult>(wts_mtp_import_backup(mtkeyPath ?? "", password ?? "", keyDir ?? ""));
    public static MtpCreatePackageResult MtpCreateSignedPackage(object request) =>
        Consume<MtpCreatePackageResult>(wts_mtp_create_signed_package(JsonSerializer.Serialize(request)));
    public static MtpVerificationResult MtpVerifyFile(string path, string? officialOverride = null, string? lang = null) =>
        Consume<MtpVerificationResult>(wts_mtp_verify_file(path ?? "", officialOverride ?? "", lang ?? Loc.EffectiveLang));
    public static MtpVerificationResult MtpVerifyPackage(MtpPluginPackage pkg, string? officialOverride = null, string? lang = null) =>
        Consume<MtpVerificationResult>(wts_mtp_verify_package(JsonSerializer.Serialize(pkg), officialOverride ?? "", lang ?? Loc.EffectiveLang));
    public static MtpSecurityAuditReport MtpAuditSecurity(MtpPluginPackage pkg, string? officialOverride = null, string? lang = null) =>
        Consume<MtpSecurityAuditReport>(wts_mtp_audit_security(JsonSerializer.Serialize(pkg), officialOverride ?? "", lang ?? Loc.EffectiveLang));
    public static MtpInstallResult MtpInstallPackage(string memoryPath, MtpPluginPackage pkg, bool allowThirdParty = true, string? officialOverride = null, bool allowSystemChanges = false, string? lang = null) =>
        Consume<MtpInstallResult>(wts_mtp_install_package(memoryPath ?? "", JsonSerializer.Serialize(pkg), allowThirdParty ? 1 : 0, officialOverride ?? "", allowSystemChanges ? 1 : 0, lang ?? Loc.EffectiveLang));
    public static bool MtpRegisterAssoc(string exePath) => wts_mtp_register_assoc(exePath ?? "") != 0;
    public static bool MtpIsAssocRegistered() => wts_mtp_is_assoc_registered() != 0;
    public static int MtpCompareSemVer(string a, string b)
    {
        var r = wts_mtp_compare_semver(a ?? "", b ?? "");
        if (r == -999) throw new ArgumentException("Expected a valid semantic version (major.minor.patch).");
        return r;
    }
    public static bool MtpIsSafeId(string? id) => wts_mtp_is_safe_id(id ?? "") != 0;
}
