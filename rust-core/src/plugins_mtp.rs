#![allow(non_snake_case, non_camel_case_types)]

use crate::auth::bytes_to_hex_upper;
use crate::memory_file::{
    load_memory, now_unix, save_memory_atomic, CustomProfile, CustomTweak, MiniAppConfig,
    WorkshopMod,
};
use crate::native_mods::is_managed_dll_path;
use crate::notif_styler::{self, NotificationStylerSettings};
use crate::tweaks::find_tweak;
use crate::win32::{notify_shell_change, reg_read_sz, reg_write, wide, DWORD, HKEY_CURRENT_USER, REG_SZ};
use aes_gcm::aead::{Aead, KeyInit, Payload};
use aes_gcm::{Aes256Gcm, Nonce};
use base64::engine::general_purpose::STANDARD as B64;
use base64::Engine;
use hmac::Hmac;
use p256::ecdsa::signature::{Signer, Verifier};
use p256::ecdsa::{Signature, SigningKey, VerifyingKey};
use p256::pkcs8::{DecodePrivateKey, DecodePublicKey, EncodePrivateKey, EncodePublicKey};
use pbkdf2::pbkdf2;
use serde::{Deserialize, Serialize};
use sha2::{Digest, Sha256};
use std::collections::HashSet;
use std::ffi::c_void;
use std::fs;
use std::path::{Path, PathBuf};
use std::ptr;
use zeroize::Zeroize;

pub const PLUGIN_EXTENSION: &str = ".mtp";
pub const PLUGIN_PROG_ID: &str = "MyTweakerStudio.Plugin";
pub const FORMAT_VERSION: &str = "mytweaker-plugin-v1";
pub const DEFAULT_ALGORITHM: &str = "ECDSA-P256-SHA256";
pub const CURRENT_APP_VERSION: &str = env!("CARGO_PKG_VERSION");

pub const EMBEDDED_OFFICIAL_PUBLIC_KEY_B64: &str =
    "MFkwEwYHKoZIzj0CAQYIKoZIzj0DAQcDQgAEs+jSwlcBOtSIpQikOslSYTmhCMsFWJUvuNz7nsXTZEClrW1JNpxGmX06CtONe2J2zuFNSRIP/tzgvOT3bnGHHQ==";

const PBKDF2_ITERS: u32 = 120_000;

#[repr(C)]
struct DATA_BLOB {
    cbData: DWORD,
    pbData: *mut u8,
}

#[link(name = "Crypt32")]
unsafe extern "system" {
    fn CryptProtectData(
        pDataIn: *mut DATA_BLOB,
        szDataDescr: *const u16,
        pOptionalEntropy: *mut DATA_BLOB,
        pvReserved: *mut c_void,
        pPromptStruct: *mut c_void,
        dwFlags: DWORD,
        pDataOut: *mut DATA_BLOB,
    ) -> i32;
    fn CryptUnprotectData(
        pDataIn: *mut DATA_BLOB,
        ppszDataDescr: *mut *mut u16,
        pOptionalEntropy: *mut DATA_BLOB,
        pvReserved: *mut c_void,
        pPromptStruct: *mut c_void,
        dwFlags: DWORD,
        pDataOut: *mut DATA_BLOB,
    ) -> i32;
}

#[link(name = "Kernel32")]
unsafe extern "system" {
    fn LocalFree(hMem: *mut c_void) -> *mut c_void;
}

#[derive(Debug, Clone, Serialize, Deserialize, Default)]
#[serde(default)]
pub struct MtpPluginPayload {
    pub custom_tweaks: Vec<CustomTweak>,
    pub mods: Vec<WorkshopMod>,
    pub custom_profiles: Vec<CustomProfile>,
    pub mini_apps: Vec<MiniAppConfig>,
    pub enable_tweak_ids: Vec<String>,
    pub enable_autostart: bool,
    pub notification_styler: Option<NotificationStylerSettings>,
}

#[derive(Debug, Clone, Serialize, Deserialize)]
#[serde(default)]
pub struct MtpPluginPackage {
    pub format: String,
    pub id: String,
    pub name: String,
    pub version: String,
    pub description: String,
    pub changelog: String,
    pub author: String,
    pub created_utc: String,
    pub min_app_version: String,
    pub payload: MtpPluginPayload,
    pub algorithm: String,
    pub signer_public_key_spki_b64: String,
    pub key_fingerprint: String,
    pub signature_b64: String,
}

impl Default for MtpPluginPackage {
    fn default() -> Self {
        Self {
            format: FORMAT_VERSION.to_string(),
            id: String::new(),
            name: String::new(),
            version: "1.0.0".to_string(),
            description: String::new(),
            changelog: String::new(),
            author: String::new(),
            created_utc: String::new(),
            min_app_version: CURRENT_APP_VERSION.to_string(),
            payload: MtpPluginPayload::default(),
            algorithm: DEFAULT_ALGORITHM.to_string(),
            signer_public_key_spki_b64: String::new(),
            key_fingerprint: String::new(),
            signature_b64: String::new(),
        }
    }
}

#[derive(Serialize)]
struct CanonicalSigningEnvelope<'a> {
    format: &'a str,
    id: &'a str,
    name: &'a str,
    version: &'a str,
    description: &'a str,
    changelog: &'a str,
    author: &'a str,
    created_utc: &'a str,
    min_app_version: &'a str,
    algorithm: &'a str,
    signer_public_key_spki_b64: &'a str,
    payload: &'a MtpPluginPayload,
}

#[derive(Debug, Clone, Copy, PartialEq, Eq, Serialize, Deserialize)]
pub enum MtpSignatureStatus {
    OfficialAuthor,
    ThirdPartyValid,
    Tampered,
    Unsigned,
    UpdateRequired,
}

#[derive(Debug, Clone, Serialize, Deserialize)]
pub struct MtpVerificationResult {
    pub status: MtpSignatureStatus,
    pub is_signature_mathematically_valid: bool,
    pub is_official_author: bool,
    pub is_safe_to_install: bool,
    pub signer_fingerprint: String,
    pub official_fingerprint: String,
    pub headline: String,
    pub details: String,
    pub package: Option<MtpPluginPackage>,
}

#[derive(Debug, Clone, Serialize, Deserialize)]
pub struct MtpInstallResult {
    pub ok: bool,
    pub data_installed: bool,
    pub message: String,
    pub installed_tweaks: usize,
    pub installed_mods: usize,
    pub installed_profiles: usize,
    pub installed_mini_apps: usize,
    pub verification: Option<MtpVerificationResult>,
}

#[derive(Debug, Clone, Serialize, Deserialize)]
pub struct MtpKeyBackupFile {
    pub format: String,
    pub salt_b64: String,
    pub nonce_b64: String,
    pub tag_b64: String,
    pub cipher_b64: String,
    pub public_key_spki_b64: String,
    pub fingerprint: String,
}

#[derive(Debug, Clone, Serialize, Deserialize)]
pub struct MtpKeyPairResult {
    pub ok: bool,
    pub message: String,
    pub public_key_spki_b64: String,
    pub fingerprint: String,
}

#[derive(Debug, Clone, Serialize, Deserialize)]
pub struct MtpSecurityAuditReport {
    pub overall_badge: String,
    pub risk_level: String,
    pub signature_summary: String,
    pub registry_summary: String,
    pub script_summary: String,
    pub native_summary: String,
    pub checklist_items: Vec<String>,
    pub warnings: Vec<String>,
    pub is_recommended_safe: bool,
}

