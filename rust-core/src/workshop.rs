use crate::auth::bytes_to_hex_lower;
use crate::memory_file::MiniAppConfig;
use serde::{Deserialize, Serialize};
use sha2::{Digest, Sha256};
use std::collections::HashMap;
use std::fs::{self, File};
use std::io::{BufRead, BufReader, Read};
use std::os::windows::process::CommandExt;
use std::path::Path;
use std::process::{Child, Command, Stdio};
use std::sync::{Arc, Mutex, OnceLock};
use std::thread;
use std::time::{SystemTime, UNIX_EPOCH};

const CREATE_NO_WINDOW: u32 = 0x0800_0000;
const MAX_LOG_LINES: usize = 300;

#[derive(Debug, Clone, Serialize, Deserialize, Default)]
pub struct FileSecurityReport {
    pub exists: bool,
    pub sha256: String,
    pub size_bytes: u64,
    pub is_signed: bool,
    pub is_signature_valid: bool,
    pub signer_subject: String,
    pub file_kind: String,
    pub risk_badge: String,
}

#[derive(Debug, Clone, Serialize, Deserialize)]
pub struct MiniAppStatus {
    pub running: bool,
    pub pid: Option<u32>,
    pub logs: Vec<String>,
}

#[derive(Debug, Clone, Serialize, Deserialize)]
pub struct MiniAppOpResult {
    pub ok: bool,
    pub message: String,
    pub pid: Option<u32>,
}

#[derive(Debug, Clone, Serialize, Deserialize)]
pub struct WorkshopTemplate {
    pub id: String,
    pub kind: String, // "tweak" | "mod" | "app_mod" | "plugin"
    pub title: String,
    pub subtitle: String,
    pub category: String,
    pub json_payload: String,
}

struct RunningMiniApp {
    child: Child,
    pid: u32,
    logs: Arc<Mutex<Vec<String>>>,
}

struct MiniAppRegistry {
    running: HashMap<String, RunningMiniApp>,
    last_logs: HashMap<String, Arc<Mutex<Vec<String>>>>,
}

fn registry() -> &'static Mutex<MiniAppRegistry> {
    static REG: OnceLock<Mutex<MiniAppRegistry>> = OnceLock::new();
    REG.get_or_init(|| {
        Mutex::new(MiniAppRegistry {
            running: HashMap::new(),
            last_logs: HashMap::new(),
        })
    })
}

fn now_hms() -> String {
    let secs = SystemTime::now()
        .duration_since(UNIX_EPOCH)
        .map(|d| d.as_secs())
        .unwrap_or(0);
    let h = (secs / 3600) % 24;
    let m = (secs / 60) % 60;
    let s = secs % 60;
    format!("{h:02}:{m:02}:{s:02}")
}

fn append_log(logs: &Arc<Mutex<Vec<String>>>, line: String) {
    if line.is_empty() {
        return;
    }
    if let Ok(mut guard) = logs.lock() {
        guard.push(format!("[{}] {line}", now_hms()));
        if guard.len() > MAX_LOG_LINES {
            let excess = guard.len() - MAX_LOG_LINES;
            guard.drain(0..excess);
        }
    }
}

fn reap_if_exited(reg: &mut MiniAppRegistry, app_id: &str) -> bool {
    let exited = if let Some(entry) = reg.running.get_mut(app_id) {
        match entry.child.try_wait() {
            Ok(Some(status)) => {
                append_log(
                    &entry.logs,
                    format!("Процесс завершён (код {})", status.code().unwrap_or(0)),
                );
                true
            }
            Ok(None) => false,
            Err(_) => true,
        }
    } else {
        return false;
    };
    if exited {
        reg.running.remove(app_id);
        return false;
    }
    true
}

pub fn mini_app_status(app_id: &str) -> MiniAppStatus {
    let mut reg = match registry().lock() {
        Ok(g) => g,
        Err(_) => {
            return MiniAppStatus {
                running: false,
                pid: None,
                logs: Vec::new(),
            };
        }
    };
    let running = reap_if_exited(&mut reg, app_id);
    let pid = if running {
        reg.running.get(app_id).map(|e| e.pid)
    } else {
        None
    };
    let logs = reg
        .running
        .get(app_id)
        .map(|e| e.logs.clone())
        .or_else(|| reg.last_logs.get(app_id).cloned())
        .and_then(|l| l.lock().ok().map(|v| v.clone()))
        .unwrap_or_default();
    MiniAppStatus { running, pid, logs }
}

fn is_system_command(exe: &str) -> bool {
    !exe.contains('\\') && !exe.contains('/')
}

