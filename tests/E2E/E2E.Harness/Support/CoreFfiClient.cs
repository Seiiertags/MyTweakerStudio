using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;

namespace E2E.Harness.Support;

public sealed class CoreFfiClient : IDisposable
{
    private readonly string _shadowDir;
    private nint _handle;
    private readonly WtsFreeCstrDelegate _freeCstr;
    private bool _disposed;

    public string SourceDllPath { get; }
    public string LoadedDllPath { get; }

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate void WtsFreeCstrDelegate(nint ptr);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate nint Fn0Delegate();

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate nint Fn1PtrDelegate(nint p1);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate nint Fn2PtrDelegate(nint p1, nint p2);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate nint Fn2PtrI32Delegate(nint p1, nint p2, int v3);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate nint Fn3PtrI32Delegate(nint p1, nint p2, int v3, nint p4);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate nint Fn3PtrDelegate(nint p1, nint p2, nint p3);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate nint Fn4PtrDelegate(nint p1, nint p2, nint p3, nint p4);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate nint Fn5PtrU32Delegate(nint p1, nint p2, nint p3, nint p4, nint p5, uint v6);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate nint Fn1PtrU32Delegate(nint p1, uint v2);

    public CoreFfiClient(string? dllPath = null)
    {
        SourceDllPath = dllPath ?? RepoLocator.CoreDllPath;
        if (!File.Exists(SourceDllPath))
            throw new FileNotFoundException($"Core DLL not found at '{SourceDllPath}'.", SourceDllPath);

        _shadowDir = Path.Combine(Path.GetTempPath(), $"WTS_E2E_Dll_{Environment.ProcessId}_{Guid.NewGuid():N}");
        Directory.CreateDirectory(_shadowDir);
        LoadedDllPath = Path.Combine(_shadowDir, Path.GetFileName(SourceDllPath));

        try
        {
            File.Copy(SourceDllPath, LoadedDllPath, overwrite: true);
            _handle = NativeLibrary.Load(LoadedDllPath);
            _freeCstr = RequireExport<WtsFreeCstrDelegate>("wts_free_cstr");
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    public bool HasExport(string exportName)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        return NativeLibrary.TryGetExport(_handle, exportName, out _);
    }

    private TDelegate RequireExport<TDelegate>(string exportName) where TDelegate : Delegate
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (!NativeLibrary.TryGetExport(_handle, exportName, out var address) || address == nint.Zero)
        {
            throw new MissingMethodException(
                $"FFI export '{exportName}' not found in '{LoadedDllPath}' (source: '{SourceDllPath}'). Milestone feature may not be built yet.");
        }

        return Marshal.GetDelegateForFunctionPointer<TDelegate>(address);
    }

    private string InvokeAndFree(Func<nint> call, string exportName)
    {
        nint resultPtr = nint.Zero;
        try
        {
            resultPtr = call();
            if (resultPtr == nint.Zero)
                throw new InvalidOperationException($"FFI export '{exportName}' returned a null pointer.");

            return Marshal.PtrToStringUTF8(resultPtr)
                ?? throw new InvalidOperationException($"FFI export '{exportName}' returned non-UTF8 JSON bytes.");
        }
        finally
        {
            if (resultPtr != nint.Zero)
                _freeCstr(resultPtr);
        }
    }

    private static nint AllocUtf8(string? value)
    {
        return value == null ? nint.Zero : Marshal.StringToCoTaskMemUTF8(value);
    }

    private static void FreeUtf8(nint ptr)
    {
        if (ptr != nint.Zero)
            Marshal.FreeCoTaskMem(ptr);
    }

    private string Call0Raw(string exportName)
    {
        var fn = RequireExport<Fn0Delegate>(exportName);
        return InvokeAndFree(() => fn(), exportName);
    }

    private string Call1Raw(string exportName, string? p1)
    {
        var fn = RequireExport<Fn1PtrDelegate>(exportName);
        nint a1 = AllocUtf8(p1);
        try { return InvokeAndFree(() => fn(a1), exportName); }
        finally { FreeUtf8(a1); }
    }

    private string Call1PtrRaw(string exportName, nint p1)
    {
        var fn = RequireExport<Fn1PtrDelegate>(exportName);
        return InvokeAndFree(() => fn(p1), exportName);
    }

    private string Call2Raw(string exportName, string? p1, string? p2)
    {
        var fn = RequireExport<Fn2PtrDelegate>(exportName);
        nint a1 = AllocUtf8(p1);
        nint a2 = AllocUtf8(p2);
        try { return InvokeAndFree(() => fn(a1, a2), exportName); }
        finally { FreeUtf8(a2); FreeUtf8(a1); }
    }