#[derive(Debug, Clone, Serialize, Deserialize)]
pub struct MtpKeyStatus {
    pub has_local_key: bool,
    pub local_public_key_b64: String,
    pub local_fingerprint: String,
    pub official_fingerprint: String,
    pub matches_official: bool,
}

pub fn default_key_dir() -> PathBuf {
    let local = std::env::var_os("LOCALAPPDATA")
        .map(PathBuf::from)
        .unwrap_or_else(|| PathBuf::from("."));
    local.join("MyTweakerStudio").join("author_keys")
}

fn resolve_key_dir(key_dir: Option<&str>) -> PathBuf {
    match key_dir {
        Some(d) if !d.trim().is_empty() => PathBuf::from(d.trim()),
        _ => default_key_dir(),
    }
}

pub fn private_key_path(key_dir: Option<&str>) -> PathBuf {
    resolve_key_dir(key_dir).join("author_private.dpapi")
}

pub fn public_key_path(key_dir: Option<&str>) -> PathBuf {
    resolve_key_dir(key_dir).join("author_public.spki")
}

pub fn compute_public_key_fingerprint(spki_b64: &str) -> String {
    let trimmed = spki_b64.trim();
    if trimmed.is_empty() {
        return String::new();
    }
    let Ok(bytes) = B64.decode(trimmed) else {
        return String::new();
    };
    let digest = Sha256::digest(&bytes);
    bytes_to_hex_upper(&digest)[..16].to_string()
}

pub fn get_key_status(key_dir: Option<&str>, official_override: Option<&str>) -> MtpKeyStatus {
    let official = official_override
        .map(str::trim)
        .filter(|s| !s.is_empty())
        .unwrap_or(EMBEDDED_OFFICIAL_PUBLIC_KEY_B64);
    let priv_p = private_key_path(key_dir);
    let pub_p = public_key_path(key_dir);
    let has_local = priv_p.is_file() && pub_p.is_file();
    let local_pub = fs::read_to_string(&pub_p)
        .map(|s| s.trim().to_string())
        .unwrap_or_default();
    let local_fp = compute_public_key_fingerprint(&local_pub);
    let official_fp = compute_public_key_fingerprint(official);
    let matches = !local_pub.is_empty() && local_pub == official;

    MtpKeyStatus {
        has_local_key: has_local,
        local_public_key_b64: local_pub,
        local_fingerprint: local_fp,
        official_fingerprint: official_fp,
        matches_official: matches,
    }
}

fn dpapi_protect(plain: &[u8]) -> Result<Vec<u8>, String> {
    let mut input_copy = plain.to_vec();
    let mut in_blob = DATA_BLOB {
        cbData: input_copy.len() as DWORD,
        pbData: input_copy.as_mut_ptr(),
    };
    let mut out_blob = DATA_BLOB {
        cbData: 0,
        pbData: ptr::null_mut(),
    };
    let descr = wide("MyTweakerStudio Author Key");
    let ok = unsafe {
        CryptProtectData(
            &mut in_blob,
            descr.as_ptr(),
            ptr::null_mut(),
            ptr::null_mut(),
            ptr::null_mut(),
            0,
            &mut out_blob,
        )
    };
    input_copy.zeroize();
    if ok == 0 || out_blob.pbData.is_null() {
        return Err("DPAPI CryptProtectData failed.".to_string());
    }
    let slice = unsafe { std::slice::from_raw_parts(out_blob.pbData, out_blob.cbData as usize) };
    let res = slice.to_vec();
    unsafe {
        LocalFree(out_blob.pbData as *mut c_void);
    }
    Ok(res)
}

fn dpapi_unprotect(cipher: &[u8]) -> Result<Vec<u8>, String> {
    let mut input_copy = cipher.to_vec();
    let mut in_blob = DATA_BLOB {
        cbData: input_copy.len() as DWORD,
        pbData: input_copy.as_mut_ptr(),
    };
    let mut out_blob = DATA_BLOB {
        cbData: 0,
        pbData: ptr::null_mut(),
    };
    let ok = unsafe {
        CryptUnprotectData(
            &mut in_blob,
            ptr::null_mut(),
            ptr::null_mut(),
            ptr::null_mut(),
            ptr::null_mut(),
            0,
            &mut out_blob,
        )
    };
    if ok == 0 || out_blob.pbData.is_null() {
        return Err("DPAPI CryptUnprotectData failed.".to_string());
    }
    let slice = unsafe { std::slice::from_raw_parts(out_blob.pbData, out_blob.cbData as usize) };
    let res = slice.to_vec();
    unsafe {
        ptr::write_bytes(out_blob.pbData, 0, out_blob.cbData as usize);
        LocalFree(out_blob.pbData as *mut c_void);
    }
    Ok(res)
}

pub fn generate_developer_key_pair(key_dir: Option<&str>, overwrite: bool) -> MtpKeyPairResult {
    let dir = resolve_key_dir(key_dir);
    if let Err(e) = fs::create_dir_all(&dir) {
        return MtpKeyPairResult {
            ok: false,
            message: format!("Failed to create key directory: {e}"),
            public_key_spki_b64: String::new(),
            fingerprint: String::new(),
        };
    }

    let priv_p = dir.join("author_private.dpapi");
    let pub_p = dir.join("author_public.spki");
    if !overwrite && priv_p.is_file() && pub_p.is_file() {
        if let Ok(existing) = fs::read_to_string(&pub_p) {
            let trimmed = existing.trim().to_string();
            let fp = compute_public_key_fingerprint(&trimmed);
            return MtpKeyPairResult {
                ok: true,
                message: "Loaded existing author key pair.".to_string(),
                public_key_spki_b64: trimmed,
                fingerprint: fp,
            };
        }
    }

    let mut secret_bytes = [0u8; 32];
    if let Err(e) = getrandom::getrandom(&mut secret_bytes) {
        return MtpKeyPairResult {
            ok: false,
            message: format!("RNG failure: {e}"),
            public_key_spki_b64: String::new(),
            fingerprint: String::new(),
        };
    }
    let signing_key = match SigningKey::from_bytes((&secret_bytes).into()) {
        Ok(k) => k,
        Err(e) => {
            secret_bytes.zeroize();
            return MtpKeyPairResult {
                ok: false,
                message: format!("Invalid P-256 key generated: {e}"),
                public_key_spki_b64: String::new(),
                fingerprint: String::new(),
            };
        }
    };
    secret_bytes.zeroize();

    let pkcs8_doc = match signing_key.to_pkcs8_der() {
        Ok(d) => d,
        Err(e) => {
            return MtpKeyPairResult {
                ok: false,
                message: format!("PKCS#8 export failed: {e}"),
                public_key_spki_b64: String::new(),
                fingerprint: String::new(),
            };
        }
    };
    let spki_doc = match signing_key.verifying_key().to_public_key_der() {
        Ok(d) => d,
        Err(e) => {
            return MtpKeyPairResult {
                ok: false,
                message: format!("SPKI export failed: {e}"),
                public_key_spki_b64: String::new(),
                fingerprint: String::new(),
            };
        }
    };

    let protected = match dpapi_protect(pkcs8_doc.as_bytes()) {
        Ok(p) => p,
        Err(e) => {
            return MtpKeyPairResult {
                ok: false,
                message: e,
                public_key_spki_b64: String::new(),
                fingerprint: String::new(),
            };
        }
    };
    if let Err(e) = fs::write(&priv_p, &protected) {
        return MtpKeyPairResult {
            ok: false,
            message: format!("Failed to write private key: {e}"),
            public_key_spki_b64: String::new(),
            fingerprint: String::new(),
        };
    }
    let pub_b64 = B64.encode(spki_doc.as_bytes());
    if let Err(e) = fs::write(&pub_p, &pub_b64) {
        return MtpKeyPairResult {
            ok: false,
            message: format!("Failed to write public key: {e}"),
            public_key_spki_b64: String::new(),
            fingerprint: String::new(),
        };
    }
    let fp = compute_public_key_fingerprint(&pub_b64);
    MtpKeyPairResult {
        ok: true,
        message: "Developer ECDSA P-256 key pair created.".to_string(),
        public_key_spki_b64: pub_b64,
        fingerprint: fp,
    }
}