fn spawn_pipe_reader<R: Read + Send + 'static>(reader: R, logs: Arc<Mutex<Vec<String>>>, is_err: bool) {
    thread::spawn(move || {
        let buf = BufReader::new(reader);
        for line in buf.lines().map_while(Result::ok) {
            if is_err {
                append_log(&logs, format!("[ERR] {line}"));
            } else {
                append_log(&logs, line);
            }
        }
    });
}

pub fn mini_app_start(cfg: &MiniAppConfig) -> MiniAppOpResult {
    if cfg.executable_path.trim().is_empty() {
        return MiniAppOpResult {
            ok: false,
            message: "Не указан путь к файлу мини-приложения.".to_string(),
            pid: None,
        };
    }

    let exe_path = Path::new(&cfg.executable_path);
    if !exe_path.exists() && !is_system_command(&cfg.executable_path) {
        return MiniAppOpResult {
            ok: false,
            message: format!("Файл не найден: {}", cfg.executable_path),
            pid: None,
        };
    }

    {
        if let Ok(mut reg) = registry().lock() {
            if reap_if_exited(&mut reg, &cfg.id) {
                return MiniAppOpResult {
                    ok: false,
                    message: format!("Мини-приложение «{}» уже запущено.", cfg.name),
                    pid: reg.running.get(&cfg.id).map(|e| e.pid),
                };
            }
        }
    }

    let ext = exe_path
        .extension()
        .and_then(|e| e.to_str())
        .map(|s| s.to_ascii_lowercase())
        .unwrap_or_default();

    let work_dir = if !cfg.working_directory.trim().is_empty()
        && Path::new(&cfg.working_directory).is_dir()
    {
        Path::new(&cfg.working_directory).to_path_buf()
    } else if let Some(parent) = exe_path.parent().filter(|p| p.is_dir()) {
        parent.to_path_buf()
    } else {
        std::env::current_dir().unwrap_or_else(|_| Path::new(".").to_path_buf())
    };

    let logs = Arc::new(Mutex::new(Vec::new()));

    // Elevated launch uses PowerShell Start-Process -Verb RunAs
    if cfg.run_as_admin {
        let script = format!(
            "$p = Start-Process -FilePath '{}' -ArgumentList '{}' -WorkingDirectory '{}' -Verb RunAs -PassThru; Write-Output $p.Id",
            cfg.executable_path.replace('\'', "''"),
            cfg.arguments.replace('\'', "''"),
            work_dir.to_string_lossy().replace('\'', "''"),
        );
        append_log(&logs, format!("Запуск (admin): {}", cfg.executable_path));
        match crate::win32::run_powershell_silent(&script) {
            Ok(out) => {
                let pid = out.trim().parse::<u32>().ok();
                if let Ok(mut reg) = registry().lock() {
                    reg.last_logs.insert(cfg.id.clone(), logs);
                }
                return MiniAppOpResult {
                    ok: true,
                    message: format!("«{}» запущено от администратора", cfg.name),
                    pid,
                };
            }
            Err(e) => {
                return MiniAppOpResult {
                    ok: false,
                    message: format!("Ошибка запуска: {e}"),
                    pid: None,
                };
            }
        }
    }

    let mut cmd = match ext.as_str() {
        "ps1" => {
            let mut c = Command::new("powershell.exe");
            c.args(["-NoProfile", "-ExecutionPolicy", "Bypass", "-File", &cfg.executable_path]);
            if !cfg.arguments.trim().is_empty() {
                c.raw_arg(&cfg.arguments);
            }
            c.creation_flags(CREATE_NO_WINDOW);
            c
        }
        "bat" | "cmd" => {
            let mut c = Command::new("cmd.exe");
            let inner = if cfg.arguments.trim().is_empty() {
                format!("\"{}\"", cfg.executable_path)
            } else {
                format!("\"{}\" {}", cfg.executable_path, cfg.arguments)
            };
            c.raw_arg(format!("/c \"{inner}\""));
            c.creation_flags(CREATE_NO_WINDOW);
            c
        }
        "py" => {
            let mut c = Command::new("python.exe");
            c.arg(&cfg.executable_path);
            if !cfg.arguments.trim().is_empty() {
                c.raw_arg(&cfg.arguments);
            }
            c.creation_flags(CREATE_NO_WINDOW);
            c
        }
        _ => {
            let mut c = Command::new(&cfg.executable_path);
            if !cfg.arguments.trim().is_empty() {
                c.raw_arg(&cfg.arguments);
            }
            c
        }
    };

    cmd.current_dir(&work_dir)
        .stdout(Stdio::piped())
        .stderr(Stdio::piped());

    append_log(&logs, format!("Запуск: {} {}", cfg.executable_path, cfg.arguments));

    let mut child = match cmd.spawn() {
        Ok(c) => c,
        Err(e) => {
            return MiniAppOpResult {
                ok: false,
                message: format!("Ошибка запуска: {e}"),
                pid: None,
            };
        }
    };

    let pid = child.id();
    if let Some(stdout) = child.stdout.take() {
        spawn_pipe_reader(stdout, logs.clone(), false);
    }
    if let Some(stderr) = child.stderr.take() {
        spawn_pipe_reader(stderr, logs.clone(), true);
    }

    if let Ok(mut reg) = registry().lock() {
        reg.last_logs.insert(cfg.id.clone(), logs.clone());
        reg.running.insert(
            cfg.id.clone(),
            RunningMiniApp { child, pid, logs },
        );
    }

    MiniAppOpResult {
        ok: true,
        message: format!("«{}» запущено (PID {pid})", cfg.name),
        pid: Some(pid),
    }
}

