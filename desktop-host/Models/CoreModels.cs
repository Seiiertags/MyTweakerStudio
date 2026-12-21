using System.Text.Json.Serialization;

namespace WinTweakStudio.Models;

public sealed class DashboardPayload
{
    [JsonPropertyName("system")] public SystemInfo System { get; set; } = new();
    [JsonPropertyName("tweaks")] public List<TweakSnapshot> Tweaks { get; set; } = [];
    [JsonPropertyName("custom_tweaks")] public List<CustomTweakSnapshot> CustomTweaks { get; set; } = [];
    [JsonPropertyName("presets")] public List<AutomationPreset> Presets { get; set; } = [];
    [JsonPropertyName("memory")] public MemoryFile Memory { get; set; } = new();
    [JsonPropertyName("memory_file_bytes")] public ulong MemoryFileBytes { get; set; }
    [JsonPropertyName("memory_file_path")] public string MemoryFilePath { get; set; } = "";
}

public sealed class RamSnapshot
{
    [JsonPropertyName("total_ram_mb")] public ulong TotalRamMb { get; set; }
    [JsonPropertyName("available_ram_mb")] public ulong AvailableRamMb { get; set; }
    [JsonPropertyName("memory_load_percent")] public uint MemoryLoadPercent { get; set; }
    [JsonPropertyName("total_pagefile_mb")] public ulong TotalPagefileMb { get; set; }
    [JsonPropertyName("available_pagefile_mb")] public ulong AvailablePagefileMb { get; set; }
}

public sealed class SystemInfo
{
    [JsonPropertyName("os_family")] public string OsFamily { get; set; } = "win11";
    [JsonPropertyName("os_display")] public string OsDisplay { get; set; } = "Windows";
    [JsonPropertyName("major")] public uint Major { get; set; }
    [JsonPropertyName("minor")] public uint Minor { get; set; }
    [JsonPropertyName("build")] public uint Build { get; set; }
    [JsonPropertyName("is_windows_11")] public bool IsWindows11 { get; set; }
    [JsonPropertyName("is_admin")] public bool IsAdmin { get; set; }
    [JsonPropertyName("total_ram_mb")] public ulong TotalRamMb { get; set; }
    [JsonPropertyName("available_ram_mb")] public ulong AvailableRamMb { get; set; }
    [JsonPropertyName("memory_load_percent")] public uint MemoryLoadPercent { get; set; }
    [JsonPropertyName("total_pagefile_mb")] public ulong TotalPagefileMb { get; set; }
    [JsonPropertyName("available_pagefile_mb")] public ulong AvailablePagefileMb { get; set; }
}

public sealed class TweakSnapshot
{
    [JsonPropertyName("id")] public string Id { get; set; } = "";
    [JsonPropertyName("name")] public string Name { get; set; } = "";
    [JsonPropertyName("description")] public string Description { get; set; } = "";
    [JsonPropertyName("category")] public string Category { get; set; } = "";
    [JsonPropertyName("os")] public string Os { get; set; } = "All";
    [JsonPropertyName("compatible")] public bool Compatible { get; set; }
    [JsonPropertyName("risk")] public string Risk { get; set; } = "Safe";
    [JsonPropertyName("requires_admin")] public bool RequiresAdmin { get; set; }
    [JsonPropertyName("restart_explorer")] public bool RestartExplorer { get; set; }
    [JsonPropertyName("requires_reboot")] public bool RequiresReboot { get; set; }
    [JsonPropertyName("off_label")] public string OffLabel { get; set; } = "Выкл.";
    [JsonPropertyName("on_label")] public string OnLabel { get; set; } = "Вкл.";
    [JsonPropertyName("state")] public int State { get; set; }
    [JsonPropertyName("registry_path")] public string RegistryPath { get; set; } = "";
    [JsonIgnore] public bool IsCustom { get; set; }
    [JsonIgnore] public string AuthorName { get; set; } = "";
}

public sealed class CustomRegistryOp
{
    [JsonPropertyName("hive")] public string Hive { get; set; } = "HKCU";
    [JsonPropertyName("path")] public string Path { get; set; } = "";
    [JsonPropertyName("value_name")] public string ValueName { get; set; } = "";
    [JsonPropertyName("value_type")] public string ValueType { get; set; } = "DWORD";
    [JsonPropertyName("on_value")] public string OnValue { get; set; } = "1";
    [JsonPropertyName("off_value")] public string OffValue { get; set; } = "0";
}

