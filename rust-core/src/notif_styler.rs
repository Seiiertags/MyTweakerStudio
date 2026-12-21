use crate::hook_engine::{attach_native_mod, detach_native_mod, list_running_processes, AttachResult};
use crate::memory_file::MemoryFile;
use crate::win32::{
    reg_read_sz, reg_read_u32, reg_write, run_cmd_capture, HKEY_CURRENT_USER, REG_DWORD, REG_SZ,
};
use serde::{Deserialize, Serialize};
use std::collections::HashSet;
use std::fs;
use std::path::{Path, PathBuf};
use std::sync::{Mutex, OnceLock};

pub const MOD_ID: &str = "notification-center-styler";
const REG_SUBKEY: &str = r"Software\MyTweakerStudio\NotificationStyler";
const TARGET_PROCESSES: &[&str] = &["ShellHost.exe", "ShellExperienceHost.exe"];

#[derive(Debug, Clone, Serialize, Deserialize)]
pub struct NotificationPresetInfo {
    pub id: &'static str,
    pub name: &'static str,
    pub description: &'static str,
    pub tint_hex: &'static str,
    pub accent_hex: &'static str,
    pub border_hex: &'static str,
    pub default_opacity: i32,
    pub default_radius: i32,
    pub backdrop_type: i32,
}

pub const PRESETS: &[NotificationPresetInfo] = &[
    NotificationPresetInfo {
        id: "liquid-glass",
        name: "Liquid Glass",
        description: "Глубокое жидкое стекло с голубым контуром и высоким блюром",
        tint_hex: "#8C101626",
        accent_hex: "#FF70BFFF",
        border_hex: "#68FFFFFF",
        default_opacity: 52,
        default_radius: 16,
        backdrop_type: 3,
    },
    NotificationPresetInfo {
        id: "translucent-shell",
        name: "Translucent Shell",
        description: "Классический стиль Windhawk TranslucentShell с мягким матовым затемнением",
        tint_hex: "#7A0D111A",
        accent_hex: "#FFA58BFF",
        border_hex: "#42FFFFFF",
        default_opacity: 48,
        default_radius: 14,
        backdrop_type: 3,
    },
    NotificationPresetInfo {
        id: "frosty-glass",
        name: "Frosty Glass",
        description: "Морозный прозрачный ледяной эффект со светлой кромкой",
        tint_hex: "#70162234",
        accent_hex: "#FF7CE8FF",
        border_hex: "#80D8F3FF",
        default_opacity: 44,
        default_radius: 18,
        backdrop_type: 3,
    },
    NotificationPresetInfo {
        id: "matter-dark",
        name: "Matter Dark",
        description: "Строгий минималистичный матовый графит с тонкой рамкой",
        tint_hex: "#C8141417",
        accent_hex: "#FFE2E4EC",
        border_hex: "#35FFFFFF",
        default_opacity: 78,
        default_radius: 12,
        backdrop_type: 2,
    },
    NotificationPresetInfo {
        id: "midnight-rose",
        name: "Midnight Rose (Seiiertags)",
        description: "Фирменная сливово-розовая тема в стиле плагина Seiiertags",
        tint_hex: "#9A180D20",
        accent_hex: "#FFFF4FA3",
        border_hex: "#72FF7BBF",
        default_opacity: 60,
        default_radius: 16,
        backdrop_type: 3,
    },
    NotificationPresetInfo {
        id: "amber-acrylic",
        name: "Amber Glow",
        description: "Тёплое янтарное стекло с золотым свечением границы",
        tint_hex: "#961B150B",
        accent_hex: "#FFFBBF24",
        border_hex: "#64FBBF24",
        default_opacity: 58,
        default_radius: 14,
        backdrop_type: 3,
    },
];

#[derive(Debug, Clone, Serialize, Deserialize)]
#[serde(default)]
pub struct NotificationStylerSettings {
    pub enabled: bool,
    pub preset_id: String,
    pub opacity_percent: i32,
    pub corner_radius: i32,
    pub backdrop_type: i32,
    pub tint_hex: String,
    pub accent_hex: String,
    pub border_hex: String,
}

impl Default for NotificationStylerSettings {
    fn default() -> Self {
        Self {
            enabled: true,
            preset_id: "liquid-glass".to_string(),
            opacity_percent: 52,
            corner_radius: 16,
            backdrop_type: 3,
            tint_hex: String::new(),
            accent_hex: String::new(),
            border_hex: String::new(),
        }
    }
}

struct StylerState {
    seen_pids: HashSet<u32>,
    permissions_prepared_path: Option<String>,
}

fn state() -> &'static Mutex<StylerState> {
    static STATE: OnceLock<Mutex<StylerState>> = OnceLock::new();
    STATE.get_or_init(|| {
        Mutex::new(StylerState {
            seen_pids: HashSet::new(),
            permissions_prepared_path: None,
        })
    })
}