fn load_local_signing_key(key_dir: Option<&str>) -> Result<SigningKey, String> {
    let priv_p = private_key_path(key_dir);
    if !priv_p.is_file() {
        return Err(format!(
            "Local DPAPI-protected private key not found: {}",
            priv_p.display()
        ));
    }
    let protected = fs::read(&priv_p).map_err(|e| format!("Failed to read key: {e}"))?;
    let mut pkcs8 = dpapi_unprotect(&protected)?;
    let key = SigningKey::from_pkcs8_der(&pkcs8)
        .map_err(|e| format!("Invalid PKCS#8 private key: {e}"));
    pkcs8.zeroize();
    key
}

pub fn export_encrypted_key_backup(
    output_mtkey_path: &str,
    password: &str,
    key_dir: Option<&str>,
) -> Result<String, String> {
    if password.len() < 6 {
        return Err("Passphrase must be at least 6 characters.".to_string());
    }
    let signing_key = load_local_signing_key(key_dir)?;
    let pkcs8_doc = signing_key
        .to_pkcs8_der()
        .map_err(|e| format!("PKCS#8 export failed: {e}"))?;
    let spki_doc = signing_key
        .verifying_key()
        .to_public_key_der()
        .map_err(|e| format!("SPKI export failed: {e}"))?;

    let mut salt = [0u8; 16];
    let mut nonce_bytes = [0u8; 12];
    getrandom::getrandom(&mut salt).map_err(|e| e.to_string())?;
    getrandom::getrandom(&mut nonce_bytes).map_err(|e| e.to_string())?;

    let mut key_bytes = [0u8; 32];
    pbkdf2::<Hmac<Sha256>>(password.as_bytes(), &salt, PBKDF2_ITERS, &mut key_bytes)
        .map_err(|e| format!("PBKDF2 error: {e}"))?;

    let cipher = Aes256Gcm::new((&key_bytes).into());
    key_bytes.zeroize();

    let combined = cipher
        .encrypt(
            &Nonce::from(nonce_bytes),
            Payload {
                msg: pkcs8_doc.as_bytes(),
                aad: &[],
            },
        )
        .map_err(|_| "AES-256-GCM encryption failed.".to_string())?;

    let (ct, tag) = combined.split_at(combined.len().saturating_sub(16));
    let spki_b64 = B64.encode(spki_doc.as_bytes());
    let fp = compute_public_key_fingerprint(&spki_b64);

    let backup = MtpKeyBackupFile {
        format: "mytweaker-author-key-v1".to_string(),
        salt_b64: B64.encode(salt),
        nonce_b64: B64.encode(nonce_bytes),
        tag_b64: B64.encode(tag),
        cipher_b64: B64.encode(ct),
        public_key_spki_b64: spki_b64,
        fingerprint: fp.clone(),
    };

    let out_p = Path::new(output_mtkey_path);
    if let Some(parent) = out_p.parent().filter(|p| !p.as_os_str().is_empty()) {
        fs::create_dir_all(parent).map_err(|e| e.to_string())?;
    }
    let json = serde_json::to_string_pretty(&backup).map_err(|e| e.to_string())?;
    fs::write(out_p, json).map_err(|e| e.to_string())?;
    Ok(fp)
}

pub fn import_encrypted_key_backup(
    mtkey_path: &str,
    password: &str,
    key_dir: Option<&str>,
) -> Result<String, String> {
    let raw = fs::read_to_string(mtkey_path).map_err(|e| format!("Cannot read backup: {e}"))?;
    let backup: MtpKeyBackupFile =
        serde_json::from_str(raw.trim_start_matches('\u{feff}')).map_err(|e| format!("Invalid backup file: {e}"))?;

    let salt = B64.decode(backup.salt_b64.trim()).map_err(|e| e.to_string())?;
    let nonce_bytes = B64.decode(backup.nonce_b64.trim()).map_err(|e| e.to_string())?;
    let tag = B64.decode(backup.tag_b64.trim()).map_err(|e| e.to_string())?;
    let ct = B64.decode(backup.cipher_b64.trim()).map_err(|e| e.to_string())?;
    if nonce_bytes.len() != 12 || tag.len() != 16 {
        return Err("Invalid nonce or authentication tag length.".to_string());
    }

    let mut key_bytes = [0u8; 32];
    pbkdf2::<Hmac<Sha256>>(password.as_bytes(), &salt, PBKDF2_ITERS, &mut key_bytes)
        .map_err(|e| format!("PBKDF2 error: {e}"))?;
    let cipher = Aes256Gcm::new((&key_bytes).into());
    key_bytes.zeroize();

    let mut combined = Vec::with_capacity(ct.len() + tag.len());
    combined.extend_from_slice(&ct);
    combined.extend_from_slice(&tag);

    let mut nonce_arr = [0u8; 12];
    nonce_arr.copy_from_slice(&nonce_bytes);
    let mut pkcs8 = cipher
        .decrypt(
            &Nonce::from(nonce_arr),
            Payload {
                msg: &combined,
                aad: &[],
            },
        )
        .map_err(|_| "Wrong passphrase or corrupted backup file.".to_string())?;

    let signing_key = SigningKey::from_pkcs8_der(&pkcs8)
        .map_err(|e| format!("Invalid decrypted private key: {e}"));
    let signing_key = match signing_key {
        Ok(k) => k,
        Err(e) => {
            pkcs8.zeroize();
            return Err(e);
        }
    };
    let spki_doc = signing_key
        .verifying_key()
        .to_public_key_der()
        .map_err(|e| {
            pkcs8.zeroize();
            e.to_string()
        })?;
    let spki_b64 = B64.encode(spki_doc.as_bytes());
    let protected = dpapi_protect(&pkcs8);
    pkcs8.zeroize();
    let protected = protected?;

    let dir = resolve_key_dir(key_dir);
    fs::create_dir_all(&dir).map_err(|e| e.to_string())?;
    fs::write(dir.join("author_private.dpapi"), protected).map_err(|e| e.to_string())?;
    fs::write(dir.join("author_public.spki"), &spki_b64).map_err(|e| e.to_string())?;
    Ok(compute_public_key_fingerprint(&spki_b64))
}

pub fn build_canonical_signing_bytes(pkg: &MtpPluginPackage) -> Result<Vec<u8>, String> {
    let env = CanonicalSigningEnvelope {
        format: &pkg.format,
        id: &pkg.id,
        name: &pkg.name,
        version: &pkg.version,
        description: &pkg.description,
        changelog: &pkg.changelog,
        author: &pkg.author,
        created_utc: &pkg.created_utc,
        min_app_version: &pkg.min_app_version,
        algorithm: &pkg.algorithm,
        signer_public_key_spki_b64: &pkg.signer_public_key_spki_b64,
        payload: &pkg.payload,
    };
    serde_json::to_vec(&env).map_err(|e| format!("Canonical serialization failed: {e}"))
}