public sealed class CustomTweakSnapshot
{
    [JsonPropertyName("id")] public string Id { get; set; } = "";
    [JsonPropertyName("author_id")] public string AuthorId { get; set; } = "";
    [JsonPropertyName("author_name")] public string AuthorName { get; set; } = "";
    [JsonPropertyName("name")] public string Name { get; set; } = "";
    [JsonPropertyName("description")] public string Description { get; set; } = "";
    [JsonPropertyName("category")] public string Category { get; set; } = "Performance";
    [JsonPropertyName("os")] public string Os { get; set; } = "All";
    [JsonPropertyName("ops")] public List<CustomRegistryOp> Ops { get; set; } = [];
    [JsonPropertyName("created_unix")] public ulong CreatedUnix { get; set; }
    [JsonPropertyName("state")] public int State { get; set; }
}

public sealed class LocalAccount
{
    [JsonPropertyName("id")] public string Id { get; set; } = "";
    [JsonPropertyName("username")] public string Username { get; set; } = "";
    [JsonPropertyName("bio")] public string Bio { get; set; } = "";
    [JsonPropertyName("password_hash")] public string PasswordHash { get; set; } = "";
    [JsonPropertyName("avatar_hex")] public string AvatarHex { get; set; } = "#A58BFF";
    [JsonPropertyName("created_unix")] public ulong CreatedUnix { get; set; }
}

public sealed class WorkshopMod
{
    [JsonPropertyName("id")] public string Id { get; set; } = "";
    [JsonPropertyName("kind")] public string Kind { get; set; } = "windows_mod";
    [JsonPropertyName("author_id")] public string AuthorId { get; set; } = "";
    [JsonPropertyName("author_name")] public string AuthorName { get; set; } = "";
    [JsonPropertyName("name")] public string Name { get; set; } = "";
    [JsonPropertyName("version")] public string Version { get; set; } = "1.0.0";
    [JsonPropertyName("description")] public string Description { get; set; } = "";
    [JsonPropertyName("enabled")] public bool Enabled { get; set; }
    [JsonPropertyName("created_unix")] public ulong CreatedUnix { get; set; }
    [JsonPropertyName("ops")] public List<CustomRegistryOp> Ops { get; set; } = [];
    [JsonPropertyName("script_on")] public string ScriptOn { get; set; } = "";
    [JsonPropertyName("script_off")] public string ScriptOff { get; set; } = "";
    [JsonPropertyName("restart_explorer")] public bool RestartExplorer { get; set; }
    [JsonPropertyName("accent_override")] public string AccentOverride { get; set; } = "";
    [JsonPropertyName("theme_override")] public string ThemeOverride { get; set; } = "";
    [JsonPropertyName("hero_title_override")] public string HeroTitleOverride { get; set; } = "";
    [JsonPropertyName("hero_badge_override")] public string HeroBadgeOverride { get; set; } = "";
    [JsonPropertyName("corner_radius_override")] public uint? CornerRadiusOverride { get; set; }
    [JsonPropertyName("animation_speed_override")] public string AnimationSpeedOverride { get; set; } = "";
    [JsonPropertyName("author")] public string Author { get; set; } = "";
    [JsonPropertyName("readme")] public string Readme { get; set; } = "";
    [JsonPropertyName("source_code")] public string SourceCode { get; set; } = "";
    [JsonPropertyName("settings_yaml")] public string SettingsYaml { get; set; } = "";
    [JsonPropertyName("settings_values")] public Dictionary<string, string> SettingsValues { get; set; } = [];
    [JsonPropertyName("dll_path")] public string DllPath { get; set; } = "";
    [JsonPropertyName("include_patterns")] public List<string> IncludePatterns { get; set; } = [];
    [JsonPropertyName("exclude_patterns")] public List<string> ExcludePatterns { get; set; } = [];
    [JsonPropertyName("architecture")] public string Architecture { get; set; } = "";
    [JsonPropertyName("ignore_filter_lists")] public bool IgnoreFilterLists { get; set; }
    [JsonPropertyName("last_error")] public string LastError { get; set; } = "";
}

public sealed class AutomationPreset
{
    [JsonPropertyName("id")] public string Id { get; set; } = "";
    [JsonPropertyName("name")] public string Name { get; set; } = "";
    [JsonPropertyName("subtitle")] public string Subtitle { get; set; } = "";
    [JsonPropertyName("accent")] public string Accent { get; set; } = "#A58BFF";
    [JsonPropertyName("icon")] public string Icon { get; set; } = "⚡";
    [JsonPropertyName("tweak_ids")] public List<string> TweakIds { get; set; } = [];
}