pub fn get_installed_dll_path() -> PathBuf {
    if let Some(common) = std::env::var_os("PROGRAMDATA") {
        let dir = PathBuf::from(common).join("MyTweakerStudio").join("mods");
        if fs::create_dir_all(&dir).is_ok() {
            return dir.join("mytweaker_notif_styler.dll");
        }
    }
    let local = std::env::var_os("LOCALAPPDATA")
        .map(PathBuf::from)
        .unwrap_or_else(|| PathBuf::from("."));
    let dir = local.join("MyTweakerStudio").join("mods");
    let _ = fs::create_dir_all(&dir);
    dir.join("mytweaker_notif_styler.dll")
}

pub fn ensure_dll_ready(source_dll_path: Option<&Path>) -> Result<PathBuf, String> {
    let dst = get_installed_dll_path();
    if let Some(src) = source_dll_path {
        if src.exists() {
            let bytes = fs::read(src).map_err(|e| format!("Failed to read source styler DLL: {e}"))?;
            let needs_write = match fs::read(&dst) {
                Ok(existing) => existing != bytes,
                Err(_) => true,
            };
            if needs_write {
                if let Some(parent) = dst.parent() {
                    fs::create_dir_all(parent)
                        .map_err(|e| format!("Failed to create mods dir: {e}"))?;
                }
                fs::write(&dst, &bytes).map_err(|e| format!("Failed to write styler DLL: {e}"))?;
            }
        }
    }
    if !dst.exists() {
        return Err("mytweaker_notif_styler.dll missing.".to_string());
    }
    prepare_permissions_if_needed(&dst);
    Ok(dst)
}

pub fn prepare_permissions_if_needed(dll_path: &Path) {
    let dst_str = dll_path.to_string_lossy().to_string();
    let mut guard = match state().lock() {
        Ok(g) => g,
        Err(_) => return,
    };
    if guard.permissions_prepared_path.as_deref() == Some(dst_str.as_str()) {
        return;
    }
    if let Some(dir) = dll_path.parent() {
        let dir_str = dir.to_string_lossy().to_string();
        if let Ok((code, _, _)) = run_cmd_capture(
            "icacls.exe",
            &[&dir_str, "/grant", "*S-1-15-2-1:(OI)(CI)(RX)", "/T", "/Q"],
        ) {
            if code == 0 {
                guard.permissions_prepared_path = Some(dst_str);
            }
        }
    }
}

pub fn load_config() -> NotificationStylerSettings {
    let mut cfg = NotificationStylerSettings::default();
    cfg.enabled = reg_read_u32(HKEY_CURRENT_USER, REG_SUBKEY, "Enabled").unwrap_or(0) != 0;
    cfg.preset_id = reg_read_sz(HKEY_CURRENT_USER, REG_SUBKEY, "PresetId")
        .unwrap_or_else(|| "liquid-glass".to_string());
    cfg.opacity_percent = reg_read_u32(HKEY_CURRENT_USER, REG_SUBKEY, "OpacityPercent")
        .map(|v| (v as i32).clamp(10, 98))
        .unwrap_or(52);
    cfg.corner_radius = reg_read_u32(HKEY_CURRENT_USER, REG_SUBKEY, "CornerRadius")
        .map(|v| (v as i32).clamp(0, 28))
        .unwrap_or(16);
    cfg.backdrop_type = reg_read_u32(HKEY_CURRENT_USER, REG_SUBKEY, "BackdropType")
        .map(|v| v as i32)
        .unwrap_or(3);
    cfg.tint_hex = reg_read_sz(HKEY_CURRENT_USER, REG_SUBKEY, "TintHex").unwrap_or_default();
    cfg.accent_hex = reg_read_sz(HKEY_CURRENT_USER, REG_SUBKEY, "AccentHex").unwrap_or_default();
    cfg.border_hex = reg_read_sz(HKEY_CURRENT_USER, REG_SUBKEY, "BorderHex").unwrap_or_default();
    cfg
}

fn reg_write_sz(path: &str, name: &str, value: &str) -> Result<(), String> {
    let bytes: Vec<u8> = value
        .encode_utf16()
        .chain(std::iter::once(0))
        .flat_map(u16::to_le_bytes)
        .collect();
    reg_write(HKEY_CURRENT_USER, path, name, REG_SZ, &bytes)
}

fn reg_write_dword(path: &str, name: &str, value: u32) -> Result<(), String> {
    reg_write(HKEY_CURRENT_USER, path, name, REG_DWORD, &value.to_le_bytes())
}