pub fn create_signed_package(
    name: &str,
    version: &str,
    author: &str,
    description: &str,
    payload: MtpPluginPayload,
    changelog: &str,
    id: Option<&str>,
    key_dir: Option<&str>,
    min_app_version: Option<&str>,
) -> Result<MtpPluginPackage, String> {
    if name.trim().is_empty() {
        return Err("Plugin name is required.".to_string());
    }
    let signing_key = load_local_signing_key(key_dir)?;
    let spki_doc = signing_key
        .verifying_key()
        .to_public_key_der()
        .map_err(|e| e.to_string())?;
    let spki_b64 = B64.encode(spki_doc.as_bytes());
    let fp = compute_public_key_fingerprint(&spki_b64);

    let pkg_id = id
        .map(str::trim)
        .filter(|s| !s.is_empty())
        .map(str::to_string)
        .unwrap_or_else(|| slugify(name));
    let pkg_ver = if version.trim().is_empty() {
        "1.0.0"
    } else {
        version.trim()
    };
    let pkg_author = if author.trim().is_empty() {
        "MyTweakerStudio Author"
    } else {
        author.trim()
    };
    let min_ver = min_app_version
        .map(str::trim)
        .filter(|s| !s.is_empty())
        .unwrap_or(CURRENT_APP_VERSION);

    let created = format!("{}Z", now_unix());
    let mut pkg = MtpPluginPackage {
        format: FORMAT_VERSION.to_string(),
        id: pkg_id,
        name: name.trim().to_string(),
        version: pkg_ver.to_string(),
        description: description.trim().to_string(),
        changelog: changelog.trim().to_string(),
        author: pkg_author.to_string(),
        created_utc: created,
        min_app_version: min_ver.to_string(),
        payload,
        algorithm: DEFAULT_ALGORITHM.to_string(),
        signer_public_key_spki_b64: spki_b64,
        key_fingerprint: fp,
        signature_b64: String::new(),
    };

    let canonical = build_canonical_signing_bytes(&pkg)?;
    let sig: Signature = signing_key.sign(&canonical);
    pkg.signature_b64 = B64.encode(sig.to_bytes());
    Ok(pkg)
}

fn loc(en: bool, en_text: &str, ru_text: &str) -> String {
    if en {
        en_text.to_string()
    } else {
        ru_text.to_string()
    }
}

pub fn verify_file(
    path: &str,
    official_override: Option<&str>,
    lang: &str,
) -> MtpVerificationResult {
    let en = lang.eq_ignore_ascii_case("en");
    let official_key = official_override
        .map(str::trim)
        .filter(|s| !s.is_empty())
        .unwrap_or(EMBEDDED_OFFICIAL_PUBLIC_KEY_B64);
    let official_fp = compute_public_key_fingerprint(official_key);

    if !Path::new(path).is_file() {
        return MtpVerificationResult {
            status: MtpSignatureStatus::Tampered,
            is_signature_mathematically_valid: false,
            is_official_author: false,
            is_safe_to_install: false,
            signer_fingerprint: String::new(),
            official_fingerprint: official_fp,
            headline: loc(en, "Plugin file not found", "Файл плагина не найден"),
            details: path.to_string(),
            package: None,
        };
    }

    let json = match fs::read_to_string(path) {
        Ok(s) => s,
        Err(e) => {
            return MtpVerificationResult {
                status: MtpSignatureStatus::Tampered,
                is_signature_mathematically_valid: false,
                is_official_author: false,
                is_safe_to_install: false,
                signer_fingerprint: String::new(),
                official_fingerprint: official_fp,
                headline: loc(en, "Failed to parse .mtp package", "Не удалось прочитать пакет .mtp"),
                details: e.to_string(),
                package: None,
            };
        }
    };

    let pkg: MtpPluginPackage = match serde_json::from_str(json.trim_start_matches('\u{feff}')) {
        Ok(p) => p,
        Err(e) => {
            return MtpVerificationResult {
                status: MtpSignatureStatus::Tampered,
                is_signature_mathematically_valid: false,
                is_official_author: false,
                is_safe_to_install: false,
                signer_fingerprint: String::new(),
                official_fingerprint: official_fp,
                headline: loc(en, "Failed to parse .mtp package", "Не удалось прочитать пакет .mtp"),
                details: e.to_string(),
                package: None,
            };
        }
    };

    verify_package(&pkg, Some(official_key), lang)
}

