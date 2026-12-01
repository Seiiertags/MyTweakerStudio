using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Win32;
using WinTweakStudio.Models;

namespace WinTweakStudio.Services;

/// <summary>
/// Handles asymmetric ECDSA P-256 signing (with a DPAPI-encrypted private key stored only on the author's PC),
/// verification against the embedded official public key, .mtp plugin installation, and Windows file association.
/// </summary>
public static class PluginSystemService
{
    public const string PluginExtension = ".mtp";
    public const string PluginProgId = "MyTweakerStudio.Plugin";

    /// <summary>
    /// Embedded official ECDSA P-256 public key (SubjectPublicKeyInfo, Base64).
    /// Only the public key is shipped inside MyTweakerStudio; the private key stays DPAPI-encrypted on the author's PC.
    /// </summary>
    public const string EmbeddedOfficialPublicKeyBase64 =
        "MFkwEwYHKoZIzj0CAQYIKoZIzj0DAQcDQgAEs+jSwlcBOtSIpQikOslSYTmhCMsFWJUvuNz7nsXTZEClrW1JNpxGmX06CtONe2J2zuFNSRIP/tzgvOT3bnGHHQ==";

    private static readonly JsonSerializerOptions PackageJsonOptions = new()
    {
        WriteIndented = true
    };

    private static readonly JsonSerializerOptions CanonicalJsonOptions = new()
    {
        WriteIndented = false,
        DefaultIgnoreCondition = JsonIgnoreCondition.Never
    };

    public static string DefaultKeyDirectory =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MyTweakerStudio", "author_keys");

    public static string GetPrivateKeyPath(string? keyDir = null) =>
        Path.Combine(keyDir ?? DefaultKeyDirectory, "author_private.dpapi");

    public static string GetPublicKeyPath(string? keyDir = null) =>
        Path.Combine(keyDir ?? DefaultKeyDirectory, "author_public.spki");

    public static string ComputePublicKeyFingerprint(string? spkiBase64)
    {
        if (string.IsNullOrWhiteSpace(spkiBase64))
            return "";

        try
        {
            var bytes = Convert.FromBase64String(spkiBase64.Trim());
            return Convert.ToHexString(SHA256.HashData(bytes))[..16];
        }
        catch
        {
            return "";
        }
    }

    public static string GetOfficialPublicKeyFingerprint(string? officialPublicKeyOverrideB64 = null) =>
        ComputePublicKeyFingerprint(officialPublicKeyOverrideB64 ?? EmbeddedOfficialPublicKeyBase64);

    public static bool HasLocalAuthorPrivateKey(string? keyDir = null) =>
        File.Exists(GetPrivateKeyPath(keyDir)) && File.Exists(GetPublicKeyPath(keyDir));

    public static string GetLocalPublicKeyBase64(string? keyDir = null)
    {
        var pubPath = GetPublicKeyPath(keyDir);
        return File.Exists(pubPath) ? File.ReadAllText(pubPath, Encoding.UTF8).Trim() : "";
    }

    public static bool LocalKeyMatchesOfficial(string? keyDir = null, string? officialPublicKeyOverrideB64 = null)
    {
        var localPub = GetLocalPublicKeyBase64(keyDir);
        if (string.IsNullOrWhiteSpace(localPub))
            return false;

        var official = (officialPublicKeyOverrideB64 ?? EmbeddedOfficialPublicKeyBase64).Trim();
        return string.Equals(localPub.Trim(), official, StringComparison.Ordinal);
    }

