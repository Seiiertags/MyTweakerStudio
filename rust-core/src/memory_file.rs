use crate::tweaks::{
    apply_dism_feature, apply_service_restore_scm, apply_task_change, enumerate_active_nic_paths,
    find_tweak, query_dism_feature_state, read_task_enabled_for_snapshot, Hive, RegAction,
    SideEffect, TweakDef, TCPIP_INTERFACES_PATH,
};
use crate::win32::{
    decode_utf16_le_bytes, get_active_power_scheme_guid, is_hibernation_enabled, move_file_replace,
    reg_create_key, reg_delete_tree, reg_delete_value, reg_key_exists, reg_read, reg_write,
    run_powercfg, HKEY, HKEY_CURRENT_USER, HKEY_LOCAL_MACHINE, REG_DWORD, REG_SZ,
};
use serde::{Deserialize, Serialize};
use std::collections::BTreeMap;
use std::fs::{self, OpenOptions};
use std::io::Write;
use std::path::Path;
use std::time::{SystemTime, UNIX_EPOCH};

#[derive(Debug, Clone, Serialize, Deserialize, Default)]
#[serde(default)]
pub struct BaselineEntry {
    pub hive: String, // "HKCU" | "HKLM"
    pub path: String,
    pub value_name: String,
    pub existed: bool,
    pub reg_type: u32,
    pub data_hex: String,
    #[serde(default)]
    pub key_tree_delete: Option<String>,
    #[serde(default)]
    pub create_key_only: bool,
}

#[derive(Debug, Clone, Serialize, Deserialize, Default, PartialEq, Eq)]
#[serde(default)]
pub struct TaskBaselineEntry {
    pub task_path: String,
    pub existed: bool,
    pub was_enabled: bool,
}

#[derive(Debug, Clone, Serialize, Deserialize, Default, PartialEq, Eq)]
#[serde(default)]
pub struct FeatureBaselineEntry {
    pub feature_name: String,
    pub existed: bool,
    pub prior_state: String,
}

#[derive(Debug, Clone, Serialize, Deserialize, Default)]
#[serde(default)]
pub struct BaselineRecord {
    pub tweak_id: String,
    pub tweak_name: String,
    pub captured_unix: u64,
    pub entries: Vec<BaselineEntry>,
    #[serde(default)]
    pub task_states: Vec<TaskBaselineEntry>,
    #[serde(default)]
    pub feature_states: Vec<FeatureBaselineEntry>,
    #[serde(default)]
    pub side_effect_backup: Option<String>,
}

#[derive(Debug, Clone, Serialize, Deserialize)]
pub struct HistoryEntry {
    pub timestamp_unix: u64,
    pub action: String,
    pub tweak_id: String,
    pub title: String,
    pub detail: String,
    pub ok: bool,
}

#[derive(Debug, Clone, Serialize, Deserialize)]
pub struct CustomProfile {
    pub id: String,
    pub name: String,
    pub description: String,
    pub tweak_ids: Vec<String>,
}

#[derive(Debug, Clone, Serialize, Deserialize)]
pub struct LocalAccount {
    pub id: String,
    pub username: String,
    #[serde(default)]
    pub bio: String,
    #[serde(default)]
    pub password_hash: String,
    #[serde(default)]
    pub avatar_hex: String,
    pub created_unix: u64,
}

#[derive(Debug, Clone, Serialize, Deserialize)]
pub struct CustomRegistryOp {
    pub hive: String,       // "HKCU" | "HKLM"
    pub path: String,
    pub value_name: String,
    pub value_type: String, // "DWORD" | "SZ"
    pub on_value: String,
    pub off_value: String,
}

impl CustomRegistryOp {
    pub fn hive_hkey(&self) -> crate::win32::HKEY {
        if self.hive.eq_ignore_ascii_case("HKLM") {
            HKEY_LOCAL_MACHINE
        } else {
            HKEY_CURRENT_USER
        }
    }

    pub fn encode_value(&self, enable: bool) -> Result<(u32, Vec<u8>), String> {
        let raw = if enable { &self.on_value } else { &self.off_value };
        if self.value_type.eq_ignore_ascii_case("SZ") {
            let bytes: Vec<u8> = raw
                .encode_utf16()
                .chain(std::iter::once(0))
                .flat_map(u16::to_le_bytes)
                .collect();
            Ok((REG_SZ, bytes))
        } else {
            let parsed = if let Some(hex) = raw.strip_prefix("0x").or_else(|| raw.strip_prefix("0X")) {
                u32::from_str_radix(hex, 16)
            } else {
                raw.trim().parse::<u32>()
            }
            .map_err(|_| format!("Некорректное число DWORD: '{raw}'"))?;
            Ok((REG_DWORD, parsed.to_le_bytes().to_vec()))
        }
    }
}