pub fn verify_package(
    pkg: &MtpPluginPackage,
    official_override: Option<&str>,
    lang: &str,
) -> MtpVerificationResult {
    let en = lang.eq_ignore_ascii_case("en");
    let official_key = official_override
        .map(str::trim)
        .filter(|s| !s.is_empty())
        .unwrap_or(EMBEDDED_OFFICIAL_PUBLIC_KEY_B64);
    let official_fp = compute_public_key_fingerprint(official_key);

    if pkg.format != FORMAT_VERSION || pkg.algorithm != DEFAULT_ALGORITHM {
        return MtpVerificationResult {
            status: MtpSignatureStatus::Tampered,
            is_signature_mathematically_valid: false,
            is_official_author: false,
            is_safe_to_install: false,
            signer_fingerprint: String::new(),
            official_fingerprint: official_fp,
            headline: loc(
                en,
                "Invalid plugin format or algorithm.",
                "Недопустимый формат или алгоритм плагина.",
            ),
            details: String::new(),
            package: Some(pkg.clone()),
        };
    }

    let signer_key = pkg.signer_public_key_spki_b64.trim();
    let signer_fp = compute_public_key_fingerprint(signer_key);
    if pkg.signature_b64.trim().is_empty() || signer_key.is_empty() {
        return MtpVerificationResult {
            status: MtpSignatureStatus::Unsigned,
            is_signature_mathematically_valid: false,
            is_official_author: false,
            is_safe_to_install: false,
            signer_fingerprint: signer_fp,
            official_fingerprint: official_fp,
            headline: loc(en, "Unsigned plugin package", "Пакет плагина не подписан"),
            details: loc(
                en,
                "This .mtp package has no ECDSA digital signature. Installation is blocked for safety.",
                "У этого .mtp файла отсутствует цифровая подпись ECDSA. Установка заблокирована ради безопасности.",
            ),
            package: Some(pkg.clone()),
        };
    }

    let valid_sig = (|| -> Result<bool, ()> {
        let key_bytes = B64.decode(signer_key).map_err(|_| ())?;
        let vk = VerifyingKey::from_public_key_der(&key_bytes).map_err(|_| ())?;
        let sig_bytes = B64.decode(pkg.signature_b64.trim()).map_err(|_| ())?;
        let sig = Signature::from_slice(&sig_bytes).map_err(|_| ())?;
        let canonical = build_canonical_signing_bytes(pkg).map_err(|_| ())?;
        Ok(vk.verify(&canonical, &sig).is_ok())
    })()
    .unwrap_or(false);

    if !valid_sig {
        return MtpVerificationResult {
            status: MtpSignatureStatus::Tampered,
            is_signature_mathematically_valid: false,
            is_official_author: false,
            is_safe_to_install: false,
            signer_fingerprint: signer_fp,
            official_fingerprint: official_fp,
            headline: loc(
                en,
                "Invalid digital signature — file modified or forged",
                "Недействительная цифровая подпись — файл изменён или подделан",
            ),
            details: loc(
                en,
                "Signature verification against the public key failed. The plugin contents were altered after signing.",
                "Сверка подписи с публичным ключом завершилась ошибкой. Содержимое плагина было изменено после подписи.",
            ),
            package: Some(pkg.clone()),
        };
    }

    if let Some(err) = validate_install_payload(pkg) {
        return MtpVerificationResult {
            status: MtpSignatureStatus::Tampered,
            is_signature_mathematically_valid: true,
            is_official_author: false,
            is_safe_to_install: false,
            signer_fingerprint: signer_fp,
            official_fingerprint: official_fp,
            headline: err,
            details: String::new(),
            package: Some(pkg.clone()),
        };
    }
    if parse_semver(&pkg.version).is_none() || parse_semver(&pkg.min_app_version).is_none() {
        return MtpVerificationResult {
            status: MtpSignatureStatus::Tampered,
            is_signature_mathematically_valid: true,
            is_official_author: false,
            is_safe_to_install: false,
            signer_fingerprint: signer_fp,
            official_fingerprint: official_fp,
            headline: loc(en, "Invalid plugin version.", "Недопустимая версия плагина."),
            details: String::new(),
            package: Some(pkg.clone()),
        };
    }

    let is_official = signer_key == official_key;
    if compare_semver(&pkg.min_app_version, CURRENT_APP_VERSION).unwrap_or(0) > 0 {
        return MtpVerificationResult {
            status: MtpSignatureStatus::UpdateRequired,
            is_signature_mathematically_valid: true,
            is_official_author: is_official,
            is_safe_to_install: false,
            signer_fingerprint: signer_fp,
            official_fingerprint: official_fp,
            headline: loc(
                en,
                &format!("Update required: MyTweakerStudio {}+", pkg.min_app_version),
                &format!("Требуется обновление MyTweakerStudio до версии {}+", pkg.min_app_version),
            ),
            details: loc(
                en,
                &format!("You are running {CURRENT_APP_VERSION}, while this plugin requires {}+.", pkg.min_app_version),
                &format!("У вас установлена версия {CURRENT_APP_VERSION}, а плагин требует {}+.", pkg.min_app_version),
            ),
            package: Some(pkg.clone()),
        };
    }

    if is_official {
        MtpVerificationResult {
            status: MtpSignatureStatus::OfficialAuthor,
            is_signature_mathematically_valid: true,
            is_official_author: true,
            is_safe_to_install: true,
            signer_fingerprint: signer_fp.clone(),
            official_fingerprint: official_fp,
            headline: loc(
                en,
                "Official developer signature verified",
                "Официальная подпись разработчика подтверждена",
            ),
            details: loc(
                en,
                &format!("Verified with embedded public key ({signer_fp})."),
                &format!("Подтверждено встроенным публичным ключом ({signer_fp})."),
            ),
            package: Some(pkg.clone()),
        }
    } else {
        MtpVerificationResult {
            status: MtpSignatureStatus::ThirdPartyValid,
            is_signature_mathematically_valid: true,
            is_official_author: false,
            is_safe_to_install: true,
            signer_fingerprint: signer_fp.clone(),
            official_fingerprint: official_fp.clone(),
            headline: loc(
                en,
                "Signed by external developer (not official key)",
                "Подписано сторонним разработчиком (не официальный ключ)",
            ),
            details: loc(
                en,
                &format!("Integrity passed ({signer_fp}), differs from official key ({official_fp})."),
                &format!("Целостность подтверждена ({signer_fp}), ключ отличается от официального ({official_fp})."),
            ),
            package: Some(pkg.clone()),
        }
    }
}

pub fn requests_system_changes(pkg: &MtpPluginPackage) -> bool {
    !pkg.payload.enable_tweak_ids.is_empty()
        || pkg.payload.enable_autostart
        || pkg.payload.notification_styler.is_some()
}

pub fn validate_install_payload(pkg: &MtpPluginPackage) -> Option<String> {
    let mut ids: HashSet<String> = HashSet::new();
    let mut check = |id: &str, name: &str, prefix: &str| -> bool {
        let resolved = if id.trim().is_empty() {
            if !name.chars().any(|c| c.is_alphanumeric()) {
                return false;
            }
            format!("{prefix}{}", slugify(name))
        } else {
            id.trim().to_string()
        };
        is_safe_identifier(&resolved) && ids.insert(resolved.to_ascii_lowercase())
    };

    for t in &pkg.payload.custom_tweaks {
        if !check(&t.id, &t.name, "mtp.") {
            return Some("Invalid or duplicate tweak in plugin.".to_string());
        }
    }
    for m in &pkg.payload.mods {
        if !check(&m.id, &m.name, "mtp.mod.") {
            return Some("Invalid or duplicate mod in plugin.".to_string());
        }
        if !m.dll_path.trim().is_empty()
            && m.id != notif_styler::MOD_ID
            && !is_managed_dll_path(&m.dll_path)
        {
            return Some("Invalid mod DLL path in plugin.".to_string());
        }
    }
    for p in &pkg.payload.custom_profiles {
        if !check(&p.id, &p.name, "mtp.profile.")
            || p.tweak_ids.iter().any(|id| !is_safe_identifier(id))
        {
            return Some("Invalid or duplicate profile in plugin.".to_string());
        }
    }
    for a in &pkg.payload.mini_apps {
        if !check(&a.id, &a.name, "mtp.app.") {
            return Some("Invalid or duplicate mini-app in plugin.".to_string());
        }
    }
    if pkg
        .payload
        .enable_tweak_ids
        .iter()
        .any(|id| !is_safe_identifier(id))
    {
        return Some("Invalid auto-enable tweak identifier.".to_string());
    }
    None
}