public sealed class MemoryFile
{
    [JsonPropertyName("schema_version")] public uint SchemaVersion { get; set; } = 3;
    [JsonPropertyName("os_display")] public string OsDisplay { get; set; } = "";
    [JsonPropertyName("build")] public uint Build { get; set; }
    [JsonPropertyName("baselines")] public Dictionary<string, BaselineRecord> Baselines { get; set; } = [];
    [JsonPropertyName("history")] public List<HistoryEntry> History { get; set; } = [];
    [JsonPropertyName("custom_profiles")] public List<CustomProfile> CustomProfiles { get; set; } = [];
    [JsonPropertyName("favorites")] public List<string> Favorites { get; set; } = [];
    [JsonPropertyName("customization")] public AppCustomization Customization { get; set; } = new();
    [JsonPropertyName("accounts")] public List<LocalAccount> Accounts { get; set; } = [];
    [JsonPropertyName("active_account_id")] public string ActiveAccountId { get; set; } = "";
    [JsonPropertyName("custom_tweaks")] public List<CustomTweakSnapshot> CustomTweaks { get; set; } = [];
    [JsonPropertyName("mods")] public List<WorkshopMod> Mods { get; set; } = [];
    [JsonPropertyName("mini_apps")] public List<MiniAppConfig> MiniApps { get; set; } = [];
    [JsonPropertyName("active_guard_tweaks")] public List<string> ActiveGuardTweaks { get; set; } = [];
    [JsonPropertyName("auto_reapply_enabled")] public bool AutoReapplyEnabled { get; set; }
    [JsonPropertyName("latency_before")] public LatencySnapshot? LatencyBefore { get; set; }
}

public sealed class LatencySnapshot
{
    [JsonPropertyName("ok")] public bool Ok { get; set; }
    [JsonPropertyName("timestamp_unix")] public ulong TimestampUnix { get; set; }
    [JsonPropertyName("timer_resolution_ms")] public double TimerResolutionMs { get; set; }
    [JsonPropertyName("sleep_avg_ms")] public double SleepAvgMs { get; set; }
    [JsonPropertyName("sleep_p95_ms")] public double SleepP95Ms { get; set; }
    [JsonPropertyName("jitter_us")] public double JitterUs { get; set; }
    [JsonPropertyName("dispatch_ns")] public double DispatchNs { get; set; }
    [JsonPropertyName("reg_read_us")] public double RegReadUs { get; set; }
    [JsonPropertyName("mem_alloc_us")] public double MemAllocUs { get; set; }
    [JsonPropertyName("score")] public uint Score { get; set; }
    [JsonPropertyName("grade")] public string Grade { get; set; } = "";
    [JsonPropertyName("message")] public string Message { get; set; } = "";
}

public sealed class ReapplyGuardResult
{
    [JsonPropertyName("ok")] public bool Ok { get; set; }
    [JsonPropertyName("checked_count")] public int CheckedCount { get; set; }
    [JsonPropertyName("drifted_ids")] public List<string> DriftedIds { get; set; } = [];
    [JsonPropertyName("restored_ids")] public List<string> RestoredIds { get; set; } = [];
    [JsonPropertyName("failed_ids")] public List<string> FailedIds { get; set; } = [];
    [JsonPropertyName("message")] public string Message { get; set; } = "";
}

public sealed class TrustedInstallerResult
{
    [JsonPropertyName("ok")] public bool Ok { get; set; }
    [JsonPropertyName("action")] public string Action { get; set; } = "";
    [JsonPropertyName("target")] public string Target { get; set; } = "";
    [JsonPropertyName("elevated_as")] public string ElevatedAs { get; set; } = "";
    [JsonPropertyName("exit_code")] public int ExitCode { get; set; }
    [JsonPropertyName("output")] public string Output { get; set; } = "";
    [JsonPropertyName("message")] public string Message { get; set; } = "";
}

public sealed class BaselineRecord
{
    [JsonPropertyName("tweak_id")] public string TweakId { get; set; } = "";
    [JsonPropertyName("tweak_name")] public string TweakName { get; set; } = "";
    [JsonPropertyName("captured_unix")] public ulong CapturedUnix { get; set; }
    [JsonPropertyName("entries")] public List<BaselineEntry> Entries { get; set; } = [];
}

public sealed class BaselineEntry
{
    [JsonPropertyName("hive")] public string Hive { get; set; } = "HKCU";
    [JsonPropertyName("path")] public string Path { get; set; } = "";
    [JsonPropertyName("value_name")] public string ValueName { get; set; } = "";
    [JsonPropertyName("existed")] public bool Existed { get; set; }
    [JsonPropertyName("reg_type")] public uint RegType { get; set; }
    [JsonPropertyName("data_hex")] public string DataHex { get; set; } = "";
}

public sealed class HistoryEntry
{
    [JsonPropertyName("timestamp_unix")] public ulong TimestampUnix { get; set; }
    [JsonPropertyName("action")] public string Action { get; set; } = "";
    [JsonPropertyName("tweak_id")] public string TweakId { get; set; } = "";
    [JsonPropertyName("title")] public string Title { get; set; } = "";
    [JsonPropertyName("detail")] public string Detail { get; set; } = "";
    [JsonPropertyName("ok")] public bool Ok { get; set; }
}