#[derive(Debug, Clone, Serialize, Deserialize)]
pub struct CustomTweak {
    pub id: String,
    pub author_id: String,
    pub author_name: String,
    pub name: String,
    pub description: String,
    pub category: String,
    pub os: String, // "All" | "Win10" | "Win11"
    pub ops: Vec<CustomRegistryOp>,
    pub created_unix: u64,
}

#[derive(Debug, Clone, Serialize, Deserialize)]
#[serde(default)]
pub struct WorkshopMod {
    pub id: String,
    pub kind: String, // "windows_mod" | "app_mod"
    pub author_id: String,
    pub author_name: String,
    pub name: String,
    pub version: String,
    pub description: String,
    pub enabled: bool,
    pub created_unix: u64,
    // Windows Mod (Windhawk-style) fields:
    pub ops: Vec<CustomRegistryOp>,
    pub script_on: String,
    pub script_off: String,
    pub restart_explorer: bool,
    // MyTweakerStudio App Mod fields:
    pub accent_override: String,
    pub theme_override: String,
    pub hero_title_override: String,
    pub hero_badge_override: String,
    pub corner_radius_override: Option<u32>,
    pub animation_speed_override: String,
    // Windhawk / Native Hook Mod metadata (M2/M4, #[serde(default)]):
    #[serde(default)]
    pub author: String,
    #[serde(default)]
    pub readme: String,
    #[serde(default)]
    pub source_code: String,
    #[serde(default)]
    pub settings_yaml: String,
    #[serde(default)]
    pub settings_values: BTreeMap<String, String>,
    #[serde(default)]
    pub dll_path: String,
    #[serde(default)]
    pub include_patterns: Vec<String>,
    #[serde(default)]
    pub exclude_patterns: Vec<String>,
    #[serde(default)]
    pub architecture: String,
    #[serde(default)]
    pub ignore_filter_lists: bool,
    #[serde(default)]
    pub last_error: String,
}

impl Default for WorkshopMod {
    fn default() -> Self {
        Self {
            id: String::new(),
            kind: "windows_mod".to_string(),
            author_id: "local".to_string(),
            author_name: "Локальный автор".to_string(),
            name: String::new(),
            version: "1.0.0".to_string(),
            description: String::new(),
            enabled: false,
            created_unix: 0,
            ops: Vec::new(),
            script_on: String::new(),
            script_off: String::new(),
            restart_explorer: false,
            accent_override: String::new(),
            theme_override: String::new(),
            hero_title_override: String::new(),
            hero_badge_override: String::new(),
            corner_radius_override: None,
            animation_speed_override: String::new(),
            author: String::new(),
            readme: String::new(),
            source_code: String::new(),
            settings_yaml: String::new(),
            settings_values: BTreeMap::new(),
            dll_path: String::new(),
            include_patterns: Vec::new(),
            exclude_patterns: Vec::new(),
            architecture: String::new(),
            ignore_filter_lists: false,
            last_error: String::new(),
        }
    }
}

#[derive(Debug, Clone, Serialize, Deserialize, Default, PartialEq, Eq)]
#[serde(default)]
pub struct MiniAppConfig {
    pub id: String,
    pub name: String,
    pub description: String,
    pub executable_path: String,
    pub arguments: String,
    pub working_directory: String,
    pub run_as_admin: bool,
    pub auto_start: bool,
    pub category: String,
    pub created_at: u64,
}

#[derive(Debug, Clone, Serialize, Deserialize)]
#[serde(default)]
pub struct AppCustomization {
    pub theme_id: String,
    pub accent_hex: String,
    pub backdrop: String, // "mica" | "acrylic" | "solid"
    pub corner_radius: u32,
    pub density: String,         // "comfortable" | "compact"
    pub animation_speed: String, // "smooth" | "fast" | "off"
    pub card_layout: String,     // "grid" | "list"
    pub card_opacity: u32,       // 65..100
    pub portable_memory: bool,
    #[serde(default = "default_language")]
    pub language: String,        // "auto" | "ru" | "en"
    #[serde(default)]
    pub eula_accepted: bool,
}

fn default_language() -> String {
    "auto".to_string()
}

impl Default for AppCustomization {
    fn default() -> Self {
        Self {
            theme_id: "obsidian-violet".to_string(),
            accent_hex: "#A58BFF".to_string(),
            backdrop: "mica".to_string(),
            corner_radius: 12,
            density: "comfortable".to_string(),
            animation_speed: "smooth".to_string(),
            card_layout: "grid".to_string(),
            card_opacity: 92,
            portable_memory: false,
            language: "auto".to_string(),
            eula_accepted: false,
        }
    }
}