pub fn save_config(cfg: &NotificationStylerSettings) -> Result<(), String> {
    let preset = PRESETS
        .iter()
        .find(|p| p.id == cfg.preset_id)
        .unwrap_or(&PRESETS[0]);
    let tint = if cfg.tint_hex.trim().is_empty() {
        preset.tint_hex
    } else {
        cfg.tint_hex.trim()
    };
    let accent = if cfg.accent_hex.trim().is_empty() {
        preset.accent_hex
    } else {
        cfg.accent_hex.trim()
    };
    let border = if cfg.border_hex.trim().is_empty() {
        preset.border_hex
    } else {
        cfg.border_hex.trim()
    };

    let backdrop = if cfg.backdrop_type > 0 {
        cfg.backdrop_type as u32
    } else {
        preset.backdrop_type as u32
    };

    reg_write_dword(REG_SUBKEY, "Enabled", if cfg.enabled { 1 } else { 0 })?;
    reg_write_sz(REG_SUBKEY, "PresetId", preset.id)?;
    reg_write_dword(REG_SUBKEY, "OpacityPercent", cfg.opacity_percent.clamp(10, 98) as u32)?;
    reg_write_dword(REG_SUBKEY, "CornerRadius", cfg.corner_radius.clamp(0, 28) as u32)?;
    reg_write_dword(REG_SUBKEY, "BackdropType", backdrop)?;
    reg_write_sz(REG_SUBKEY, "TintHex", tint)?;
    reg_write_sz(REG_SUBKEY, "AccentHex", accent)?;
    reg_write_sz(REG_SUBKEY, "BorderHex", border)?;
    Ok(())
}

pub fn is_registry_flag_enabled() -> bool {
    reg_read_u32(HKEY_CURRENT_USER, REG_SUBKEY, "Enabled").unwrap_or(0) != 0
}

pub fn is_styler_enabled_in_memory_or_registry(mem: Option<&MemoryFile>) -> bool {
    if let Some(m) = mem {
        return m.mods.iter().any(|x| x.id == MOD_ID && x.enabled);
    }
    is_registry_flag_enabled()
}

pub fn detach() {
    if let Ok(mut g) = state().lock() {
        g.seen_pids.clear();
    }
    let dll = get_installed_dll_path();
    if dll.exists() {
        let _ = detach_native_mod(&dll.to_string_lossy(), 0);
    }
}

pub fn disable_and_persist() {
    let mut cfg = load_config();
    cfg.enabled = false;
    let _ = save_config(&cfg);
    detach();
}

pub fn apply_now(cfg: &NotificationStylerSettings, force_reattach: bool) -> AttachResult {
    if let Err(e) = save_config(cfg) {
        return AttachResult {
            ok: false,
            message: format!("Failed to save styler config: {e}"),
            attached_pids: Vec::new(),
            skipped: Vec::new(),
            errors: vec![e],
        };
    }

    if !cfg.enabled {
        detach();
        return AttachResult {
            ok: true,
            message: "Стилизация Центра уведомлений отключена.".to_string(),
            attached_pids: Vec::new(),
            skipped: Vec::new(),
            errors: Vec::new(),
        };
    }

    // Enable Windows transparency so Acrylic backdrop works immediately.
    let _ = reg_write_dword(
        r"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize",
        "EnableTransparency",
        1,
    );

    let dll = get_installed_dll_path();
    if !dll.exists() {
        return AttachResult {
            ok: false,
            message: "Не найден встроенный модуль mytweaker_notif_styler.dll.".to_string(),
            attached_pids: Vec::new(),
            skipped: Vec::new(),
            errors: vec!["DLL missing".to_string()],
        };
    }
    prepare_permissions_if_needed(&dll);
    let dll_str = dll.to_string_lossy().to_string();

    if force_reattach {
        let _ = detach_native_mod(&dll_str, 0);
        if let Ok(mut g) = state().lock() {
            g.seen_pids.clear();
        }
    }

    let includes: Vec<String> = TARGET_PROCESSES.iter().map(|s| s.to_string()).collect();
    let res = attach_native_mod(MOD_ID, &dll_str, &includes, &[], "{}", 0);
    if let Ok(mut g) = state().lock() {
        for &pid in &res.attached_pids {
            g.seen_pids.insert(pid);
        }
    }
    res
}

pub fn check_and_attach_new_shell_processes(mem: Option<&MemoryFile>) -> bool {
    if !is_styler_enabled_in_memory_or_registry(mem) {
        return false;
    }
    let dll = get_installed_dll_path();
    if !dll.exists() {
        return false;
    }
    prepare_permissions_if_needed(&dll);

    let current_pids: HashSet<u32> = list_running_processes()
        .into_iter()
        .filter(|p| {
            let n = p.name.to_ascii_lowercase();
            n == "shellhost.exe" || n == "shellexperiencehost.exe"
        })
        .map(|p| p.pid)
        .collect();

    let needs_attach = {
        let mut g = match state().lock() {
            Ok(g) => g,
            Err(_) => return false,
        };
        g.seen_pids.retain(|pid| current_pids.contains(pid));
        current_pids.iter().any(|pid| !g.seen_pids.contains(pid))
    };

    if !needs_attach {
        return false;
    }

    let includes: Vec<String> = TARGET_PROCESSES.iter().map(|s| s.to_string()).collect();
    let res = attach_native_mod(
        MOD_ID,
        &dll.to_string_lossy(),
        &includes,
        &[],
        "{}",
        0,
    );
    if let Ok(mut g) = state().lock() {
        for &pid in &res.attached_pids {
            g.seen_pids.insert(pid);
        }
    }
    res.ok
}