pub fn audit_package_security(
    pkg: &MtpPluginPackage,
    existing_verify: Option<MtpVerificationResult>,
    official_override: Option<&str>,
    lang: &str,
) -> MtpSecurityAuditReport {
    let en = lang.eq_ignore_ascii_case("en");
    let verify = existing_verify.unwrap_or_else(|| verify_package(pkg, official_override, lang));
    let mut checklist = Vec::new();
    let mut warnings = Vec::new();

    match verify.status {
        MtpSignatureStatus::OfficialAuthor => checklist.push(loc(
            en,
            "✓ Cryptographic signature verified (Official Seiiertags key)",
            "✓ Цифровая подпись проверена (Официальный ключ Seiiertags)",
        )),
        MtpSignatureStatus::ThirdPartyValid => {
            checklist.push(loc(
                en,
                "⚠ Valid third-party ECDSA signature (not official key)",
                "⚠ Подписано сторонним разработчиком (ключ отличается от официального)",
            ));
            warnings.push(loc(
                en,
                "Third-party signer key: inspect tweaks/scripts before applying.",
                "Сторонний ключ подписи: проверьте содержимое перед запуском.",
            ));
        }
        MtpSignatureStatus::UpdateRequired => {
            checklist.push(loc(
                en,
                &format!("⛔ Requires MyTweakerStudio {}+", pkg.min_app_version),
                &format!("⛔ Требуется обновление MyTweakerStudio до {}+", pkg.min_app_version),
            ));
            warnings.push(verify.details.clone());
        }
        _ => {
            checklist.push(loc(
                en,
                "⛔ Signature missing or tampered — execution blocked",
                "⛔ Подпись отсутствует или файл изменён — запуск заблокирован",
            ));
            warnings.push(verify.details.clone());
        }
    }

    let danger_tokens = [
        "invoke-expression",
        "iex ",
        "encodedcommand",
        "-enc ",
        "downloadstring",
        "invoke-webrequest",
        "iwr ",
        "curl ",
        "certutil",
        "format-volume",
        "bcdedit",
        "vssadmin delete",
    ];

    let mut has_hklm = pkg
        .payload
        .custom_tweaks
        .iter()
        .any(|tw| tw.ops.iter().any(|o| o.hive.eq_ignore_ascii_case("HKLM")));
    let mut has_scripts = false;
    let mut has_suspicious_script = false;
    let mut has_native_dll = false;

    for m in &pkg.payload.mods {
        if m.ops.iter().any(|o| o.hive.eq_ignore_ascii_case("HKLM")) {
            has_hklm = true;
        }
        if !m.script_on.trim().is_empty() || !m.script_off.trim().is_empty() {
            has_scripts = true;
            let joined = format!("{}\n{}", m.script_on, m.script_off).to_ascii_lowercase();
            if danger_tokens.iter().any(|tok| joined.contains(tok)) {
                has_suspicious_script = true;
            }
        }
        if m.kind == "native_cpp" || m.kind == "native_dll" || !m.dll_path.trim().is_empty() {
            has_native_dll = true;
        }
    }

    if has_hklm {
        checklist.push(loc(
            en,
            "⚠ Modifies system-wide HKLM registry (baseline rollback snapshot saved)",
            "⚠ Изменяет системную ветку HKLM (снимок для отката в memory.mts создаётся)",
        ));
    } else {
        checklist.push(loc(
            en,
            "✓ Registry scope is user-level / safe (HKCU only or non-registry)",
            "✓ Безопасный уровень реестра (без модификации HKLM или только HKCU)",
        ));
    }

    if has_suspicious_script {
        checklist.push(loc(
            en,
            "⚠ Elevated script command detected in PowerShell payload",
            "⚠ В PowerShell-скрипте обнаружены сетевые/опасные команды",
        ));
        warnings.push(loc(
            en,
            "Script contains download or dynamic execution commands.",
            "Скрипт содержит команды загрузки или динамического запуска.",
        ));
    } else if has_scripts {
        checklist.push(loc(
            en,
            "✓ PowerShell scripts scanned cleanly (no obfuscation/downloaders)",
            "✓ PowerShell-скрипты проверены (обфускация и загрузчики не обнаружены)",
        ));
    } else {
        checklist.push(loc(
            en,
            "✓ No external PowerShell execution hooks",
            "✓ Сторонние PowerShell-скрипты отсутствуют",
        ));
    }

    if has_native_dll {
        checklist.push(loc(
            en,
            "ℹ Includes native hook module (protected by Safe Mode switch)",
            "ℹ Содержит нативный модуль (можно выгрузить в 1 клик через Safe Mode)",
        ));
    }
    if !pkg.payload.mini_apps.is_empty() {
        let count = pkg.payload.mini_apps.len();
        checklist.push(loc(
            en,
            &format!("ℹ Registers {count} mini-app tool(s) inside Workshop"),
            &format!("ℹ Добавляет мини-приложения ({count}) во вкладку Мастерской"),
        ));
    }

    let (badge, risk) = if !verify.is_safe_to_install {
        (loc(en, "BLOCKED", "ЗАБЛОКИРОВАНО"), "Blocked")
    } else if has_suspicious_script {
        (loc(en, "REVIEW", "ПРОВЕРЬТЕ СКРИПТ"), "High")
    } else if verify.is_official_author {
        (loc(en, "VERIFIED SAFE", "ПРОВЕРЕНО И БЕЗОПАСНО"), "Safe")
    } else {
        (loc(en, "CAUTION", "ВНИМАНИЕ"), "Moderate")
    };

    MtpSecurityAuditReport {
        overall_badge: badge,
        risk_level: risk.to_string(),
        signature_summary: verify.headline.clone(),
        registry_summary: if has_hklm { "HKLM + HKCU" } else { "HKCU / Safe" }.to_string(),
        script_summary: if has_suspicious_script {
            "Flagged commands"
        } else if has_scripts {
            "Clean PS1"
        } else {
            "None"
        }
        .to_string(),
        native_summary: if has_native_dll {
            "Native Hook / XAML"
        } else {
            "None"
        }
        .to_string(),
        checklist_items: checklist,
        warnings,
        is_recommended_safe: verify.is_safe_to_install && !has_suspicious_script,
    }
}