#[derive(Debug, Clone, Serialize, Deserialize)]
#[serde(default)]
pub struct MemoryFile {
    pub schema_version: u32,
    pub os_display: String,
    pub build: u32,
    pub baselines: BTreeMap<String, BaselineRecord>,
    pub history: Vec<HistoryEntry>,
    pub custom_profiles: Vec<CustomProfile>,
    pub favorites: Vec<String>,
    pub customization: AppCustomization,
    pub accounts: Vec<LocalAccount>,
    pub active_account_id: String,
    pub custom_tweaks: Vec<CustomTweak>,
    pub mods: Vec<WorkshopMod>,
    pub workshop_seeded: bool,
    #[serde(default)]
    pub mini_apps: Vec<MiniAppConfig>,
    #[serde(default)]
    pub active_guard_tweaks: Vec<String>,
    #[serde(default)]
    pub auto_reapply_enabled: bool,
    #[serde(default)]
    pub latency_before: Option<crate::power_tools::LatencySnapshot>,
}

impl Default for MemoryFile {
    fn default() -> Self {
        Self {
            schema_version: 3,
            os_display: String::new(),
            build: 0,
            baselines: BTreeMap::new(),
            history: Vec::new(),
            custom_profiles: Vec::new(),
            favorites: Vec::new(),
            customization: AppCustomization::default(),
            accounts: Vec::new(),
            active_account_id: String::new(),
            custom_tweaks: Vec::new(),
            mods: Vec::new(),
            workshop_seeded: false,
            mini_apps: Vec::new(),
            active_guard_tweaks: Vec::new(),
            auto_reapply_enabled: false,
            latency_before: None,
        }
    }
}

pub fn sync_guard_tweak(mem: &mut MemoryFile, tweak_id: &str, enable: bool) {
    if enable {
        if !mem.active_guard_tweaks.iter().any(|x| x == tweak_id) {
            mem.active_guard_tweaks.push(tweak_id.to_string());
        }
    } else {
        mem.active_guard_tweaks.retain(|x| x != tweak_id);
    }
}

pub fn now_unix() -> u64 {
    SystemTime::now()
        .duration_since(UNIX_EPOCH)
        .unwrap_or_default()
        .as_secs()
}

pub fn to_hex(bytes: &[u8]) -> String {
    let mut s = String::with_capacity(bytes.len() * 2);
    for b in bytes {
        use std::fmt::Write;
        let _ = write!(&mut s, "{b:02x}");
    }
    s
}

pub fn from_hex(hex: &str) -> Result<Vec<u8>, String> {
    if hex.len() % 2 != 0 {
        return Err("Некорректный hex-буфер в файле памяти".to_string());
    }
    let mut out = Vec::with_capacity(hex.len() / 2);
    let bytes = hex.as_bytes();
    for i in (0..bytes.len()).step_by(2) {
        let part = std::str::from_utf8(&bytes[i..i + 2]).map_err(|_| "UTF-8 ошибка hex")?;
        let val = u8::from_str_radix(part, 16).map_err(|_| "Некорректный hex символ")?;
        out.push(val);
    }
    Ok(out)
}