    public static (string PublicKeySpkiB64, string Fingerprint) GenerateDeveloperKeyPair(string? keyDir = null, bool overwrite = false)
    {
        var dir = keyDir ?? DefaultKeyDirectory;
        Directory.CreateDirectory(dir);
        var privPath = GetPrivateKeyPath(dir);
        var pubPath = GetPublicKeyPath(dir);

        if (!overwrite && File.Exists(privPath) && File.Exists(pubPath))
        {
            var existingPub = File.ReadAllText(pubPath, Encoding.UTF8).Trim();
            return (existingPub, ComputePublicKeyFingerprint(existingPub));
        }

        using var ecdsa = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var pkcs8 = ecdsa.ExportPkcs8PrivateKey();
        var spki = ecdsa.ExportSubjectPublicKeyInfo();
        try
        {
            var protectedPriv = DpapiProtect(pkcs8);
            File.WriteAllBytes(privPath, protectedPriv);
            var pubB64 = Convert.ToBase64String(spki);
            File.WriteAllText(pubPath, pubB64, Encoding.UTF8);
            return (pubB64, ComputePublicKeyFingerprint(pubB64));
        }
        finally
        {
            CryptographicOperations.ZeroMemory(pkcs8);
        }
    }

    public static void ExportEncryptedKeyBackup(string outputMtkeyPath, string password, string? keyDir = null)
    {
        if (string.IsNullOrEmpty(password) || password.Length < 6)
            throw new ArgumentException("Passphrase must be at least 6 characters.", nameof(password));

        using var ecdsa = LoadLocalAuthorEcdsa(keyDir);
        var pkcs8 = ecdsa.ExportPkcs8PrivateKey();
        var spkiB64 = Convert.ToBase64String(ecdsa.ExportSubjectPublicKeyInfo());
        try
        {
            var salt = RandomNumberGenerator.GetBytes(16);
            var nonce = RandomNumberGenerator.GetBytes(12);
            var key = Rfc2898DeriveBytes.Pbkdf2(password, salt, 120_000, HashAlgorithmName.SHA256, 32);
            var cipher = new byte[pkcs8.Length];
            var tag = new byte[16];
            try
            {
                using var aes = new AesGcm(key, 16);
                aes.Encrypt(nonce, pkcs8, cipher, tag);
            }
            finally
            {
                CryptographicOperations.ZeroMemory(key);
            }

            var backup = new MtpKeyBackupFile
            {
                SaltB64 = Convert.ToBase64String(salt),
                NonceB64 = Convert.ToBase64String(nonce),
                TagB64 = Convert.ToBase64String(tag),
                CipherB64 = Convert.ToBase64String(cipher),
                PublicKeySpkiB64 = spkiB64,
                Fingerprint = ComputePublicKeyFingerprint(spkiB64)
            };
            var dir = Path.GetDirectoryName(outputMtkeyPath);
            if (!string.IsNullOrWhiteSpace(dir)) Directory.CreateDirectory(dir);
            File.WriteAllText(outputMtkeyPath, JsonSerializer.Serialize(backup, PackageJsonOptions), Encoding.UTF8);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(pkcs8);
        }
    }

    public static string ImportEncryptedKeyBackup(string mtkeyPath, string password, string? keyDir = null)
    {
        var backup = JsonSerializer.Deserialize<MtpKeyBackupFile>(File.ReadAllText(mtkeyPath, Encoding.UTF8))
            ?? throw new InvalidDataException("Invalid backup file.");

        var salt = Convert.FromBase64String(backup.SaltB64);
        var nonce = Convert.FromBase64String(backup.NonceB64);
        var tag = Convert.FromBase64String(backup.TagB64);
        var cipher = Convert.FromBase64String(backup.CipherB64);
        var key = Rfc2898DeriveBytes.Pbkdf2(password, salt, 120_000, HashAlgorithmName.SHA256, 32);
        var pkcs8 = new byte[cipher.Length];
        try
        {
            using var aes = new AesGcm(key, 16);
            aes.Decrypt(nonce, cipher, tag, pkcs8);

            using var ecdsa = ECDsa.Create();
            ecdsa.ImportPkcs8PrivateKey(pkcs8, out _);
            var spkiB64 = Convert.ToBase64String(ecdsa.ExportSubjectPublicKeyInfo());

            var dir = keyDir ?? DefaultKeyDirectory;
            Directory.CreateDirectory(dir);
            File.WriteAllBytes(GetPrivateKeyPath(dir), DpapiProtect(pkcs8));
            File.WriteAllText(GetPublicKeyPath(dir), spkiB64, Encoding.UTF8);
            return ComputePublicKeyFingerprint(spkiB64);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(key);
            CryptographicOperations.ZeroMemory(pkcs8);
        }
    }

