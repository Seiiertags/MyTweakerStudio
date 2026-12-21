using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using WinTweakStudio.Models;

namespace WinTweakStudio.Services;

/// <summary>
/// Thin UI facade over rust-core's plugins_mtp module.
/// All ECDSA P-256 signing, verification, DPAPI key storage, .mtkey backups, security audits,
/// payload validation, atomic memory.mts install, and .mtp file association live in Rust.
/// </summary>
public static class PluginSystemService
{
    public const string PluginExtension = ".mtp";
    public const string PluginProgId = "MyTweakerStudio.Plugin";
    public const string CurrentAppVersion = "1.4.0";

    public const string EmbeddedOfficialPublicKeyBase64 =
        "MFkwEwYHKoZIzj0CAQYIKoZIzj0DAQcDQgAEs+jSwlcBOtSIpQikOslSYTmhCMsFWJUvuNz7nsXTZEClrW1JNpxGmX06CtONe2J2zuFNSRIP/tzgvOT3bnGHHQ==";

    private static readonly JsonSerializerOptions PackageJsonOptions = new() { WriteIndented = true };

    public static string DefaultKeyDirectory =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MyTweakerStudio", "author_keys");

    public static string GetPrivateKeyPath(string? keyDir = null) =>
        Path.Combine(keyDir ?? DefaultKeyDirectory, "author_private.dpapi");

    public static string GetPublicKeyPath(string? keyDir = null) =>
        Path.Combine(keyDir ?? DefaultKeyDirectory, "author_public.spki");

    public static string ComputePublicKeyFingerprint(string? spkiBase64) =>
        CoreBridge.MtpFingerprint(spkiBase64 ?? "");

    public static string GetOfficialPublicKeyFingerprint(string? officialPublicKeyOverrideB64 = null) =>
        ComputePublicKeyFingerprint(officialPublicKeyOverrideB64 ?? EmbeddedOfficialPublicKeyBase64);

    public static bool HasLocalAuthorPrivateKey(string? keyDir = null) =>
        CoreBridge.MtpGetKeyStatus(keyDir).HasLocalKey;

    public static string GetLocalPublicKeyBase64(string? keyDir = null) =>
        CoreBridge.MtpGetKeyStatus(keyDir).LocalPublicKeyB64;

    public static bool LocalKeyMatchesOfficial(string? keyDir = null, string? officialPublicKeyOverrideB64 = null) =>
        CoreBridge.MtpGetKeyStatus(keyDir, officialPublicKeyOverrideB64).MatchesOfficial;

    public static (string PublicKeySpkiB64, string Fingerprint) GenerateDeveloperKeyPair(string? keyDir = null, bool overwrite = false)
    {
        var res = CoreBridge.MtpGenerateKeyPair(keyDir, overwrite);
        if (!res.Ok) throw new InvalidOperationException(res.Message);
        return (res.PublicKeySpkiB64, res.Fingerprint);
    }

    public static void ExportEncryptedKeyBackup(string outputMtkeyPath, string password, string? keyDir = null)
    {
        var res = CoreBridge.MtpExportBackup(outputMtkeyPath, password, keyDir);
        if (!res.Ok) throw new InvalidOperationException(res.Message);
    }

    public static string ImportEncryptedKeyBackup(string mtkeyPath, string password, string? keyDir = null)
    {
        var res = CoreBridge.MtpImportBackup(mtkeyPath, password, keyDir);
        if (!res.Ok) throw new InvalidOperationException(res.Message);
        return res.Message;
    }

    public static MtpPluginPackage CreateSignedPackage(
        string name,
        string version,
        string author,
        string description,
        MtpPluginPayload payload,
        string changelog = "",
        string? id = null,
        string? keyDir = null,
        ECDsa? explicitSigner = null,
        string? minAppVersion = null)
    {
        if (explicitSigner != null)
            throw new NotSupportedException("External ECDsa signers are deprecated; signing is handled by rust-core.");

        var res = CoreBridge.MtpCreateSignedPackage(new
        {
            name,
            version,
            author,
            description,
            changelog,
            id,
            key_dir = keyDir,
            min_app_version = minAppVersion,
            payload = payload ?? new MtpPluginPayload()
        });
        if (!res.Ok || res.Package == null)
            throw new InvalidOperationException(res.Message);
        return res.Package;
    }