pub fn seed_default_workshop_if_needed(mem: &mut MemoryFile) -> bool {
    if mem.workshop_seeded {
        return false;
    }
    mem.workshop_seeded = true;
    let now = now_unix();
    mem.mods = vec![
        WorkshopMod {
            id: "mod-win-ultra-shell".to_string(),
            kind: "windows_mod".to_string(),
            author_id: "mts-team".to_string(),
            author_name: "MyTweakerStudio".to_string(),
            name: "Wind-Style: Мгновенный Shell и Проводник".to_string(),
            version: "1.0.0".to_string(),
            description: "Комбинированный Windows-мод: убирает задержку всплывающих подсказок, ускоряет анимацию меню и отключает авто-поиск в сети из панели задач.".to_string(),
            enabled: false,
            created_unix: now,
            ops: vec![
                CustomRegistryOp {
                    hive: "HKCU".to_string(),
                    path: "Control Panel\\Desktop".to_string(),
                    value_name: "MenuShowDelay".to_string(),
                    value_type: "SZ".to_string(),
                    on_value: "20".to_string(),
                    off_value: "400".to_string(),
                },
                CustomRegistryOp {
                    hive: "HKCU".to_string(),
                    path: "Software\\Microsoft\\Windows\\CurrentVersion\\Explorer\\Advanced".to_string(),
                    value_name: "ExtendedUIHoverTime".to_string(),
                    value_type: "DWORD".to_string(),
                    on_value: "50".to_string(),
                    off_value: "400".to_string(),
                },
            ],
            restart_explorer: true,
            ..Default::default()
        },
        WorkshopMod {
            id: "mod-win-usb-latency".to_string(),
            kind: "windows_mod".to_string(),
            author_id: "mts-team".to_string(),
            author_name: "MyTweakerStudio".to_string(),
            name: "Gaming HID: Запрет энергосбережения USB-портов".to_string(),
            version: "1.0.0".to_string(),
            description: "Отключает выборочную приостановку USB (DisableSelectiveSuspend) для стабильного 1000–8000 Hz отклика мыши и клавиатуры.".to_string(),
            enabled: false,
            created_unix: now,
            ops: vec![CustomRegistryOp {
                hive: "HKLM".to_string(),
                path: "SYSTEM\\CurrentControlSet\\Services\\USB".to_string(),
                value_name: "DisableSelectiveSuspend".to_string(),
                value_type: "DWORD".to_string(),
                on_value: "1".to_string(),
                off_value: "0".to_string(),
            }],
            ..Default::default()
        },
        WorkshopMod {
            id: "mod-app-cyberneon".to_string(),
            kind: "app_mod".to_string(),
            author_id: "mts-team".to_string(),
            author_name: "MyTweakerStudio".to_string(),
            name: "CyberNeon HUD (Мод интерфейса MyTweakerStudio)".to_string(),
            version: "1.2.2".to_string(),
            description: "Меняет стиль самого MyTweakerStudio: неоновый бирюзовый акцент #00F5D4, закругления 16px и кастомный заголовок HUD.".to_string(),
            enabled: false,
            created_unix: now,
            accent_override: "#00F5D4".to_string(),
            theme_override: "cyber-cyan".to_string(),
            hero_title_override: "CYBERNEON EDITION".to_string(),
            hero_badge_override: "⚡ АКТИВЕН МОД ИНТЕРФЕЙСА: CYBERNEON HUD".to_string(),
            corner_radius_override: Some(16),
            animation_speed_override: "fast".to_string(),
            ..Default::default()
        },
    ];
    true
}

fn normalize_seeded_mods(mem: &mut MemoryFile) {
    if let Some(m) = mem
        .mods
        .iter_mut()
        .find(|m| m.id == "mod-win-ultra-shell" && m.author_id == "mts-team" && !m.enabled)
    {
        for op in &mut m.ops {
            if op.value_name == "MenuShowDelay" && op.on_value == "10" {
                op.on_value = "20".to_string();
            }
        }
    }
}

fn create_corrupt_backup(path: &Path) -> Result<std::path::PathBuf, String> {
    let ts = now_unix();
    let file_name = path
        .file_name()
        .and_then(|n| n.to_str())
        .unwrap_or("memory.mts");
    let mut candidate = path.with_file_name(format!("{file_name}.corrupt.{ts}.bak"));
    if candidate.exists() {
        for idx in 1..=100 {
            let next = path.with_file_name(format!("{file_name}.corrupt.{ts}.{idx}.bak"));
            if !next.exists() {
                candidate = next;
                break;
            }
        }
    }
    fs::copy(path, &candidate)
        .map_err(|e| format!("не удалось создать резервную копию повреждённого файла: {e}"))?;
    Ok(candidate)
}

pub fn load_memory(path: &Path) -> Result<MemoryFile, String> {
    let bytes = match fs::read(path) {
        Ok(b) => b,
        Err(e) if e.kind() == std::io::ErrorKind::NotFound => {
            let mut mem = MemoryFile::default();
            seed_default_workshop_if_needed(&mut mem);
            return Ok(mem);
        }
        Err(e) => {
            return Err(format!(
                "Не удалось прочитать файл памяти '{}': {e}",
                path.display()
            ));
        }
    };

    let clean = bytes.strip_prefix(&[0xEF, 0xBB, 0xBF]).unwrap_or(&bytes);
    let parsed: Result<MemoryFile, String> = match serde_json::from_slice::<serde_json::Value>(clean) {
        Ok(val) if val.is_object() => serde_json::from_value::<MemoryFile>(val).map_err(|e| e.to_string()),
        Ok(_) => Err("ожидался JSON-объект верхнего уровня ({...})".to_string()),
        Err(e) => Err(e.to_string()),
    };
    match parsed {
        Ok(mut mem) => {
            seed_default_workshop_if_needed(&mut mem);
            normalize_seeded_mods(&mut mem);
            Ok(mem)
        }
        Err(parse_err) => {
            let backup_note = match create_corrupt_backup(path) {
                Ok(bak) => format!("Резервная копия повреждённого файла сохранена: '{}'", bak.display()),
                Err(be) => be,
            };
            Err(format!(
                "Файл памяти '{}' повреждён ({parse_err}). {backup_note}",
                path.display()
            ))
        }
    }
}