    public static ECDsa LoadLocalAuthorEcdsa(string? keyDir = null)
    {
        var privPath = GetPrivateKeyPath(keyDir);
        if (!File.Exists(privPath))
            throw new FileNotFoundException("Local DPAPI-protected private key not found.", privPath);

        var protectedBytes = File.ReadAllBytes(privPath);
        var pkcs8 = DpapiUnprotect(protectedBytes);
        try
        {
            var ecdsa = ECDsa.Create();
            ecdsa.ImportPkcs8PrivateKey(pkcs8, out _);
            return ecdsa;
        }
        finally
        {
            CryptographicOperations.ZeroMemory(pkcs8);
        }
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
        ECDsa? explicitSigner = null)
    {
        if (string.IsNullOrWhiteSpace(name))
            throw new ArgumentException("Plugin name is required.", nameof(name));

        using var ownedSigner = explicitSigner is null ? LoadLocalAuthorEcdsa(keyDir) : null;
        var signer = explicitSigner ?? ownedSigner!;
        var spki = signer.ExportSubjectPublicKeyInfo();
        var spkiB64 = Convert.ToBase64String(spki);

        var pkg = new MtpPluginPackage
        {
            Format = MtpPluginPackage.FormatVersion,
            Id = string.IsNullOrWhiteSpace(id) ? Slugify(name) : id.Trim(),
            Name = name.Trim(),
            Version = string.IsNullOrWhiteSpace(version) ? "1.0.0" : version.Trim(),
            Description = description?.Trim() ?? "",
            Changelog = changelog?.Trim() ?? "",
            Author = string.IsNullOrWhiteSpace(author) ? "MyTweakerStudio Author" : author.Trim(),
            CreatedUtc = DateTime.UtcNow.ToString("O"),
            MinAppVersion = "1.3.0",
            Payload = payload ?? new MtpPluginPayload(),
            Algorithm = MtpPluginPackage.DefaultAlgorithm,
            SignerPublicKeySpkiB64 = spkiB64,
            KeyFingerprint = ComputePublicKeyFingerprint(spkiB64)
        };

        var canonical = BuildCanonicalSigningBytes(pkg);
        var sig = signer.SignData(canonical, HashAlgorithmName.SHA256);
        pkg.SignatureB64 = Convert.ToBase64String(sig);
        return pkg;
    }

    public static void SavePackageToFile(string path, MtpPluginPackage pkg)
    {
        var dir = Path.GetDirectoryName(path);
        if (!string.IsNullOrWhiteSpace(dir)) Directory.CreateDirectory(dir);
        File.WriteAllText(path, JsonSerializer.Serialize(pkg, PackageJsonOptions), Encoding.UTF8);
    }

    public static MtpVerificationResult VerifyFile(string path, string? officialPublicKeyOverrideB64 = null)
    {
        var officialKey = (officialPublicKeyOverrideB64 ?? EmbeddedOfficialPublicKeyBase64).Trim();
        var officialFp = ComputePublicKeyFingerprint(officialKey);

        if (!File.Exists(path))
        {
            return new MtpVerificationResult
            {
                Status = MtpSignatureStatus.Tampered,
                OfficialFingerprint = officialFp,
                Headline = Loc.T("Plugin file not found", "Файл плагина не найден"),
                Details = path
            };
        }

        try
        {
            var json = File.ReadAllText(path, Encoding.UTF8);
            var pkg = JsonSerializer.Deserialize<MtpPluginPackage>(json);
            if (pkg is null || !string.Equals(pkg.Format, MtpPluginPackage.FormatVersion, StringComparison.Ordinal))
            {
                return new MtpVerificationResult
                {
                    Status = MtpSignatureStatus.Tampered,
                    OfficialFingerprint = officialFp,
                    Headline = Loc.T("Unsupported or damaged .mtp format", "Неподдерживаемый или повреждённый формат .mtp"),
                    Details = path
                };
            }

            return VerifyPackage(pkg, officialKey);
        }
        catch (Exception ex)
        {
            return new MtpVerificationResult
            {
                Status = MtpSignatureStatus.Tampered,
                OfficialFingerprint = officialFp,
                Headline = Loc.T("Failed to parse .mtp package", "Не удалось прочитать пакет .mtp"),
                Details = ex.Message
            };
        }
    }