    public static void SavePackageToFile(string path, MtpPluginPackage pkg)
    {
        var dir = Path.GetDirectoryName(path);
        if (!string.IsNullOrWhiteSpace(dir)) Directory.CreateDirectory(dir);
        File.WriteAllText(path, JsonSerializer.Serialize(pkg, PackageJsonOptions), new UTF8Encoding(false));
    }

    public static MtpVerificationResult VerifyFile(string path, string? officialPublicKeyOverrideB64 = null) =>
        CoreBridge.MtpVerifyFile(path, officialPublicKeyOverrideB64);

    public static MtpVerificationResult VerifyPackage(MtpPluginPackage pkg, string? officialPublicKeyOverrideB64 = null) =>
        CoreBridge.MtpVerifyPackage(pkg, officialPublicKeyOverrideB64);

    public static MtpSecurityAuditReport AuditPackageSecurity(MtpPluginPackage pkg, MtpVerificationResult? existingVerify = null)
    {
        var officialOverride = existingVerify?.IsOfficialAuthor == true ? pkg.SignerPublicKeySpkiB64 : null;
        return CoreBridge.MtpAuditSecurity(pkg, officialOverride);
    }

    public static bool RequestsSystemChanges(MtpPluginPackage pkg) =>
        pkg.Payload.EnableTweakIds.Count > 0 || pkg.Payload.EnableAutostart || pkg.Payload.NotificationStyler != null;

    public static MtpInstallResult InstallPackage(
        string memoryPath,
        MtpPluginPackage pkg,
        bool allowThirdParty = true,
        string? officialPublicKeyOverrideB64 = null,
        bool allowSystemChanges = false)
    {
        if (pkg.Payload.Mods.Any(m => m.Id == NotificationStylerService.ModId))
        {
            NotificationStylerService.EnsureDllExtracted(out _);
        }

        var installed = CoreBridge.MtpInstallPackage(memoryPath, pkg, allowThirdParty, officialPublicKeyOverrideB64, allowSystemChanges);
        if (!installed.Ok || !installed.DataInstalled)
            return installed;

        // Apply optional OS-level post-install actions requested by the signed plugin.
        var errors = new List<string>();
        foreach (var id in pkg.Payload.EnableTweakIds)
        {
            var r = CoreBridge.ApplyTweak(memoryPath, id, true);
            if (!r.Ok) errors.Add(r.Message);
        }
        if (pkg.Payload.NotificationStyler != null)
        {
            var r = NotificationStylerService.ApplyNow(pkg.Payload.NotificationStyler, forceReattach: true);
            if (!r.Ok) errors.Add(r.Message);
        }
        if (pkg.Payload.EnableAutostart)
        {
            var r = StartupService.SetWindowsAutostart(true);
            if (!r.Ok) errors.Add(r.Message);
        }
        if (errors.Count > 0)
        {
            installed.Ok = false;
            installed.Message = Loc.T("Plugin data installed, but some system changes failed: ",
                "Данные плагина установлены, но часть изменений системы не выполнена: ") + string.Join("; ", errors);
        }
        return installed;
    }

    public static bool RegisterMtpFileAssociation(string? exePath = null)
    {
        var resolvedExe = string.IsNullOrWhiteSpace(exePath) ? Environment.ProcessPath : exePath;
        return !string.IsNullOrWhiteSpace(resolvedExe) && CoreBridge.MtpRegisterAssoc(resolvedExe);
    }

    public static bool IsMtpFileAssociationRegistered() =>
        CoreBridge.MtpIsAssocRegistered();

    public static int CompareSemVer(string a, string b) =>
        CoreBridge.MtpCompareSemVer(a, b);

    public static bool IsSafeIdentifier(string? id) =>
        CoreBridge.MtpIsSafeId(id);
}