pub fn save_memory_atomic(path: &Path, mem: &MemoryFile) -> Result<(), String> {
    if let Some(parent) = path.parent() {
        if !parent.as_os_str().is_empty() {
            fs::create_dir_all(parent)
                .map_err(|e| format!("Не удалось создать папку файла памяти: {e}"))?;
        }
    }
    let json = serde_json::to_string_pretty(mem)
        .map_err(|e| format!("Не удалось сериализовать файл памяти: {e}"))?;
    let file_name = path
        .file_name()
        .and_then(|n| n.to_str())
        .unwrap_or("memory.mts");
    let tmp = path.with_file_name(format!("{file_name}.{}.tmp", std::process::id()));
    {
        let mut f = OpenOptions::new()
            .write(true)
            .create(true)
            .truncate(true)
            .open(&tmp)
            .map_err(|e| format!("Не удалось записать временный файл памяти: {e}"))?;
        if let Err(e) = f.write_all(json.as_bytes()).and_then(|_| f.sync_all()) {
            drop(f);
            let _ = fs::remove_file(&tmp);
            return Err(format!("Ошибка сброса файла памяти на диск: {e}"));
        }
    }
    if let Err(e) = move_file_replace(&tmp, path) {
        let _ = fs::remove_file(&tmp);
        return Err(e);
    }
    Ok(())
}

pub fn capture_reg_entry(
    hive: HKEY,
    hive_name: &str,
    path: &str,
    value_name: &str,
) -> Result<BaselineEntry, String> {
    let snapshot = reg_read(hive, path, value_name)?;
    let (existed, reg_type, data_hex) = match snapshot {
        Some((typ, bytes)) => (true, typ, to_hex(&bytes)),
        None => (false, 0, String::new()),
    };
    Ok(BaselineEntry {
        hive: hive_name.to_string(),
        path: path.to_string(),
        value_name: value_name.to_string(),
        existed,
        reg_type,
        data_hex,
        key_tree_delete: None,
        create_key_only: false,
    })
}

pub fn capture_baseline_if_missing(mem: &mut MemoryFile, tweak: &TweakDef) -> Result<bool, String> {
    if mem.baselines.contains_key(tweak.id) {
        return Ok(false);
    }

    let mut entries = Vec::with_capacity(tweak.ops.len());
    for op in tweak.ops {
        let hive_name = match op.hive {
            Hive::HKCU => "HKCU",
            Hive::HKLM => "HKLM",
        };
        let tree_path = match (op.on, op.off) {
            (RegAction::Set(_), RegAction::DeleteTree(p))
            | (RegAction::DeleteTree(p), RegAction::Set(_)) => Some(p),
            _ => None,
        };

        let (snapshot, tree_del, create_key_only) = if let Some(p) = tree_path {
            let key_exists = reg_key_exists(op.hive.as_hkey(), op.path);
            let snap = if key_exists {
                reg_read(op.hive.as_hkey(), op.path, op.name)?
            } else {
                None
            };
            if snap.is_some() {
                (snap, None, false)
            } else if key_exists {
                (None, None, true)
            } else {
                (None, Some(p.to_string()), false)
            }
        } else {
            let snap = if op.probe_key_exists {
                if reg_key_exists(op.hive.as_hkey(), op.path) {
                    reg_read(op.hive.as_hkey(), op.path, op.name)?
                } else {
                    None
                }
            } else {
                reg_read(op.hive.as_hkey(), op.path, op.name)?
            };
            (snap, None, false)
        };

        let (existed, reg_type, data_hex) = match snapshot {
            Some((typ, bytes)) => (true, typ, to_hex(&bytes)),
            None => (false, 0, String::new()),
        };

        entries.push(BaselineEntry {
            hive: hive_name.to_string(),
            path: op.path.to_string(),
            value_name: op.name.to_string(),
            existed,
            reg_type,
            data_hex,
            key_tree_delete: tree_del,
            create_key_only,
        });
    }

    let mut task_states = Vec::new();
    let mut feature_states = Vec::new();
    let mut side_effect_backup: Option<String> = None;

    if let Some(effect) = tweak.side_effect {
        match effect {
            SideEffect::Hibernation => {
                side_effect_backup = Some(if is_hibernation_enabled() { "on" } else { "off" }.to_string());
            }
            SideEffect::HighPerfPower => {
                side_effect_backup = Some(get_active_power_scheme_guid()?);
            }
            SideEffect::ServiceControl { services, .. } => {
                for &svc in services {
                    let svc_path = format!("SYSTEM\\CurrentControlSet\\Services\\{svc}");
                    if reg_key_exists(HKEY_LOCAL_MACHINE, &svc_path) {
                        entries.push(capture_reg_entry(HKEY_LOCAL_MACHINE, "HKLM", &svc_path, "Start")?);
                        entries.push(capture_reg_entry(
                            HKEY_LOCAL_MACHINE,
                            "HKLM",
                            &svc_path,
                            "DelayedAutoStart",
                        )?);
                    }
                }
            }
            SideEffect::ScheduledTask { paths } => {
                for &tp in paths {
                    task_states.push(read_task_enabled_for_snapshot(tp)?);
                }
            }
            SideEffect::WindowsFeature { feature_name, .. } => {
                feature_states.push(query_dism_feature_state(feature_name)?);
            }
            SideEffect::TcpNoDelayAllNics => {
                let nic_paths = enumerate_active_nic_paths(HKEY_LOCAL_MACHINE, TCPIP_INTERFACES_PATH)?;
                for nic_path in nic_paths {
                    for val_name in ["TcpAckFrequency", "TcpNoDelay", "TcpDelAckTicks"] {
                        entries.push(capture_reg_entry(
                            HKEY_LOCAL_MACHINE,
                            "HKLM",
                            &nic_path,
                            val_name,
                        )?);
                    }
                }
            }
        }
    }

    mem.baselines.insert(
        tweak.id.to_string(),
        BaselineRecord {
            tweak_id: tweak.id.to_string(),
            tweak_name: tweak.name.to_string(),
            captured_unix: now_unix(),
            entries,
            task_states,
            feature_states,
            side_effect_backup,
        },
    );
    Ok(true)
}