    public static MtpVerificationResult VerifyPackage(MtpPluginPackage pkg, string? officialPublicKeyOverrideB64 = null)
    {
        var officialKey = (officialPublicKeyOverrideB64 ?? EmbeddedOfficialPublicKeyBase64).Trim();
        var officialFp = ComputePublicKeyFingerprint(officialKey);
        var signerKey = pkg.SignerPublicKeySpkiB64?.Trim() ?? "";
        var signerFp = ComputePublicKeyFingerprint(signerKey);

        if (string.IsNullOrWhiteSpace(pkg.SignatureB64) || string.IsNullOrWhiteSpace(signerKey))
        {
            return new MtpVerificationResult
            {
                Status = MtpSignatureStatus.Unsigned,
                OfficialFingerprint = officialFp,
                SignerFingerprint = signerFp,
                Package = pkg,
                Headline = Loc.T("Unsigned plugin package", "Пакет плагина не подписан"),
                Details = Loc.T(
                    "This .mtp package has no ECDSA digital signature. Installation is blocked for safety.",
                    "У этого .mtp файла отсутствует цифровая подпись ECDSA. Установка заблокирована ради безопасности.")
            };
        }

        bool validSig;
        try
        {
            using var ecdsa = ECDsa.Create();
            ecdsa.ImportSubjectPublicKeyInfo(Convert.FromBase64String(signerKey), out _);
            var canonical = BuildCanonicalSigningBytes(pkg);
            var sig = Convert.FromBase64String(pkg.SignatureB64.Trim());
            validSig = ecdsa.VerifyData(canonical, sig, HashAlgorithmName.SHA256);
        }
        catch
        {
            validSig = false;
        }

        if (!validSig)
        {
            return new MtpVerificationResult
            {
                Status = MtpSignatureStatus.Tampered,
                IsSignatureMathematicallyValid = false,
                IsOfficialAuthor = false,
                IsSafeToInstall = false,
                SignerFingerprint = signerFp,
                OfficialFingerprint = officialFp,
                Package = pkg,
                Headline = Loc.T("Invalid digital signature — file modified or forged", "Недействительная цифровая подпись — файл изменён или подделан"),
                Details = Loc.T(
                    "Signature verification against the public key failed. The plugin contents were altered after signing.",
                    "Сверка подписи с публичным ключом завершилась ошибкой. Содержимое плагина было изменено после подписи.")
            };
        }

        var isOfficial = string.Equals(signerKey, officialKey, StringComparison.Ordinal);
        if (isOfficial)
        {
            return new MtpVerificationResult
            {
                Status = MtpSignatureStatus.OfficialAuthor,
                IsSignatureMathematicallyValid = true,
                IsOfficialAuthor = true,
                IsSafeToInstall = true,
                SignerFingerprint = signerFp,
                OfficialFingerprint = officialFp,
                Package = pkg,
                Headline = Loc.T("Official developer signature verified", "Официальная подпись разработчика подтверждена"),
                Details = Loc.T(
                    $"Verified with embedded public key ({signerFp}). This release came directly from the official author.",
                    $"Подтверждено встроенным публичным ключом ({signerFp}). Это официальное обновление от автора.")
            };
        }

        return new MtpVerificationResult
        {
            Status = MtpSignatureStatus.ThirdPartyValid,
            IsSignatureMathematicallyValid = true,
            IsOfficialAuthor = false,
            IsSafeToInstall = true,
            SignerFingerprint = signerFp,
            OfficialFingerprint = officialFp,
            Package = pkg,
            Headline = Loc.T("Signed by external developer (not official key)", "Подписано сторонним разработчиком (не официальный ключ)"),
            Details = Loc.T(
                $"Cryptographic integrity passed ({signerFp}), but the key differs from the official embedded key ({officialFp}).",
                $"Целостность подтверждена ({signerFp}), однако ключ отличается от официального ключа программы ({officialFp}).")
        };
    }