pub fn mini_app_stop(app_id: &str) -> MiniAppOpResult {
    let entry = {
        let mut reg = match registry().lock() {
            Ok(g) => g,
            Err(_) => {
                return MiniAppOpResult {
                    ok: false,
                    message: "MiniApp registry lock error.".to_string(),
                    pid: None,
                };
            }
        };
        reg.running.remove(app_id)
    };

    let Some(mut entry) = entry else {
        return MiniAppOpResult {
            ok: true,
            message: "Процесс уже остановлен.".to_string(),
            pid: None,
        };
    };

    let pid = entry.pid;
    // Kill entire process tree on Windows via taskkill /T /F
    let _ = Command::new("taskkill.exe")
        .args(["/PID", &pid.to_string(), "/T", "/F"])
        .creation_flags(CREATE_NO_WINDOW)
        .stdout(Stdio::null())
        .stderr(Stdio::null())
        .status();
    let _ = entry.child.kill();
    let _ = entry.child.wait();
    append_log(&entry.logs, "Остановлено пользователем".to_string());

    MiniAppOpResult {
        ok: true,
        message: "Мини-приложение остановлено.".to_string(),
        pid: Some(pid),
    }
}

pub fn mini_app_stop_all() {
    let ids: Vec<String> = match registry().lock() {
        Ok(reg) => reg.running.keys().cloned().collect(),
        Err(_) => return,
    };
    for id in ids {
        let _ = mini_app_stop(&id);
    }
}

pub fn inspect_package_security(file_path: &str) -> FileSecurityReport {
    let mut report = FileSecurityReport::default();
    if file_path.trim().is_empty() {
        return report;
    }
    let path = Path::new(file_path);
    if !path.is_file() {
        return report;
    }

    report.exists = true;
    report.size_bytes = fs::metadata(path).map(|m| m.len()).unwrap_or(0);
    let ext = path
        .extension()
        .and_then(|e| e.to_str())
        .map(|s| format!(".{}", s.to_ascii_lowercase()))
        .unwrap_or_default();

    report.file_kind = match ext.as_str() {
        ".exe" => "Executable (.exe)".to_string(),
        ".dll" => "Native DLL (.dll)".to_string(),
        ".cpp" => "C++ Mod Source (.cpp)".to_string(),
        ".ps1" => "PowerShell Script (.ps1)".to_string(),
        ".bat" | ".cmd" => "Batch Script (.bat/.cmd)".to_string(),
        ".py" => "Python Script (.py)".to_string(),
        ".mtsmod" => "MyTweakerStudio Package (.mtsmod)".to_string(),
        ".mtp" => "MyTweakerStudio Signed Plugin (.mtp)".to_string(),
        ".reg" => "Registry Script (.reg)".to_string(),
        _ => ext.clone(),
    };

    if let Ok(mut file) = File::open(path) {
        let mut hasher = Sha256::new();
        let mut buf = [0u8; 64 * 1024];
        while let Ok(n) = file.read(&mut buf) {
            if n == 0 {
                break;
            }
            hasher.update(&buf[..n]);
        }
        report.sha256 = bytes_to_hex_lower(&hasher.finalize());
    }

    if ext == ".exe" || ext == ".dll" {
        let escaped = file_path.replace('\'', "''");
        let ps = format!(
            "$s = Get-AuthenticodeSignature -LiteralPath '{escaped}'; \
             if ($s.SignerCertificate) {{ \
               $subj = $s.SignerCertificate.GetNameInfo('SimpleName', $false); \
               $valid = ($s.Status -eq 'Valid'); \
               Write-Output (\"1|\" + $valid + \"|\" + $subj) \
             }} else {{ Write-Output '0|False|' }}"
        );
        if let Ok(out) = crate::win32::run_powershell_silent(&ps) {
            let line = out.trim();
            let parts: Vec<&str> = line.splitn(3, '|').collect();
            if parts.len() == 3 && parts[0] == "1" {
                report.is_signed = true;
                report.is_signature_valid = parts[1].eq_ignore_ascii_case("true");
                report.signer_subject = parts[2].to_string();
            }
        }
    }

    report.risk_badge = match (ext.as_str(), report.is_signed, report.is_signature_valid) {
        (_, true, true) => "Signed (Valid)".to_string(),
        (".exe" | ".dll", true, false) => "Signed (Untrusted)".to_string(),
        (".exe" | ".dll", false, _) => "Unsigned Binary".to_string(),
        (".ps1" | ".bat" | ".cmd" | ".py", _, _) => "Script (Inspect Before Run)".to_string(),
        (".cpp", _, _) => "C++ Source (Compiled Locally)".to_string(),
        (".mtp", _, _) => "Signed Plugin Container".to_string(),
        _ => "Data Package".to_string(),
    };

    report
}