pub fn capture_custom_ops_baseline(
    mem: &mut MemoryFile,
    key_id: &str,
    title: &str,
    ops: &[CustomRegistryOp],
) -> Result<bool, String> {
    if mem.baselines.contains_key(key_id) || ops.is_empty() {
        return Ok(false);
    }
    let mut entries = Vec::with_capacity(ops.len());
    for op in ops {
        let snapshot = reg_read(op.hive_hkey(), &op.path, &op.value_name)?;
        let (existed, reg_type, data_hex) = match snapshot {
            Some((typ, bytes)) => (true, typ, to_hex(&bytes)),
            None => (false, 0, String::new()),
        };
        entries.push(BaselineEntry {
            hive: op.hive.to_uppercase(),
            path: op.path.clone(),
            value_name: op.value_name.clone(),
            existed,
            reg_type,
            data_hex,
            key_tree_delete: None,
            create_key_only: false,
        });
    }
    mem.baselines.insert(
        key_id.to_string(),
        BaselineRecord {
            tweak_id: key_id.to_string(),
            tweak_name: title.to_string(),
            captured_unix: now_unix(),
            entries,
            task_states: Vec::new(),
            feature_states: Vec::new(),
            side_effect_backup: None,
        },
    );
    Ok(true)
}

pub fn execute_custom_ops(ops: &[CustomRegistryOp], enable: bool) -> Result<(), String> {
    for op in ops {
        let (typ, bytes) = op.encode_value(enable)?;
        reg_write(op.hive_hkey(), &op.path, &op.value_name, typ, &bytes)?;
    }
    Ok(())
}

pub fn read_custom_ops_state(ops: &[CustomRegistryOp]) -> i32 {
    if ops.is_empty() {
        return -1;
    }
    let mut all_on = true;
    let mut all_off = true;
    for op in ops {
        let cur = match reg_read(op.hive_hkey(), &op.path, &op.value_name) {
            Ok(v) => v,
            Err(_) => return -1,
        };
        match cur {
            Some((t, b)) => {
                if let Ok((ot, ob)) = op.encode_value(true) {
                    if t != ot || b != ob {
                        all_on = false;
                    }
                } else {
                    all_on = false;
                }
                if let Ok((ft, fb)) = op.encode_value(false) {
                    if t != ft || b != fb {
                        all_off = false;
                    }
                } else {
                    all_off = false;
                }
            }
            None => {
                all_on = false;
                all_off = false;
            }
        }
    }
    if all_on {
        1
    } else if all_off {
        0
    } else {
        -1
    }
}