    private string Call2PtrRaw(string exportName, nint p1, nint p2)
    {
        var fn = RequireExport<Fn2PtrDelegate>(exportName);
        return InvokeAndFree(() => fn(p1, p2), exportName);
    }

    private string Call2I32Raw(string exportName, string? p1, string? p2, int v3)
    {
        var fn = RequireExport<Fn2PtrI32Delegate>(exportName);
        nint a1 = AllocUtf8(p1);
        nint a2 = AllocUtf8(p2);
        try { return InvokeAndFree(() => fn(a1, a2, v3), exportName); }
        finally { FreeUtf8(a2); FreeUtf8(a1); }
    }

    private string Call2PtrI32Raw(string exportName, nint p1, nint p2, int v3)
    {
        var fn = RequireExport<Fn2PtrI32Delegate>(exportName);
        return InvokeAndFree(() => fn(p1, p2, v3), exportName);
    }

    private string CallBatchRaw(string exportName, string? memPath, string? idsJson, int enable, string? profileName)
    {
        var fn = RequireExport<Fn3PtrI32Delegate>(exportName);
        nint a1 = AllocUtf8(memPath);
        nint a2 = AllocUtf8(idsJson);
        nint a4 = AllocUtf8(profileName);
        try { return InvokeAndFree(() => fn(a1, a2, enable, a4), exportName); }
        finally { FreeUtf8(a4); FreeUtf8(a2); FreeUtf8(a1); }
    }

    private static JsonDocument ParseJson(string raw, string exportName)
    {
        try
        {
            return JsonDocument.Parse(raw);
        }
        catch (JsonException ex)
        {
            throw new InvalidOperationException($"FFI export '{exportName}' returned invalid JSON: {ex.Message}\nRaw: {raw}", ex);
        }
    }

    // ==================== Existing 22 FFI Exports ====================

    public string GetRamInfoRaw() => Call0Raw("wts_get_ram_info");
    public JsonDocument GetRamInfo() => ParseJson(GetRamInfoRaw(), "wts_get_ram_info");

    public string GetDashboardRaw(string memoryPath) => Call1Raw("wts_get_dashboard_json", memoryPath);
    public JsonDocument GetDashboard(string memoryPath) => ParseJson(GetDashboardRaw(memoryPath), "wts_get_dashboard_json");
    public string GetDashboardRawFromPtr(nint memoryPathPtr) => Call1PtrRaw("wts_get_dashboard_json", memoryPathPtr);

    public string ApplyTweakRaw(string memoryPath, string tweakId, bool enable)
        => Call2I32Raw("wts_apply_tweak", memoryPath, tweakId, enable ? 1 : 0);
    public JsonDocument ApplyTweak(string memoryPath, string tweakId, bool enable)
        => ParseJson(ApplyTweakRaw(memoryPath, tweakId, enable), "wts_apply_tweak");
    public string ApplyTweakRawFromPtr(nint memoryPathPtr, nint tweakIdPtr, int enable)
        => Call2PtrI32Raw("wts_apply_tweak", memoryPathPtr, tweakIdPtr, enable);

    public string ApplyBatchRaw(string memoryPath, IEnumerable<string> tweakIds, bool enable, string profileName)
    {
        var idsJson = JsonSerializer.Serialize(tweakIds.ToArray());
        return CallBatchRaw("wts_apply_batch", memoryPath, idsJson, enable ? 1 : 0, profileName);
    }
    public JsonDocument ApplyBatch(string memoryPath, IEnumerable<string> tweakIds, bool enable, string profileName)
        => ParseJson(ApplyBatchRaw(memoryPath, tweakIds, enable, profileName), "wts_apply_batch");

    public string RevertTweakRaw(string memoryPath, string tweakId) => Call2Raw("wts_revert_tweak", memoryPath, tweakId);
    public JsonDocument RevertTweak(string memoryPath, string tweakId)
        => ParseJson(RevertTweakRaw(memoryPath, tweakId), "wts_revert_tweak");
    public string RevertTweakRawFromPtr(nint memoryPathPtr, nint tweakIdPtr)
        => Call2PtrRaw("wts_revert_tweak", memoryPathPtr, tweakIdPtr);

    public string RevertAllRaw(string memoryPath) => Call1Raw("wts_revert_all", memoryPath);
    public JsonDocument RevertAll(string memoryPath) => ParseJson(RevertAllRaw(memoryPath), "wts_revert_all");

