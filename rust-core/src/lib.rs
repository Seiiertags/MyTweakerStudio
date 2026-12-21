#![cfg(windows)]

mod auth;
mod hook_engine;
mod memory_file;
mod memory_lock;
mod native_mods;
mod notif_styler;
mod plugins_mtp;
mod power_tools;
#[cfg(test)]
mod regression_tests;
mod sysinfo;
mod tweaks;
mod win32;
mod workshop;

use memory_file::{
    capture_baseline_if_missing, capture_custom_ops_baseline, execute_custom_ops, load_memory,
    now_unix, push_history, read_custom_ops_state, restore_baseline_for_tweak,
    restore_entries_only, save_memory_atomic, sync_guard_tweak, AppCustomization, CustomProfile,
    CustomTweak, LocalAccount, MemoryFile, MiniAppConfig, WorkshopMod,
};
use power_tools::{measure_latency, run_trusted_installer, LatencySnapshot};
use serde::Serialize;
use std::ffi::{CStr, CString};
use std::fs;
use std::os::raw::c_char;
use std::path::{Path, PathBuf};
use tweaks::{
    execute_tweak_ops, find_tweak, is_side_effect_compatible, read_tweak_state, scan_all,
    AutomationPreset, TweakDef, TweakSnapshot, PRESETS,
};
use win32::{
    get_memory_status, get_system_info, notify_shell_change, optimize_ram, restart_explorer,
    run_powershell_silent, SystemInfo,
};

#[derive(Serialize)]
struct CustomTweakSnapshot {
    #[serde(flatten)]
    tweak: CustomTweak,
    state: i32,
}

#[derive(Serialize)]
struct DashboardPayload {
    system: SystemInfo,
    tweaks: Vec<TweakSnapshot>,
    custom_tweaks: Vec<CustomTweakSnapshot>,
    presets: &'static [AutomationPreset],
    memory: MemoryFile,
    memory_file_bytes: u64,
    memory_file_path: String,
}

#[derive(Serialize)]
struct RamSnapshot {
    total_ram_mb: u64,
    available_ram_mb: u64,
    memory_load_percent: u32,
    total_pagefile_mb: u64,
    available_pagefile_mb: u64,
}

#[derive(Serialize)]
struct OpResult {
    ok: bool,
    message: String,
    restart_explorer: bool,
    requires_reboot: bool,
    new_state: i32,
}

#[derive(Serialize)]
struct BatchItemResult {
    id: String,
    name: String,
    ok: bool,
    message: String,
}

#[derive(Serialize)]
struct BatchResult {
    ok: bool,
    applied_count: usize,
    failed_count: usize,
    restart_explorer: bool,
    requires_reboot: bool,
    items: Vec<BatchItemResult>,
    message: String,
}

#[derive(Serialize)]
struct SimpleResult {
    ok: bool,
    message: String,
}

#[derive(Serialize)]
struct RevertAllResult {
    ok: bool,
    message: String,
    restart_explorer: bool,
    requires_reboot: bool,
}

unsafe fn read_cstr(ptr: *const c_char) -> Result<String, String> {
    if ptr.is_null() {
        return Err("Передан пустой указатель строки".to_string());
    }
    unsafe { CStr::from_ptr(ptr) }
        .to_str()
        .map(|s| s.to_string())
        .map_err(|_| "Некорректная строка UTF-8".to_string())
}