pub fn install_package_data_only(
    memory_path: &Path,
    pkg_in: &MtpPluginPackage,
    allow_third_party: bool,
    official_override: Option<&str>,
    allow_system_changes: bool,
    lang: &str,
) -> MtpInstallResult {
    let en = lang.eq_ignore_ascii_case("en");
    let pkg = pkg_in.clone();
    let verification = verify_package(&pkg, official_override, lang);

    if !verification.is_safe_to_install || (!verification.is_official_author && !allow_third_party) {
        return MtpInstallResult {
            ok: false,
            data_installed: false,
            message: if verification.is_safe_to_install {
                loc(
                    en,
                    "Third-party plugin blocked by policy.",
                    "Сторонний плагин отклонён пользователем.",
                )
            } else {
                verification.headline.clone()
            },
            installed_tweaks: 0,
            installed_mods: 0,
            installed_profiles: 0,
            installed_mini_apps: 0,
            verification: Some(verification),
        };
    }

    if let Some(err) = validate_install_payload(&pkg) {
        return MtpInstallResult {
            ok: false,
            data_installed: false,
            message: err,
            installed_tweaks: 0,
            installed_mods: 0,
            installed_profiles: 0,
            installed_mini_apps: 0,
            verification: Some(verification),
        };
    }

    if requests_system_changes(&pkg) && !allow_system_changes {
        return MtpInstallResult {
            ok: false,
            data_installed: false,
            message: loc(
                en,
                "System changes require explicit confirmation.",
                "Изменения системы требуют отдельного подтверждения.",
            ),
            installed_tweaks: 0,
            installed_mods: 0,
            installed_profiles: 0,
            installed_mini_apps: 0,
            verification: Some(verification),
        };
    }

    if pkg
        .payload
        .custom_tweaks
        .iter()
        .any(|t| find_tweak(&t.id).is_some())
        || pkg
            .payload
            .mods
            .iter()
            .any(|m| find_tweak(&m.id).is_some())
    {
        return MtpInstallResult {
            ok: false,
            data_installed: false,
            message: "Plugin identifiers conflict with built-in tweaks.".to_string(),
            installed_tweaks: 0,
            installed_mods: 0,
            installed_profiles: 0,
            installed_mini_apps: 0,
            verification: Some(verification),
        };
    }

    let mut mem = match load_memory(memory_path) {
        Ok(m) => m,
        Err(e) => {
            return MtpInstallResult {
                ok: false,
                data_installed: false,
                message: e,
                installed_tweaks: 0,
                installed_mods: 0,
                installed_profiles: 0,
                installed_mini_apps: 0,
                verification: Some(verification),
            };
        }
    };

    let mut tweaks_added = 0usize;
    for mut tw in pkg.payload.custom_tweaks {
        if tw.id.trim().is_empty() {
            tw.id = format!("mtp.{}", slugify(&tw.name));
        }
        if !is_safe_identifier(&tw.id) || find_tweak(&tw.id).is_some() {
            return MtpInstallResult {
                ok: false,
                data_installed: false,
                message: loc(
                    en,
                    "Blocked unsafe tweak identifier.",
                    "Небезопасный идентификатор твика заблокирован.",
                ),
                installed_tweaks: 0,
                installed_mods: 0,
                installed_profiles: 0,
                installed_mini_apps: 0,
                verification: Some(verification),
            };
        }
        if tw.author_name.trim().is_empty() {
            tw.author_name = pkg.author.clone();
        }
        if tw.created_unix == 0 {
            tw.created_unix = now_unix();
        }
        mem.custom_tweaks.retain(|x| x.id != tw.id);
        mem.custom_tweaks.push(tw);
        tweaks_added += 1;
    }

    let mut mods_added = 0usize;
    for mut m in pkg.payload.mods {
        if m.id.trim().is_empty() {
            m.id = format!("mtp.mod.{}", slugify(&m.name));
        }
        if !is_safe_identifier(&m.id) {
            return MtpInstallResult {
                ok: false,
                data_installed: false,
                message: loc(
                    en,
                    "Blocked unsafe mod identifier.",
                    "Небезопасный идентификатор мода заблокирован.",
                ),
                installed_tweaks: 0,
                installed_mods: 0,
                installed_profiles: 0,
                installed_mini_apps: 0,
                verification: Some(verification),
            };
        }
        if m.id == notif_styler::MOD_ID {
            m.dll_path = notif_styler::get_installed_dll_path()
                .to_string_lossy()
                .to_string();
        } else if !m.dll_path.trim().is_empty() && m.dll_path.contains("..") {
            return MtpInstallResult {
                ok: false,
                data_installed: false,
                message: loc(
                    en,
                    "Blocked unsafe DLL path.",
                    "Небезопасный путь DLL заблокирован.",
                ),
                installed_tweaks: 0,
                installed_mods: 0,
                installed_profiles: 0,
                installed_mini_apps: 0,
                verification: Some(verification),
            };
        }
        if m.author_name.trim().is_empty() {
            m.author_name = pkg.author.clone();
        }
        if m.author.trim().is_empty() {
            m.author = pkg.author.clone();
        }
        if m.created_unix == 0 {
            m.created_unix = now_unix();
        }
        mem.mods.retain(|x| x.id != m.id);
        mem.mods.push(m);
        mods_added += 1;
    }

    let mut profiles_added = 0usize;
    for mut p in pkg.payload.custom_profiles {
        if p.id.trim().is_empty() {
            p.id = format!("mtp.profile.{}", slugify(&p.name));
        }
        if !is_safe_identifier(&p.id) {
            return MtpInstallResult {
                ok: false,
                data_installed: false,
                message: loc(
                    en,
                    "Blocked unsafe profile identifier.",
                    "Небезопасный идентификатор профиля заблокирован.",
                ),
                installed_tweaks: 0,
                installed_mods: 0,
                installed_profiles: 0,
                installed_mini_apps: 0,
                verification: Some(verification),
            };
        }
        mem.custom_profiles.retain(|x| x.id != p.id);
        mem.custom_profiles.push(p);
        profiles_added += 1;
    }

    let mut apps_added = 0usize;
    for mut a in pkg.payload.mini_apps {
        if a.id.trim().is_empty() {
            a.id = format!("mtp.app.{}", slugify(&a.name));
        }
        if !is_safe_identifier(&a.id) {
            return MtpInstallResult {
                ok: false,
                data_installed: false,
                message: loc(
                    en,
                    "Blocked unsafe app identifier.",
                    "Небезопасный идентификатор приложения заблокирован.",
                ),
                installed_tweaks: 0,
                installed_mods: 0,
                installed_profiles: 0,
                installed_mini_apps: 0,
                verification: Some(verification),
            };
        }
        if a.created_at == 0 {
            a.created_at = now_unix();
        }
        mem.mini_apps.retain(|x| x.id != a.id);
        mem.mini_apps.push(a);
        apps_added += 1;
    }

    if let Err(e) = save_memory_atomic(memory_path, &mem) {
        return MtpInstallResult {
            ok: false,
            data_installed: false,
            message: e,
            installed_tweaks: 0,
            installed_mods: 0,
            installed_profiles: 0,
            installed_mini_apps: 0,
            verification: Some(verification),
        };
    }

    MtpInstallResult {
        ok: true,
        data_installed: true,
        message: loc(
            en,
            &format!(
                "Plugin \"{}\" v{} installed ({tweaks_added} tweaks, {mods_added} mods, {profiles_added} profiles, {apps_added} apps).",
                pkg.name, pkg.version
            ),
            &format!(
                "Плагин «{}» v{} установлен (твиков: {tweaks_added}, модов: {mods_added}, профилей: {profiles_added}, мини-программ: {apps_added}).",
                pkg.name, pkg.version
            ),
        ),
        installed_tweaks: tweaks_added,
        installed_mods: mods_added,
        installed_profiles: profiles_added,
        installed_mini_apps: apps_added,
        verification: Some(verification),
    }
}

pub fn register_mtp_file_association(exe_path: &str) -> bool {
    let resolved = exe_path.trim();
    if resolved.is_empty() || !Path::new(resolved).is_file() {
        return false;
    }
    let write_sz = |sub: &str, name: &str, val: &str| -> bool {
        let bytes: Vec<u8> = val
            .encode_utf16()
            .chain(std::iter::once(0))
            .flat_map(u16::to_le_bytes)
            .collect();
        reg_write(HKEY_CURRENT_USER, sub, name, REG_SZ, &bytes).is_ok()
    };

    let ext_key = format!(r"Software\Classes\{PLUGIN_EXTENSION}");
    let prog_key = format!(r"Software\Classes\{PLUGIN_PROG_ID}");
    let icon_key = format!(r"{prog_key}\DefaultIcon");
    let cmd_key = format!(r"{prog_key}\shell\open\command");

    let ok = write_sz(&ext_key, "", PLUGIN_PROG_ID)
        && write_sz(
            &ext_key,
            "Content Type",
            "application/vnd.mytweakerstudio.plugin+json",
        )
        && write_sz(&ext_key, "PerceivedType", "document")
        && write_sz(&prog_key, "", "MyTweakerStudio Plugin (.mtp)")
        && write_sz(&prog_key, "FriendlyTypeName", "MyTweakerStudio Plugin (.mtp)")
        && write_sz(&icon_key, "", &format!("\"{resolved}\",0"))
        && write_sz(&cmd_key, "", &format!("\"{resolved}\" \"%1\""));

    if ok {
        notify_shell_change();
    }
    ok
}

pub fn is_mtp_file_association_registered() -> bool {
    let ext_key = format!(r"Software\Classes\{PLUGIN_EXTENSION}");
    let cmd_key = format!(r"Software\Classes\{PLUGIN_PROG_ID}\shell\open\command");
    if reg_read_sz(HKEY_CURRENT_USER, &ext_key, "").as_deref() == Some(PLUGIN_PROG_ID) {
        if reg_read_sz(HKEY_CURRENT_USER, &cmd_key, "")
            .is_some_and(|s| !s.trim().is_empty())
        {
            return true;
        }
    }
    false
}

pub fn parse_semver(version: &str) -> Option<([u32; 3], Vec<String>)> {
    let v = version.trim();
    if v.is_empty() || v.len() > 128 {
        return None;
    }
    let v = v.strip_prefix('v').or_else(|| v.strip_prefix('V')).unwrap_or(v);
    let no_build = v.split('+').next()?;
    let (core, pre_opt) = match no_build.split_once('-') {
        Some((c, p)) => (c, Some(p)),
        None => (no_build, None),
    };
    let mut parts_iter = core.split('.');
    let mut parts = [0u32; 3];
    for slot in &mut parts {
        let seg = parts_iter.next()?;
        if seg.is_empty() || !seg.bytes().all(|b| b.is_ascii_digit()) {
            return None;
        }
        if seg.len() > 1 && seg.starts_with('0') {
            return None;
        }
        *slot = seg.parse::<u32>().ok()?;
    }
    if parts_iter.next().is_some() {
        return None;
    }
    let mut pre = Vec::new();
    if let Some(p) = pre_opt {
        if p.is_empty() {
            return None;
        }
        for seg in p.split('.') {
            if seg.is_empty()
                || !seg
                    .bytes()
                    .all(|b| b.is_ascii_alphanumeric() || b == b'-')
            {
                return None;
            }
            if seg.len() > 1 && seg.starts_with('0') && seg.bytes().all(|b| b.is_ascii_digit()) {
                return None;
            }
            pre.push(seg.to_string());
        }
    }
    Some((parts, pre))
}

