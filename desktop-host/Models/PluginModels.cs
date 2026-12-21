using System.Text.Json.Serialization;

namespace WinTweakStudio.Models;

public sealed class NotificationStylerSettings
{
    [JsonPropertyName("enabled")] public bool Enabled { get; set; } = true;
    [JsonPropertyName("preset_id")] public string PresetId { get; set; } = "liquid-glass";
    [JsonPropertyName("opacity_percent")] public int OpacityPercent { get; set; } = 52;
    [JsonPropertyName("corner_radius")] public int CornerRadius { get; set; } = 16;
    [JsonPropertyName("backdrop_type")] public int BackdropType { get; set; } = 3;
    [JsonPropertyName("tint_hex")] public string TintHex { get; set; } = "";
    [JsonPropertyName("accent_hex")] public string AccentHex { get; set; } = "";
    [JsonPropertyName("border_hex")] public string BorderHex { get; set; } = "";
}

public sealed class MtpPluginPayload
{
    [JsonPropertyName("custom_tweaks")] public List<CustomTweakSnapshot> CustomTweaks { get; set; } = [];
    [JsonPropertyName("mods")] public List<WorkshopMod> Mods { get; set; } = [];
    [JsonPropertyName("custom_profiles")] public List<CustomProfile> CustomProfiles { get; set; } = [];
    [JsonPropertyName("mini_apps")] public List<MiniAppConfig> MiniApps { get; set; } = [];
    [JsonPropertyName("enable_tweak_ids")] public List<string> EnableTweakIds { get; set; } = [];
    [JsonPropertyName("enable_autostart")] public bool EnableAutostart { get; set; }
    [JsonPropertyName("notification_styler")] public NotificationStylerSettings? NotificationStyler { get; set; }
}

public sealed class MtpPluginPackage
{
    public const string FormatVersion = "mytweaker-plugin-v1";
    public const string DefaultAlgorithm = "ECDSA-P256-SHA256";

