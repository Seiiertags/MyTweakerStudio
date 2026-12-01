using System.Runtime.InteropServices;
using System.Text.Json;
using WinTweakStudio.Models;

namespace WinTweakStudio.Services;

public static class WorkshopBridge
{
    private const string DllName = "mytweaker_core.dll";
    private static readonly JsonSerializerOptions JsonOpts = new() { PropertyNameCaseInsensitive = true };

    static WorkshopBridge()
    {
        // Ensure CoreBridge's NativeLibrary DllImportResolver is registered before any P/Invoke here runs.
        System.Runtime.CompilerServices.RuntimeHelpers.RunClassConstructor(typeof(CoreBridge).TypeHandle);
    }

    [DllImport(DllName, CallingConvention = CallingConvention.StdCall)]
    private static extern void wts_free_cstr(nint ptr);

    [DllImport(DllName, CallingConvention = CallingConvention.StdCall)]
    private static extern nint wts_get_system_details([MarshalAs(UnmanagedType.LPUTF8Str)] string memoryPath);

    [DllImport(DllName, CallingConvention = CallingConvention.StdCall)]
    private static extern nint wts_validate_mod_dll([MarshalAs(UnmanagedType.LPUTF8Str)] string dllPath);

    [DllImport(DllName, CallingConvention = CallingConvention.StdCall)]
    private static extern nint wts_compile_mod_cpp(
        [MarshalAs(UnmanagedType.LPUTF8Str)] string sourceCode,
        [MarshalAs(UnmanagedType.LPUTF8Str)] string modId,
        [MarshalAs(UnmanagedType.LPUTF8Str)] string outDllPath,
        [MarshalAs(UnmanagedType.LPUTF8Str)] string compilerOpts);

    [DllImport(DllName, CallingConvention = CallingConvention.StdCall)]
    private static extern nint wts_attach_native_mod(
        [MarshalAs(UnmanagedType.LPUTF8Str)] string modId,
        [MarshalAs(UnmanagedType.LPUTF8Str)] string dllPath,
        [MarshalAs(UnmanagedType.LPUTF8Str)] string includeJson,
        [MarshalAs(UnmanagedType.LPUTF8Str)] string excludeJson,
        [MarshalAs(UnmanagedType.LPUTF8Str)] string settingsJson,
        uint targetPid);

    [DllImport(DllName, CallingConvention = CallingConvention.StdCall)]
    private static extern nint wts_detach_native_mod(
        [MarshalAs(UnmanagedType.LPUTF8Str)] string dllPath,
        uint targetPid);

    [DllImport(DllName, CallingConvention = CallingConvention.StdCall)]
    private static extern nint wts_get_native_mod_logs(
        [MarshalAs(UnmanagedType.LPUTF8Str)] string modId,
        [MarshalAs(UnmanagedType.LPUTF8Str)] string dllPath);

    [DllImport(DllName, CallingConvention = CallingConvention.StdCall)]
    private static extern nint wts_list_processes();

    [DllImport(DllName, CallingConvention = CallingConvention.StdCall)]
    private static extern nint wts_set_safe_mode(int enabled);

    [DllImport(DllName, CallingConvention = CallingConvention.StdCall)]
    private static extern nint wts_save_mini_app(
        [MarshalAs(UnmanagedType.LPUTF8Str)] string memoryPath,
        [MarshalAs(UnmanagedType.LPUTF8Str)] string miniAppJson);

    [DllImport(DllName, CallingConvention = CallingConvention.StdCall)]
    private static extern nint wts_delete_mini_app(
        [MarshalAs(UnmanagedType.LPUTF8Str)] string memoryPath,
        [MarshalAs(UnmanagedType.LPUTF8Str)] string appId);

    [DllImport(DllName, CallingConvention = CallingConvention.StdCall)]
    private static extern nint wts_check_and_prepare_recovery(
        [MarshalAs(UnmanagedType.LPUTF8Str)] string memoryPath,
        [MarshalAs(UnmanagedType.LPUTF8Str)] string desktopDirOverride,
        int simulateTrigger);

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

    public static SystemDetails GetSystemDetails(string memoryPath) =>
        Consume<SystemDetails>(wts_get_system_details(memoryPath));

    public static DllValidationResult ValidateModDll(string dllPath) =>
        Consume<DllValidationResult>(wts_validate_mod_dll(dllPath));

    public static CompileModResult CompileModCpp(string sourceCode, string modId, string outDllPath, string compilerOpts = "") =>
        Consume<CompileModResult>(wts_compile_mod_cpp(sourceCode, modId, outDllPath, compilerOpts));