pub fn compare_semver(a: &str, b: &str) -> Result<i32, String> {
    let (pa, prea) = parse_semver(a)
        .ok_or_else(|| "Expected a valid semantic version (major.minor.patch).".to_string())?;
    let (pb, preb) = parse_semver(b)
        .ok_or_else(|| "Expected a valid semantic version (major.minor.patch).".to_string())?;
    for i in 0..3 {
        if pa[i] != pb[i] {
            return Ok(if pa[i] < pb[i] { -1 } else { 1 });
        }
    }
    if prea.is_empty() || preb.is_empty() {
        let la = if prea.is_empty() { 1 } else { 0 };
        let lb = if preb.is_empty() { 1 } else { 0 };
        return Ok(la - lb);
    }
    for (left, right) in prea.iter().zip(preb.iter()) {
        let ln = left.bytes().all(|b| b.is_ascii_digit());
        let rn = right.bytes().all(|b| b.is_ascii_digit());
        let ord = match (ln, rn) {
            (true, true) => left.len().cmp(&right.len()).then_with(|| left.cmp(right)),
            (true, false) => std::cmp::Ordering::Less,
            (false, true) => std::cmp::Ordering::Greater,
            (false, false) => left.cmp(right),
        };
        if ord != std::cmp::Ordering::Equal {
            return Ok(if ord == std::cmp::Ordering::Less { -1 } else { 1 });
        }
    }
    Ok((prea.len() as i32 - preb.len() as i32).signum())
}

pub fn is_safe_identifier(id: &str) -> bool {
    if id.trim().is_empty() || id.len() > 96 || id.ends_with('.') {
        return false;
    }
    if id.contains("..") || id.contains('/') || id.contains('\\') || id.contains(':') {
        return false;
    }
    let stem = id.split('.').next().unwrap_or("").to_ascii_uppercase();
    if matches!(stem.as_str(), "CON" | "PRN" | "AUX" | "NUL") {
        return false;
    }
    if stem.len() == 4
        && (stem.starts_with("COM") || stem.starts_with("LPT"))
        && matches!(stem.as_bytes()[3], b'1'..=b'9')
    {
        return false;
    }
    id.chars()
        .all(|c| c.is_alphanumeric() || matches!(c, '.' | '-' | '_'))
}

pub fn slugify(value: &str) -> String {
    let mut out = String::with_capacity(value.len());
    for ch in value.trim().chars().flat_map(|c| c.to_lowercase()) {
        if ch.is_alphanumeric() {
            out.push(ch);
        } else if !out.is_empty() && !out.ends_with('-') {
            out.push('-');
        }
    }
    let trimmed = out.trim_matches('-').to_string();
    if trimmed.is_empty() {
        format!("plugin-{}", now_unix() & 0xffff_ffff)
    } else {
        trimmed
    }
}

#[cfg(test)]
mod tests {
    use super::*;

    fn temp_dir(tag: &str) -> PathBuf {
        let dir = std::env::temp_dir().join(format!("wts_mtp_{tag}_{}", now_unix()));
        let _ = fs::remove_dir_all(&dir);
        fs::create_dir_all(&dir).unwrap();
        dir
    }

    #[test]
    fn mtp_embedded_official_key_parses_and_has_fingerprint() {
        let der = B64.decode(EMBEDDED_OFFICIAL_PUBLIC_KEY_B64).unwrap();
        VerifyingKey::from_public_key_der(&der).unwrap();
        let fp = compute_public_key_fingerprint(EMBEDDED_OFFICIAL_PUBLIC_KEY_B64);
        assert_eq!(fp.len(), 16);
    }

    #[test]
    fn mtp_roundtrip_backup_sign_verify_tamper_and_audit() {
        let dir = temp_dir("roundtrip");
        let k1 = dir.join("k1");
        let k2 = dir.join("k2");
        let backup = dir.join("author.mtkey");
        let mem_path = dir.join("memory.mts");

        let kp = generate_developer_key_pair(Some(k1.to_str().unwrap()), true);
        assert!(kp.ok, "{}", kp.message);
        assert_eq!(kp.fingerprint.len(), 16);

        let exp_fp = export_encrypted_key_backup(
            backup.to_str().unwrap(),
            "StrongPass!2026",
            Some(k1.to_str().unwrap()),
        )
        .unwrap();
        assert_eq!(exp_fp, kp.fingerprint);

        let imp_fp = import_encrypted_key_backup(
            backup.to_str().unwrap(),
            "StrongPass!2026",
            Some(k2.to_str().unwrap()),
        )
        .unwrap();
        assert_eq!(imp_fp, kp.fingerprint);

        let payload = MtpPluginPayload {
            custom_tweaks: vec![CustomTweak {
                id: "mtp.rust.tweak".to_string(),
                author_id: "local".to_string(),
                author_name: "Tester".to_string(),
                name: "Rust Tweak".to_string(),
                description: "Signed by Rust".to_string(),
                category: "Performance".to_string(),
                os: "All".to_string(),
                ops: Vec::new(),
                created_unix: 0,
            }],
            ..Default::default()
        };

        let pkg = create_signed_package(
            "Rust Pack",
            "1.0.0",
            "Tester",
            "Clean test pack",
            payload,
            "• initial",
            None,
            Some(k2.to_str().unwrap()),
            None,
        )
        .unwrap();

        let ver_official = verify_package(&pkg, Some(&kp.public_key_spki_b64), "en");
        assert_eq!(ver_official.status, MtpSignatureStatus::OfficialAuthor);
        assert!(ver_official.is_safe_to_install);

        let ver_third = verify_package(&pkg, None, "en");
        assert_eq!(ver_third.status, MtpSignatureStatus::ThirdPartyValid);
        assert!(!ver_third.is_official_author);

        let audit = audit_package_security(&pkg, Some(ver_official), Some(&kp.public_key_spki_b64), "en");
        assert!(audit.is_recommended_safe);

        let mut tampered = pkg.clone();
        tampered.description = "Hacked!".to_string();
        let ver_bad = verify_package(&tampered, Some(&kp.public_key_spki_b64), "en");
        assert_eq!(ver_bad.status, MtpSignatureStatus::Tampered);
        assert!(!ver_bad.is_safe_to_install);

        let install = install_package_data_only(
            &mem_path,
            &pkg,
            true,
            Some(&kp.public_key_spki_b64),
            false,
            "en",
        );
        assert!(install.ok, "{}", install.message);
        assert_eq!(install.installed_tweaks, 1);

        let _ = fs::remove_dir_all(&dir);
    }

    #[test]
    fn semver_and_safe_identifier_checks() {
        assert_eq!(compare_semver("2.0.0", "1.4.0").unwrap(), 1);
        assert_eq!(compare_semver("1.4.0", CURRENT_APP_VERSION).unwrap(), 0);
        assert!(!is_safe_identifier("../evil"));
        assert!(!is_safe_identifier(r"bad\path"));
        assert!(is_safe_identifier("seiiertags.notif_styler-1"));
    }
}