    public static MtpInstallResult InstallPackage(
        string memoryPath,
        MtpPluginPackage pkg,
        bool allowThirdParty = true,
        string? officialPublicKeyOverrideB64 = null)
    {
        var verification = VerifyPackage(pkg, officialPublicKeyOverrideB64);
        if (!verification.IsSafeToInstall)
        {
            return new MtpInstallResult
            {
                Ok = false,
                Message = verification.Headline,
                Verification = verification
            };
        }

        if (!verification.IsOfficialAuthor && !allowThirdParty)
        {
            return new MtpInstallResult
            {
                Ok = false,
                Message = Loc.T("Third-party plugin blocked by policy.", "Сторонний плагин отклонён пользователем."),
                Verification = verification
            };
        }

        int tweaksAdded = 0, modsAdded = 0, profilesAdded = 0, appsAdded = 0;

        foreach (var tw in pkg.Payload.CustomTweaks)
        {
            if (string.IsNullOrWhiteSpace(tw.Id)) tw.Id = $"mtp.{Slugify(tw.Name)}";
            if (string.IsNullOrWhiteSpace(tw.AuthorName)) tw.AuthorName = pkg.Author;
            var res = CoreBridge.SaveCustomTweak(memoryPath, tw);
            if (!res.Ok)
            {
                return new MtpInstallResult { Ok = false, Message = res.Message, Verification = verification };
            }
            tweaksAdded++;
        }

        foreach (var mod in pkg.Payload.Mods)
        {
            if (string.IsNullOrWhiteSpace(mod.Id)) mod.Id = $"mtp.mod.{Slugify(mod.Name)}";
            if (string.IsNullOrWhiteSpace(mod.AuthorName)) mod.AuthorName = pkg.Author;
            if (string.IsNullOrWhiteSpace(mod.Author)) mod.Author = pkg.Author;
            var res = CoreBridge.SaveMod(memoryPath, mod);
            if (!res.Ok)
            {
                return new MtpInstallResult { Ok = false, Message = res.Message, Verification = verification };
            }
            modsAdded++;
        }

        foreach (var profile in pkg.Payload.CustomProfiles)
        {
            if (string.IsNullOrWhiteSpace(profile.Id)) profile.Id = $"mtp.profile.{Slugify(profile.Name)}";
            var res = CoreBridge.SaveCustomProfile(memoryPath, profile);
            if (!res.Ok)
            {
                return new MtpInstallResult { Ok = false, Message = res.Message, Verification = verification };
            }
            profilesAdded++;
        }

        foreach (var app in pkg.Payload.MiniApps)
        {
            if (string.IsNullOrWhiteSpace(app.Id)) app.Id = $"mtp.app.{Slugify(app.Name)}";
            var res = WorkshopBridge.SaveMiniApp(memoryPath, app);
            if (!res.Ok)
            {
                return new MtpInstallResult { Ok = false, Message = res.Message, Verification = verification };
            }
            appsAdded++;
        }

        foreach (var tweakId in pkg.Payload.EnableTweakIds)
        {
            if (!string.IsNullOrWhiteSpace(tweakId))
                _ = CoreBridge.ApplyTweak(memoryPath, tweakId.Trim(), true);
        }

        return new MtpInstallResult
        {
            Ok = true,
            InstalledTweaks = tweaksAdded,
            InstalledMods = modsAdded,
            InstalledProfiles = profilesAdded,
            InstalledMiniApps = appsAdded,
            Verification = verification,
            Message = Loc.T(
                $"Plugin \"{pkg.Name}\" v{pkg.Version} installed ({tweaksAdded} tweaks, {modsAdded} mods, {profilesAdded} profiles, {appsAdded} apps).",
                $"Плагин «{pkg.Name}» v{pkg.Version} установлен (твиков: {tweaksAdded}, модов: {modsAdded}, профилей: {profilesAdded}, мини-программ: {appsAdded}).")
        };
    }