pub fn push_history(
    mem: &mut MemoryFile,
    action: &str,
    tweak_id: &str,
    title: &str,
    detail: &str,
    ok: bool,
) {
    mem.history.insert(
        0,
        HistoryEntry {
            timestamp_unix: now_unix(),
            action: action.to_string(),
            tweak_id: tweak_id.to_string(),
            title: title.to_string(),
            detail: detail.to_string(),
            ok,
        },
    );
    if mem.history.len() > 250 {
        mem.history.truncate(250);
    }
}

pub fn restore_entries_only(entries: &[BaselineEntry]) -> Result<(), String> {
    for entry in entries {
        let hive = match entry.hive.as_str() {
            "HKLM" => Hive::HKLM.as_hkey(),
            _ => Hive::HKCU.as_hkey(),
        };

        if entry.existed {
            let bytes = from_hex(&entry.data_hex)?;
            reg_write(hive, &entry.path, &entry.value_name, entry.reg_type, &bytes)?;
        } else if entry.create_key_only {
            reg_create_key(hive, &entry.path)?;
            reg_delete_value(hive, &entry.path, &entry.value_name)?;
        } else if let Some(tree) = &entry.key_tree_delete {
            reg_delete_tree(hive, tree)?;
        } else {
            reg_delete_value(hive, &entry.path, &entry.value_name)?;
        }
    }
    Ok(())
}

pub(crate) fn resolve_hibernation_restore_on(record: &BaselineRecord) -> bool {
    match record.side_effect_backup.as_deref() {
        Some("on") => true,
        Some("off") => false,
        _ => record
            .entries
            .iter()
            .any(|e| e.existed && e.data_hex == "01000000"),
    }
}

pub(crate) fn resolve_power_scheme_restore_guid(record: &BaselineRecord) -> String {
    if let Some(guid) = record
        .side_effect_backup
        .as_deref()
        .map(str::trim)
        .filter(|s| !s.is_empty())
    {
        return guid.to_string();
    }
    record
        .entries
        .first()
        .filter(|e| e.existed)
        .and_then(|e| from_hex(&e.data_hex).ok())
        .map(|b| decode_utf16_le_bytes(&b))
        .map(|s| s.trim().to_string())
        .filter(|s| !s.is_empty())
        .unwrap_or_else(|| "381b4222-f694-41f0-9685-ff5bb260df2e".to_string())
}

pub fn restore_baseline_for_tweak(mem: &mut MemoryFile, tweak_id: &str) -> Result<String, String> {
    let record = mem
        .baselines
        .get(tweak_id)
        .cloned()
        .ok_or_else(|| "В файле памяти нет сохранённого исходного состояния для этого параметра".to_string())?;

    let tweak_opt = find_tweak(tweak_id);
    if let Some(t) = tweak_opt {
        if let Some(effect) = t.side_effect {
            match effect {
                SideEffect::Hibernation => {
                    let restore_on = resolve_hibernation_restore_on(&record);
                    run_powercfg(&["/h", if restore_on { "on" } else { "off" }])?;
                }
                SideEffect::HighPerfPower => {
                    let prev_guid = resolve_power_scheme_restore_guid(&record);
                    run_powercfg(&["/setactive", &prev_guid])?;
                }
                SideEffect::ScheduledTask { .. } => {
                    for task in &record.task_states {
                        if task.existed {
                            apply_task_change(&task.task_path, task.was_enabled)?;
                        }
                    }
                }
                SideEffect::WindowsFeature { .. } => {
                    for feat in &record.feature_states {
                        if feat.existed {
                            if feat.prior_state.starts_with("Enable") {
                                apply_dism_feature(&feat.feature_name, true)?;
                            } else if feat.prior_state.starts_with("Disable") {
                                apply_dism_feature(&feat.feature_name, false)?;
                            }
                        }
                    }
                }
                SideEffect::ServiceControl { .. } | SideEffect::TcpNoDelayAllNics => {}
            }
        }
    }

    if let Some(t) = tweak_opt {
        if let Some(SideEffect::ServiceControl {
            services,
            start_on_restore,
            ..
        }) = t.side_effect
        {
            apply_service_restore_scm(services, &record.entries, start_on_restore)?;
        }
    }

    restore_entries_only(&record.entries)?;

    if let Some(m) = mem.mods.iter_mut().find(|x| x.id == tweak_id) {
        m.enabled = false;
    }

    mem.baselines.remove(tweak_id);
    push_history(
        mem,
        "restore",
        tweak_id,
        &record.tweak_name,
        "Восстановлено исходное состояние из файла памяти",
        true,
    );
    Ok(format!("Исходное состояние «{}» восстановлено", record.tweak_name))
}

fn format_reg_hex_bytes(bytes: &[u8]) -> String {
    bytes
        .iter()
        .map(|b| format!("{b:02x}"))
        .collect::<Vec<_>>()
        .join(",")
}