fn to_cstr_json<T: Serialize>(val: &T) -> *mut c_char {
    let json = serde_json::to_string(val).unwrap_or_else(|e| {
        format!(r#"{{"ok":false,"message":"Ошибка сериализации JSON: {e}"}}"#)
    });
    CString::new(json)
        .unwrap_or_else(|_| CString::new(r#"{"ok":false,"message":"NUL byte"}"#).unwrap())
        .into_raw()
}

fn err_json(msg: &str) -> *mut c_char {
    to_cstr_json(&SimpleResult {
        ok: false,
        message: msg.to_string(),
    })
}

macro_rules! lock_memory {
    () => {
        match memory_lock::MemoryLock::acquire() {
            Ok(lock) => lock,
            Err(message) => return op_err(&message, -1),
        }
    };
}

fn op_err(msg: &str, new_state: i32) -> *mut c_char {
    to_cstr_json(&OpResult {
        ok: false,
        message: msg.to_string(),
        restart_explorer: false,
        requires_reboot: false,
        new_state,
    })
}

fn current_state_for_id(mem: &MemoryFile, id: &str) -> i32 {
    if let Some(bt) = find_tweak(id) {
        read_tweak_state(bt)
    } else if let Some(ct) = mem.custom_tweaks.iter().find(|x| x.id == id) {
        read_custom_ops_state(&ct.ops)
    } else if let Some(m) = mem.mods.iter().find(|x| x.id == id) {
        if m.enabled { 1 } else { 0 }
    } else {
        -1
    }
}

#[unsafe(no_mangle)]
pub unsafe extern "system" fn wts_free_cstr(ptr: *mut c_char) {
    if !ptr.is_null() {
        unsafe { drop(CString::from_raw(ptr)) };
    }
}

#[unsafe(no_mangle)]
pub unsafe extern "system" fn wts_get_system_details(memory_path: *const c_char) -> *mut c_char {
    let mem_path_str = match unsafe { read_cstr(memory_path) } {
        Ok(v) => v,
        Err(e) => return to_cstr_json(&sysinfo::SystemDetails::error(e)),
    };
    let details = sysinfo::collect_system_details(Path::new(&mem_path_str), &mem_path_str);
    to_cstr_json(&details)
}

#[unsafe(no_mangle)]
pub unsafe extern "system" fn wts_get_ram_info() -> *mut c_char {
    let (total_ram_mb, available_ram_mb, memory_load_percent, total_pagefile_mb, available_pagefile_mb) =
        get_memory_status();
    to_cstr_json(&RamSnapshot {
        total_ram_mb,
        available_ram_mb,
        memory_load_percent,
        total_pagefile_mb,
        available_pagefile_mb,
    })
}

#[unsafe(no_mangle)]
pub unsafe extern "system" fn wts_get_dashboard_json(memory_path: *const c_char) -> *mut c_char {
    let _memory_lock = lock_memory!();
    let mem_path_str = match unsafe { read_cstr(memory_path) } {
        Ok(p) => p,
        Err(e) => return err_json(&e),
    };
    let mem_path = PathBuf::from(&mem_path_str);
    let system = get_system_info();
    let mut memory = match load_memory(&mem_path) {
        Ok(m) => m,
        Err(e) => return err_json(&e),
    };
    if memory.os_display.is_empty() || memory.build != system.build || !mem_path.exists() {
        memory.os_display = system.os_display.clone();
        memory.build = system.build;
        if let Err(e) = save_memory_atomic(&mem_path, &memory) {
            return err_json(&e);
        }
    }
    let tweaks = scan_all(system.is_windows_11);
    let custom_tweaks = memory
        .custom_tweaks
        .iter()
        .cloned()
        .map(|tweak| {
            let state = read_custom_ops_state(&tweak.ops);
            CustomTweakSnapshot { tweak, state }
        })
        .collect();
    let bytes = fs::metadata(&mem_path).map(|m| m.len()).unwrap_or(0);

    to_cstr_json(&DashboardPayload {
        system,
        tweaks,
        custom_tweaks,
        presets: PRESETS,
        memory,
        memory_file_bytes: bytes,
        memory_file_path: mem_path_str,
    })
}

fn rollback_failed_new_baseline(mem: &mut MemoryFile, tweak: &TweakDef) {
    let has_multi_or_side_effect_changes = tweak.ops.len() > 1 || tweak.side_effect.is_some();
    if has_multi_or_side_effect_changes {
        let should_restore = mem
            .baselines
            .get(tweak.id)
            .map(|r| !r.entries.is_empty() || !r.task_states.is_empty() || !r.feature_states.is_empty() || r.side_effect_backup.is_some())
            .unwrap_or(false);
        if should_restore && restore_baseline_for_tweak(mem, tweak.id).is_err() {
            // A failed rollback must never discard the only recovery snapshot.
            return;
        }
    }
    mem.baselines.remove(tweak.id);
}

#[unsafe(no_mangle)]
pub unsafe extern "system" fn wts_apply_tweak(
    memory_path: *const c_char,
    tweak_id: *const c_char,
    enable: i32,
) -> *mut c_char {
    let _memory_lock = lock_memory!();
    let mem_path_str = match unsafe { read_cstr(memory_path) } {
        Ok(v) => v,
        Err(e) => return op_err(&e, -1),
    };
    let id = match unsafe { read_cstr(tweak_id) } {
        Ok(v) => v,
        Err(e) => return op_err(&e, -1),
    };

    let mem_path = Path::new(&mem_path_str);
    let mut mem = match load_memory(mem_path) {
        Ok(m) => m,
        Err(e) => {
            let cur = find_tweak(&id).map(read_tweak_state).unwrap_or(-1);
            return op_err(&e, cur);
        }
    };
    let enable_bool = enable != 0;

    if let Some(tweak) = find_tweak(&id) {
        let newly_captured = match capture_baseline_if_missing(&mut mem, tweak) {
            Ok(v) => v,
            Err(e) => {
                return op_err(&format!("Ошибка снимка в файл памяти: {e}"), read_tweak_state(tweak));
            }
        };

        if newly_captured {
            if let Err(e) = save_memory_atomic(mem_path, &mem) {
                return op_err(&format!("Cannot persist rollback snapshot; tweak was not applied: {e}"), read_tweak_state(tweak));
            }
        }
        if let Err(e) = execute_tweak_ops(tweak, enable_bool) {
            if newly_captured {
                rollback_failed_new_baseline(&mut mem, tweak);
            }
            push_history(&mut mem, "error", tweak.id, tweak.name, &e, false);
            let mut msg = e;
            if let Err(se) = save_memory_atomic(mem_path, &mem) {
                msg.push_str(&format!("; ошибка сохранения файла памяти: {se}"));
            }
            return op_err(&msg, read_tweak_state(tweak));
        }

        notify_shell_change();
        sync_guard_tweak(&mut mem, tweak.id, enable_bool);
        let label = if enable_bool { tweak.on_label } else { tweak.off_label };
        push_history(
            &mut mem,
            if enable_bool { "enable" } else { "disable" },
            tweak.id,
            tweak.name,
            &format!("Установлено: {label}"),
            true,
        );
        if let Err(e) = save_memory_atomic(mem_path, &mem) {
            return to_cstr_json(&OpResult {
                ok: false,
                message: format!("Твик применён, но не удалось обновить файл памяти: {e}"),
                restart_explorer: tweak.restart_explorer,
                requires_reboot: tweak.requires_reboot,
                new_state: read_tweak_state(tweak),
            });
        }

        return to_cstr_json(&OpResult {
            ok: true,
            message: format!("«{}» → {label}", tweak.name),
            restart_explorer: tweak.restart_explorer,
            requires_reboot: tweak.requires_reboot,
            new_state: read_tweak_state(tweak),
        });
    }

    if let Some(custom) = mem.custom_tweaks.iter().find(|c| c.id == id).cloned() {
        let newly_captured = match capture_custom_ops_baseline(&mut mem, &custom.id, &custom.name, &custom.ops) {
            Ok(v) => v,
            Err(e) => {
                return op_err(
                    &format!("Ошибка снимка в файл памяти: {e}"),
                    read_custom_ops_state(&custom.ops),
                );
            }
        };
        if newly_captured {
            if let Err(e) = save_memory_atomic(mem_path, &mem) {
                return op_err(&format!("Cannot persist rollback snapshot; tweak was not applied: {e}"), read_custom_ops_state(&custom.ops));
            }
        }
        if let Err(e) = execute_custom_ops(&custom.ops, enable_bool) {
            if newly_captured {
                let mut restored = true;
                if custom.ops.len() > 1 {
                    if let Some(rec) = mem.baselines.get(&custom.id).cloned() {
                        restored = restore_entries_only(&rec.entries).is_ok();
                    }
                }
                if restored { mem.baselines.remove(&custom.id); }
            }
            push_history(&mut mem, "error", &custom.id, &custom.name, &e, false);
            let mut msg = e;
            if let Err(se) = save_memory_atomic(mem_path, &mem) {
                msg.push_str(&format!("; ошибка сохранения файла памяти: {se}"));
            }
            return op_err(&msg, read_custom_ops_state(&custom.ops));
        }
        notify_shell_change();
        sync_guard_tweak(&mut mem, &custom.id, enable_bool);
        let st = read_custom_ops_state(&custom.ops);
        push_history(
            &mut mem,
            if enable_bool { "enable" } else { "disable" },
            &custom.id,
            &custom.name,
            if enable_bool { "Кастомный твик включён" } else { "Кастомный твик выключен" },
            true,
        );
        if let Err(e) = save_memory_atomic(mem_path, &mem) {
            return to_cstr_json(&OpResult {
                ok: false,
                message: format!("Твик применён, но не удалось обновить файл памяти: {e}"),
                restart_explorer: false,
                requires_reboot: false,
                new_state: st,
            });
        }
        return to_cstr_json(&OpResult {
            ok: true,
            message: format!("«{}» → {}", custom.name, if enable_bool { "Включено" } else { "Выключено" }),
            restart_explorer: false,
            requires_reboot: false,
            new_state: st,
        });
    }

    op_err("Неизвестный идентификатор твика", -1)
}

#[unsafe(no_mangle)]
pub unsafe extern "system" fn wts_apply_batch(
    memory_path: *const c_char,
    ids_json: *const c_char,
    enable: i32,
    profile_name: *const c_char,
) -> *mut c_char {
    let _memory_lock = lock_memory!();
    let batch_err = |msg: String| {
        to_cstr_json(&BatchResult {
            ok: false,
            applied_count: 0,
            failed_count: 0,
            restart_explorer: false,
            requires_reboot: false,
            items: Vec::new(),
            message: msg,
        })
    };

    let mem_path_str = match unsafe { read_cstr(memory_path) } {
        Ok(v) => v,
        Err(e) => return batch_err(e),
    };
    let ids_raw = match unsafe { read_cstr(ids_json) } {
        Ok(v) => v,
        Err(e) => return batch_err(e),
    };
    let profile = unsafe { read_cstr(profile_name) }.unwrap_or_else(|_| "Профиль автоматизации".to_string());
    let ids: Vec<String> = match serde_json::from_str(&ids_raw) {
        Ok(v) => v,
        Err(e) => return batch_err(format!("Некорректный список твиков: {e}")),
    };

    let sys = get_system_info();
    let mem_path = Path::new(&mem_path_str);
    let mut mem = match load_memory(mem_path) {
        Ok(m) => m,
        Err(e) => return batch_err(e),
    };
    let enable_bool = enable != 0;

    let mut applied = 0usize;
    let mut failed = 0usize;
    let mut need_explorer = false;
    let mut need_reboot = false;
    let mut items = Vec::with_capacity(ids.len());

    for id in &ids {
        let Some(tweak) = find_tweak(id) else {
            failed += 1;
            items.push(BatchItemResult {
                id: id.clone(),
                name: id.clone(),
                ok: false,
                message: "Неизвестный твик".to_string(),
            });
            continue;
        };

        if !tweak.os.matches(sys.is_windows_11) || !is_side_effect_compatible(tweak.side_effect) {
            let reason = if !tweak.os.matches(sys.is_windows_11) {
                "Пропущен (для другой версии Windows)"
            } else {
                "Пропущен (компонент отсутствует в системе)"
            };
            items.push(BatchItemResult {
                id: id.clone(),
                name: tweak.name.to_string(),
                ok: true,
                message: reason.to_string(),
            });
            continue;
        }

        let newly_captured = match capture_baseline_if_missing(&mut mem, tweak) {
            Ok(v) => v,
            Err(e) => {
                failed += 1;
                items.push(BatchItemResult {
                    id: id.clone(),
                    name: tweak.name.to_string(),
                    ok: false,
                    message: format!("Ошибка записи в файл памяти: {e}"),
                });
                continue;
            }
        };

        if newly_captured {
            if let Err(e) = save_memory_atomic(mem_path, &mem) {
                failed += 1;
                // Remove the uncommitted snapshot so a later duplicate ID cannot bypass persistence.
                mem.baselines.remove(tweak.id);
                items.push(BatchItemResult { id: id.clone(), name: tweak.name.to_string(), ok: false,
                    message: format!("Cannot persist rollback snapshot; tweak was not applied: {e}") });
                continue;
            }
        }
        match execute_tweak_ops(tweak, enable_bool) {
            Ok(()) => {
                applied += 1;
                sync_guard_tweak(&mut mem, tweak.id, enable_bool);
                if tweak.restart_explorer {
                    need_explorer = true;
                }
                if tweak.requires_reboot {
                    need_reboot = true;
                }
                items.push(BatchItemResult {
                    id: id.clone(),
                    name: tweak.name.to_string(),
                    ok: true,
                    message: if enable_bool {
                        tweak.on_label.to_string()
                    } else {
                        tweak.off_label.to_string()
                    },
                });
            }
            Err(e) => {
                if newly_captured {
                    rollback_failed_new_baseline(&mut mem, tweak);
                }
                failed += 1;
                items.push(BatchItemResult {
                    id: id.clone(),
                    name: tweak.name.to_string(),
                    ok: false,
                    message: e,
                });
            }
        }
    }

    if applied > 0 {
        notify_shell_change();
    }

    push_history(
        &mut mem,
        "batch",
        "automation",
        &profile,
        &format!("Применено: {applied}, ошибок: {failed}"),
        failed == 0,
    );
    let mut ok = failed == 0;
    let mut message = format!("Профиль «{profile}»: применено {applied}, ошибок {failed}");
    if let Err(e) = save_memory_atomic(mem_path, &mem) {
        ok = false;
        message.push_str(&format!("; ошибка сохранения файла памяти: {e}"));
    }

    to_cstr_json(&BatchResult {
        ok,
        applied_count: applied,
        failed_count: failed,
        restart_explorer: need_explorer,
        requires_reboot: need_reboot,
        items,
        message,
    })
}

#[unsafe(no_mangle)]
pub unsafe extern "system" fn wts_revert_tweak(
    memory_path: *const c_char,
    tweak_id: *const c_char,
) -> *mut c_char {
    let _memory_lock = lock_memory!();
    let mem_path_str = match unsafe { read_cstr(memory_path) } {
        Ok(v) => v,
        Err(e) => return op_err(&e, -1),
    };
    let id = match unsafe { read_cstr(tweak_id) } {
        Ok(v) => v,
        Err(e) => return op_err(&e, -1),
    };

    let mem_path = Path::new(&mem_path_str);
    let mut mem = match load_memory(mem_path) {
        Ok(m) => m,
        Err(e) => {
            let cur = find_tweak(&id).map(read_tweak_state).unwrap_or(-1);
            return op_err(&e, cur);
        }
    };
    let mod_restart = mem
        .mods
        .iter()
        .find(|m| m.id == id)
        .map(|m| m.restart_explorer)
        .unwrap_or(false);
    match restore_baseline_for_tweak(&mut mem, &id) {
        Ok(msg) => {
            sync_guard_tweak(&mut mem, &id, false);
            notify_shell_change();
            let t = find_tweak(&id);
            let new_state = current_state_for_id(&mem, &id);
            let restart_explorer = t.map(|x| x.restart_explorer).unwrap_or(mod_restart);
            let requires_reboot = t.map(|x| x.requires_reboot).unwrap_or(false);
            if let Err(e) = save_memory_atomic(mem_path, &mem) {
                return to_cstr_json(&OpResult {
                    ok: false,
                    message: format!("Параметр восстановлен, но не удалось обновить файл памяти: {e}"),
                    restart_explorer,
                    requires_reboot,
                    new_state,
                });
            }
            to_cstr_json(&OpResult {
                ok: true,
                message: msg,
                restart_explorer,
                requires_reboot,
                new_state,
            })
        }
        Err(e) => {
            let cur = current_state_for_id(&mem, &id);
            op_err(&e, cur)
        }
    }
}

#[unsafe(no_mangle)]
pub unsafe extern "system" fn wts_revert_all(memory_path: *const c_char) -> *mut c_char {
    let _memory_lock = lock_memory!();
    let revert_err = |msg: String| {
        to_cstr_json(&RevertAllResult {
            ok: false,
            message: msg,
            restart_explorer: false,
            requires_reboot: false,
        })
    };

    let mem_path_str = match unsafe { read_cstr(memory_path) } {
        Ok(v) => v,
        Err(e) => return revert_err(e),
    };
    let mem_path = Path::new(&mem_path_str);
    let mut mem = match load_memory(mem_path) {
        Ok(m) => m,
        Err(e) => return revert_err(e),
    };
    let keys: Vec<String> = mem.baselines.keys().cloned().collect();
    if keys.is_empty() {
        return to_cstr_json(&RevertAllResult {
            ok: true,
            message: "В файле памяти пока нет изменённых параметров".to_string(),
            restart_explorer: false,
            requires_reboot: false,
        });
    }

    let mut restored = 0usize;
    let mut failed = 0usize;
    let mut need_explorer = false;
    let mut need_reboot = false;
    for id in keys {
        let bt = find_tweak(&id);
        let mod_item = mem.mods.iter().find(|m| m.id == id).cloned();
        let title = mem
            .baselines
            .get(&id)
            .map(|b| b.tweak_name.clone())
            .filter(|s| !s.is_empty())
            .unwrap_or_else(|| id.clone());
        match restore_baseline_for_tweak(&mut mem, &id) {
            Ok(_) => {
                restored += 1;
                if bt.map(|x| x.restart_explorer).unwrap_or(false)
                    || mod_item.as_ref().map(|m| m.restart_explorer).unwrap_or(false)
                {
                    need_explorer = true;
                }
                if bt.map(|x| x.requires_reboot).unwrap_or(false) {
                    need_reboot = true;
                }
            }
            Err(e) => {
                failed += 1;
                push_history(&mut mem, "restore_error", &id, &title, &e, false);
            }
        }
    }
    if restored > 0 {
        notify_shell_change();
    }
    let mut ok = failed == 0;
    let mut message = format!("Откат из файла памяти: восстановлено {restored}, ошибок {failed}");
    if failed == 0 {
        mem.active_guard_tweaks.clear();
    }
    if let Err(e) = save_memory_atomic(mem_path, &mem) {
        ok = false;
        message.push_str(&format!("; ошибка сохранения файла памяти: {e}"));
    }

    to_cstr_json(&RevertAllResult {
        ok,
        message,
        restart_explorer: need_explorer,
        requires_reboot: need_reboot,
    })
}

#[unsafe(no_mangle)]
pub unsafe extern "system" fn wts_save_customization(
    memory_path: *const c_char,
    customization_json: *const c_char,
) -> *mut c_char {
    let _memory_lock = lock_memory!();
    let mem_path_str = match unsafe { read_cstr(memory_path) } {
        Ok(v) => v,
        Err(e) => return err_json(&e),
    };
    let raw = match unsafe { read_cstr(customization_json) } {
        Ok(v) => v,
        Err(e) => return err_json(&e),
    };
    let custom: AppCustomization = match serde_json::from_str(&raw) {
        Ok(v) => v,
        Err(e) => return err_json(&format!("Некорректный JSON настроек: {e}")),
    };
    let mem_path = Path::new(&mem_path_str);
    let mut mem = match load_memory(mem_path) {
        Ok(m) => m,
        Err(e) => return err_json(&e),
    };
    mem.customization = custom;
    match save_memory_atomic(mem_path, &mem) {
        Ok(()) => to_cstr_json(&SimpleResult {
            ok: true,
            message: "Кастомизация сохранена в файл памяти".to_string(),
        }),
        Err(e) => err_json(&e),
    }
}

#[unsafe(no_mangle)]
pub unsafe extern "system" fn wts_save_custom_profile(
    memory_path: *const c_char,
    profile_json: *const c_char,
) -> *mut c_char {
    let _memory_lock = lock_memory!();
    let mem_path_str = match unsafe { read_cstr(memory_path) } {
        Ok(v) => v,
        Err(e) => return err_json(&e),
    };
    let raw = match unsafe { read_cstr(profile_json) } {
        Ok(v) => v,
        Err(e) => return err_json(&e),
    };
    let profile: CustomProfile = match serde_json::from_str(&raw) {
        Ok(v) => v,
        Err(e) => return err_json(&format!("Некорректный профиль: {e}")),
    };
    let mem_path = Path::new(&mem_path_str);
    let mut mem = match load_memory(mem_path) {
        Ok(m) => m,
        Err(e) => return err_json(&e),
    };
    if let Some(existing) = mem.custom_profiles.iter_mut().find(|p| p.id == profile.id) {
        *existing = profile;
    } else {
        mem.custom_profiles.push(profile);
    }
    match save_memory_atomic(mem_path, &mem) {
        Ok(()) => to_cstr_json(&SimpleResult {
            ok: true,
            message: "Профиль сохранён в файл памяти".to_string(),
        }),
        Err(e) => err_json(&e),
    }
}

#[unsafe(no_mangle)]
pub unsafe extern "system" fn wts_delete_custom_profile(
    memory_path: *const c_char,
    profile_id: *const c_char,
) -> *mut c_char {
    let _memory_lock = lock_memory!();
    let mem_path_str = match unsafe { read_cstr(memory_path) } {
        Ok(v) => v,
        Err(e) => return err_json(&e),
    };
    let id = match unsafe { read_cstr(profile_id) } {
        Ok(v) => v,
        Err(e) => return err_json(&e),
    };
    let mem_path = Path::new(&mem_path_str);
    let mut mem = match load_memory(mem_path) {
        Ok(m) => m,
        Err(e) => return err_json(&e),
    };
    mem.custom_profiles.retain(|p| p.id != id);
    match save_memory_atomic(mem_path, &mem) {
        Ok(()) => to_cstr_json(&SimpleResult {
            ok: true,
            message: "Профиль удалён".to_string(),
        }),
        Err(e) => err_json(&e),
    }
}

#[unsafe(no_mangle)]
pub unsafe extern "system" fn wts_toggle_favorite(
    memory_path: *const c_char,
    tweak_id: *const c_char,
) -> *mut c_char {
    let _memory_lock = lock_memory!();
    let mem_path_str = match unsafe { read_cstr(memory_path) } {
        Ok(v) => v,
        Err(e) => return err_json(&e),
    };
    let id = match unsafe { read_cstr(tweak_id) } {
        Ok(v) => v,
        Err(e) => return err_json(&e),
    };
    let mem_path = Path::new(&mem_path_str);
    let mut mem = match load_memory(mem_path) {
        Ok(m) => m,
        Err(e) => return err_json(&e),
    };
    if mem.favorites.iter().any(|x| x == &id) {
        mem.favorites.retain(|x| x != &id);
    } else {
        mem.favorites.push(id);
    }
    match save_memory_atomic(mem_path, &mem) {
        Ok(()) => to_cstr_json(&SimpleResult {
            ok: true,
            message: "Избранное обновлено".to_string(),
        }),
        Err(e) => err_json(&e),
    }
}

#[unsafe(no_mangle)]
pub unsafe extern "system" fn wts_clear_history(memory_path: *const c_char) -> *mut c_char {
    let _memory_lock = lock_memory!();
    let mem_path_str = match unsafe { read_cstr(memory_path) } {
        Ok(v) => v,
        Err(e) => return err_json(&e),
    };
    let mem_path = Path::new(&mem_path_str);
    let mut mem = match load_memory(mem_path) {
        Ok(m) => m,
        Err(e) => return err_json(&e),
    };
    mem.history.clear();
    match save_memory_atomic(mem_path, &mem) {
        Ok(()) => to_cstr_json(&SimpleResult {
            ok: true,
            message: "Журнал истории очищен (исходные снимки сохранены)".to_string(),
        }),
        Err(e) => err_json(&e),
    }
}

#[unsafe(no_mangle)]
pub unsafe extern "system" fn wts_optimize_ram(memory_path: *const c_char) -> *mut c_char {
    let _memory_lock = lock_memory!();
    let res = optimize_ram();
    if let Ok(mem_path_str) = unsafe { read_cstr(memory_path) } {
        let mem_path = Path::new(&mem_path_str);
        if let Ok(mut mem) = load_memory(mem_path) {
            push_history(
                &mut mem,
                "ram",
                "ram-trim",
                "Оптимизация RAM",
                &format!(
                    "Обработано процессов: {}, освобождено: {} МБ ({}% → {}%)",
                    res.processes_trimmed,
                    res.freed_mb.max(0),
                    res.memory_load_before,
                    res.memory_load_after
                ),
                true,
            );
            let _ = save_memory_atomic(mem_path, &mem);
        }
    }
    to_cstr_json(&res)
}

#[unsafe(no_mangle)]
pub unsafe extern "system" fn wts_restart_explorer() -> *mut c_char {
    match restart_explorer() {
        Ok(()) => to_cstr_json(&SimpleResult {
            ok: true,
            message: "Проводник Windows перезапущен".to_string(),
        }),
        Err(e) => err_json(&e),
    }
}

#[unsafe(no_mangle)]
pub unsafe extern "system" fn wts_migrate_memory(
    old_path: *const c_char,
    new_path: *const c_char,
) -> *mut c_char {
    let _memory_lock = lock_memory!();
    let old_s = match unsafe { read_cstr(old_path) } {
        Ok(v) => v,
        Err(e) => return err_json(&e),
    };
    let new_s = match unsafe { read_cstr(new_path) } {
        Ok(v) => v,
        Err(e) => return err_json(&e),
    };
    let mem = match load_memory(Path::new(&old_s)) {
        Ok(m) => m,
        Err(e) => return err_json(&e),
    };
    match save_memory_atomic(Path::new(&new_s), &mem) {
        Ok(()) => to_cstr_json(&SimpleResult {
            ok: true,
            message: format!("Файл памяти перенесён в {new_s}"),
        }),
        Err(e) => err_json(&e),
    }
}

// ==================== LOCAL ACCOUNTS & WORKSHOP ====================

#[unsafe(no_mangle)]
pub unsafe extern "system" fn wts_save_account(
    memory_path: *const c_char,
    account_json: *const c_char,
    activate: i32,
) -> *mut c_char {
    let _memory_lock = lock_memory!();
    let mem_path_str = match unsafe { read_cstr(memory_path) } {
        Ok(v) => v,
        Err(e) => return err_json(&e),
    };
    let raw = match unsafe { read_cstr(account_json) } {
        Ok(v) => v,
        Err(e) => return err_json(&e),
    };
    let mut acc: LocalAccount = match serde_json::from_str(&raw) {
        Ok(v) => v,
        Err(e) => return err_json(&format!("Некорректные данные аккаунта: {e}")),
    };
    if acc.created_unix == 0 {
        acc.created_unix = now_unix();
    }

    let mem_path = Path::new(&mem_path_str);
    let mut mem = match load_memory(mem_path) {
        Ok(m) => m,
        Err(e) => return err_json(&e),
    };
    if let Some(existing) = mem.accounts.iter_mut().find(|a| a.id == acc.id) {
        *existing = acc.clone();
    } else {
        mem.accounts.push(acc.clone());
    }
    if activate != 0 {
        mem.active_account_id = acc.id.clone();
    }
    match save_memory_atomic(mem_path, &mem) {
        Ok(()) => to_cstr_json(&SimpleResult {
            ok: true,
            message: format!("Локальный аккаунт «{}» активен", acc.username),
        }),
        Err(e) => err_json(&e),
    }
}

#[unsafe(no_mangle)]
pub unsafe extern "system" fn wts_set_active_account(
    memory_path: *const c_char,
    account_id: *const c_char,
) -> *mut c_char {
    let _memory_lock = lock_memory!();
    let mem_path_str = match unsafe { read_cstr(memory_path) } {
        Ok(v) => v,
        Err(e) => return err_json(&e),
    };
    let id = match unsafe { read_cstr(account_id) } {
        Ok(v) => v,
        Err(e) => return err_json(&e),
    };
    let mem_path = Path::new(&mem_path_str);
    let mut mem = match load_memory(mem_path) {
        Ok(m) => m,
        Err(e) => return err_json(&e),
    };
    mem.active_account_id = id;
    match save_memory_atomic(mem_path, &mem) {
        Ok(()) => to_cstr_json(&SimpleResult {
            ok: true,
            message: "Активная учётная запись переключена".to_string(),
        }),
        Err(e) => err_json(&e),
    }
}

#[unsafe(no_mangle)]
pub unsafe extern "system" fn wts_save_custom_tweak(
    memory_path: *const c_char,
    tweak_json: *const c_char,
) -> *mut c_char {
    let _memory_lock = lock_memory!();
    let mem_path_str = match unsafe { read_cstr(memory_path) } {
        Ok(v) => v,
        Err(e) => return err_json(&e),
    };
    let raw = match unsafe { read_cstr(tweak_json) } {
        Ok(v) => v,
        Err(e) => return err_json(&e),
    };
    let mut tweak: CustomTweak = match serde_json::from_str(&raw) {
        Ok(v) => v,
        Err(e) => return err_json(&format!("Некорректный формат твика: {e}")),
    };
    if tweak.created_unix == 0 {
        tweak.created_unix = now_unix();
    }
    let mem_path = Path::new(&mem_path_str);
    let mut mem = match load_memory(mem_path) {
        Ok(m) => m,
        Err(e) => return err_json(&e),
    };
    if let Some(ex) = mem.custom_tweaks.iter_mut().find(|x| x.id == tweak.id) {
        *ex = tweak.clone();
    } else {
        mem.custom_tweaks.push(tweak.clone());
    }
    match save_memory_atomic(mem_path, &mem) {
        Ok(()) => to_cstr_json(&SimpleResult {
            ok: true,
            message: format!("Кастомный твик «{}» загружен в локальный каталог", tweak.name),
        }),
        Err(e) => err_json(&e),
    }
}

#[unsafe(no_mangle)]
pub unsafe extern "system" fn wts_delete_custom_tweak(
    memory_path: *const c_char,
    tweak_id: *const c_char,
) -> *mut c_char {
    let _memory_lock = lock_memory!();
    let mem_path_str = match unsafe { read_cstr(memory_path) } {
        Ok(v) => v,
        Err(e) => return err_json(&e),
    };
    let id = match unsafe { read_cstr(tweak_id) } {
        Ok(v) => v,
        Err(e) => return err_json(&e),
    };
    let mem_path = Path::new(&mem_path_str);
    let mut mem = match load_memory(mem_path) {
        Ok(m) => m,
        Err(e) => return err_json(&e),
    };
    mem.custom_tweaks.retain(|x| x.id != id);
    match save_memory_atomic(mem_path, &mem) {
        Ok(()) => to_cstr_json(&SimpleResult {
            ok: true,
            message: "Кастомный твик удалён".to_string(),
        }),
        Err(e) => err_json(&e),
    }
}

#[unsafe(no_mangle)]
pub unsafe extern "system" fn wts_save_mod(
    memory_path: *const c_char,
    mod_json: *const c_char,
) -> *mut c_char {
    let _memory_lock = lock_memory!();
    let mem_path_str = match unsafe { read_cstr(memory_path) } {
        Ok(v) => v,
        Err(e) => return err_json(&e),
    };
    let raw = match unsafe { read_cstr(mod_json) } {
        Ok(v) => v,
        Err(e) => return err_json(&e),
    };
    let mut item: WorkshopMod = match serde_json::from_str(&raw) {
        Ok(v) => v,
        Err(e) => return err_json(&format!("Некорректный формат мода: {e}")),
    };
    if item.created_unix == 0 {
        item.created_unix = now_unix();
    }
    let mem_path = Path::new(&mem_path_str);
    let mut mem = match load_memory(mem_path) {
        Ok(m) => m,
        Err(e) => return err_json(&e),
    };
    if let Some(ex) = mem.mods.iter_mut().find(|x| x.id == item.id) {
        *ex = item.clone();
    } else {
        mem.mods.push(item.clone());
    }
    match save_memory_atomic(mem_path, &mem) {
        Ok(()) => to_cstr_json(&SimpleResult {
            ok: true,
            message: format!("Мод «{}» сохранён в локальную мастерскую", item.name),
        }),
        Err(e) => err_json(&e),
    }
}

#[unsafe(no_mangle)]
pub unsafe extern "system" fn wts_toggle_mod(
    memory_path: *const c_char,
    mod_id: *const c_char,
    enable: i32,
) -> *mut c_char {
    let _memory_lock = lock_memory!();
    let mem_path_str = match unsafe { read_cstr(memory_path) } {
        Ok(v) => v,
        Err(e) => return op_err(&e, -1),
    };
    let id = match unsafe { read_cstr(mod_id) } {
        Ok(v) => v,
        Err(e) => return op_err(&e, -1),
    };
    let mem_path = Path::new(&mem_path_str);
    let mut mem = match load_memory(mem_path) {
        Ok(m) => m,
        Err(e) => return op_err(&e, -1),
    };
    let Some(idx) = mem.mods.iter().position(|x| x.id == id) else {
        return op_err("Мод не найден", -1);
    };
    let enable_bool = enable != 0;
    let item = mem.mods[idx].clone();
    let prev_state = if item.enabled { 1 } else { 0 };

    if item.kind == "windows_mod" {
        if enable_bool {
            if let Err(e) = capture_custom_ops_baseline(&mut mem, &item.id, &item.name, &item.ops) {
                return op_err(&e, prev_state);
            }
            if let Err(e) = save_memory_atomic(mem_path, &mem) {
                return op_err(&format!("Cannot persist rollback snapshot; mod was not applied: {e}"), prev_state);
            }
            if let Err(e) = execute_custom_ops(&item.ops, true) {
                if !item.ops.is_empty() && mem.baselines.contains_key(&item.id) {
                    let _ = restore_baseline_for_tweak(&mut mem, &item.id);
                }
                push_history(&mut mem, "error", &item.id, &item.name, &e, false);
                let mut msg = e;
                if let Err(se) = save_memory_atomic(mem_path, &mem) {
                    msg.push_str(&format!("; ошибка сохранения файла памяти: {se}"));
                }
                let cur_state = if mem.mods[idx].enabled { 1 } else { 0 };
                return op_err(&msg, cur_state);
            }
            if !item.script_on.trim().is_empty() {
                if let Err(e) = run_powershell_silent(&item.script_on) {
                    let mut msg = e;
                    if !item.ops.is_empty() && mem.baselines.contains_key(&item.id) {
                        if let Err(re) = restore_baseline_for_tweak(&mut mem, &item.id) {
                            msg.push_str(&format!("; ошибка отката операций мода: {re}"));
                        }
                    }
                    push_history(&mut mem, "error", &item.id, &item.name, &msg, false);
                    if let Err(se) = save_memory_atomic(mem_path, &mem) {
                        msg.push_str(&format!("; ошибка сохранения файла памяти: {se}"));
                    }
                    let cur_state = if mem.mods[idx].enabled { 1 } else { 0 };
                    return op_err(&msg, cur_state);
                }
            }
        } else {
            if !item.script_off.trim().is_empty() {
                if let Err(e) = run_powershell_silent(&item.script_off) {
                    let mut msg = e;
                    push_history(&mut mem, "error", &item.id, &item.name, &msg, false);
                    if let Err(se) = save_memory_atomic(mem_path, &mem) {
                        msg.push_str(&format!("; ошибка сохранения файла памяти: {se}"));
                    }
                    return op_err(&msg, prev_state);
                }
            }
            if mem.baselines.contains_key(&item.id) {
                if let Err(e) = restore_baseline_for_tweak(&mut mem, &item.id) {
                    let mut msg = e;
                    push_history(&mut mem, "error", &item.id, &item.name, &msg, false);
                    if let Err(se) = save_memory_atomic(mem_path, &mem) {
                        msg.push_str(&format!("; ошибка сохранения файла памяти: {se}"));
                    }
                    return op_err(&msg, prev_state);
                }
            } else if !item.ops.is_empty() {
                if let Err(e) = execute_custom_ops(&item.ops, false) {
                    let mut msg = e;
                    push_history(&mut mem, "error", &item.id, &item.name, &msg, false);
                    if let Err(se) = save_memory_atomic(mem_path, &mem) {
                        msg.push_str(&format!("; ошибка сохранения файла памяти: {se}"));
                    }
                    return op_err(&msg, prev_state);
                }
            }
        }
        notify_shell_change();
    }

    mem.mods[idx].enabled = enable_bool;
    push_history(
        &mut mem,
        if enable_bool { "mod_on" } else { "mod_off" },
        &item.id,
        &item.name,
        if enable_bool { "Мод активирован" } else { "Мод отключён" },
        true,
    );
    let target_state = if enable_bool { 1 } else { 0 };
    if let Err(e) = save_memory_atomic(mem_path, &mem) {
        let reported_state = if item.kind == "app_mod" {
            prev_state
        } else {
            target_state
        };
        return to_cstr_json(&OpResult {
            ok: false,
            message: format!("Мод «{}» переключён, но не удалось обновить файл памяти: {e}", item.name),
            restart_explorer: item.restart_explorer,
            requires_reboot: false,
            new_state: reported_state,
        });
    }

    to_cstr_json(&OpResult {
        ok: true,
        message: format!(
            "Мод «{}» {}",
            item.name,
            if enable_bool { "включён" } else { "отключён" }
        ),
        restart_explorer: item.restart_explorer,
        requires_reboot: false,
        new_state: target_state,
    })
}

#[unsafe(no_mangle)]
pub unsafe extern "system" fn wts_delete_mod(
    memory_path: *const c_char,
    mod_id: *const c_char,
) -> *mut c_char {
    let _memory_lock = lock_memory!();
    let mem_path_str = match unsafe { read_cstr(memory_path) } {
        Ok(v) => v,
        Err(e) => return err_json(&e),
    };
    let id = match unsafe { read_cstr(mod_id) } {
        Ok(v) => v,
        Err(e) => return err_json(&e),
    };
    let mem_path = Path::new(&mem_path_str);
    let mut mem = match load_memory(mem_path) {
        Ok(m) => m,
        Err(e) => return err_json(&e),
    };
    mem.mods.retain(|x| x.id != id);
    match save_memory_atomic(mem_path, &mem) {
        Ok(()) => to_cstr_json(&SimpleResult {
            ok: true,
            message: "Мод удалён из локальной мастерской".to_string(),
        }),
        Err(e) => err_json(&e),
    }
}

// ==================== NATIVE HOOK ENGINE & MINI-APPS ====================

#[unsafe(no_mangle)]
pub unsafe extern "system" fn wts_validate_mod_dll(dll_path: *const c_char) -> *mut c_char {
    let path = match unsafe { read_cstr(dll_path) } {
        Ok(v) => v,
        Err(e) => return err_json(&e),
    };
    to_cstr_json(&hook_engine::validate_mod_dll(&path))
}

#[unsafe(no_mangle)]
pub unsafe extern "system" fn wts_compile_mod_cpp(
    source_code: *const c_char,
    mod_id: *const c_char,
    out_dll_path: *const c_char,
    compiler_opts: *const c_char,
) -> *mut c_char {
    let src = match unsafe { read_cstr(source_code) } {
        Ok(v) => v,
        Err(e) => return err_json(&e),
    };
    let id = match unsafe { read_cstr(mod_id) } {
        Ok(v) => v,
        Err(e) => return err_json(&e),
    };
    let out = match unsafe { read_cstr(out_dll_path) } {
        Ok(v) => v,
        Err(e) => return err_json(&e),
    };
    let opts = unsafe { read_cstr(compiler_opts) }.unwrap_or_default();
    to_cstr_json(&hook_engine::compile_mod_cpp(&src, &id, &out, &opts))
}

#[unsafe(no_mangle)]
pub unsafe extern "system" fn wts_attach_native_mod(
    mod_id: *const c_char,
    dll_path: *const c_char,
    include_json: *const c_char,
    exclude_json: *const c_char,
    settings_json: *const c_char,
    target_pid: u32,
) -> *mut c_char {
    let id = match unsafe { read_cstr(mod_id) } {
        Ok(v) => v,
        Err(e) => return err_json(&e),
    };
    let path = match unsafe { read_cstr(dll_path) } {
        Ok(v) => v,
        Err(e) => return err_json(&e),
    };
    let inc_raw = unsafe { read_cstr(include_json) }.unwrap_or_else(|_| "[]".to_string());
    let exc_raw = unsafe { read_cstr(exclude_json) }.unwrap_or_else(|_| "[]".to_string());
    let settings = unsafe { read_cstr(settings_json) }.unwrap_or_else(|_| "{}".to_string());
    let includes: Vec<String> = serde_json::from_str(&inc_raw).unwrap_or_default();
    let excludes: Vec<String> = serde_json::from_str(&exc_raw).unwrap_or_default();
    to_cstr_json(&hook_engine::attach_native_mod(
        &id, &path, &includes, &excludes, &settings, target_pid,
    ))
}

#[unsafe(no_mangle)]
pub unsafe extern "system" fn wts_detach_native_mod(
    dll_path: *const c_char,
    target_pid: u32,
) -> *mut c_char {
    let path = match unsafe { read_cstr(dll_path) } {
        Ok(v) => v,
        Err(e) => return err_json(&e),
    };
    to_cstr_json(&hook_engine::detach_native_mod(&path, target_pid))
}

#[unsafe(no_mangle)]
pub unsafe extern "system" fn wts_get_native_mod_logs(
    mod_id: *const c_char,
    dll_path: *const c_char,
) -> *mut c_char {
    let id = unsafe { read_cstr(mod_id) }.unwrap_or_default();
    let path = unsafe { read_cstr(dll_path) }.unwrap_or_default();
    to_cstr_json(&hook_engine::get_native_mod_logs(&id, &path))
}

#[unsafe(no_mangle)]
pub unsafe extern "system" fn wts_list_processes() -> *mut c_char {
    to_cstr_json(&hook_engine::list_running_processes())
}

#[unsafe(no_mangle)]
pub unsafe extern "system" fn wts_set_safe_mode(enabled: i32) -> *mut c_char {
    let val: u32 = if enabled != 0 { 1 } else { 0 };
    match win32::reg_write(
        win32::HKEY_CURRENT_USER,
        "Software\\MyTweakerStudio",
        "SafeMode",
        win32::REG_DWORD,
        &val.to_le_bytes(),
    ) {
        Ok(()) => to_cstr_json(&SimpleResult {
            ok: true,
            message: if val == 1 {
                "Безопасный режим (Safe Mode) включён: нативные хуки приостановлены".to_string()
            } else {
                "Безопасный режим отключён".to_string()
            },
        }),
        Err(e) => err_json(&e),
    }
}

#[unsafe(no_mangle)]
pub unsafe extern "system" fn wts_save_mini_app(
    memory_path: *const c_char,
    mini_app_json: *const c_char,
) -> *mut c_char {
    let _memory_lock = lock_memory!();
    let mem_path_str = match unsafe { read_cstr(memory_path) } {
        Ok(v) => v,
        Err(e) => return err_json(&e),
    };
    let raw = match unsafe { read_cstr(mini_app_json) } {
        Ok(v) => v,
        Err(e) => return err_json(&e),
    };
    let mut app: MiniAppConfig = match serde_json::from_str(&raw) {
        Ok(v) => v,
        Err(e) => return err_json(&format!("Некорректная конфигурация мини-приложения: {e}")),
    };
    if app.created_at == 0 {
        app.created_at = now_unix();
    }
    let mem_path = Path::new(&mem_path_str);
    let mut mem = match load_memory(mem_path) {
        Ok(m) => m,
        Err(e) => return err_json(&e),
    };
    if let Some(ex) = mem.mini_apps.iter_mut().find(|x| x.id == app.id) {
        *ex = app.clone();
    } else {
        mem.mini_apps.push(app.clone());
    }
    match save_memory_atomic(mem_path, &mem) {
        Ok(()) => to_cstr_json(&SimpleResult {
            ok: true,
            message: format!("Мини-приложение «{}» сохранено в Мастерскую", app.name),
        }),
        Err(e) => err_json(&e),
    }
}

#[unsafe(no_mangle)]
pub unsafe extern "system" fn wts_delete_mini_app(
    memory_path: *const c_char,
    app_id: *const c_char,
) -> *mut c_char {
    let _memory_lock = lock_memory!();
    let mem_path_str = match unsafe { read_cstr(memory_path) } {
        Ok(v) => v,
        Err(e) => return err_json(&e),
    };
    let id = match unsafe { read_cstr(app_id) } {
        Ok(v) => v,
        Err(e) => return err_json(&e),
    };
    let mem_path = Path::new(&mem_path_str);
    let mut mem = match load_memory(mem_path) {
        Ok(m) => m,
        Err(e) => return err_json(&e),
    };
    mem.mini_apps.retain(|x| x.id != id);
    match save_memory_atomic(mem_path, &mem) {
        Ok(()) => to_cstr_json(&SimpleResult {
            ok: true,
            message: "Мини-приложение удалено".to_string(),
        }),
        Err(e) => err_json(&e),
    }
}

#[derive(Serialize)]
pub struct RecoveryStatusResult {
    ok: bool,
    triggered: bool,
    reason: String,
    folder_path: String,
    files_created: Vec<String>,
    message: String,
}

pub fn check_and_prepare_recovery(
    mem_path: &Path,
    desktop_dir_override: &str,
    simulate_trigger: bool,
) -> RecoveryStatusResult {
    unsafe extern "system" {
        fn GetSystemMetrics(nIndex: i32) -> i32;
    }
    const SM_CLEANBOOT: i32 = 67;

    let safe_boot_val = unsafe { GetSystemMetrics(SM_CLEANBOOT) };
    let crash_flag = mem_path
        .parent()
        .map(|p| p.join("crash_recovery.flag").exists())
        .unwrap_or(false);

    let reason = if safe_boot_val != 0 {
        "safe_mode"
    } else if crash_flag {
        "unexpected_crash"
    } else if simulate_trigger {
        "simulated_recovery"
    } else {
        "normal_boot"
    };

    if reason == "normal_boot" {
        return RecoveryStatusResult {
            ok: true,
            triggered: false,
            reason: reason.to_string(),
            folder_path: String::new(),
            files_created: Vec::new(),
            message: "Система работает в обычном режиме; папка восстановления на рабочем столе не создавалась."
                .to_string(),
        };
    }

    let mem = match load_memory(mem_path) {
        Ok(m) => m,
        Err(e) => {
            return RecoveryStatusResult {
                ok: false,
                triggered: false,
                reason: reason.to_string(),
                folder_path: String::new(),
                files_created: Vec::new(),
                message: e,
            };
        }
    };

    if mem.baselines.is_empty() {
        return RecoveryStatusResult {
            ok: true,
            triggered: false,
            reason: reason.to_string(),
            folder_path: String::new(),
            files_created: Vec::new(),
            message: "Активных изменений реестра для аварийного отката нет.".to_string(),
        };
    }

    let desktop_dir = if !desktop_dir_override.trim().is_empty() {
        PathBuf::from(desktop_dir_override.trim())
    } else if let Ok(up) = std::env::var("USERPROFILE") {
        PathBuf::from(up).join("Desktop")
    } else {
        return RecoveryStatusResult {
            ok: false,
            triggered: false,
            reason: reason.to_string(),
            folder_path: String::new(),
            files_created: Vec::new(),
            message: "Не удалось определить путь к рабочему столу.".to_string(),
        };
    };

    let bundle_dir = desktop_dir.join("MyTweakerStudio_Recovery");
    if let Err(e) = fs::create_dir_all(&bundle_dir) {
        return RecoveryStatusResult {
            ok: false,
            triggered: false,
            reason: reason.to_string(),
            folder_path: String::new(),
            files_created: Vec::new(),
            message: format!("Не удалось создать папку восстановления: {e}"),
        };
    }

    let (reg, bat, readme) = memory_file::build_recovery_bundle_files(&mem);
    let reg_path = bundle_dir.join("01_rollback_all.reg");
    let bat_path = bundle_dir.join("02_rollback_all.bat");
    let readme_path = bundle_dir.join("README_RECOVERY.txt");

    if let Err(e) = fs::write(&reg_path, reg.as_bytes())
        .and_then(|_| fs::write(&bat_path, bat.as_bytes()))
        .and_then(|_| fs::write(&readme_path, readme.as_bytes()))
    {
        return RecoveryStatusResult {
            ok: false,
            triggered: false,
            reason: reason.to_string(),
            folder_path: bundle_dir.to_string_lossy().to_string(),
            files_created: Vec::new(),
            message: format!("Ошибка записи файлов восстановления: {e}"),
        };
    }

    if crash_flag {
        if let Some(p) = mem_path.parent() {
            let _ = fs::remove_file(p.join("crash_recovery.flag"));
        }
    }

    RecoveryStatusResult {
        ok: true,
        triggered: true,
        reason: reason.to_string(),
        folder_path: bundle_dir.to_string_lossy().to_string(),
        files_created: vec![
            reg_path.to_string_lossy().to_string(),
            bat_path.to_string_lossy().to_string(),
            readme_path.to_string_lossy().to_string(),
        ],
        message: format!(
            "Подготовлена папка аварийного отката на рабочем столе ({})",
            bundle_dir.display()
        ),
    }
}

#[unsafe(no_mangle)]
pub unsafe extern "system" fn wts_check_and_prepare_recovery(
    memory_path: *const c_char,
    desktop_dir_override: *const c_char,
    simulate_trigger: i32,
) -> *mut c_char {
    let mem_path_str = match unsafe { read_cstr(memory_path) } {
        Ok(v) => v,
        Err(e) => return err_json(&e),
    };
    let desktop_str = unsafe { read_cstr(desktop_dir_override) }.unwrap_or_default();
    to_cstr_json(&check_and_prepare_recovery(
        Path::new(&mem_path_str),
        &desktop_str,
        simulate_trigger != 0,
    ))
}

#[derive(Serialize)]
struct ReapplyGuardResult {
    ok: bool,
    checked_count: usize,
    drifted_ids: Vec<String>,
    restored_ids: Vec<String>,
    failed_ids: Vec<String>,
    message: String,
}

#[unsafe(no_mangle)]
pub unsafe extern "system" fn wts_measure_latency() -> *mut c_char {
    to_cstr_json(&measure_latency())
}

#[unsafe(no_mangle)]
pub unsafe extern "system" fn wts_save_latency_before(
    memory_path: *const c_char,
    snapshot_json: *const c_char,
) -> *mut c_char {
    let _memory_lock = lock_memory!();
    let mem_path_str = match unsafe { read_cstr(memory_path) } {
        Ok(v) => v,
        Err(e) => return err_json(&e),
    };
    let snap_raw = match unsafe { read_cstr(snapshot_json) } {
        Ok(v) => v,
        Err(e) => return err_json(&e),
    };
    let snap: LatencySnapshot = match serde_json::from_str(&snap_raw) {
        Ok(s) => s,
        Err(e) => return err_json(&format!("Некорректный JSON замера: {e}")),
    };
    let mem_path = Path::new(&mem_path_str);
    let mut mem = match load_memory(mem_path) {
        Ok(m) => m,
        Err(e) => return err_json(&e),
    };
    mem.latency_before = Some(snap);
    match save_memory_atomic(mem_path, &mem) {
        Ok(()) => to_cstr_json(&SimpleResult {
            ok: true,
            message: "Базовый замер задержек (До) сохранён".to_string(),
        }),
        Err(e) => err_json(&e),
    }
}

#[unsafe(no_mangle)]
pub unsafe extern "system" fn wts_set_auto_reapply(
    memory_path: *const c_char,
    enabled: i32,
) -> *mut c_char {
    let _memory_lock = lock_memory!();
    let mem_path_str = match unsafe { read_cstr(memory_path) } {
        Ok(v) => v,
        Err(e) => return err_json(&e),
    };
    let mem_path = Path::new(&mem_path_str);
    let mut mem = match load_memory(mem_path) {
        Ok(m) => m,
        Err(e) => return err_json(&e),
    };
    mem.auto_reapply_enabled = enabled != 0;
    if mem.auto_reapply_enabled && mem.active_guard_tweaks.is_empty() {
        // Seed active_guard_tweaks from currently active tweaks that have baselines
        let is_win11 = get_system_info().is_windows_11;
        for id in mem.baselines.keys() {
            if let Some(t) = find_tweak(id) {
                if t.os.matches(is_win11) && read_tweak_state(t) == 1 {
                    mem.active_guard_tweaks.push(id.clone());
                }
            } else if let Some(ct) = mem.custom_tweaks.iter().find(|c| c.id == *id) {
                if read_custom_ops_state(&ct.ops) == 1 {
                    mem.active_guard_tweaks.push(id.clone());
                }
            }
        }
    }
    match save_memory_atomic(mem_path, &mem) {
        Ok(()) => to_cstr_json(&SimpleResult {
            ok: true,
            message: if mem.auto_reapply_enabled {
                format!("Защита пресета включена (под охраной: {} твиков)", mem.active_guard_tweaks.len())
            } else {
                "Авто-восстановление твиков выключено".to_string()
            },
        }),
        Err(e) => err_json(&e),
    }
}

#[unsafe(no_mangle)]
pub unsafe extern "system" fn wts_check_and_reapply_guard(memory_path: *const c_char) -> *mut c_char {
    let _memory_lock = lock_memory!();
    let guard_err = |msg: String| {
        to_cstr_json(&ReapplyGuardResult {
            ok: false,
            checked_count: 0,
            drifted_ids: Vec::new(),
            restored_ids: Vec::new(),
            failed_ids: Vec::new(),
            message: msg,
        })
    };

    let mem_path_str = match unsafe { read_cstr(memory_path) } {
        Ok(v) => v,
        Err(e) => return guard_err(e),
    };
    let mem_path = Path::new(&mem_path_str);
    let mut mem = match load_memory(mem_path) {
        Ok(m) => m,
        Err(e) => return guard_err(e),
    };

    let ids = mem.active_guard_tweaks.clone();
    let is_win11 = get_system_info().is_windows_11;
    let mut drifted = Vec::new();
    let mut restored = Vec::new();
    let mut failed = Vec::new();

    for id in &ids {
        if let Some(t) = find_tweak(id) {
            if !t.os.matches(is_win11) || !is_side_effect_compatible(t.side_effect) {
                continue;
            }
            if read_tweak_state(t) == 0 {
                drifted.push(id.clone());
                match execute_tweak_ops(t, true) {
                    Ok(()) => restored.push(id.clone()),
                    Err(_) => failed.push(id.clone()),
                }
            }
        } else if let Some(ct) = mem.custom_tweaks.iter().find(|c| c.id == *id).cloned() {
            if read_custom_ops_state(&ct.ops) == 0 {
                drifted.push(id.clone());
                match execute_custom_ops(&ct.ops, true) {
                    Ok(()) => restored.push(id.clone()),
                    Err(_) => failed.push(id.clone()),
                }
            }
        }
    }

    if !restored.is_empty() {
        notify_shell_change();
        push_history(
            &mut mem,
            "auto_reapply",
            "guard",
            "Авто-восстановление пресета",
            &format!("Обнаружен сброс: {}, возвращено: {}", drifted.len(), restored.len()),
            failed.is_empty(),
        );
        let _ = save_memory_atomic(mem_path, &mem);
    }

    let message = if drifted.is_empty() {
        format!("Все {} защищённых твиков на месте (сбросов нет)", ids.len())
    } else {
        format!(
            "Обнаружен сброс Windows ({}); автоматически восстановлено: {}, ошибок: {}",
            drifted.len(),
            restored.len(),
            failed.len()
        )
    };

    to_cstr_json(&ReapplyGuardResult {
        ok: failed.is_empty(),
        checked_count: ids.len(),
        drifted_ids: drifted,
        restored_ids: restored,
        failed_ids: failed,
        message,
    })
}

#[unsafe(no_mangle)]
pub unsafe extern "system" fn wts_run_trusted_installer(
    action: *const c_char,
    target: *const c_char,
) -> *mut c_char {
    let act = unsafe { read_cstr(action) }.unwrap_or_default();
    let tgt = unsafe { read_cstr(target) }.unwrap_or_default();
    to_cstr_json(&run_trusted_installer(&act, &tgt))
}

// =========================================================================
// Auth & Hashing
// =========================================================================

#[unsafe(no_mangle)]
pub unsafe extern "system" fn wts_hash_password(raw: *const c_char) -> *mut c_char {
    let raw_str = unsafe { read_cstr(raw) }.unwrap_or_default();
    to_cstr_json(&auth::hash_password(&raw_str))
}

// =========================================================================
// Native Mod Parsing / YAML / Compile Orchestration
// =========================================================================

#[unsafe(no_mangle)]
pub unsafe extern "system" fn wts_parse_windhawk_header(source: *const c_char) -> *mut c_char {
    let src = unsafe { read_cstr(source) }.unwrap_or_default();
    to_cstr_json(&native_mods::parse_windhawk_header(&src))
}

#[unsafe(no_mangle)]
pub unsafe extern "system" fn wts_parse_yaml_settings(yaml: *const c_char) -> *mut c_char {
    let y = unsafe { read_cstr(yaml) }.unwrap_or_default();
    to_cstr_json(&native_mods::parse_yaml_settings(&y))
}

#[unsafe(no_mangle)]
pub unsafe extern "system" fn wts_is_managed_dll_path(path: *const c_char) -> i32 {
    let p = unsafe { read_cstr(path) }.unwrap_or_default();
    if native_mods::is_managed_dll_path(&p) { 1 } else { 0 }
}

#[unsafe(no_mangle)]
pub unsafe extern "system" fn wts_compile_mod_source(
    mod_id: *const c_char,
    source_code: *const c_char,
    compiler_opts: *const c_char,
) -> *mut c_char {
    let id = unsafe { read_cstr(mod_id) }.unwrap_or_default();
    let src = unsafe { read_cstr(source_code) }.unwrap_or_default();
    let opts = unsafe { read_cstr(compiler_opts) }.unwrap_or_default();
    to_cstr_json(&native_mods::compile_mod_source(&id, &src, &opts))
}

// =========================================================================
// Notification Center Styler
// =========================================================================

#[unsafe(no_mangle)]
pub unsafe extern "system" fn wts_notif_get_presets() -> *mut c_char {
    to_cstr_json(&notif_styler::PRESETS)
}

#[unsafe(no_mangle)]
pub unsafe extern "system" fn wts_notif_get_dll_path() -> *mut c_char {
    to_cstr_json(&notif_styler::get_installed_dll_path().to_string_lossy().to_string())
}

#[unsafe(no_mangle)]
pub unsafe extern "system" fn wts_notif_load_config() -> *mut c_char {
    to_cstr_json(&notif_styler::load_config())
}

#[unsafe(no_mangle)]
pub unsafe extern "system" fn wts_notif_save_config(cfg_json: *const c_char) -> *mut c_char {
    let raw = match unsafe { read_cstr(cfg_json) } {
        Ok(v) => v,
        Err(e) => return err_json(&e),
    };
    let cfg: notif_styler::NotificationStylerSettings = match serde_json::from_str(&raw) {
        Ok(c) => c,
        Err(e) => return err_json(&format!("Invalid config JSON: {e}")),
    };
    match notif_styler::save_config(&cfg) {
        Ok(()) => to_cstr_json(&SimpleResult {
            ok: true,
            message: "Saved.".to_string(),
        }),
        Err(e) => err_json(&e),
    }
}

#[unsafe(no_mangle)]
pub unsafe extern "system" fn wts_notif_is_reg_enabled() -> i32 {
    if notif_styler::is_registry_flag_enabled() { 1 } else { 0 }
}

#[unsafe(no_mangle)]
pub unsafe extern "system" fn wts_notif_apply_now(
    cfg_json: *const c_char,
    force_reattach: i32,
) -> *mut c_char {
    let raw = unsafe { read_cstr(cfg_json) }.unwrap_or_default();
    let cfg: notif_styler::NotificationStylerSettings = match serde_json::from_str(&raw) {
        Ok(c) => c,
        Err(e) => {
            return to_cstr_json(&hook_engine::AttachResult {
                ok: false,
                message: format!("Invalid config JSON: {e}"),
                attached_pids: Vec::new(),
                skipped: Vec::new(),
                errors: vec![e.to_string()],
            });
        }
    };
    to_cstr_json(&notif_styler::apply_now(&cfg, force_reattach != 0))
}

#[unsafe(no_mangle)]
pub unsafe extern "system" fn wts_notif_detach() {
    notif_styler::detach();
}

#[unsafe(no_mangle)]
pub unsafe extern "system" fn wts_notif_disable_and_persist() {
    notif_styler::disable_and_persist();
}

#[unsafe(no_mangle)]
pub unsafe extern "system" fn wts_notif_prepare_dll(src_path: *const c_char) -> *mut c_char {
    let src = unsafe { read_cstr(src_path) }.unwrap_or_default();
    let opt = if src.trim().is_empty() {
        None
    } else {
        Some(Path::new(src.trim()))
    };
    match notif_styler::ensure_dll_ready(opt) {
        Ok(p) => to_cstr_json(&SimpleResult {
            ok: true,
            message: p.to_string_lossy().to_string(),
        }),
        Err(e) => err_json(&e),
    }
}

#[unsafe(no_mangle)]
pub unsafe extern "system" fn wts_notif_watch_shell(memory_path: *const c_char) -> i32 {
    let mp = unsafe { read_cstr(memory_path) }.unwrap_or_default();
    let mem = if mp.trim().is_empty() {
        None
    } else {
        load_memory(Path::new(mp.trim())).ok()
    };
    if notif_styler::check_and_attach_new_shell_processes(mem.as_ref()) { 1 } else { 0 }
}

// =========================================================================
// Workshop Templates, Package Security & Mini-Apps
// =========================================================================

#[unsafe(no_mangle)]
pub unsafe extern "system" fn wts_inspect_package_security(file_path: *const c_char) -> *mut c_char {
    let fp = unsafe { read_cstr(file_path) }.unwrap_or_default();
    to_cstr_json(&workshop::inspect_package_security(&fp))
}

#[unsafe(no_mangle)]
pub unsafe extern "system" fn wts_get_workshop_templates() -> *mut c_char {
    to_cstr_json(&workshop::get_builtin_templates())
}

#[unsafe(no_mangle)]
pub unsafe extern "system" fn wts_mini_app_start(cfg_json: *const c_char) -> *mut c_char {
    let raw = unsafe { read_cstr(cfg_json) }.unwrap_or_default();
    let cfg: MiniAppConfig = match serde_json::from_str(&raw) {
        Ok(c) => c,
        Err(e) => {
            return to_cstr_json(&workshop::MiniAppOpResult {
                ok: false,
                message: format!("Invalid MiniApp JSON: {e}"),
                pid: None,
            });
        }
    };
    to_cstr_json(&workshop::mini_app_start(&cfg))
}

#[unsafe(no_mangle)]
pub unsafe extern "system" fn wts_mini_app_stop(app_id: *const c_char) -> *mut c_char {
    let id = unsafe { read_cstr(app_id) }.unwrap_or_default();
    to_cstr_json(&workshop::mini_app_stop(&id))
}

#[unsafe(no_mangle)]
pub unsafe extern "system" fn wts_mini_app_stop_all() {
    workshop::mini_app_stop_all();
}

#[unsafe(no_mangle)]
pub unsafe extern "system" fn wts_mini_app_status(app_id: *const c_char) -> *mut c_char {
    let id = unsafe { read_cstr(app_id) }.unwrap_or_default();
    to_cstr_json(&workshop::mini_app_status(&id))
}

// =========================================================================
// Signed .mtp Plugins & Author Keys
// =========================================================================

#[unsafe(no_mangle)]
pub unsafe extern "system" fn wts_mtp_get_key_status(
    key_dir: *const c_char,
    official_override: *const c_char,
) -> *mut c_char {
    let kd = unsafe { read_cstr(key_dir) }.ok();
    let ov = unsafe { read_cstr(official_override) }.ok();
    to_cstr_json(&plugins_mtp::get_key_status(kd.as_deref(), ov.as_deref()))
}

#[unsafe(no_mangle)]
pub unsafe extern "system" fn wts_mtp_fingerprint(spki_b64: *const c_char) -> *mut c_char {
    let s = unsafe { read_cstr(spki_b64) }.unwrap_or_default();
    to_cstr_json(&plugins_mtp::compute_public_key_fingerprint(&s))
}

#[unsafe(no_mangle)]
pub unsafe extern "system" fn wts_mtp_generate_keypair(
    key_dir: *const c_char,
    overwrite: i32,
) -> *mut c_char {
    let kd = unsafe { read_cstr(key_dir) }.ok();
    to_cstr_json(&plugins_mtp::generate_developer_key_pair(
        kd.as_deref(),
        overwrite != 0,
    ))
}

#[unsafe(no_mangle)]
pub unsafe extern "system" fn wts_mtp_export_backup(
    out_path: *const c_char,
    password: *const c_char,
    key_dir: *const c_char,
) -> *mut c_char {
    let out = unsafe { read_cstr(out_path) }.unwrap_or_default();
    let pwd = unsafe { read_cstr(password) }.unwrap_or_default();
    let kd = unsafe { read_cstr(key_dir) }.ok();
    match plugins_mtp::export_encrypted_key_backup(&out, &pwd, kd.as_deref()) {
        Ok(fp) => to_cstr_json(&SimpleResult { ok: true, message: fp }),
        Err(e) => err_json(&e),
    }
}

#[unsafe(no_mangle)]
pub unsafe extern "system" fn wts_mtp_import_backup(
    mtkey_path: *const c_char,
    password: *const c_char,
    key_dir: *const c_char,
) -> *mut c_char {
    let path = unsafe { read_cstr(mtkey_path) }.unwrap_or_default();
    let pwd = unsafe { read_cstr(password) }.unwrap_or_default();
    let kd = unsafe { read_cstr(key_dir) }.ok();
    match plugins_mtp::import_encrypted_key_backup(&path, &pwd, kd.as_deref()) {
        Ok(fp) => to_cstr_json(&SimpleResult { ok: true, message: fp }),
        Err(e) => err_json(&e),
    }
}

#[unsafe(no_mangle)]
pub unsafe extern "system" fn wts_mtp_create_signed_package(
    req_json: *const c_char,
) -> *mut c_char {
    #[derive(serde::Deserialize)]
    struct CreateReq {
        name: String,
        version: String,
        author: String,
        description: String,
        changelog: String,
        id: Option<String>,
        key_dir: Option<String>,
        min_app_version: Option<String>,
        payload: plugins_mtp::MtpPluginPayload,
    }
    #[derive(Serialize)]
    struct CreateRes {
        ok: bool,
        message: String,
        package: Option<plugins_mtp::MtpPluginPackage>,
    }
    let raw = match unsafe { read_cstr(req_json) } {
        Ok(v) => v,
        Err(e) => {
            return to_cstr_json(&CreateRes {
                ok: false,
                message: e,
                package: None,
            });
        }
    };
    let req: CreateReq = match serde_json::from_str(&raw) {
        Ok(r) => r,
        Err(e) => {
            return to_cstr_json(&CreateRes {
                ok: false,
                message: format!("Invalid package request JSON: {e}"),
                package: None,
            });
        }
    };
    match plugins_mtp::create_signed_package(
        &req.name,
        &req.version,
        &req.author,
        &req.description,
        req.payload,
        &req.changelog,
        req.id.as_deref(),
        req.key_dir.as_deref(),
        req.min_app_version.as_deref(),
    ) {
        Ok(pkg) => to_cstr_json(&CreateRes {
            ok: true,
            message: "Signed.".to_string(),
            package: Some(pkg),
        }),
        Err(e) => to_cstr_json(&CreateRes {
            ok: false,
            message: e,
            package: None,
        }),
    }
}

#[unsafe(no_mangle)]
pub unsafe extern "system" fn wts_mtp_verify_file(
    path: *const c_char,
    official_override: *const c_char,
    lang: *const c_char,
) -> *mut c_char {
    let p = unsafe { read_cstr(path) }.unwrap_or_default();
    let ov = unsafe { read_cstr(official_override) }.ok();
    let l = unsafe { read_cstr(lang) }.unwrap_or_else(|_| "ru".to_string());
    to_cstr_json(&plugins_mtp::verify_file(&p, ov.as_deref(), &l))
}

#[unsafe(no_mangle)]
pub unsafe extern "system" fn wts_mtp_verify_package(
    pkg_json: *const c_char,
    official_override: *const c_char,
    lang: *const c_char,
) -> *mut c_char {
    let raw = unsafe { read_cstr(pkg_json) }.unwrap_or_default();
    let ov = unsafe { read_cstr(official_override) }.ok();
    let l = unsafe { read_cstr(lang) }.unwrap_or_else(|_| "ru".to_string());
    let pkg: plugins_mtp::MtpPluginPackage = match serde_json::from_str(&raw) {
        Ok(p) => p,
        Err(e) => {
            return to_cstr_json(&plugins_mtp::MtpVerificationResult {
                status: plugins_mtp::MtpSignatureStatus::Tampered,
                is_signature_mathematically_valid: false,
                is_official_author: false,
                is_safe_to_install: false,
                signer_fingerprint: String::new(),
                official_fingerprint: plugins_mtp::compute_public_key_fingerprint(
                    ov.as_deref().unwrap_or(plugins_mtp::EMBEDDED_OFFICIAL_PUBLIC_KEY_B64),
                ),
                headline: "Failed to parse .mtp package".to_string(),
                details: e.to_string(),
                package: None,
            });
        }
    };
    to_cstr_json(&plugins_mtp::verify_package(&pkg, ov.as_deref(), &l))
}

#[unsafe(no_mangle)]
pub unsafe extern "system" fn wts_mtp_audit_security(
    pkg_json: *const c_char,
    official_override: *const c_char,
    lang: *const c_char,
) -> *mut c_char {
    let raw = unsafe { read_cstr(pkg_json) }.unwrap_or_default();
    let ov = unsafe { read_cstr(official_override) }.ok();
    let l = unsafe { read_cstr(lang) }.unwrap_or_else(|_| "ru".to_string());
    let pkg: plugins_mtp::MtpPluginPackage = serde_json::from_str(&raw).unwrap_or_default();
    to_cstr_json(&plugins_mtp::audit_package_security(&pkg, None, ov.as_deref(), &l))
}

#[unsafe(no_mangle)]
pub unsafe extern "system" fn wts_mtp_install_package(
    memory_path: *const c_char,
    pkg_json: *const c_char,
    allow_third_party: i32,
    official_override: *const c_char,
    allow_system_changes: i32,
    lang: *const c_char,
) -> *mut c_char {
    let mp = unsafe { read_cstr(memory_path) }.unwrap_or_default();
    let raw = unsafe { read_cstr(pkg_json) }.unwrap_or_default();
    let ov = unsafe { read_cstr(official_override) }.ok();
    let l = unsafe { read_cstr(lang) }.unwrap_or_else(|_| "ru".to_string());
    let pkg: plugins_mtp::MtpPluginPackage = match serde_json::from_str(&raw) {
        Ok(p) => p,
        Err(e) => {
            return to_cstr_json(&plugins_mtp::MtpInstallResult {
                ok: false,
                data_installed: false,
                message: format!("Invalid package JSON: {e}"),
                installed_tweaks: 0,
                installed_mods: 0,
                installed_profiles: 0,
                installed_mini_apps: 0,
                verification: None,
            });
        }
    };
    let _lock = lock_memory!();
    to_cstr_json(&plugins_mtp::install_package_data_only(
        Path::new(&mp),
        &pkg,
        allow_third_party != 0,
        ov.as_deref(),
        allow_system_changes != 0,
        &l,
    ))
}

#[unsafe(no_mangle)]
pub unsafe extern "system" fn wts_mtp_register_assoc(exe_path: *const c_char) -> i32 {
    let p = unsafe { read_cstr(exe_path) }.unwrap_or_default();
    if plugins_mtp::register_mtp_file_association(&p) { 1 } else { 0 }
}

#[unsafe(no_mangle)]
pub unsafe extern "system" fn wts_mtp_is_assoc_registered() -> i32 {
    if plugins_mtp::is_mtp_file_association_registered() { 1 } else { 0 }
}

#[unsafe(no_mangle)]
pub unsafe extern "system" fn wts_mtp_compare_semver(
    a: *const c_char,
    b: *const c_char,
) -> i32 {
    let sa = unsafe { read_cstr(a) }.unwrap_or_default();
    let sb = unsafe { read_cstr(b) }.unwrap_or_default();
    plugins_mtp::compare_semver(&sa, &sb).unwrap_or(-999)
}

#[unsafe(no_mangle)]
pub unsafe extern "system" fn wts_mtp_is_safe_id(id: *const c_char) -> i32 {
    let s = unsafe { read_cstr(id) }.unwrap_or_default();
    if plugins_mtp::is_safe_identifier(&s) { 1 } else { 0 }
}

#[cfg(test)]
mod tests {
    use super::*;
    use crate::memory_file::{
        capture_reg_entry, resolve_hibernation_restore_on, resolve_power_scheme_restore_guid,
        restore_entries_only, BaselineEntry, BaselineRecord, CustomRegistryOp,
        FeatureBaselineEntry, TaskBaselineEntry,
    };
    use crate::tweaks::{
        apply_nic_nodelay, enumerate_active_nic_paths, parse_dism_feature_state,
        parse_task_xml_enabled, read_nic_nodelay_state, Category, Hive, OsTarget, RegAction,
        RegOp, RegVal, RiskLevel, SideEffect, TweakDef, TWEAKS,
    };
    use crate::win32::{
        extract_guid, reg_create_key, reg_delete_tree, reg_key_exists, reg_read, reg_read_u32,
        reg_write, run_powercfg, HKEY_CURRENT_USER, REG_DWORD, REG_MULTI_SZ, REG_SZ,
    };
    use std::collections::HashSet;
    use std::sync::atomic::{AtomicU64, Ordering};
    use std::sync::Mutex;

    static NEXT_ID: AtomicU64 = AtomicU64::new(1);
    static CWD_LOCK: Mutex<()> = Mutex::new(());

    fn unique_id(prefix: &str) -> String {
        let n = NEXT_ID.fetch_add(1, Ordering::Relaxed);
        format!("{prefix}_{}_{n}", std::process::id())
    }

    struct TempDirGuard {
        path: PathBuf,
    }

    impl TempDirGuard {
        fn new(prefix: &str) -> Self {
            let path = std::env::temp_dir().join(unique_id(prefix));
            fs::create_dir_all(&path).unwrap();
            Self { path }
        }
    }

    impl Drop for TempDirGuard {
        fn drop(&mut self) {
            let _ = fs::remove_dir_all(&self.path);
        }
    }

    struct RegTestGuard {
        subkey: String,
    }

    impl RegTestGuard {
        fn new(prefix: &str) -> Self {
            let subkey = format!("Software\\MyTweakerStudio_Tests\\{}", unique_id(prefix));
            let _ = reg_delete_tree(HKEY_CURRENT_USER, &subkey);
            Self { subkey }
        }

        fn child(&self, rel: &str) -> String {
            format!("{}\\{rel}", self.subkey)
        }
    }

    impl Drop for RegTestGuard {
        fn drop(&mut self) {
            let _ = reg_delete_tree(HKEY_CURRENT_USER, &self.subkey);
        }
    }

    unsafe fn take_ffi_json(ptr: *mut c_char) -> serde_json::Value {
        assert!(!ptr.is_null());
        let s = unsafe { CStr::from_ptr(ptr) }.to_str().unwrap().to_string();
        unsafe { wts_free_cstr(ptr) };
        serde_json::from_str(&s).unwrap()
    }

    fn encode_sz(s: &str) -> Vec<u8> {
        s.encode_utf16()
            .chain(std::iter::once(0))
            .flat_map(u16::to_le_bytes)
            .collect()
    }

    fn encode_multi_sz(items: &[&str]) -> Vec<u8> {
        let mut units = Vec::new();
        for s in items {
            units.extend(s.encode_utf16());
            units.push(0);
        }
        units.push(0);
        units.into_iter().flat_map(u16::to_le_bytes).collect()
    }

    #[test]
    fn tweak_catalog_has_115_plus_unique_valid_tweaks() {
        const ORIGINAL_80_IDS: &[&str] = &[
            // Appearance (10)
            "dark-mode-apps",
            "dark-mode-system",
            "transparency",
            "accent-titlebars",
            "window-min-anim",
            "drag-full-windows",
            "logon-acrylic-off",
            "no-shortcut-suffix",
            "classic-photo-viewer",
            "snap-assist",
            // Taskbar & Start (13)
            "taskbar-left",
            "taskbar-widgets-off",
            "taskbar-chat-off",
            "taskbar-copilot-off",
            "taskbar-clock-seconds",
            "taskbar-end-task",
            "taskbar-search-hide",
            "win10-news-off",
            "win10-cortana-off",
            "win10-people-off",
            "win10-taskview-off",
            "tray-show-all",
            "start-recommended-off",
            // Explorer & Shell (13)
            "win11-classic-menu",
            "win11-compact-mode",
            "win11-hide-gallery",
            "win11-hide-home",
            "win10-hide-3d-objects",
            "win10-onedrive-nav-off",
            "file-extensions",
            "hidden-files",
            "explorer-launch-pc",
            "explorer-checkboxes-off",
            "explorer-recent-off",
            "bing-start-search-off",
            "drive-letters-first",
            // Performance & Gaming (13)
            "game-mode-on",
            "hags-on",
            "gamedvr-off",
            "menu-delay-fast",
            "mouse-accel-off",
            "power-throttling-off",
            "mmcss-gaming",
            "gpu-priority-high",
            "startup-delay-off",
            "fast-service-shutdown",
            "background-apps-off",
            "full-screen-opt-off",
            "high-perf-power",
            // Memory & Storage (8)
            "disable-paging-exec",
            "large-system-cache",
            "clear-pagefile-shutdown",
            "ntfs-memory-usage-high",
            "ntfs-8dot3-off",
            "prefetch-ssd-off",
            "hibernation-off",
            "storage-sense-on",
            // Privacy & Telemetry (14)
            "advertising-id-off",
            "tailored-exp-off",
            "telemetry-minimal",
            "feedback-freq-off",
            "app-diag-off",
            "activity-history-off",
            "cloud-clipboard-off",
            "soft-landing-off",
            "suggested-apps-off",
            "start-tips-off",
            "silent-apps-off",
            "wer-off",
            "win11-copilot-policy-off",
            "win11-recall-off",
            // Network & System (9)
            "delivery-opt-off",
            "qos-reserve-off",
            "wu-no-auto-reboot",
            "sticky-keys-off",
            "verbose-status-on",
            "numlock-startup",
            "bsod-no-autoreboot",
            "network-ipv4-prefer",
            "win10-aero-shake-off",
        ];
        assert_eq!(ORIGINAL_80_IDS.len(), 80);
        let orig_set: HashSet<&str> = ORIGINAL_80_IDS.iter().copied().collect();

        assert!(TWEAKS.len() >= 115, "Expected >= 115 tweaks, found {}", TWEAKS.len());
        let mut ids = HashSet::new();
        for t in TWEAKS {
            assert!(!t.id.is_empty());
            assert!(ids.insert(t.id), "Duplicate tweak id: {}", t.id);
            assert!(!t.name.trim().is_empty(), "Empty name for {}", t.id);
            assert!(!t.description.trim().is_empty(), "Empty description for {}", t.id);
            assert!(!t.off_label.trim().is_empty(), "Empty off_label for {}", t.id);
            assert!(!t.on_label.trim().is_empty(), "Empty on_label for {}", t.id);
            assert!(
                !t.ops.is_empty() || t.side_effect.is_some(),
                "Tweak {} has neither ops nor side_effect",
                t.id
            );
            let risk_json = serde_json::to_string(&t.risk).unwrap();
            assert!(
                matches!(risk_json.as_str(), "\"Safe\"" | "\"Moderate\"" | "\"Advanced\""),
                "Invalid risk serialized for {}: {risk_json}",
                t.id
            );
            if !orig_set.contains(t.id) && matches!(t.risk, RiskLevel::Moderate | RiskLevel::Advanced) {
                assert!(
                    t.description.contains("Внимание:") || t.description.contains("ПРОДВИНУТЫЙ РИСК:"),
                    "New Moderate/Advanced tweak {} missing Russian risk warning in description",
                    t.id
                );
            }
            if t.category == Category::Services {
                assert!(t.requires_admin, "Service/Task/Feature tweak {} must require admin", t.id);
                assert!(
                    t.description.contains("Внимание:") || t.description.contains("ПРОДВИНУТЫЙ РИСК:"),
                    "Service tweak {} missing Russian risk warning in description",
                    t.id
                );
            }
            if t.ops.iter().any(|op| op.hive == Hive::HKLM) {
                assert!(t.requires_admin, "HKLM tweak {} must set requires_admin = true", t.id);
            }
        }
        for &orig_id in ORIGINAL_80_IDS {
            assert!(ids.contains(orig_id), "Original tweak ID missing: {orig_id}");
        }
        for p in PRESETS {
            for id in p.tweak_ids {
                assert!(ids.contains(id), "Preset {} references unknown tweak {}", p.id, id);
            }
        }

        // Verify scan_all populates registry_path meaningfully for SideEffect-only tweaks
        let snaps = scan_all(true);
        for check_id in [
            "svc-diagtrack-off",
            "task-compat-appraiser-off",
            "comp-recall-feature-off",
            "nagle-tcp-nodelay",
            "hibernation-off",
            "high-perf-power",
        ] {
            let s = snaps.iter().find(|x| x.id == check_id).unwrap();
            assert!(
                !s.registry_path.is_empty(),
                "Expected non-empty registry_path for {check_id}"
            );
        }
    }

    #[test]
    fn more_than_80_tweaks_per_windows_version() {
        let win10_count = TWEAKS
            .iter()
            .filter(|t| matches!(t.os, OsTarget::All | OsTarget::Win10))
            .count();
        let win11_count = TWEAKS
            .iter()
            .filter(|t| matches!(t.os, OsTarget::All | OsTarget::Win11))
            .count();
        assert!(win10_count > 80, "Win10 tweaks = {win10_count}, expected > 80");
        assert!(win11_count > 80, "Win11 tweaks = {win11_count}, expected > 80");
    }

    #[test]
    fn memory_file_roundtrip_and_workshop_seed() {
        let raw = vec![0x01u8, 0x00, 0xff, 0x2a];
        let hex = memory_file::to_hex(&raw);
        assert_eq!(hex, "0100ff2a");
        assert_eq!(memory_file::from_hex(&hex).unwrap(), raw);

        let guard = TempDirGuard::new("mts_roundtrip");
        let path = guard.path.join("memory.mts");

        let mut mem = MemoryFile::default();
        memory_file::seed_default_workshop_if_needed(&mut mem);
        assert!(!mem.mods.is_empty());
        mem.favorites.push("dark-mode-apps".to_string());
        mem.customization.accent_hex = "#5CDAA9".to_string();
        save_memory_atomic(&path, &mem).unwrap();

        let loaded = load_memory(&path).unwrap();
        assert_eq!(loaded.favorites, vec!["dark-mode-apps"]);
        assert_eq!(loaded.customization.accent_hex, "#5CDAA9");
        assert!(loaded.mods.iter().any(|m| m.kind == "app_mod"));
    }

    #[test]
    fn mod_win_ultra_shell_aligns_with_menu_delay_fast() {
        let mut mem = MemoryFile::default();
        memory_file::seed_default_workshop_if_needed(&mut mem);
        let ultra = mem.mods.iter().find(|m| m.id == "mod-win-ultra-shell").unwrap();
        let delay_op = ultra.ops.iter().find(|o| o.value_name == "MenuShowDelay").unwrap();
        assert_eq!(delay_op.on_value, "20");

        // Normalization on load when unenabled seeded mod still has legacy "10"
        let guard = TempDirGuard::new("mts_seed_norm");
        let path = guard.path.join("memory.mts");
        let mut legacy = mem.clone();
        legacy
            .mods
            .iter_mut()
            .find(|m| m.id == "mod-win-ultra-shell")
            .unwrap()
            .ops[0]
            .on_value = "10".to_string();
        save_memory_atomic(&path, &legacy).unwrap();

        let reloaded = load_memory(&path).unwrap();
        let ultra2 = reloaded.mods.iter().find(|m| m.id == "mod-win-ultra-shell").unwrap();
        assert_eq!(ultra2.ops[0].on_value, "20");
    }

    #[test]
    fn v3_memory_file_deserializes_cleanly_without_new_fields() {
        let v3_json = r##"{
            "schema_version": 3,
            "os_display": "Windows 11 (Build 26200)",
            "build": 26200,
            "baselines": {
                "dark-mode-apps": {
                    "tweak_id": "dark-mode-apps",
                    "tweak_name": "Тёмный режим приложений",
                    "captured_unix": 1700000000,
                    "entries": [
                        {
                            "hive": "HKCU",
                            "path": "Software\\Microsoft\\Windows\\CurrentVersion\\Themes\\Personalize",
                            "value_name": "AppsUseLightTheme",
                            "existed": true,
                            "reg_type": 4,
                            "data_hex": "01000000"
                        }
                    ]
                }
            },
            "history": [],
            "custom_profiles": [],
            "favorites": ["dark-mode-apps"],
            "customization": { "theme_id": "obsidian-violet", "accent_hex": "#A58BFF" },
            "accounts": [],
            "active_account_id": "",
            "custom_tweaks": [],
            "mods": [
                {
                    "id": "mod-legacy",
                    "kind": "windows_mod",
                    "author_id": "u1",
                    "author_name": "User",
                    "name": "Legacy Mod",
                    "version": "1.0.0",
                    "description": "Legacy",
                    "enabled": false,
                    "created_unix": 1700000000,
                    "ops": [],
                    "script_on": "",
                    "script_off": "",
                    "restart_explorer": false
                }
            ],
            "workshop_seeded": true
        }"##;
        let mem: MemoryFile = serde_json::from_str(v3_json).unwrap();
        assert_eq!(mem.schema_version, 3);
        assert_eq!(mem.favorites, vec!["dark-mode-apps"]);
        assert!(mem.mini_apps.is_empty());
        let rec = mem.baselines.get("dark-mode-apps").unwrap();
        assert!(rec.task_states.is_empty());
        assert!(rec.feature_states.is_empty());
        assert!(rec.side_effect_backup.is_none());
        assert!(!rec.entries[0].create_key_only);
        assert_eq!(mem.mods[0].author_name, "User");
        assert!(mem.mods[0].include_patterns.is_empty());
    }

    #[test]
    fn corrupt_memory_file_creates_backup_and_returns_error() {
        let guard = TempDirGuard::new("mts_corrupt");
        let path = guard.path.join("memory.mts");
        let corrupt_bytes = b"{ this is not valid json !!!";
        fs::write(&path, corrupt_bytes).unwrap();

        let err = load_memory(&path).unwrap_err();
        assert!(err.contains("повреждён"), "Unexpected err: {err}");
        // Original corrupt file must NOT be overwritten or deleted
        assert_eq!(fs::read(&path).unwrap(), corrupt_bytes);

        let baks: Vec<_> = fs::read_dir(&guard.path)
            .unwrap()
            .filter_map(|e| e.ok())
            .filter(|e| {
                let name = e.file_name().to_string_lossy().into_owned();
                name.starts_with("memory.mts.corrupt.") && name.ends_with(".bak")
            })
            .collect();
        assert_eq!(baks.len(), 1, "Expected 1 corrupt backup file");
        assert_eq!(fs::read(baks[0].path()).unwrap(), corrupt_bytes);

        // Verify FFI endpoints do not overwrite corrupt file
        let c_mem = CString::new(path.to_str().unwrap()).unwrap();
        let c_id = CString::new("dark-mode-apps").unwrap();
        let dash = unsafe { take_ffi_json(wts_get_dashboard_json(c_mem.as_ptr())) };
        assert_eq!(dash["ok"], false);
        assert_eq!(fs::read(&path).unwrap(), corrupt_bytes);

        let apply_res = unsafe { take_ffi_json(wts_apply_tweak(c_mem.as_ptr(), c_id.as_ptr(), 1)) };
        assert_eq!(apply_res["ok"], false);
        assert!(apply_res.get("new_state").is_some());
        assert_eq!(fs::read(&path).unwrap(), corrupt_bytes);

        let rev_res = unsafe { take_ffi_json(wts_revert_all(c_mem.as_ptr())) };
        assert_eq!(rev_res["ok"], false);
        assert_eq!(fs::read(&path).unwrap(), corrupt_bytes);
    }

    #[test]
    fn save_memory_atomic_replaces_existing_file_and_handles_relative_filename() {
        let guard = TempDirGuard::new("mts_atomic");
        let path = guard.path.join("memory.mts");
        let mut mem = MemoryFile::default();
        mem.favorites.push("first".to_string());
        save_memory_atomic(&path, &mem).unwrap();

        mem.favorites.push("second".to_string());
        save_memory_atomic(&path, &mem).unwrap();
        let loaded = load_memory(&path).unwrap();
        assert_eq!(loaded.favorites, vec!["first", "second"]);

        // Ensure no leftover .tmp files
        let tmps: Vec<_> = fs::read_dir(&guard.path)
            .unwrap()
            .filter_map(|e| e.ok())
            .filter(|e| e.file_name().to_string_lossy().ends_with(".tmp"))
            .collect();
        assert!(tmps.is_empty());

        // Relative filename with empty parent ("")
        let _cwd_guard = CWD_LOCK.lock().unwrap();
        let orig_cwd = std::env::current_dir().unwrap();
        struct RestoreCwd(PathBuf);
        impl Drop for RestoreCwd {
            fn drop(&mut self) {
                let _ = std::env::set_current_dir(&self.0);
            }
        }
        let _restore = RestoreCwd(orig_cwd);
        std::env::set_current_dir(&guard.path).unwrap();
        save_memory_atomic(Path::new("rel_memory.mts"), &mem).unwrap();
        assert!(guard.path.join("rel_memory.mts").exists());
    }

    #[test]
    fn isolated_reg_tweak_snapshot_apply_scan_rollback() {
        let reg = RegTestGuard::new("reg_ops");
        let sub_a = Box::leak(reg.child("Alpha").into_boxed_str());
        let sub_b = Box::leak(reg.child("Beta").into_boxed_str());

        // Pre-seed Alpha\DwordVal = 7, Alpha\SzVal = "orig"; leave Beta\AbsentVal absent
        reg_write(HKEY_CURRENT_USER, sub_a, "DwordVal", REG_DWORD, &7u32.to_le_bytes()).unwrap();
        reg_write(HKEY_CURRENT_USER, sub_a, "SzVal", REG_SZ, &encode_sz("orig")).unwrap();

        let ops: &'static [RegOp] = Box::leak(
            vec![
                RegOp {
                    hive: Hive::HKCU,
                    path: sub_a,
                    name: "DwordVal",
                    on: RegAction::Set(RegVal::Dword(1)),
                    off: RegAction::Set(RegVal::Dword(0)),
                    probe_key_exists: false,
                },
                RegOp {
                    hive: Hive::HKCU,
                    path: sub_a,
                    name: "SzVal",
                    on: RegAction::Set(RegVal::Sz("fast")),
                    off: RegAction::Set(RegVal::Sz("slow")),
                    probe_key_exists: false,
                },
                RegOp {
                    hive: Hive::HKCU,
                    path: sub_b,
                    name: "AbsentVal",
                    on: RegAction::Set(RegVal::Dword(99)),
                    off: RegAction::DeleteValue,
                    probe_key_exists: false,
                },
            ]
            .into_boxed_slice(),
        );

        let tweak = TweakDef {
            id: "test-isolated-reg",
            name: "Isolated Reg Test",
            description: "Test",
            category: Category::Explorer,
            os: OsTarget::All,
            risk: RiskLevel::Safe,
            requires_admin: false,
            restart_explorer: false,
            requires_reboot: false,
            off_label: "Off",
            on_label: "On",
            ops,
            side_effect: None,
        };

        assert_eq!(read_tweak_state(&tweak), -1); // pre-existing custom values (7 / "orig")
        let mut mem = MemoryFile::default();
        assert!(capture_baseline_if_missing(&mut mem, &tweak).unwrap());
        assert!(!capture_baseline_if_missing(&mut mem, &tweak).unwrap());

        execute_tweak_ops(&tweak, true).unwrap();
        assert_eq!(read_tweak_state(&tweak), 1);

        execute_tweak_ops(&tweak, false).unwrap();
        assert_eq!(read_tweak_state(&tweak), 0);
        assert!(reg_read(HKEY_CURRENT_USER, sub_b, "AbsentVal").unwrap().is_none());

        execute_tweak_ops(&tweak, true).unwrap();
        assert_eq!(read_tweak_state(&tweak), 1);

        // Rollback via restore_entries_only (tweak isn't in static TWEAKS)
        let rec = mem.baselines.remove(tweak.id).unwrap();
        restore_entries_only(&rec.entries).unwrap();
        assert_eq!(reg_read_u32(HKEY_CURRENT_USER, sub_a, "DwordVal"), Some(7));
        assert_eq!(
            reg_read(HKEY_CURRENT_USER, sub_a, "SzVal").unwrap().unwrap().1,
            encode_sz("orig")
        );
        assert!(reg_read(HKEY_CURRENT_USER, sub_b, "AbsentVal").unwrap().is_none());
    }

    #[test]
    fn isolated_delete_tree_snapshot_and_rollback() {
        let reg = RegTestGuard::new("del_tree");

        // Case A: win10-hide-3d-objects pattern (on: DeleteTree, off: Set) where key exists WITHOUT (Default) value
        let key_empty_default = Box::leak(reg.child("Obj3DNoDefault").into_boxed_str());
        reg_create_key(HKEY_CURRENT_USER, key_empty_default).unwrap();
        assert!(reg_key_exists(HKEY_CURRENT_USER, key_empty_default));
        assert!(reg_read(HKEY_CURRENT_USER, key_empty_default, "").unwrap().is_none());

        let ops_3d: &'static [RegOp] = Box::leak(
            vec![RegOp {
                hive: Hive::HKCU,
                path: key_empty_default,
                name: "",
                on: RegAction::DeleteTree(key_empty_default),
                off: RegAction::Set(RegVal::Sz("3D Objects")),
                probe_key_exists: true,
            }]
            .into_boxed_slice(),
        );
        let tweak_3d = TweakDef {
            id: "test-3d-no-default",
            name: "3D",
            description: "",
            category: Category::Explorer,
            os: OsTarget::Win10,
            risk: RiskLevel::Safe,
            requires_admin: false,
            restart_explorer: false,
            requires_reboot: false,
            off_label: "Shown",
            on_label: "Hidden",
            ops: ops_3d,
            side_effect: None,
        };

        assert_eq!(read_tweak_state(&tweak_3d), 0); // key exists => Shown (OFF)
        let mut mem = MemoryFile::default();
        capture_baseline_if_missing(&mut mem, &tweak_3d).unwrap();
        let entry = &mem.baselines.get(tweak_3d.id).unwrap().entries[0];
        assert!(!entry.existed);
        assert!(entry.create_key_only);
        assert!(entry.key_tree_delete.is_none());

        execute_tweak_ops(&tweak_3d, true).unwrap();
        assert!(!reg_key_exists(HKEY_CURRENT_USER, key_empty_default));
        assert_eq!(read_tweak_state(&tweak_3d), 1);

        restore_entries_only(&mem.baselines.get(tweak_3d.id).unwrap().entries).unwrap();
        assert!(reg_key_exists(HKEY_CURRENT_USER, key_empty_default));
        assert!(reg_read(HKEY_CURRENT_USER, key_empty_default, "").unwrap().is_none());
        assert_eq!(read_tweak_state(&tweak_3d), 0);

        // Case B: win11-classic-menu pattern (on: Set, off: DeleteTree) when key did not exist
        let key_classic_root = Box::leak(reg.child("ClassicMenu").into_boxed_str());
        let key_classic_inproc = Box::leak(reg.child("ClassicMenu\\InprocServer32").into_boxed_str());
        let ops_classic: &'static [RegOp] = Box::leak(
            vec![RegOp {
                hive: Hive::HKCU,
                path: key_classic_inproc,
                name: "",
                on: RegAction::Set(RegVal::Sz("")),
                off: RegAction::DeleteTree(key_classic_root),
                probe_key_exists: true,
            }]
            .into_boxed_slice(),
        );
        let tweak_classic = TweakDef {
            id: "test-classic",
            name: "Classic",
            description: "",
            category: Category::Explorer,
            os: OsTarget::Win11,
            risk: RiskLevel::Safe,
            requires_admin: false,
            restart_explorer: false,
            requires_reboot: false,
            off_label: "New",
            on_label: "Classic",
            ops: ops_classic,
            side_effect: None,
        };
        assert_eq!(read_tweak_state(&tweak_classic), 0);
        capture_baseline_if_missing(&mut mem, &tweak_classic).unwrap();
        execute_tweak_ops(&tweak_classic, true).unwrap();
        assert_eq!(read_tweak_state(&tweak_classic), 1);
        restore_entries_only(&mem.baselines.get(tweak_classic.id).unwrap().entries).unwrap();
        assert!(!reg_key_exists(HKEY_CURRENT_USER, key_classic_root));
        assert_eq!(read_tweak_state(&tweak_classic), 0);
    }

    #[test]
    fn isolated_service_style_start_and_delayed_auto_start_rollback() {
        let reg = RegTestGuard::new("svc_mock");
        let wsearch = reg.child("Services\\MockWSearch");
        let sysmain = reg.child("Services\\MockSysMain");

        reg_write(HKEY_CURRENT_USER, &wsearch, "Start", REG_DWORD, &2u32.to_le_bytes()).unwrap();
        reg_write(
            HKEY_CURRENT_USER,
            &wsearch,
            "DelayedAutoStart",
            REG_DWORD,
            &1u32.to_le_bytes(),
        )
        .unwrap();
        reg_write(HKEY_CURRENT_USER, &sysmain, "Start", REG_DWORD, &2u32.to_le_bytes()).unwrap();

        let entries = vec![
            capture_reg_entry(HKEY_CURRENT_USER, "HKCU", &wsearch, "Start").unwrap(),
            capture_reg_entry(HKEY_CURRENT_USER, "HKCU", &wsearch, "DelayedAutoStart").unwrap(),
            capture_reg_entry(HKEY_CURRENT_USER, "HKCU", &sysmain, "Start").unwrap(),
            capture_reg_entry(HKEY_CURRENT_USER, "HKCU", &sysmain, "DelayedAutoStart").unwrap(),
        ];

        // Mutate like disabling services
        reg_write(HKEY_CURRENT_USER, &wsearch, "Start", REG_DWORD, &4u32.to_le_bytes()).unwrap();
        reg_write(
            HKEY_CURRENT_USER,
            &wsearch,
            "DelayedAutoStart",
            REG_DWORD,
            &0u32.to_le_bytes(),
        )
        .unwrap();
        reg_write(HKEY_CURRENT_USER, &sysmain, "Start", REG_DWORD, &4u32.to_le_bytes()).unwrap();
        reg_write(
            HKEY_CURRENT_USER,
            &sysmain,
            "DelayedAutoStart",
            REG_DWORD,
            &0u32.to_le_bytes(),
        )
        .unwrap();

        restore_entries_only(&entries).unwrap();
        assert_eq!(reg_read_u32(HKEY_CURRENT_USER, &wsearch, "Start"), Some(2));
        assert_eq!(reg_read_u32(HKEY_CURRENT_USER, &wsearch, "DelayedAutoStart"), Some(1));
        assert_eq!(reg_read_u32(HKEY_CURRENT_USER, &sysmain, "Start"), Some(2));
        assert!(reg_read(HKEY_CURRENT_USER, &sysmain, "DelayedAutoStart").unwrap().is_none());
    }

    #[test]
    fn isolated_nic_multi_adapter_snapshot_and_rollback() {
        let reg = RegTestGuard::new("nic_mock");
        let base = reg.child("Interfaces");
        let nic_active = format!("{base}\\{{11111111-1111-1111-1111-111111111111}}");
        let nic_inactive = format!("{base}\\{{22222222-2222-2222-2222-222222222222}}");

        reg_write(
            HKEY_CURRENT_USER,
            &nic_active,
            "DhcpIPAddress",
            REG_SZ,
            &encode_sz("192.168.1.42"),
        )
        .unwrap();
        reg_write(
            HKEY_CURRENT_USER,
            &nic_active,
            "TcpAckFrequency",
            REG_DWORD,
            &2u32.to_le_bytes(),
        )
        .unwrap();
        reg_write(
            HKEY_CURRENT_USER,
            &nic_inactive,
            "IPAddress",
            REG_MULTI_SZ,
            &encode_multi_sz(&["0.0.0.0"]),
        )
        .unwrap();

        let active = enumerate_active_nic_paths(HKEY_CURRENT_USER, &base).unwrap();
        assert_eq!(active, vec![nic_active.clone()]);
        assert_eq!(read_nic_nodelay_state(HKEY_CURRENT_USER, &base), 0);

        let mut baseline = Vec::new();
        for n in &active {
            for v in ["TcpAckFrequency", "TcpNoDelay", "TcpDelAckTicks"] {
                baseline.push(capture_reg_entry(HKEY_CURRENT_USER, "HKCU", n, v).unwrap());
            }
        }

        apply_nic_nodelay(HKEY_CURRENT_USER, &base, true).unwrap();
        assert_eq!(read_nic_nodelay_state(HKEY_CURRENT_USER, &base), 1);
        assert!(reg_read(HKEY_CURRENT_USER, &nic_inactive, "TcpNoDelay").unwrap().is_none());

        restore_entries_only(&baseline).unwrap();
        assert_eq!(reg_read_u32(HKEY_CURRENT_USER, &nic_active, "TcpAckFrequency"), Some(2));
        assert!(reg_read(HKEY_CURRENT_USER, &nic_active, "TcpNoDelay").unwrap().is_none());
        assert!(reg_read(HKEY_CURRENT_USER, &nic_active, "TcpDelAckTicks").unwrap().is_none());
        assert_eq!(read_nic_nodelay_state(HKEY_CURRENT_USER, &base), 0);
    }

    #[test]
    fn task_xml_and_dism_output_parsers_and_baseline_roundtrip() {
        let utf16_disabled: Vec<u8> = [0xFFu8, 0xFE]
            .into_iter()
            .chain(
                "<Task><Settings><Enabled>false</Enabled></Settings></Task>"
                    .encode_utf16()
                    .flat_map(u16::to_le_bytes),
            )
            .collect();
        assert!(!parse_task_xml_enabled(&utf16_disabled));

        let utf8_enabled = b"\xEF\xBB\xBF<Task><Settings><Enabled>true</Enabled></Settings></Task>";
        assert!(parse_task_xml_enabled(utf8_enabled));

        let utf8_omitted = b"<Task><Settings><Hidden>true</Hidden></Settings></Task>";
        assert!(parse_task_xml_enabled(utf8_omitted));

        assert_eq!(
            parse_dism_feature_state("Feature Name : Recall\nState : Enabled\n"),
            Some("Enabled".to_string())
        );
        assert_eq!(
            parse_dism_feature_state("State : Disable Pending\n"),
            Some("DisablePending".to_string())
        );
        assert_eq!(
            parse_dism_feature_state("State : Disabled with Payload Removed\n"),
            Some("DisabledWithPayloadRemoved".to_string())
        );

        let rec = BaselineRecord {
            tweak_id: "comp-recall-feature-off".to_string(),
            tweak_name: "Recall".to_string(),
            captured_unix: 1700000000,
            entries: vec![BaselineEntry {
                create_key_only: true,
                ..Default::default()
            }],
            task_states: vec![TaskBaselineEntry {
                task_path: "\\Test\\Task".to_string(),
                existed: true,
                was_enabled: true,
            }],
            feature_states: vec![FeatureBaselineEntry {
                feature_name: "Recall".to_string(),
                existed: true,
                prior_state: "Enabled".to_string(),
            }],
            side_effect_backup: Some("381b4222-f694-41f0-9685-ff5bb260df2e".to_string()),
        };
        let json = serde_json::to_string(&rec).unwrap();
        let back: BaselineRecord = serde_json::from_str(&json).unwrap();
        assert_eq!(back.task_states, rec.task_states);
        assert_eq!(back.feature_states, rec.feature_states);
        assert_eq!(back.side_effect_backup, rec.side_effect_backup);
        assert!(back.entries[0].create_key_only);
    }

    #[test]
    fn sysinfo_unit_and_live_ffi_tests() {
        assert_eq!(
            sysinfo::normalize_os_name("Windows 10 Pro", "Professional", 10, 26200),
            "Windows 11 Pro"
        );
        assert_eq!(
            sysinfo::normalize_os_name("Windows Server 2022 Standard", "ServerStandard", 10, 26200),
            "Windows Server 2022 Standard"
        );
        assert_eq!(
            extract_guid("Power Scheme GUID: 381B4222-F694-41F0-9685-FF5BB260DF2E  (Balanced)"),
            Some("381b4222-f694-41f0-9685-ff5bb260df2e".to_string())
        );

        let reg_entries = vec![sysinfo::RegistryGpuEntry {
            driver_desc: "NVIDIA GeForce RTX 3070".to_string(),
            driver_version: "31.0.15.5123".to_string(),
            matching_device_id: "pci\\ven_10de&dev_2484&subsys_000010de".to_string(),
            vram_mb: 8192,
        }];
        assert_eq!(
            sysinfo::match_gpu_driver(0x10DE, 0x2484, "NVIDIA GeForce RTX 3070", &reg_entries),
            "31.0.15.5123"
        );
        // Empty DXGI adapter name must never false-match the first registry GPU
        assert_eq!(sysinfo::match_gpu_driver(0, 0, "", &reg_entries), "");
        assert_eq!(sysinfo::match_gpu_driver(0, 0, "   ", &reg_entries), "");
        assert!(sysinfo::match_gpu_registry_entry(0, 0, "", &reg_entries).is_none());

        // DXGI dedicated_video_memory == 0 falls back to matched registry entry's vram_mb
        let igpu = sysinfo::resolve_dxgi_gpu_info(
            "NVIDIA GeForce RTX 3070".to_string(),
            0x10DE,
            0x2484,
            0,
            &reg_entries,
        );
        assert_eq!(igpu.vram_mb, 8192);
        assert_eq!(igpu.driver_version, "31.0.15.5123");

        let big_vram_bytes: u64 = 8 * 1024 * 1024 * 1024;
        assert_eq!(big_vram_bytes / (1024 * 1024), 8192);

        let guard = TempDirGuard::new("mts_sysinfo_ro");
        let missing = guard.path.join("missing.mts");
        assert_eq!(sysinfo::inspect_memory_file_readonly(&missing), (false, 0, 0, 0));
        assert!(!missing.exists());

        let corrupt = guard.path.join("corrupt.mts");
        fs::write(&corrupt, b"{bad").unwrap();
        assert_eq!(sysinfo::inspect_memory_file_readonly(&corrupt), (false, 4, 0, 0));
        assert_eq!(fs::read(&corrupt).unwrap(), b"{bad");

        let valid = guard.path.join("valid.mts");
        let mut mem = MemoryFile::default();
        memory_file::seed_default_workshop_if_needed(&mut mem);
        save_memory_atomic(&valid, &mem).unwrap();
        let (is_valid, sz, b_cnt, m_cnt) = sysinfo::inspect_memory_file_readonly(&valid);
        assert!(is_valid);
        assert!(sz > 0);
        assert_eq!(b_cnt, 0);
        assert_eq!(m_cnt, mem.mods.len());

        // Null pointer error contract for wts_get_system_details
        let null_details = unsafe { take_ffi_json(wts_get_system_details(std::ptr::null())) };
        assert_eq!(null_details["ok"], false);
        assert!(!null_details["message"].as_str().unwrap_or("").is_empty());

        // Live FFI wts_get_system_details
        let c_valid = CString::new(valid.to_str().unwrap()).unwrap();
        let details = unsafe { take_ffi_json(wts_get_system_details(c_valid.as_ptr())) };
        assert_eq!(details["ok"], true);
        assert_eq!(details["app_version"], env!("CARGO_PKG_VERSION"));
        assert_eq!(details["core_dll_version"], env!("CARGO_PKG_VERSION"));
        assert!(!details["os_name"].as_str().unwrap().is_empty());
        assert!(!details["os_build"].as_str().unwrap().is_empty());
        assert!(!details["os_arch"].as_str().unwrap().is_empty());
        assert!(!details["hostname"].as_str().unwrap().is_empty());
        assert!(!details["uac_status"].as_str().unwrap().is_empty());
        assert!(!details["cpu_name"].as_str().unwrap().is_empty());
        assert!(details["cpu_cores"].as_u64().unwrap() > 0);
        assert!(details["cpu_threads"].as_u64().unwrap() > 0);
        assert!(details["ram_total_mb"].as_u64().unwrap() > 0);
        assert!(details["disks"].as_array().unwrap().iter().any(|d| d["drive"] == "C:\\"));
        assert_eq!(details["memory_valid"], true);
        assert_eq!(details["mods_count"], mem.mods.len());
    }

    #[test]
    fn ffi_error_contract_and_toggle_mod_tests() {
        let dir = TempDirGuard::new("mts_ffi_mods");
        let mem_path = dir.path.join("memory.mts");
        let reg = RegTestGuard::new("ffi_mod");
        let reg_path = reg.child("ModKey");

        // Pre-seed initial registry value = 5
        reg_write(HKEY_CURRENT_USER, &reg_path, "Setting", REG_DWORD, &5u32.to_le_bytes()).unwrap();

        let mut mem = MemoryFile::default();
        mem.workshop_seeded = true;
        mem.mods.push(WorkshopMod {
            id: "test-mod-ok".to_string(),
            kind: "windows_mod".to_string(),
            name: "Test Mod OK".to_string(),
            ops: vec![CustomRegistryOp {
                hive: "HKCU".to_string(),
                path: reg_path.clone(),
                value_name: "Setting".to_string(),
                value_type: "DWORD".to_string(),
                on_value: "1".to_string(),
                off_value: "0".to_string(),
            }],
            ..Default::default()
        });
        mem.mods.push(WorkshopMod {
            id: "test-mod-script-fail".to_string(),
            kind: "windows_mod".to_string(),
            name: "Test Mod Fail".to_string(),
            ops: vec![CustomRegistryOp {
                hive: "HKCU".to_string(),
                path: reg_path.clone(),
                value_name: "Setting".to_string(),
                value_type: "DWORD".to_string(),
                on_value: "9".to_string(),
                off_value: "0".to_string(),
            }],
            script_on: "exit 1".to_string(),
            ..Default::default()
        });
        save_memory_atomic(&mem_path, &mem).unwrap();

        let c_mem = CString::new(mem_path.to_str().unwrap()).unwrap();
        let c_ok = CString::new("test-mod-ok").unwrap();
        let c_fail = CString::new("test-mod-script-fail").unwrap();
        let c_unknown = CString::new("does-not-exist").unwrap();

        // Unknown tweak/revert always returns OpResult with new_state = -1
        let unk_apply = unsafe { take_ffi_json(wts_apply_tweak(c_mem.as_ptr(), c_unknown.as_ptr(), 1)) };
        assert_eq!(unk_apply["ok"], false);
        assert_eq!(unk_apply["new_state"], -1);

        let unk_rev = unsafe { take_ffi_json(wts_revert_tweak(c_mem.as_ptr(), c_unknown.as_ptr())) };
        assert_eq!(unk_rev["ok"], false);
        assert_eq!(unk_rev["new_state"], -1);

        // script_on failure rolls back ops back to original value 5 and preserves new_state = 0
        let fail_toggle = unsafe { take_ffi_json(wts_toggle_mod(c_mem.as_ptr(), c_fail.as_ptr(), 1)) };
        assert_eq!(fail_toggle["ok"], false);
        assert_eq!(fail_toggle["new_state"], 0);
        assert_eq!(reg_read_u32(HKEY_CURRENT_USER, &reg_path, "Setting"), Some(5));

        // Enable test-mod-ok -> writes 1, captures baseline (5)
        let on_res = unsafe { take_ffi_json(wts_toggle_mod(c_mem.as_ptr(), c_ok.as_ptr(), 1)) };
        assert_eq!(on_res["ok"], true);
        assert_eq!(on_res["new_state"], 1);
        assert_eq!(reg_read_u32(HKEY_CURRENT_USER, &reg_path, "Setting"), Some(1));

        // Disable test-mod-ok -> restores BaselineRecord (5, NOT off_value 0!)
        let off_res = unsafe { take_ffi_json(wts_toggle_mod(c_mem.as_ptr(), c_ok.as_ptr(), 0)) };
        assert_eq!(off_res["ok"], true);
        assert_eq!(off_res["new_state"], 0);
        assert_eq!(reg_read_u32(HKEY_CURRENT_USER, &reg_path, "Setting"), Some(5));
        let mem_after = load_memory(&mem_path).unwrap();
        assert!(!mem_after.baselines.contains_key("test-mod-ok"));

        // wts_revert_all returns RevertAllResult with restart_explorer/requires_reboot and logs errors
        let mut mem_err = load_memory(&mem_path).unwrap();
        mem_err.baselines.insert(
            "bad-hex-entry".to_string(),
            BaselineRecord {
                tweak_id: "bad-hex-entry".to_string(),
                tweak_name: "Broken Entry".to_string(),
                captured_unix: 1,
                entries: vec![BaselineEntry {
                    hive: "HKCU".to_string(),
                    path: reg_path.clone(),
                    value_name: "Setting".to_string(),
                    existed: true,
                    reg_type: REG_DWORD,
                    data_hex: "ZZZ".to_string(),
                    ..Default::default()
                }],
                ..Default::default()
            },
        );
        save_memory_atomic(&mem_path, &mem_err).unwrap();
        let rev_all = unsafe { take_ffi_json(wts_revert_all(c_mem.as_ptr())) };
        assert_eq!(rev_all["ok"], false);
        assert!(rev_all.get("restart_explorer").is_some());
        assert!(rev_all.get("requires_reboot").is_some());
        let mem_hist = load_memory(&mem_path).unwrap();
        assert!(mem_hist.history.iter().any(|h| h.action == "restore_error" && h.tweak_id == "bad-hex-entry"));
    }

    #[test]
    fn side_effect_restore_resolution_tests() {
        let mut hib = BaselineRecord {
            tweak_id: "hibernation-off".to_string(),
            tweak_name: "Hibernation".to_string(),
            captured_unix: 1,
            entries: vec![],
            task_states: vec![],
            feature_states: vec![],
            side_effect_backup: Some("on".to_string()),
        };
        assert!(resolve_hibernation_restore_on(&hib));

        hib.side_effect_backup = Some("off".to_string());
        assert!(!resolve_hibernation_restore_on(&hib));

        hib.side_effect_backup = None;
        hib.entries = vec![BaselineEntry {
            existed: false,
            data_hex: String::new(),
            ..Default::default()
        }];
        assert!(!resolve_hibernation_restore_on(&hib));

        hib.entries = vec![BaselineEntry {
            existed: true,
            data_hex: "01000000".to_string(),
            ..Default::default()
        }];
        assert!(resolve_hibernation_restore_on(&hib));

        let mut pwr = BaselineRecord {
            tweak_id: "high-perf-power".to_string(),
            tweak_name: "Power".to_string(),
            captured_unix: 1,
            entries: vec![],
            task_states: vec![],
            feature_states: vec![],
            side_effect_backup: Some("a1841308-3541-4fab-bc81-f71556f20b4a".to_string()),
        };
        assert_eq!(
            resolve_power_scheme_restore_guid(&pwr),
            "a1841308-3541-4fab-bc81-f71556f20b4a"
        );

        pwr.side_effect_backup = None;
        pwr.entries = vec![BaselineEntry {
            existed: true,
            data_hex: memory_file::to_hex(&encode_sz("381b4222-f694-41f0-9685-ff5bb260df2e")),
            ..Default::default()
        }];
        assert_eq!(
            resolve_power_scheme_restore_guid(&pwr),
            "381b4222-f694-41f0-9685-ff5bb260df2e"
        );

        pwr.side_effect_backup = Some(String::new());
        pwr.entries.clear();
        assert_eq!(
            resolve_power_scheme_restore_guid(&pwr),
            "381b4222-f694-41f0-9685-ff5bb260df2e"
        );
    }

    #[test]
    fn run_powercfg_error_propagation_test() {
        let err = run_powercfg(&["/invalid_wts_flag_test"]).unwrap_err();
        assert!(err.contains("powercfg"), "Unexpected error: {err}");
        assert!(!err.trim().is_empty());
    }

    #[test]
    fn high_perf_power_case_insensitive_guid_scan_test() {
        let reg = RegTestGuard::new("pwr_guid_scan");
        let path = Box::leak(reg.child("PowerSchemes").into_boxed_str());
        let ops: &'static [RegOp] = Box::leak(
            vec![RegOp {
                hive: Hive::HKCU,
                path,
                name: "ActivePowerScheme",
                on: RegAction::Set(RegVal::Sz("8c5e7fda-e8bf-4a96-9a85-a6e23a8c635c")),
                off: RegAction::Set(RegVal::Sz("381b4222-f694-41f0-9685-ff5bb260df2e")),
                probe_key_exists: false,
            }]
            .into_boxed_slice(),
        );
        let t = TweakDef {
            id: "test-high-perf-scan",
            name: "Power Scan",
            description: "Test",
            category: Category::Performance,
            os: OsTarget::All,
            risk: RiskLevel::Moderate,
            requires_admin: false,
            restart_explorer: false,
            requires_reboot: false,
            off_label: "Balanced",
            on_label: "High",
            ops,
            side_effect: Some(SideEffect::HighPerfPower),
        };

        reg_write(
            HKEY_CURRENT_USER,
            path,
            "ActivePowerScheme",
            REG_SZ,
            &encode_sz("{8C5E7FDA-E8BF-4A96-9A85-A6E23A8C635C}"),
        )
        .unwrap();
        assert_eq!(read_tweak_state(&t), 1);

        reg_write(
            HKEY_CURRENT_USER,
            path,
            "ActivePowerScheme",
            REG_SZ,
            &encode_sz("381B4222-F694-41F0-9685-FF5BB260DF2E"),
        )
        .unwrap();
        assert_eq!(read_tweak_state(&t), 0);

        reg_write(
            HKEY_CURRENT_USER,
            path,
            "ActivePowerScheme",
            REG_SZ,
            &encode_sz("a1841308-3541-4fab-bc81-f71556f20b4a"),
        )
        .unwrap();
        assert_eq!(read_tweak_state(&t), -1);
    }

    #[test]
    fn wts_revert_tweak_mod_restart_explorer_and_toggle_cur_state_test() {
        let dir = TempDirGuard::new("mts_mod_revert");
        let mem_path = dir.path.join("memory.mts");
        let reg = RegTestGuard::new("mod_rev");
        let reg_path = reg.child("ShellMod");
        reg_write(HKEY_CURRENT_USER, &reg_path, "EnabledFlag", REG_DWORD, &7u32.to_le_bytes()).unwrap();

        let mut mem = MemoryFile::default();
        mem.workshop_seeded = true;
        mem.mods.push(WorkshopMod {
            id: "test-mod-explorer".to_string(),
            kind: "windows_mod".to_string(),
            name: "Explorer Mod".to_string(),
            restart_explorer: true,
            ops: vec![CustomRegistryOp {
                hive: "HKCU".to_string(),
                path: reg_path.clone(),
                value_name: "EnabledFlag".to_string(),
                value_type: "DWORD".to_string(),
                on_value: "1".to_string(),
                off_value: "0".to_string(),
            }],
            ..Default::default()
        });
        // Mod already marked enabled=true whose script_on fails -> rollback sets enabled=false -> new_state must be 0
        mem.mods.push(WorkshopMod {
            id: "test-mod-prev-enabled-fail".to_string(),
            kind: "windows_mod".to_string(),
            name: "Prev Enabled Fail".to_string(),
            enabled: true,
            ops: vec![CustomRegistryOp {
                hive: "HKCU".to_string(),
                path: reg_path.clone(),
                value_name: "FailFlag".to_string(),
                value_type: "DWORD".to_string(),
                on_value: "1".to_string(),
                off_value: "0".to_string(),
            }],
            script_on: "exit 1".to_string(),
            ..Default::default()
        });
        save_memory_atomic(&mem_path, &mem).unwrap();

        let c_mem = CString::new(mem_path.to_str().unwrap()).unwrap();
        let c_mod_exp = CString::new("test-mod-explorer").unwrap();
        let c_mod_prev = CString::new("test-mod-prev-enabled-fail").unwrap();

        let on_res = unsafe { take_ffi_json(wts_toggle_mod(c_mem.as_ptr(), c_mod_exp.as_ptr(), 1)) };
        assert_eq!(on_res["ok"], true);
        assert_eq!(on_res["restart_explorer"], true);
        assert_eq!(reg_read_u32(HKEY_CURRENT_USER, &reg_path, "EnabledFlag"), Some(1));

        let rev_res = unsafe { take_ffi_json(wts_revert_tweak(c_mem.as_ptr(), c_mod_exp.as_ptr())) };
        assert_eq!(rev_res["ok"], true);
        assert_eq!(rev_res["restart_explorer"], true);
        assert_eq!(rev_res["new_state"], 0);
        assert_eq!(reg_read_u32(HKEY_CURRENT_USER, &reg_path, "EnabledFlag"), Some(7));

        let mem_after_rev = load_memory(&mem_path).unwrap();
        assert!(!mem_after_rev.baselines.contains_key("test-mod-explorer"));
        assert!(!mem_after_rev.mods.iter().find(|m| m.id == "test-mod-explorer").unwrap().enabled);

        // Toggle when prev_state == 1 and script_on fails -> must report cur_state == 0 after rollback
        let fail_res = unsafe { take_ffi_json(wts_toggle_mod(c_mem.as_ptr(), c_mod_prev.as_ptr(), 1)) };
        assert_eq!(fail_res["ok"], false);
        assert_eq!(fail_res["new_state"], 0);
        assert!(reg_read(HKEY_CURRENT_USER, &reg_path, "FailFlag").unwrap().is_none());
        let mem_after_fail = load_memory(&mem_path).unwrap();
        assert!(
            !mem_after_fail
                .mods
                .iter()
                .find(|m| m.id == "test-mod-prev-enabled-fail")
                .unwrap()
                .enabled
        );
    }

    #[test]
    fn ffi_custom_tweak_disk_roundtrip_and_failed_apply_no_phantom_baseline_test() {
        let dir = TempDirGuard::new("mts_ffi_roundtrip");
        let mem_path = dir.path.join("memory.mts");
        let reg = RegTestGuard::new("ffi_rt");
        let reg_path = reg.child("CustomKey");
        reg_write(HKEY_CURRENT_USER, &reg_path, "ValA", REG_DWORD, &42u32.to_le_bytes()).unwrap();

        // Seed empty memory file on disk
        let init_mem = MemoryFile {
            workshop_seeded: true,
            ..Default::default()
        };
        save_memory_atomic(&mem_path, &init_mem).unwrap();

        let custom_ok = CustomTweak {
            id: "custom-rt-ok".to_string(),
            author_id: "local".to_string(),
            author_name: "Tester".to_string(),
            name: "Roundtrip Custom".to_string(),
            category: "Explorer".to_string(),
            os: "All".to_string(),
            description: "Isolated test tweak".to_string(),
            created_unix: 1700000000,
            ops: vec![
                CustomRegistryOp {
                    hive: "HKCU".to_string(),
                    path: reg_path.clone(),
                    value_name: "ValA".to_string(),
                    value_type: "DWORD".to_string(),
                    on_value: "1".to_string(),
                    off_value: "0".to_string(),
                },
                CustomRegistryOp {
                    hive: "HKCU".to_string(),
                    path: reg_path.clone(),
                    value_name: "ValB".to_string(),
                    value_type: "SZ".to_string(),
                    on_value: "enabled".to_string(),
                    off_value: "disabled".to_string(),
                },
            ],
        };

        let c_mem = CString::new(mem_path.to_str().unwrap()).unwrap();
        let c_custom_json = CString::new(serde_json::to_string(&custom_ok).unwrap()).unwrap();
        let c_id_ok = CString::new("custom-rt-ok").unwrap();

        let save_res = unsafe { take_ffi_json(wts_save_custom_tweak(c_mem.as_ptr(), c_custom_json.as_ptr())) };
        assert_eq!(save_res["ok"], true);

        let apply_res = unsafe { take_ffi_json(wts_apply_tweak(c_mem.as_ptr(), c_id_ok.as_ptr(), 1)) };
        assert_eq!(apply_res["ok"], true);
        assert_eq!(apply_res["new_state"], 1);
        assert_eq!(reg_read_u32(HKEY_CURRENT_USER, &reg_path, "ValA"), Some(1));
        assert_eq!(
            reg_read(HKEY_CURRENT_USER, &reg_path, "ValB").unwrap().unwrap().1,
            encode_sz("enabled")
        );

        let mem_mid = load_memory(&mem_path).unwrap();
        assert!(mem_mid.baselines.contains_key("custom-rt-ok"));

        let rev_res = unsafe { take_ffi_json(wts_revert_tweak(c_mem.as_ptr(), c_id_ok.as_ptr())) };
        assert_eq!(rev_res["ok"], true);
        assert_eq!(reg_read_u32(HKEY_CURRENT_USER, &reg_path, "ValA"), Some(42));
        assert!(reg_read(HKEY_CURRENT_USER, &reg_path, "ValB").unwrap().is_none());
        assert!(!load_memory(&mem_path).unwrap().baselines.contains_key("custom-rt-ok"));

        // Re-apply then revert via wts_revert_all
        let apply_again = unsafe { take_ffi_json(wts_apply_tweak(c_mem.as_ptr(), c_id_ok.as_ptr(), 1)) };
        assert_eq!(apply_again["ok"], true);
        let rev_all = unsafe { take_ffi_json(wts_revert_all(c_mem.as_ptr())) };
        assert_eq!(rev_all["ok"], true);
        assert_eq!(reg_read_u32(HKEY_CURRENT_USER, &reg_path, "ValA"), Some(42));
        assert!(reg_read(HKEY_CURRENT_USER, &reg_path, "ValB").unwrap().is_none());
        assert!(load_memory(&mem_path).unwrap().baselines.is_empty());

        // Failed wts_apply_tweak must roll back partial op and leave NO phantom BaselineRecord
        let custom_fail = CustomTweak {
            id: "custom-rt-fail".to_string(),
            author_id: "local".to_string(),
            author_name: "Tester".to_string(),
            name: "Failing Custom".to_string(),
            category: "Explorer".to_string(),
            os: "All".to_string(),
            description: "Fails on second op".to_string(),
            created_unix: 1700000000,
            ops: vec![
                CustomRegistryOp {
                    hive: "HKCU".to_string(),
                    path: reg_path.clone(),
                    value_name: "ValA".to_string(),
                    value_type: "DWORD".to_string(),
                    on_value: "99".to_string(),
                    off_value: "0".to_string(),
                },
                CustomRegistryOp {
                    hive: "HKCU".to_string(),
                    path: reg_path.clone(),
                    value_name: "BadDwordVal".to_string(),
                    value_type: "DWORD".to_string(),
                    on_value: "not_a_number".to_string(),
                    off_value: "0".to_string(),
                },
            ],
        };
        let c_fail_json = CString::new(serde_json::to_string(&custom_fail).unwrap()).unwrap();
        let c_id_fail = CString::new("custom-rt-fail").unwrap();
        let save_fail = unsafe { take_ffi_json(wts_save_custom_tweak(c_mem.as_ptr(), c_fail_json.as_ptr())) };
        assert_eq!(save_fail["ok"], true);

        let apply_fail = unsafe { take_ffi_json(wts_apply_tweak(c_mem.as_ptr(), c_id_fail.as_ptr(), 1)) };
        assert_eq!(apply_fail["ok"], false);
        assert_eq!(reg_read_u32(HKEY_CURRENT_USER, &reg_path, "ValA"), Some(42));
        let mem_after_fail = load_memory(&mem_path).unwrap();
        assert!(!mem_after_fail.baselines.contains_key("custom-rt-fail"));

        // Built-in failed apply rollback helper leaves no phantom baseline (e.g., Nagle 0 NICs / Recall)
        let mut mem_builtin = MemoryFile::default();
        mem_builtin.baselines.insert(
            "nagle-tcp-nodelay".to_string(),
            BaselineRecord {
                tweak_id: "nagle-tcp-nodelay".to_string(),
                tweak_name: "Nagle".to_string(),
                captured_unix: 1,
                entries: vec![],
                ..Default::default()
            },
        );
        rollback_failed_new_baseline(&mut mem_builtin, find_tweak("nagle-tcp-nodelay").unwrap());
        assert!(!mem_builtin.baselines.contains_key("nagle-tcp-nodelay"));

        mem_builtin.baselines.insert(
            "comp-recall-feature-off".to_string(),
            BaselineRecord {
                tweak_id: "comp-recall-feature-off".to_string(),
                tweak_name: "Recall".to_string(),
                captured_unix: 1,
                feature_states: vec![FeatureBaselineEntry {
                    feature_name: "Recall".to_string(),
                    existed: false,
                    prior_state: String::new(),
                }],
                ..Default::default()
            },
        );
        rollback_failed_new_baseline(&mut mem_builtin, find_tweak("comp-recall-feature-off").unwrap());
        assert!(!mem_builtin.baselines.contains_key("comp-recall-feature-off"));

        // Batch skips cross-OS (and incompatible component) tweaks cleanly with ok: true
        let sys = get_system_info();
        let cross_os_id = if sys.is_windows_11 {
            "win10-news-off"
        } else {
            "win11-classic-menu"
        };
        let mut batch_ids = vec![cross_os_id];
        let recall = find_tweak("comp-recall-feature-off").unwrap();
        if !is_side_effect_compatible(recall.side_effect) {
            batch_ids.push("comp-recall-feature-off");
        }
        let c_ids = CString::new(serde_json::to_string(&batch_ids).unwrap()).unwrap();
        let c_prof = CString::new("Compat Test").unwrap();
        let batch_res = unsafe {
            take_ffi_json(wts_apply_batch(c_mem.as_ptr(), c_ids.as_ptr(), 1, c_prof.as_ptr()))
        };
        assert_eq!(batch_res["ok"], true);
        assert_eq!(batch_res["applied_count"], 0);
        assert_eq!(batch_res["failed_count"], 0);
        assert!(load_memory(&mem_path).unwrap().baselines.is_empty());
    }

    #[test]
    fn hook_engine_validation_scoping_and_miniapp_roundtrip() {
        let dir = TempDirGuard::new("hook_engine_test");
        let bad_dll = dir.path.join("not_a_dll.dll");
        fs::write(&bad_dll, b"NOT_PE_BYTES").unwrap();

        let res_missing = hook_engine::validate_mod_dll(&dir.path.join("missing.dll").to_string_lossy());
        assert!(!res_missing.ok);

        let res_bad = hook_engine::validate_mod_dll(&bad_dll.to_string_lossy());
        assert!(!res_bad.ok);

        assert!(hook_engine::is_protected_process("lsass.exe", 900));
        assert!(hook_engine::is_protected_process("notepad.exe", std::process::id()));
        assert!(!hook_engine::is_protected_process("notepad.exe", 99999));

        assert!(hook_engine::matches_filters(
            "notepad.exe",
            r"C:\Windows\System32\notepad.exe",
            &["*.exe".to_string()],
            &["explorer.exe".to_string()],
        ));
        assert!(!hook_engine::matches_filters(
            "explorer.exe",
            r"C:\Windows\explorer.exe",
            &["*".to_string()],
            &["explorer.exe".to_string()],
        ));

        let mem_path = dir.path.join("memory.mts");
        let c_mem = CString::new(mem_path.to_string_lossy().as_bytes()).unwrap();
        let mini_json = r#"{"id":"mini-1","name":"Test Tool","description":"Test","executable_path":"cmd.exe","arguments":"/c echo ok","working_directory":"","run_as_admin":false,"auto_start":false,"category":"Utilities","created_at":0}"#;
        let c_mini = CString::new(mini_json).unwrap();
        let save_res = unsafe { take_ffi_json(wts_save_mini_app(c_mem.as_ptr(), c_mini.as_ptr())) };
        assert_eq!(save_res["ok"], true);
        let loaded = load_memory(&mem_path).unwrap();
        assert_eq!(loaded.mini_apps.len(), 1);
        assert_eq!(loaded.mini_apps[0].name, "Test Tool");

        let c_id = CString::new("mini-1").unwrap();
        let del_res = unsafe { take_ffi_json(wts_delete_mini_app(c_mem.as_ptr(), c_id.as_ptr())) };
        assert_eq!(del_res["ok"], true);
        assert!(load_memory(&mem_path).unwrap().mini_apps.is_empty());
    }

    #[test]
    fn latency_benchmark_and_trusted_installer_guard_tests() {
        let snap = measure_latency();
        assert!(snap.ok);
        assert!(snap.score >= 10 && snap.score <= 100);
        assert!(snap.sleep_avg_ms > 0.0);
        assert!(snap.timer_resolution_ms > 0.0);

        // Critical OS paths/hives/services must be strictly blocked by guardrails
        assert!(power_tools::is_critical_os_target("delete_file", r"C:\Windows\System32").is_some());
        assert!(power_tools::is_critical_os_target("delete_file", r"C:\Windows\System32\ntoskrnl.exe").is_some());
        assert!(power_tools::is_critical_os_target("delete_reg_key", r"HKLM\SYSTEM\CurrentControlSet").is_some());
        assert!(power_tools::is_critical_os_target("disable_service", "TrustedInstaller").is_some());
        assert!(power_tools::is_critical_os_target("delete_file", r"C:\Temp\some_bloat_folder").is_none());
    }

    #[test]
    fn auto_reapply_drift_guard_restores_reverted_tweak_test() {
        let dir = TempDirGuard::new("guard_reapply");
        let mem_path = dir.path.join("memory.mts");
        let c_mem = CString::new(mem_path.to_string_lossy().as_bytes()).unwrap();
        let sub = format!("Software\\MyTweakerStudio_GuardTest_{}", std::process::id());

        let custom = CustomTweak {
            id: "guard.ct.1".to_string(),
            author_id: "local".to_string(),
            author_name: "Tester".to_string(),
            name: "Guard Test Tweak".to_string(),
            description: "Drift guard verification".to_string(),
            category: "Performance".to_string(),
            os: "All".to_string(),
            ops: vec![memory_file::CustomRegistryOp {
                hive: "HKCU".to_string(),
                path: sub.clone(),
                value_name: "FastFlag".to_string(),
                value_type: "DWORD".to_string(),
                on_value: "1".to_string(),
                off_value: "0".to_string(),
            }],
            created_unix: 1,
        };
        let c_custom = CString::new(serde_json::to_string(&custom).unwrap()).unwrap();
        let save_res = unsafe { take_ffi_json(wts_save_custom_tweak(c_mem.as_ptr(), c_custom.as_ptr())) };
        assert_eq!(save_res["ok"], true);

        let c_tid = CString::new("guard.ct.1").unwrap();
        let apply_res = unsafe { take_ffi_json(wts_apply_tweak(c_mem.as_ptr(), c_tid.as_ptr(), 1)) };
        assert_eq!(apply_res["ok"], true);
        assert!(load_memory(&mem_path).unwrap().active_guard_tweaks.contains(&"guard.ct.1".to_string()));

        // Simulate Windows Update overwriting the guarded value back to 0
        crate::win32::reg_write(crate::win32::HKEY_CURRENT_USER, &sub, "FastFlag", crate::win32::REG_DWORD, &0u32.to_le_bytes()).unwrap();

        let guard_res = unsafe { take_ffi_json(wts_check_and_reapply_guard(c_mem.as_ptr())) };
        assert_eq!(guard_res["ok"], true);
        assert_eq!(guard_res["checked_count"], 1);
        assert_eq!(guard_res["restored_ids"][0], "guard.ct.1");
        assert_eq!(
            crate::win32::reg_read_u32(crate::win32::HKEY_CURRENT_USER, &sub, "FastFlag"),
            Some(1)
        );

        let _ = crate::win32::reg_delete_tree(crate::win32::HKEY_CURRENT_USER, &sub);
    }
}