    public string SaveCustomizationRaw(string memoryPath, string customizationJson)
        => Call2Raw("wts_save_customization", memoryPath, customizationJson);
    public JsonDocument SaveCustomization(string memoryPath, string customizationJson)
        => ParseJson(SaveCustomizationRaw(memoryPath, customizationJson), "wts_save_customization");

    public string SaveCustomProfileRaw(string memoryPath, string profileJson)
        => Call2Raw("wts_save_custom_profile", memoryPath, profileJson);
    public JsonDocument SaveCustomProfile(string memoryPath, string profileJson)
        => ParseJson(SaveCustomProfileRaw(memoryPath, profileJson), "wts_save_custom_profile");

    public string DeleteCustomProfileRaw(string memoryPath, string profileId)
        => Call2Raw("wts_delete_custom_profile", memoryPath, profileId);
    public JsonDocument DeleteCustomProfile(string memoryPath, string profileId)
        => ParseJson(DeleteCustomProfileRaw(memoryPath, profileId), "wts_delete_custom_profile");

    public string ToggleFavoriteRaw(string memoryPath, string tweakId)
        => Call2Raw("wts_toggle_favorite", memoryPath, tweakId);
    public JsonDocument ToggleFavorite(string memoryPath, string tweakId)
        => ParseJson(ToggleFavoriteRaw(memoryPath, tweakId), "wts_toggle_favorite");

    public string ClearHistoryRaw(string memoryPath) => Call1Raw("wts_clear_history", memoryPath);
    public JsonDocument ClearHistory(string memoryPath) => ParseJson(ClearHistoryRaw(memoryPath), "wts_clear_history");

    public string OptimizeRamRaw(string memoryPath) => Call1Raw("wts_optimize_ram", memoryPath);
    public JsonDocument OptimizeRam(string memoryPath) => ParseJson(OptimizeRamRaw(memoryPath), "wts_optimize_ram");

    public string MigrateMemoryRaw(string oldPath, string newPath) => Call2Raw("wts_migrate_memory", oldPath, newPath);
    public JsonDocument MigrateMemory(string oldPath, string newPath)
        => ParseJson(MigrateMemoryRaw(oldPath, newPath), "wts_migrate_memory");

    public string SaveAccountRaw(string memoryPath, string accountJson, bool activate)
        => Call2I32Raw("wts_save_account", memoryPath, accountJson, activate ? 1 : 0);
    public JsonDocument SaveAccount(string memoryPath, string accountJson, bool activate)
        => ParseJson(SaveAccountRaw(memoryPath, accountJson, activate), "wts_save_account");

    public string SetActiveAccountRaw(string memoryPath, string accountId)
        => Call2Raw("wts_set_active_account", memoryPath, accountId);
    public JsonDocument SetActiveAccount(string memoryPath, string accountId)
        => ParseJson(SetActiveAccountRaw(memoryPath, accountId), "wts_set_active_account");

    public string SaveCustomTweakRaw(string memoryPath, string tweakJson)
        => Call2Raw("wts_save_custom_tweak", memoryPath, tweakJson);
    public JsonDocument SaveCustomTweak(string memoryPath, string tweakJson)
        => ParseJson(SaveCustomTweakRaw(memoryPath, tweakJson), "wts_save_custom_tweak");

    public string DeleteCustomTweakRaw(string memoryPath, string tweakId)
        => Call2Raw("wts_delete_custom_tweak", memoryPath, tweakId);
    public JsonDocument DeleteCustomTweak(string memoryPath, string tweakId)
        => ParseJson(DeleteCustomTweakRaw(memoryPath, tweakId), "wts_delete_custom_tweak");

    public string SaveModRaw(string memoryPath, string modJson)
        => Call2Raw("wts_save_mod", memoryPath, modJson);
    public JsonDocument SaveMod(string memoryPath, string modJson)
        => ParseJson(SaveModRaw(memoryPath, modJson), "wts_save_mod");

    public string ToggleModRaw(string memoryPath, string modId, bool enable)
        => Call2I32Raw("wts_toggle_mod", memoryPath, modId, enable ? 1 : 0);
    public JsonDocument ToggleMod(string memoryPath, string modId, bool enable)
        => ParseJson(ToggleModRaw(memoryPath, modId, enable), "wts_toggle_mod");

    public string DeleteModRaw(string memoryPath, string modId)
        => Call2Raw("wts_delete_mod", memoryPath, modId);
    public JsonDocument DeleteMod(string memoryPath, string modId)
        => ParseJson(DeleteModRaw(memoryPath, modId), "wts_delete_mod");

    // ==================== M1 Export: wts_get_system_details ====================