    public static NativeAttachResult AttachNativeMod(
        string modId,
        string dllPath,
        IEnumerable<string> includes,
        IEnumerable<string> excludes,
        Dictionary<string, string>? settings = null,
        uint targetPid = 0) =>
        Consume<NativeAttachResult>(wts_attach_native_mod(
            modId,
            dllPath,
            JsonSerializer.Serialize(includes),
            JsonSerializer.Serialize(excludes),
            JsonSerializer.Serialize(settings ?? new Dictionary<string, string>()),
            targetPid));

    public static NativeDetachResult DetachNativeMod(string dllPath, uint targetPid = 0) =>
        Consume<NativeDetachResult>(wts_detach_native_mod(dllPath, targetPid));

    public static ModLogsResult GetNativeModLogs(string modId, string dllPath) =>
        Consume<ModLogsResult>(wts_get_native_mod_logs(modId, dllPath));

    public static List<ProcessEntryInfo> ListProcesses() =>
        Consume<List<ProcessEntryInfo>>(wts_list_processes());

    public static SimpleResult SetSafeMode(bool enabled) =>
        Consume<SimpleResult>(wts_set_safe_mode(enabled ? 1 : 0));

    public static SimpleResult SaveMiniApp(string memoryPath, MiniAppConfig app) =>
        Consume<SimpleResult>(wts_save_mini_app(memoryPath, JsonSerializer.Serialize(app)));

    public static SimpleResult DeleteMiniApp(string memoryPath, string appId) =>
        Consume<SimpleResult>(wts_delete_mini_app(memoryPath, appId));

    public static RecoveryStatusResult CheckAndPrepareRecovery(string memoryPath, string? desktopOverride = null, bool simulate = false) =>
        Consume<RecoveryStatusResult>(wts_check_and_prepare_recovery(memoryPath, desktopOverride ?? "", simulate ? 1 : 0));

    public static FileSecurityReport InspectPackageSecurity(string filePath)
    {
        var report = new FileSecurityReport();
        if (string.IsNullOrWhiteSpace(filePath) || !System.IO.File.Exists(filePath))
            return report;

        report.Exists = true;
        var fi = new System.IO.FileInfo(filePath);
        report.SizeBytes = fi.Length;
        var ext = fi.Extension.ToLowerInvariant();
        report.FileKind = ext switch
        {
            ".exe" => "Executable (.exe)",
            ".dll" => "Native DLL (.dll)",
            ".cpp" => "C++ Mod Source (.cpp)",
            ".ps1" => "PowerShell Script (.ps1)",
            ".bat" or ".cmd" => "Batch Script (.bat/.cmd)",
            ".py" => "Python Script (.py)",
            ".mtsmod" => "MyTweakerStudio Package (.mtsmod)",
            ".reg" => "Registry Script (.reg)",
            _ => ext
        };

        try
        {
            using var fs = System.IO.File.OpenRead(filePath);
            var hash = System.Security.Cryptography.SHA256.HashData(fs);
            report.Sha256 = Convert.ToHexString(hash).ToLowerInvariant();
        }
        catch { }

        if (ext is ".exe" or ".dll")
        {
            try
            {
#pragma warning disable SYSLIB0057
                var cert = System.Security.Cryptography.X509Certificates.X509Certificate.CreateFromSignedFile(filePath);
#pragma warning restore SYSLIB0057
                using var cert2 = new System.Security.Cryptography.X509Certificates.X509Certificate2(cert);
                report.IsSigned = true;
                report.SignerSubject = cert2.GetNameInfo(System.Security.Cryptography.X509Certificates.X509NameType.SimpleName, false);
                using var chain = new System.Security.Cryptography.X509Certificates.X509Chain();
                report.IsSignatureValid = chain.Build(cert2);
            }
            catch
            {
                report.IsSigned = false;
            }
        }

        report.RiskBadge = (ext, report.IsSigned, report.IsSignatureValid) switch
        {
            (_, true, true) => "Signed (Valid)",
            (".exe" or ".dll", true, false) => "Signed (Untrusted)",
            (".exe" or ".dll", false, _) => "Unsigned Binary",
            (".ps1" or ".bat" or ".cmd" or ".py", _, _) => "Script (Inspect Before Run)",
            (".cpp", _, _) => "C++ Source (Compiled Locally)",
            _ => "Data Package"
        };
        return report;
    }
}