    [JsonPropertyName("format")] public string Format { get; set; } = FormatVersion;
    [JsonPropertyName("id")] public string Id { get; set; } = "";
    [JsonPropertyName("name")] public string Name { get; set; } = "";
    [JsonPropertyName("version")] public string Version { get; set; } = "1.0.0";
    [JsonPropertyName("description")] public string Description { get; set; } = "";
    [JsonPropertyName("changelog")] public string Changelog { get; set; } = "";
    [JsonPropertyName("author")] public string Author { get; set; } = "";
    [JsonPropertyName("created_utc")] public string CreatedUtc { get; set; } = "";
    [JsonPropertyName("min_app_version")] public string MinAppVersion { get; set; } = "1.3.2";
    [JsonPropertyName("payload")] public MtpPluginPayload Payload { get; set; } = new();
    [JsonPropertyName("algorithm")] public string Algorithm { get; set; } = DefaultAlgorithm;
    [JsonPropertyName("signer_public_key_spki_b64")] public string SignerPublicKeySpkiB64 { get; set; } = "";
    [JsonPropertyName("key_fingerprint")] public string KeyFingerprint { get; set; } = "";
    [JsonPropertyName("signature_b64")] public string SignatureB64 { get; set; } = "";
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum MtpSignatureStatus
{
    OfficialAuthor,
    ThirdPartyValid,
    Tampered,
    Unsigned,
    UpdateRequired
}

public sealed class MtpVerificationResult
{
    [JsonPropertyName("status")] public MtpSignatureStatus Status { get; set; }
    [JsonPropertyName("is_signature_mathematically_valid")] public bool IsSignatureMathematicallyValid { get; set; }
    [JsonPropertyName("is_official_author")] public bool IsOfficialAuthor { get; set; }
    [JsonPropertyName("is_safe_to_install")] public bool IsSafeToInstall { get; set; }
    [JsonPropertyName("signer_fingerprint")] public string SignerFingerprint { get; set; } = "";
    [JsonPropertyName("official_fingerprint")] public string OfficialFingerprint { get; set; } = "";
    [JsonPropertyName("headline")] public string Headline { get; set; } = "";
    [JsonPropertyName("details")] public string Details { get; set; } = "";
    [JsonPropertyName("package")] public MtpPluginPackage? Package { get; set; }
}

public sealed class MtpInstallResult
{
    [JsonPropertyName("ok")] public bool Ok { get; set; }
    [JsonPropertyName("data_installed")] public bool DataInstalled { get; set; }
    [JsonPropertyName("message")] public string Message { get; set; } = "";
    [JsonPropertyName("installed_tweaks")] public int InstalledTweaks { get; set; }
    [JsonPropertyName("installed_mods")] public int InstalledMods { get; set; }
    [JsonPropertyName("installed_profiles")] public int InstalledProfiles { get; set; }
    [JsonPropertyName("installed_mini_apps")] public int InstalledMiniApps { get; set; }
    [JsonPropertyName("verification")] public MtpVerificationResult? Verification { get; set; }
}

public sealed class MtpKeyBackupFile
{
    [JsonPropertyName("format")] public string Format { get; set; } = "mytweaker-author-key-v1";
    [JsonPropertyName("salt_b64")] public string SaltB64 { get; set; } = "";
    [JsonPropertyName("nonce_b64")] public string NonceB64 { get; set; } = "";
    [JsonPropertyName("tag_b64")] public string TagB64 { get; set; } = "";
    [JsonPropertyName("cipher_b64")] public string CipherB64 { get; set; } = "";
    [JsonPropertyName("public_key_spki_b64")] public string PublicKeySpkiB64 { get; set; } = "";
    [JsonPropertyName("fingerprint")] public string Fingerprint { get; set; } = "";
}

public sealed class MtpSecurityAuditReport
{
    [JsonPropertyName("overall_badge")] public string OverallBadge { get; set; } = "SAFE";
    [JsonPropertyName("risk_level")] public string RiskLevel { get; set; } = "Safe";
    [JsonPropertyName("signature_summary")] public string SignatureSummary { get; set; } = "";
    [JsonPropertyName("registry_summary")] public string RegistrySummary { get; set; } = "";
    [JsonPropertyName("script_summary")] public string ScriptSummary { get; set; } = "";
    [JsonPropertyName("native_summary")] public string NativeSummary { get; set; } = "";
    [JsonPropertyName("checklist_items")] public List<string> ChecklistItems { get; set; } = [];
    [JsonPropertyName("warnings")] public List<string> Warnings { get; set; } = [];
    [JsonPropertyName("is_recommended_safe")] public bool IsRecommendedSafe { get; set; }
}

public sealed class MtpKeyStatus
{
    [JsonPropertyName("has_local_key")] public bool HasLocalKey { get; set; }
    [JsonPropertyName("local_public_key_b64")] public string LocalPublicKeyB64 { get; set; } = "";
    [JsonPropertyName("local_fingerprint")] public string LocalFingerprint { get; set; } = "";
    [JsonPropertyName("official_fingerprint")] public string OfficialFingerprint { get; set; } = "";
    [JsonPropertyName("matches_official")] public bool MatchesOfficial { get; set; }
}

public sealed class MtpKeyPairResult
{
    [JsonPropertyName("ok")] public bool Ok { get; set; }
    [JsonPropertyName("message")] public string Message { get; set; } = "";
    [JsonPropertyName("public_key_spki_b64")] public string PublicKeySpkiB64 { get; set; } = "";
    [JsonPropertyName("fingerprint")] public string Fingerprint { get; set; } = "";
}

public sealed class MtpCreatePackageResult
{
    [JsonPropertyName("ok")] public bool Ok { get; set; }
    [JsonPropertyName("message")] public string Message { get; set; } = "";
    [JsonPropertyName("package")] public MtpPluginPackage? Package { get; set; }
}

public sealed class WorkshopTemplateDto
{
    [JsonPropertyName("id")] public string Id { get; set; } = "";
    [JsonPropertyName("kind")] public string Kind { get; set; } = "";
    [JsonPropertyName("title")] public string Title { get; set; } = "";
    [JsonPropertyName("subtitle")] public string Subtitle { get; set; } = "";
    [JsonPropertyName("category")] public string Category { get; set; } = "";
    [JsonPropertyName("json_payload")] public string JsonPayload { get; set; } = "";
}

public sealed class MiniAppStatusDto
{
    [JsonPropertyName("running")] public bool Running { get; set; }
    [JsonPropertyName("pid")] public uint? Pid { get; set; }
    [JsonPropertyName("logs")] public List<string> Logs { get; set; } = [];
}

public sealed class MiniAppOpResultDto
{
    [JsonPropertyName("ok")] public bool Ok { get; set; }
    [JsonPropertyName("message")] public string Message { get; set; } = "";
    [JsonPropertyName("pid")] public uint? Pid { get; set; }
}

public sealed class WindhawkModHeaderDto
{
    [JsonPropertyName("name")] public string Name { get; set; } = "";
    [JsonPropertyName("description")] public string Description { get; set; } = "";
    [JsonPropertyName("version")] public string Version { get; set; } = "1.0.0";
    [JsonPropertyName("author")] public string Author { get; set; } = "";
    [JsonPropertyName("includes")] public List<string> Includes { get; set; } = [];
    [JsonPropertyName("excludes")] public List<string> Excludes { get; set; } = [];
    [JsonPropertyName("readme")] public string Readme { get; set; } = "";
    [JsonPropertyName("settings_yaml")] public string SettingsYaml { get; set; } = "";
}

public sealed class YamlOptionItemDto
{
    [JsonPropertyName("value")] public string Value { get; set; } = "";
    [JsonPropertyName("label")] public string Label { get; set; } = "";
}

public sealed class YamlSettingFieldDto
{
    [JsonPropertyName("key")] public string Key { get; set; } = "";
    [JsonPropertyName("display_name")] public string DisplayName { get; set; } = "";
    [JsonPropertyName("description")] public string Description { get; set; } = "";
    [JsonPropertyName("field_type")] public string FieldType { get; set; } = "string";
    [JsonPropertyName("default_value")] public string DefaultValue { get; set; } = "";
    [JsonPropertyName("options")] public List<YamlOptionItemDto> Options { get; set; } = [];
}
