using System.Text.Json.Serialization;

namespace WinTweakStudio.Models;

public sealed class MtpPluginPayload
{
    [JsonPropertyName("custom_tweaks")] public List<CustomTweakSnapshot> CustomTweaks { get; set; } = [];
    [JsonPropertyName("mods")] public List<WorkshopMod> Mods { get; set; } = [];
    [JsonPropertyName("custom_profiles")] public List<CustomProfile> CustomProfiles { get; set; } = [];
    [JsonPropertyName("mini_apps")] public List<MiniAppConfig> MiniApps { get; set; } = [];
    [JsonPropertyName("enable_tweak_ids")] public List<string> EnableTweakIds { get; set; } = [];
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
    [JsonPropertyName("min_app_version")] public string MinAppVersion { get; set; } = "1.3.0";
    [JsonPropertyName("payload")] public MtpPluginPayload Payload { get; set; } = new();
    [JsonPropertyName("algorithm")] public string Algorithm { get; set; } = DefaultAlgorithm;
    [JsonPropertyName("signer_public_key_spki_b64")] public string SignerPublicKeySpkiB64 { get; set; } = "";
    [JsonPropertyName("key_fingerprint")] public string KeyFingerprint { get; set; } = "";
    [JsonPropertyName("signature_b64")] public string SignatureB64 { get; set; } = "";
}

public enum MtpSignatureStatus
{
    OfficialAuthor,
    ThirdPartyValid,
    Tampered,
    Unsigned
}

public sealed class MtpVerificationResult
{
    public MtpSignatureStatus Status { get; set; }
    public bool IsSignatureMathematicallyValid { get; set; }
    public bool IsOfficialAuthor { get; set; }
    public bool IsSafeToInstall { get; set; }
    public string SignerFingerprint { get; set; } = "";
    public string OfficialFingerprint { get; set; } = "";
    public string Headline { get; set; } = "";
    public string Details { get; set; } = "";
    public MtpPluginPackage? Package { get; set; }
}

public sealed class MtpInstallResult
{
    public bool Ok { get; set; }
    public string Message { get; set; } = "";
    public int InstalledTweaks { get; set; }
    public int InstalledMods { get; set; }
    public int InstalledProfiles { get; set; }
    public int InstalledMiniApps { get; set; }
    public MtpVerificationResult? Verification { get; set; }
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