    public string GetSystemDetailsRaw(string memoryPath) => Call1Raw("wts_get_system_details", memoryPath);
    public JsonDocument GetSystemDetails(string memoryPath)
        => ParseJson(GetSystemDetailsRaw(memoryPath), "wts_get_system_details");
    public string GetSystemDetailsRawFromPtr(nint memoryPathPtr)
        => Call1PtrRaw("wts_get_system_details", memoryPathPtr);

    // ==================== M2 Native Mod Engine Exports ====================

    public string ValidateModDllRaw(string dllPath) => Call1Raw("wts_validate_mod_dll", dllPath);
    public JsonDocument ValidateModDll(string dllPath)
        => ParseJson(ValidateModDllRaw(dllPath), "wts_validate_mod_dll");

    public string CompileModCppRaw(string sourceCode, string modId, string outDllPath, string compilerOpts = "")
    {
        var fn = RequireExport<Fn4PtrDelegate>("wts_compile_mod_cpp");
        nint a1 = AllocUtf8(sourceCode);
        nint a2 = AllocUtf8(modId);
        nint a3 = AllocUtf8(outDllPath);
        nint a4 = AllocUtf8(compilerOpts);
        try { return InvokeAndFree(() => fn(a1, a2, a3, a4), "wts_compile_mod_cpp"); }
        finally { FreeUtf8(a4); FreeUtf8(a3); FreeUtf8(a2); FreeUtf8(a1); }
    }
    public JsonDocument CompileModCpp(string sourceCode, string modId, string outDllPath, string compilerOpts = "")
        => ParseJson(CompileModCppRaw(sourceCode, modId, outDllPath, compilerOpts), "wts_compile_mod_cpp");

    public string AttachNativeModRaw(
        string modId,
        string dllPath,
        string includeJson,
        string excludeJson,
        string settingsJson,
        uint targetPid)
    {
        var fn = RequireExport<Fn5PtrU32Delegate>("wts_attach_native_mod");
        nint a1 = AllocUtf8(modId);
        nint a2 = AllocUtf8(dllPath);
        nint a3 = AllocUtf8(includeJson);
        nint a4 = AllocUtf8(excludeJson);
        nint a5 = AllocUtf8(settingsJson);
        try { return InvokeAndFree(() => fn(a1, a2, a3, a4, a5, targetPid), "wts_attach_native_mod"); }
        finally { FreeUtf8(a5); FreeUtf8(a4); FreeUtf8(a3); FreeUtf8(a2); FreeUtf8(a1); }
    }
    public JsonDocument AttachNativeMod(
        string modId,
        string dllPath,
        string includeJson,
        string excludeJson,
        string settingsJson,
        uint targetPid)
        => ParseJson(AttachNativeModRaw(modId, dllPath, includeJson, excludeJson, settingsJson, targetPid), "wts_attach_native_mod");

    public string DetachNativeModRaw(string modId, uint targetPid)
    {
        var fn = RequireExport<Fn1PtrU32Delegate>("wts_detach_native_mod");
        nint a1 = AllocUtf8(modId);
        try { return InvokeAndFree(() => fn(a1, targetPid), "wts_detach_native_mod"); }
        finally { FreeUtf8(a1); }
    }
    public JsonDocument DetachNativeMod(string modId, uint targetPid)
        => ParseJson(DetachNativeModRaw(modId, targetPid), "wts_detach_native_mod");

    public string GetNativeModLogsRaw(string modId) => Call1Raw("wts_get_native_mod_logs", modId);
    public JsonDocument GetNativeModLogs(string modId)
        => ParseJson(GetNativeModLogsRaw(modId), "wts_get_native_mod_logs");

    // ==================== Raw Invalid-UTF8 Helper ====================

    public static T WithRawBytes<T>(byte[] nullTerminatedBytes, Func<nint, T> action)
    {
        nint buf = Marshal.AllocHGlobal(nullTerminatedBytes.Length);
        try
        {
            Marshal.Copy(nullTerminatedBytes, 0, buf, nullTerminatedBytes.Length);
            return action(buf);
        }
        finally
        {
            Marshal.FreeHGlobal(buf);
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;

        if (_handle != nint.Zero)
        {
            try { NativeLibrary.Free(_handle); }
            catch { }
            _handle = nint.Zero;
        }

        if (Directory.Exists(_shadowDir))
        {
            for (int i = 0; i < 5; i++)
            {
                try
                {
                    Directory.Delete(_shadowDir, recursive: true);
                    break;
                }
                catch
                {
                    Thread.Sleep(50);
                }
            }
        }
    }
}