pub fn get_builtin_templates() -> Vec<WorkshopTemplate> {
    vec![
        WorkshopTemplate {
            id: "tpl-tweak-dark-apps".to_string(),
            kind: "tweak".to_string(),
            title: "Тёмная тема приложений".to_string(),
            subtitle: "HKCU Personalize • Safe".to_string(),
            category: "Appearance".to_string(),
            json_payload: r#"{"hive":"HKCU","path":"Software\\Microsoft\\Windows\\CurrentVersion\\Themes\\Personalize","value_name":"AppsUseLightTheme","value_type":"DWORD","on_value":"0","off_value":"1"}"#.to_string(),
        },
        WorkshopTemplate {
            id: "tpl-tweak-fast-menus".to_string(),
            kind: "tweak".to_string(),
            title: "Ускорение показа меню".to_string(),
            subtitle: "MenuShowDelay = 0 ms".to_string(),
            category: "Performance".to_string(),
            json_payload: r#"{"hive":"HKCU","path":"Control Panel\\Desktop","value_name":"MenuShowDelay","value_type":"SZ","on_value":"0","off_value":"400"}"#.to_string(),
        },
        WorkshopTemplate {
            id: "tpl-tweak-no-bing".to_string(),
            kind: "tweak".to_string(),
            title: "Отключить поиск Bing в Пуск".to_string(),
            subtitle: "HKCU Search • Safe".to_string(),
            category: "Privacy".to_string(),
            json_payload: r#"{"hive":"HKCU","path":"Software\\Microsoft\\Windows\\CurrentVersion\\Search","value_name":"BingSearchEnabled","value_type":"DWORD","on_value":"0","off_value":"1"}"#.to_string(),
        },
        WorkshopTemplate {
            id: "tpl-appmod-obsidian-pro".to_string(),
            kind: "app_mod".to_string(),
            title: "Obsidian Minimal HUD".to_string(),
            subtitle: "Скругление 10px, быстрые анимации".to_string(),
            category: "UI Theme".to_string(),
            json_payload: r##"{"theme_override":"obsidian-violet","accent_override":"#8B7CFF","corner_radius_override":10,"animation_speed_override":"fast"}"##.to_string(),
        },
        WorkshopTemplate {
            id: "tpl-appmod-nord-calm".to_string(),
            kind: "app_mod".to_string(),
            title: "Nord Focus Mode".to_string(),
            subtitle: "Спокойный акцент #88C0D0".to_string(),
            category: "UI Theme".to_string(),
            json_payload: r##"{"theme_override":"nord","accent_override":"#88C0D0","corner_radius_override":12,"animation_speed_override":"smooth"}"##.to_string(),
        },
        WorkshopTemplate {
            id: "tpl-mod-clean-explorer".to_string(),
            kind: "mod".to_string(),
            title: "Classic Context Menu Mod".to_string(),
            subtitle: "Скриптовый/реестровый мод Explorer".to_string(),
            category: "Explorer".to_string(),
            json_payload: r#"{"kind":"windows_mod","restart_explorer":true,"description":"Возвращает классическое контекстное меню Windows 10"}"#.to_string(),
        },
    ]
}