    public static bool RegisterMtpFileAssociation(string? exePath = null)
    {
        try
        {
            var resolvedExe = string.IsNullOrWhiteSpace(exePath) ? Environment.ProcessPath : exePath;
            if (string.IsNullOrWhiteSpace(resolvedExe) || !File.Exists(resolvedExe))
                return false;

            using (var extKey = Registry.CurrentUser.CreateSubKey($@"Software\Classes\{PluginExtension}"))
            {
                extKey?.SetValue("", PluginProgId, RegistryValueKind.String);
                extKey?.SetValue("Content Type", "application/vnd.mytweakerstudio.plugin+json", RegistryValueKind.String);
                extKey?.SetValue("PerceivedType", "document", RegistryValueKind.String);
            }

            using (var progKey = Registry.CurrentUser.CreateSubKey($@"Software\Classes\{PluginProgId}"))
            {
                progKey?.SetValue("", "MyTweakerStudio Plugin (.mtp)", RegistryValueKind.String);
                progKey?.SetValue("FriendlyTypeName", "MyTweakerStudio Plugin (.mtp)", RegistryValueKind.String);
                using var iconKey = progKey?.CreateSubKey("DefaultIcon");
                iconKey?.SetValue("", $"\"{resolvedExe}\",0", RegistryValueKind.String);
                using var cmdKey = progKey?.CreateSubKey(@"shell\open\command");
                cmdKey?.SetValue("", $"\"{resolvedExe}\" \"%1\"", RegistryValueKind.String);
            }

            SHChangeNotify(0x08000000, 0x0000, IntPtr.Zero, IntPtr.Zero);
            return true;
        }
        catch
        {
            return false;
        }
    }

    public static bool IsMtpFileAssociationRegistered()
    {
        try
        {
            using var cuExt = Registry.CurrentUser.OpenSubKey($@"Software\Classes\{PluginExtension}");
            if (cuExt?.GetValue("") as string == PluginProgId)
            {
                using var cmd = Registry.CurrentUser.OpenSubKey($@"Software\Classes\{PluginProgId}\shell\open\command");
                if (!string.IsNullOrWhiteSpace(cmd?.GetValue("") as string))
                    return true;
            }

            using var lmExt = Registry.ClassesRoot.OpenSubKey(PluginExtension);
            return lmExt?.GetValue("") as string == PluginProgId;
        }
        catch
        {
            return false;
        }
    }

    public static byte[] BuildCanonicalSigningBytes(MtpPluginPackage pkg)
    {
        var canonicalDto = new CanonicalSigningEnvelope(
            pkg.Format,
            pkg.Id,
            pkg.Name,
            pkg.Version,
            pkg.Description,
            pkg.Changelog,
            pkg.Author,
            pkg.CreatedUtc,
            pkg.MinAppVersion,
            pkg.Algorithm,
            pkg.SignerPublicKeySpkiB64,
            pkg.Payload ?? new MtpPluginPayload());

        var json = JsonSerializer.Serialize(canonicalDto, CanonicalJsonOptions);
        return Encoding.UTF8.GetBytes(json);
    }

