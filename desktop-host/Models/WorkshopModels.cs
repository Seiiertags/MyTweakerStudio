using System.Text.Json.Serialization;

namespace WinTweakStudio.Models;

public sealed class GpuInfo
{
    [JsonPropertyName("name")] public string Name { get; set; } = "";
    [JsonPropertyName("vram_mb")] public ulong VramMb { get; set; }
    [JsonPropertyName("driver_version")] public string DriverVersion { get; set; } = "";
}

public sealed class DiskInfo
{
    [JsonPropertyName("drive")] public string Drive { get; set; } = "";
    [JsonPropertyName("label")] public string Label { get; set; } = "";
    [JsonPropertyName("fs")] public string Fs { get; set; } = "";
    [JsonPropertyName("total_gb")] public double TotalGb { get; set; }
    [JsonPropertyName("free_gb")] public double FreeGb { get; set; }
}

public sealed class SystemDetails
{
    [JsonPropertyName("ok")] public bool Ok { get; set; }
    [JsonPropertyName("os_name")] public string OsName { get; set; } = "";
    [JsonPropertyName("os_display_version")] public string OsDisplayVersion { get; set; } = "";
    [JsonPropertyName("os_build")] public string OsBuild { get; set; } = "";
    [JsonPropertyName("os_arch")] public string OsArch { get; set; } = "";
    [JsonPropertyName("hostname")] public string Hostname { get; set; } = "";
    [JsonPropertyName("uptime_seconds")] public ulong UptimeSeconds { get; set; }
    [JsonPropertyName("is_admin")] public bool IsAdmin { get; set; }
    [JsonPropertyName("uac_status")] public string UacStatus { get; set; } = "";
    [JsonPropertyName("cpu_name")] public string CpuName { get; set; } = "";
    [JsonPropertyName("cpu_cores")] public uint CpuCores { get; set; }
    [JsonPropertyName("cpu_threads")] public uint CpuThreads { get; set; }
    [JsonPropertyName("cpu_mhz")] public uint CpuMhz { get; set; }
    [JsonPropertyName("gpus")] public List<GpuInfo> Gpus { get; set; } = [];
    [JsonPropertyName("ram_total_mb")] public ulong RamTotalMb { get; set; }
    [JsonPropertyName("ram_available_mb")] public ulong RamAvailableMb { get; set; }
    [JsonPropertyName("ram_used_percent")] public uint RamUsedPercent { get; set; }
    [JsonPropertyName("disks")] public List<DiskInfo> Disks { get; set; } = [];
    [JsonPropertyName("app_version")] public string AppVersion { get; set; } = "1.3.0";
    [JsonPropertyName("core_dll_version")] public string CoreDllVersion { get; set; } = "1.3.0";
    [JsonPropertyName("memory_path")] public string MemoryPath { get; set; } = "";
    [JsonPropertyName("memory_valid")] public bool MemoryValid { get; set; }
    [JsonPropertyName("memory_size_bytes")] public ulong MemorySizeBytes { get; set; }
    [JsonPropertyName("baselines_count")] public int BaselinesCount { get; set; }
    [JsonPropertyName("mods_count")] public int ModsCount { get; set; }
    [JsonPropertyName("safe_mode")] public bool SafeMode { get; set; }
    [JsonPropertyName("message")] public string? Message { get; set; }
}

public sealed class MiniAppConfig
{
    [JsonPropertyName("id")] public string Id { get; set; } = "";
    [JsonPropertyName("name")] public string Name { get; set; } = "";
    [JsonPropertyName("description")] public string Description { get; set; } = "";
    [JsonPropertyName("executable_path")] public string ExecutablePath { get; set; } = "";
    [JsonPropertyName("arguments")] public string Arguments { get; set; } = "";
    [JsonPropertyName("working_directory")] public string WorkingDirectory { get; set; } = "";
    [JsonPropertyName("run_as_admin")] public bool RunAsAdmin { get; set; }
    [JsonPropertyName("auto_start")] public bool AutoStart { get; set; }
    [JsonPropertyName("category")] public string Category { get; set; } = "Утилиты";
    [JsonPropertyName("created_at")] public ulong CreatedAt { get; set; }
}

public sealed class DllValidationResult
{
    [JsonPropertyName("ok")] public bool Ok { get; set; }
    [JsonPropertyName("message")] public string Message { get; set; } = "";
    [JsonPropertyName("arch")] public string Arch { get; set; } = "";
    [JsonPropertyName("has_wh_init")] public bool HasWhInit { get; set; }
    [JsonPropertyName("has_wh_uninit")] public bool HasWhUninit { get; set; }
    [JsonPropertyName("has_wts_engine")] public bool HasWtsEngine { get; set; }
    [JsonPropertyName("exports")] public List<string> Exports { get; set; } = [];
}

public sealed class CompileModResult
{
    [JsonPropertyName("ok")] public bool Ok { get; set; }
    [JsonPropertyName("message")] public string Message { get; set; } = "";
    [JsonPropertyName("dll_path")] public string DllPath { get; set; } = "";
    [JsonPropertyName("compiler_log")] public string CompilerLog { get; set; } = "";
}

public sealed class NativeAttachResult
{
    [JsonPropertyName("ok")] public bool Ok { get; set; }
    [JsonPropertyName("message")] public string Message { get; set; } = "";
    [JsonPropertyName("attached_pids")] public List<uint> AttachedPids { get; set; } = [];
    [JsonPropertyName("skipped")] public List<string> Skipped { get; set; } = [];
    [JsonPropertyName("errors")] public List<string> Errors { get; set; } = [];
}

public sealed class NativeDetachResult
{
    [JsonPropertyName("ok")] public bool Ok { get; set; }
    [JsonPropertyName("message")] public string Message { get; set; } = "";
    [JsonPropertyName("detached_pids")] public List<uint> DetachedPids { get; set; } = [];
    [JsonPropertyName("errors")] public List<string> Errors { get; set; } = [];
}

public sealed class ModLogLine
{
    [JsonPropertyName("line")] public string Line { get; set; } = "";
}

public sealed class ModLogsResult
{
    [JsonPropertyName("ok")] public bool Ok { get; set; }
    [JsonPropertyName("logs")] public List<ModLogLine> Logs { get; set; } = [];
    [JsonPropertyName("active_pids")] public List<uint> ActivePids { get; set; } = [];
}

public sealed class ProcessEntryInfo
{
    [JsonPropertyName("pid")] public uint Pid { get; set; }
    [JsonPropertyName("name")] public string Name { get; set; } = "";
    [JsonPropertyName("path")] public string Path { get; set; } = "";
    [JsonPropertyName("arch")] public string Arch { get; set; } = "";
    [JsonPropertyName("is_protected")] public bool IsProtected { get; set; }
}

public sealed class YamlSettingField
{
    public string Key { get; set; } = "";
    public string DisplayName { get; set; } = "";
    public string Description { get; set; } = "";
    public string DefaultValue { get; set; } = "";
    public string FieldType { get; set; } = "string"; // "bool" | "int" | "select" | "string"
    public List<(string Value, string Label)> Options { get; set; } = [];
}