fn escape_reg_string(s: &str) -> String {
    s.replace('\\', "\\\\").replace('"', "\\\"")
}

pub fn build_recovery_bundle_files(mem: &MemoryFile) -> (String, String, String) {
    let mut reg = String::from("Windows Registry Editor Version 5.00\r\n; MyTweakerStudio Emergency Rollback Bundle\r\n\r\n");
    let mut bat = String::from("@echo off\r\nchcp 65001 >nul\r\necho [MyTweakerStudio] Restoring system baseline from memory.mts...\r\nreg import \"%~dp001_rollback_all.reg\"\r\n");

    let mut grouped: BTreeMap<String, Vec<&BaselineEntry>> = BTreeMap::new();
    for rec in mem.baselines.values() {
        for entry in &rec.entries {
            let root = if entry.hive.eq_ignore_ascii_case("HKLM") {
                "HKEY_LOCAL_MACHINE"
            } else {
                "HKEY_CURRENT_USER"
            };
            let full_key = format!("{root}\\{}", entry.path);
            grouped.entry(full_key).or_default().push(entry);

            // Also generate explicit sc config fallback in .bat for service Start values
            if entry.value_name.eq_ignore_ascii_case("Start")
                && entry
                    .path
                    .to_ascii_lowercase()
                    .starts_with("system\\currentcontrolset\\services\\")
            {
                if let Some(svc) = entry.path.split('\\').nth(3) {
                    if let Ok(bytes) = from_hex(&entry.data_hex) {
                        if bytes.len() >= 4 {
                            let st = u32::from_le_bytes([bytes[0], bytes[1], bytes[2], bytes[3]]);
                            let mode = match st {
                                2 => "auto",
                                3 => "demand",
                                4 => "disabled",
                                _ => "",
                            };
                            if !mode.is_empty() {
                                bat.push_str(&format!("sc config \"{svc}\" start= {mode} >nul 2>&1\r\n"));
                            }
                        }
                    }
                }
            }
        }
        for task in &rec.task_states {
            if task.existed {
                let flag = if task.was_enabled { "/ENABLE" } else { "/DISABLE" };
                bat.push_str(&format!(
                    "schtasks /Change /TN \"{}\" {flag} >nul 2>&1\r\n",
                    task.task_path
                ));
            }
        }
    }

    for (key_path, entries) in grouped {
        reg.push_str(&format!("[{key_path}]\r\n"));
        for e in entries {
            let val_name = if e.value_name.is_empty() {
                "@".to_string()
            } else {
                format!("\"{}\"", escape_reg_string(&e.value_name))
            };
            if !e.existed {
                reg.push_str(&format!("{val_name}=-\r\n"));
                continue;
            }
            let raw = from_hex(&e.data_hex).unwrap_or_default();
            if e.reg_type == REG_DWORD && raw.len() >= 4 {
                let v = u32::from_le_bytes([raw[0], raw[1], raw[2], raw[3]]);
                reg.push_str(&format!("{val_name}=dword:{v:08x}\r\n"));
            } else if e.reg_type == REG_SZ {
                let decoded = decode_utf16_le_bytes(&raw);
                reg.push_str(&format!("{val_name}=\"{}\"\r\n", escape_reg_string(&decoded)));
            } else if e.reg_type == 2 {
                reg.push_str(&format!("{val_name}=hex(2):{}\r\n", format_reg_hex_bytes(&raw)));
            } else if e.reg_type == 7 {
                reg.push_str(&format!("{val_name}=hex(7):{}\r\n", format_reg_hex_bytes(&raw)));
            } else {
                reg.push_str(&format!("{val_name}=hex:{}\r\n", format_reg_hex_bytes(&raw)));
            }
        }
        reg.push_str("\r\n");
    }

    bat.push_str("echo Rollback complete. Please restart Windows if needed.\r\npause\r\n");

    let readme = format!(
        "MyTweakerStudio Emergency Recovery Bundle\r\n\
         =========================================\r\n\
         Baselines included: {}\r\n\
         Created automatically because Windows booted in Safe Mode or recovered from an unexpected failure.\r\n\r\n\
         RU: Запустите 02_rollback_all.bat от имени администратора (или дважды нажмите 01_rollback_all.reg),\r\n\
         чтобы полностью вернуть исходные значения реестра, служб и задач Windows до изменений.\r\n\r\n\
         EN: Run 02_rollback_all.bat as Administrator (or double-click 01_rollback_all.reg)\r\n\
         to restore all original Windows registry, service, and scheduled task baselines.\r\n",
        mem.baselines.len()
    );

    (reg, bat, readme)
}