    private sealed record CanonicalSigningEnvelope(
        [property: JsonPropertyName("format")] string Format,
        [property: JsonPropertyName("id")] string Id,
        [property: JsonPropertyName("name")] string Name,
        [property: JsonPropertyName("version")] string Version,
        [property: JsonPropertyName("description")] string Description,
        [property: JsonPropertyName("changelog")] string Changelog,
        [property: JsonPropertyName("author")] string Author,
        [property: JsonPropertyName("created_utc")] string CreatedUtc,
        [property: JsonPropertyName("min_app_version")] string MinAppVersion,
        [property: JsonPropertyName("algorithm")] string Algorithm,
        [property: JsonPropertyName("signer_public_key_spki_b64")] string SignerPublicKeySpkiB64,
        [property: JsonPropertyName("payload")] MtpPluginPayload Payload);

    private static string Slugify(string value)
    {
        var sb = new StringBuilder(value.Length);
        foreach (var ch in value.Trim().ToLowerInvariant())
        {
            if (char.IsLetterOrDigit(ch)) sb.Append(ch);
            else if (sb.Length > 0 && sb[^1] != '-') sb.Append('-');
        }
        var slug = sb.ToString().Trim('-');
        return string.IsNullOrEmpty(slug) ? "plugin-" + Guid.NewGuid().ToString("N")[..8] : slug;
    }

    private static byte[] DpapiProtect(byte[] plain)
    {
        var inBlob = new DATA_BLOB { cbData = plain.Length, pbData = Marshal.AllocHGlobal(plain.Length) };
        var outBlob = default(DATA_BLOB);
        try
        {
            Marshal.Copy(plain, 0, inBlob.pbData, plain.Length);
            if (!CryptProtectData(ref inBlob, "MyTweakerStudio Author Key", IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, 0, out outBlob))
                throw new Win32Exception(Marshal.GetLastWin32Error());

            var res = new byte[outBlob.cbData];
            Marshal.Copy(outBlob.pbData, res, 0, outBlob.cbData);
            LocalFree(outBlob.pbData);
            return res;
        }
        finally
        {
            Marshal.FreeHGlobal(inBlob.pbData);
        }
    }

    private static byte[] DpapiUnprotect(byte[] cipher)
    {
        var inBlob = new DATA_BLOB { cbData = cipher.Length, pbData = Marshal.AllocHGlobal(cipher.Length) };
        var outBlob = default(DATA_BLOB);
        try
        {
            Marshal.Copy(cipher, 0, inBlob.pbData, cipher.Length);
            if (!CryptUnprotectData(ref inBlob, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, 0, out outBlob))
                throw new Win32Exception(Marshal.GetLastWin32Error());

            var res = new byte[outBlob.cbData];
            Marshal.Copy(outBlob.pbData, res, 0, outBlob.cbData);
            LocalFree(outBlob.pbData);
            return res;
        }
        finally
        {
            Marshal.FreeHGlobal(inBlob.pbData);
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct DATA_BLOB
    {
        public int cbData;
        public IntPtr pbData;
    }

    [DllImport("crypt32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool CryptProtectData(
        ref DATA_BLOB pDataIn,
        string szDataDescr,
        IntPtr pOptionalEntropy,
        IntPtr pvReserved,
        IntPtr pPromptStruct,
        int dwFlags,
        out DATA_BLOB pDataOut);

    [DllImport("crypt32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool CryptUnprotectData(
        ref DATA_BLOB pDataIn,
        IntPtr ppszDataDescr,
        IntPtr pOptionalEntropy,
        IntPtr pvReserved,
        IntPtr pPromptStruct,
        int dwFlags,
        out DATA_BLOB pDataOut);

    [DllImport("kernel32.dll")]
    private static extern IntPtr LocalFree(IntPtr hMem);

    [DllImport("shell32.dll")]
    private static extern void SHChangeNotify(int wEventId, uint uFlags, IntPtr dwItem1, IntPtr dwItem2);
}