public sealed class CustomProfile
{
    [JsonPropertyName("id")] public string Id { get; set; } = "";
    [JsonPropertyName("name")] public string Name { get; set; } = "";
    [JsonPropertyName("description")] public string Description { get; set; } = "";
    [JsonPropertyName("tweak_ids")] public List<string> TweakIds { get; set; } = [];
}

public sealed class AppCustomization
{
    [JsonPropertyName("theme_id")] public string ThemeId { get; set; } = "obsidian-violet";
    [JsonPropertyName("accent_hex")] public string AccentHex { get; set; } = "#A58BFF";
    [JsonPropertyName("backdrop")] public string Backdrop { get; set; } = "mica";
    [JsonPropertyName("corner_radius")] public int CornerRadius { get; set; } = 12;
    [JsonPropertyName("density")] public string Density { get; set; } = "comfortable";
    [JsonPropertyName("animation_speed")] public string AnimationSpeed { get; set; } = "smooth";
    [JsonPropertyName("card_layout")] public string CardLayout { get; set; } = "grid";
    [JsonPropertyName("card_opacity")] public int CardOpacity { get; set; } = 92;
    [JsonPropertyName("portable_memory")] public bool PortableMemory { get; set; }
    [JsonPropertyName("language")] public string Language { get; set; } = "auto";
    [JsonPropertyName("eula_accepted")] public bool EulaAccepted { get; set; }
}

public sealed class OpResult
{
    [JsonPropertyName("ok")] public bool Ok { get; set; }
    [JsonPropertyName("message")] public string Message { get; set; } = "";
    [JsonPropertyName("restart_explorer")] public bool RestartExplorer { get; set; }
    [JsonPropertyName("requires_reboot")] public bool RequiresReboot { get; set; }
    [JsonPropertyName("new_state")] public int NewState { get; set; } = -1;
}

public sealed class BatchItemResult
{
    [JsonPropertyName("id")] public string Id { get; set; } = "";
    [JsonPropertyName("name")] public string Name { get; set; } = "";
    [JsonPropertyName("ok")] public bool Ok { get; set; }
    [JsonPropertyName("message")] public string Message { get; set; } = "";
}

public sealed class BatchResult
{
    [JsonPropertyName("ok")] public bool Ok { get; set; }
    [JsonPropertyName("applied_count")] public int AppliedCount { get; set; }
    [JsonPropertyName("failed_count")] public int FailedCount { get; set; }
    [JsonPropertyName("restart_explorer")] public bool RestartExplorer { get; set; }
    [JsonPropertyName("requires_reboot")] public bool RequiresReboot { get; set; }
    [JsonPropertyName("items")] public List<BatchItemResult> Items { get; set; } = [];
    [JsonPropertyName("message")] public string Message { get; set; } = "";
}

public class SimpleResult
{
    [JsonPropertyName("ok")] public bool Ok { get; set; }
    [JsonPropertyName("message")] public string Message { get; set; } = "";
}

public sealed class RevertAllResult : SimpleResult
{
    [JsonPropertyName("restart_explorer")] public bool RestartExplorer { get; set; }
    [JsonPropertyName("requires_reboot")] public bool RequiresReboot { get; set; }
}

public sealed class RamOptimizeResult
{
    [JsonPropertyName("before_available_mb")] public ulong BeforeAvailableMb { get; set; }
    [JsonPropertyName("after_available_mb")] public ulong AfterAvailableMb { get; set; }
    [JsonPropertyName("freed_mb")] public long FreedMb { get; set; }
    [JsonPropertyName("processes_trimmed")] public uint ProcessesTrimmed { get; set; }
    [JsonPropertyName("memory_load_before")] public uint MemoryLoadBefore { get; set; }
    [JsonPropertyName("memory_load_after")] public uint MemoryLoadAfter { get; set; }
}

public sealed class RecoveryStatusResult
{
    [JsonPropertyName("ok")] public bool Ok { get; set; }
    [JsonPropertyName("triggered")] public bool Triggered { get; set; }
    [JsonPropertyName("reason")] public string Reason { get; set; } = "";
    [JsonPropertyName("folder_path")] public string FolderPath { get; set; } = "";
    [JsonPropertyName("files_created")] public List<string> FilesCreated { get; set; } = [];
    [JsonPropertyName("message")] public string Message { get; set; } = "";
}

public sealed class FileSecurityReport
{
    public bool Exists { get; set; }
    public long SizeBytes { get; set; }
    public string Sha256 { get; set; } = "";
    public bool IsSigned { get; set; }
    public bool IsSignatureValid { get; set; }
    public string SignerSubject { get; set; } = "";
    public string FileKind { get; set; } = "";
    public string RiskBadge { get; set; } = "Unknown";
}
