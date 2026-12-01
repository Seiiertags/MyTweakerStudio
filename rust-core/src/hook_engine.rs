#![allow(non_snake_case, non_camel_case_types)]

use crate::win32::{reg_write, wide, DWORD, HKEY_CURRENT_USER, REG_DWORD, REG_SZ};
use serde::Serialize;
use std::collections::BTreeMap;
use std::ffi::c_void;
use std::fs;
use std::mem::{size_of, zeroed};
use std::os::windows::process::CommandExt;
use std::path::{Path, PathBuf};
use std::process::Command;
use std::ptr;

const PROCESS_CREATE_THREAD: DWORD = 0x0002;
const PROCESS_QUERY_INFORMATION: DWORD = 0x0400;
const PROCESS_VM_OPERATION: DWORD = 0x0008;
const PROCESS_VM_WRITE: DWORD = 0x0020;
const PROCESS_VM_READ: DWORD = 0x0010;
const MEM_COMMIT: DWORD = 0x1000;
const MEM_RESERVE: DWORD = 0x2000;
const MEM_RELEASE: DWORD = 0x8000;
const PAGE_READWRITE: DWORD = 0x04;
const INFINITE_TIMEOUT_MS: DWORD = 5000;
const WAIT_OBJECT_0: DWORD = 0;
const TH32CS_SNAPPROCESS: DWORD = 0x0000_0002;
const TH32CS_SNAPMODULE: DWORD = 0x0000_0008;
const TH32CS_SNAPMODULE32: DWORD = 0x0000_0010;
const INVALID_HANDLE: *mut c_void = -1isize as *mut c_void;
const CREATE_NO_WINDOW: DWORD = 0x0800_0000;

#[repr(C)]
struct PROCESSENTRY32W {
    dwSize: DWORD,
    cntUsage: DWORD,
    th32ProcessID: DWORD,
    th32DefaultHeapID: usize,
    th32ModuleID: DWORD,
    cntThreads: DWORD,
    th32ParentProcessID: DWORD,
    pcPriClassBase: i32,
    dwFlags: DWORD,
    szExeFile: [u16; 260],
}

#[repr(C)]
struct MODULEENTRY32W {
    dwSize: DWORD,
    th32ModuleID: DWORD,
    th32ProcessID: DWORD,
    GlblcntUsage: DWORD,
    ProccntUsage: DWORD,
    modBaseAddr: *mut u8,
    modBaseSize: DWORD,
    hModule: *mut c_void,
    szModule: [u16; 256],
    szExePath: [u16; 260],
}

#[link(name = "Kernel32")]
unsafe extern "system" {
    fn GetCurrentProcessId() -> DWORD;
    fn OpenProcess(dwDesiredAccess: DWORD, bInheritHandle: i32, dwProcessId: DWORD) -> *mut c_void;
    fn CloseHandle(hObject: *mut c_void) -> i32;
    fn VirtualAllocEx(
        hProcess: *mut c_void,
        lpAddress: *mut c_void,
        dwSize: usize,
        flAllocationType: DWORD,
        flProtect: DWORD,
    ) -> *mut c_void;
    fn VirtualFreeEx(
        hProcess: *mut c_void,
        lpAddress: *mut c_void,
        dwSize: usize,
        dwFreeType: DWORD,
    ) -> i32;
    fn WriteProcessMemory(
        hProcess: *mut c_void,
        lpBaseAddress: *mut c_void,
        lpBuffer: *const c_void,
        nSize: usize,
        lpNumberOfBytesWritten: *mut usize,
    ) -> i32;
    fn CreateRemoteThread(
        hProcess: *mut c_void,
        lpThreadAttributes: *mut c_void,
        dwStackSize: usize,
        lpStartAddress: *const c_void,
        lpParameter: *mut c_void,
        dwCreationFlags: DWORD,
        lpThreadId: *mut DWORD,
    ) -> *mut c_void;
    fn WaitForSingleObject(hHandle: *mut c_void, dwMilliseconds: DWORD) -> DWORD;
    fn GetExitCodeThread(hThread: *mut c_void, lpExitCode: *mut DWORD) -> i32;
    fn GetModuleHandleW(lpModuleName: *const u16) -> *mut c_void;
    fn GetProcAddress(hModule: *mut c_void, lpProcName: *const u8) -> *const c_void;
    fn CreateToolhelp32Snapshot(dwFlags: DWORD, th32ProcessID: DWORD) -> *mut c_void;
    fn Process32FirstW(hSnapshot: *mut c_void, lppe: *mut PROCESSENTRY32W) -> i32;
    fn Process32NextW(hSnapshot: *mut c_void, lppe: *mut PROCESSENTRY32W) -> i32;
    fn Module32FirstW(hSnapshot: *mut c_void, lpme: *mut MODULEENTRY32W) -> i32;
    fn Module32NextW(hSnapshot: *mut c_void, lpme: *mut MODULEENTRY32W) -> i32;
    fn QueryFullProcessImageNameW(
        hProcess: *mut c_void,
        dwFlags: DWORD,
        lpExeName: *mut u16,
        lpdwSize: *mut DWORD,
    ) -> i32;
    fn IsWow64Process(hProcess: *mut c_void, Wow64Process: *mut i32) -> i32;
    fn GetLastError() -> DWORD;
}

type IsWow64Process2Fn = unsafe extern "system" fn(*mut c_void, *mut u16, *mut u16) -> i32;

#[derive(Debug, Clone, Serialize)]
pub struct DllValidationResult {
    pub ok: bool,
    pub message: String,
    pub arch: String,
    pub has_wh_init: bool,
    pub has_wh_uninit: bool,
    pub has_wts_engine: bool,
    pub exports: Vec<String>,
    #[serde(skip_serializing)]
    pub export_rvas: BTreeMap<String, u32>,
}

#[derive(Debug, Clone, Serialize)]
pub struct CompileResult {
    pub ok: bool,
    pub message: String,
    pub dll_path: String,
    pub compiler_log: String,
}

#[derive(Debug, Clone, Serialize)]
pub struct AttachResult {
    pub ok: bool,
    pub message: String,
    pub attached_pids: Vec<u32>,
    pub skipped: Vec<String>,
    pub errors: Vec<String>,
}

#[derive(Debug, Clone, Serialize)]
pub struct DetachResult {
    pub ok: bool,
    pub message: String,
    pub detached_pids: Vec<u32>,
    pub errors: Vec<String>,
}

#[derive(Debug, Clone, Serialize)]
pub struct ModLogLine {
    pub line: String,
}

#[derive(Debug, Clone, Serialize)]
pub struct ModLogsResult {
    pub ok: bool,
    pub logs: Vec<ModLogLine>,
    pub active_pids: Vec<u32>,
}

#[derive(Debug, Clone, Serialize)]
pub struct ProcessEntryInfo {
    pub pid: u32,
    pub name: String,
    pub path: String,
    pub arch: String,
    pub is_protected: bool,
}

fn read_u16_le(b: &[u8], off: usize) -> Option<u16> {
    b.get(off..off + 2).map(|s| u16::from_le_bytes([s[0], s[1]]))
}

fn read_u32_le(b: &[u8], off: usize) -> Option<u32> {
    b.get(off..off + 4)
        .map(|s| u32::from_le_bytes([s[0], s[1], s[2], s[3]]))
}

fn read_cstr_slice(b: &[u8], off: usize) -> Option<String> {
    if off >= b.len() {
        return None;
    }
    let end = b[off..].iter().position(|&c| c == 0)?;
    Some(String::from_utf8_lossy(&b[off..off + end]).to_string())
}

fn rva_to_offset(sections: &[(u32, u32, u32, u32)], rva: u32) -> Option<usize> {
    for &(vaddr, vsize, raw_ptr, raw_size) in sections {
        let span = vsize.max(raw_size);
        if rva >= vaddr && rva < vaddr.saturating_add(span) {
            return Some((rva - vaddr + raw_ptr) as usize);
        }
    }
    None
}

pub fn validate_mod_dll(dll_path: &str) -> DllValidationResult {
    let err = |msg: &str| DllValidationResult {
        ok: false,
        message: msg.to_string(),
        arch: "unknown".to_string(),
        has_wh_init: false,
        has_wh_uninit: false,
        has_wts_engine: false,
        exports: Vec::new(),
        export_rvas: BTreeMap::new(),
    };

    let p = Path::new(dll_path);
    if !p.exists() || !p.is_file() {
        return err("Файл DLL мода не найден");
    }
    let bytes = match fs::read(p) {
        Ok(b) => b,
        Err(e) => return err(&format!("Не удалось прочитать DLL: {e}")),
    };
    if bytes.len() < 128 || read_u16_le(&bytes, 0) != Some(0x5A4D) {
        return err("Файл не является корректным PE-модулем (отсутствует MZ заголовок)");
    }
    let pe_off = match read_u32_le(&bytes, 0x3C) {
        Some(v) => v as usize,
        None => return err("Повреждённый PE-сдвиг"),
    };
    if read_u32_le(&bytes, pe_off) != Some(0x0000_4550) {
        return err("Некорректная PE-сигнатура (ожидалось PE\\0\\0)");
    }

    let coff_off = pe_off + 4;
    let machine = read_u16_le(&bytes, coff_off).unwrap_or(0);
    let num_sections = read_u16_le(&bytes, coff_off + 2).unwrap_or(0) as usize;
    let opt_size = read_u16_le(&bytes, coff_off + 16).unwrap_or(0) as usize;
    let characteristics = read_u16_le(&bytes, coff_off + 18).unwrap_or(0);

    if (characteristics & 0x2000) == 0 {
        return err("Файл является EXE, а не библиотекой DLL (нет флага IMAGE_FILE_DLL)");
    }

    let arch = match machine {
        0x8664 => "x64",
        0x014C => "x86",
        0xAA64 => "ARM64",
        _ => "unknown",
    }
    .to_string();

    if machine != 0x8664 {
        return DllValidationResult {
            ok: false,
            message: format!("Несовместимая архитектура DLL ({arch}); хост MyTweakerStudio работает в x64"),
            arch,
            has_wh_init: false,
            has_wh_uninit: false,
            has_wts_engine: false,
            exports: Vec::new(),
            export_rvas: BTreeMap::new(),
        };
    }

    let opt_off = coff_off + 20;
    let magic = read_u16_le(&bytes, opt_off).unwrap_or(0);
    let export_dir_rva_off = if magic == 0x20B {
        opt_off + 112 // PE32+
    } else if magic == 0x10B {
        opt_off + 96 // PE32
    } else {
        return err("Неизвестный формат Optional Header");
    };

    let sec_off = opt_off + opt_size;
    let mut sections = Vec::with_capacity(num_sections);
    for i in 0..num_sections {
        let s = sec_off + i * 40;
        if s + 40 > bytes.len() {
            break;
        }
        let vsize = read_u32_le(&bytes, s + 8).unwrap_or(0);
        let vaddr = read_u32_le(&bytes, s + 12).unwrap_or(0);
        let raw_size = read_u32_le(&bytes, s + 16).unwrap_or(0);
        let raw_ptr = read_u32_le(&bytes, s + 20).unwrap_or(0);
        sections.push((vaddr, vsize, raw_ptr, raw_size));
    }

    let export_rva = read_u32_le(&bytes, export_dir_rva_off).unwrap_or(0);
    let mut exports = Vec::new();
    let mut export_rvas = BTreeMap::new();

    if export_rva > 0 {
        if let Some(exp_off) = rva_to_offset(&sections, export_rva) {
            let num_names = read_u32_le(&bytes, exp_off + 24).unwrap_or(0) as usize;
            let addr_funcs_rva = read_u32_le(&bytes, exp_off + 28).unwrap_or(0);
            let addr_names_rva = read_u32_le(&bytes, exp_off + 32).unwrap_or(0);
            let addr_ords_rva = read_u32_le(&bytes, exp_off + 36).unwrap_or(0);

            if let (Some(fn_off), Some(nm_off), Some(ord_off)) = (
                rva_to_offset(&sections, addr_funcs_rva),
                rva_to_offset(&sections, addr_names_rva),
                rva_to_offset(&sections, addr_ords_rva),
            ) {
                for i in 0..num_names.min(4096) {
                    let Some(name_rva) = read_u32_le(&bytes, nm_off + i * 4) else {
                        break;
                    };
                    let Some(ord) = read_u16_le(&bytes, ord_off + i * 2) else {
                        break;
                    };
                    let Some(func_rva) = read_u32_le(&bytes, fn_off + (ord as usize) * 4) else {
                        break;
                    };
                    if let Some(str_off) = rva_to_offset(&sections, name_rva) {
                        if let Some(sym) = read_cstr_slice(&bytes, str_off) {
                            export_rvas.insert(sym.clone(), func_rva);
                            exports.push(sym);
                        }
                    }
                }
            }
        }
    }

    let has_wh_init = export_rvas.contains_key("Wh_ModInit");
    let has_wh_uninit = export_rvas.contains_key("Wh_ModUninit");
    let has_wts_engine = export_rvas.contains_key("Wts_EngineInit");

    if !has_wh_init && !has_wts_engine {
        return DllValidationResult {
            ok: false,
            message: "DLL не экспортирует обязательную точку входа Wh_ModInit (или Wts_EngineInit)".to_string(),
            arch,
            has_wh_init,
            has_wh_uninit,
            has_wts_engine,
            exports,
            export_rvas,
        };
    }

    DllValidationResult {
        ok: true,
        message: format!("DLL проверена ({arch}, экспортов: {})", exports.len()),
        arch,
        has_wh_init,
        has_wh_uninit,
        has_wts_engine,
        exports,
        export_rvas,
    }
}

pub fn is_safe_mode_active() -> bool {
    if std::env::var("MT_SAFEMODE").ok().as_deref() == Some("1") {
        return true;
    }
    crate::win32::reg_read_u32(HKEY_CURRENT_USER, "Software\\MyTweakerStudio", "SafeMode") == Some(1)
}

pub fn is_protected_process(name: &str, pid: u32) -> bool {
    if pid <= 4 || pid == unsafe { GetCurrentProcessId() } {
        return true;
    }
    let lower = name.to_ascii_lowercase();
    matches!(
        lower.as_str(),
        "system"
            | "registry"
            | "smss.exe"
            | "csrss.exe"
            | "wininit.exe"
            | "services.exe"
            | "lsass.exe"
            | "winlogon.exe"
            | "msmpeng.exe"
            | "nissrv.exe"
            | "fontdrvhost.exe"
            | "svchost.exe"
    )
}

pub fn wildcard_match(pattern: &str, text: &str) -> bool {
    let p: Vec<char> = pattern.to_ascii_lowercase().chars().collect();
    let t: Vec<char> = text.to_ascii_lowercase().chars().collect();
    let mut pi = 0usize;
    let mut ti = 0usize;
    let mut star_pi: Option<usize> = None;
    let mut star_ti = 0usize;

    while ti < t.len() {
        if pi < p.len() && (p[pi] == '?' || p[pi] == t[ti]) {
            pi += 1;
            ti += 1;
        } else if pi < p.len() && p[pi] == '*' {
            star_pi = Some(pi);
            pi += 1;
            star_ti = ti;
        } else if let Some(sp) = star_pi {
            pi = sp + 1;
            star_ti += 1;
            ti = star_ti;
        } else {
            return false;
        }
    }
    while pi < p.len() && p[pi] == '*' {
        pi += 1;
    }
    pi == p.len()
}

pub fn matches_filters(name: &str, full_path: &str, includes: &[String], excludes: &[String]) -> bool {
    for ex in excludes {
        let pat = ex.trim();
        if !pat.is_empty() && (wildcard_match(pat, name) || (!full_path.is_empty() && wildcard_match(pat, full_path))) {
            return false;
        }
    }
    if includes.is_empty() {
        return false;
    }
    for inc in includes {
        let pat = inc.trim();
        if !pat.is_empty() && (wildcard_match(pat, name) || (!full_path.is_empty() && wildcard_match(pat, full_path))) {
            return true;
        }
    }
    false
}

fn query_process_arch_and_path(pid: u32) -> (String, String) {
    let h = unsafe { OpenProcess(PROCESS_QUERY_INFORMATION, 0, pid) };
    if h.is_null() {
        return (String::new(), "unknown".to_string());
    }
    let mut buf = [0u16; 520];
    let mut len: DWORD = buf.len() as DWORD;
    let path = if unsafe { QueryFullProcessImageNameW(h, 0, buf.as_mut_ptr(), &mut len) } != 0 {
        String::from_utf16_lossy(&buf[..len as usize])
    } else {
        String::new()
    };

    let mut arch = "x64".to_string();
    let k32 = unsafe { GetModuleHandleW(wide("kernel32.dll").as_ptr()) };
    if !k32.is_null() {
        let p = unsafe { GetProcAddress(k32, b"IsWow64Process2\0".as_ptr()) };
        if !p.is_null() {
            let f: IsWow64Process2Fn = unsafe { std::mem::transmute(p) };
            let mut proc_m: u16 = 0;
            let mut native_m: u16 = 0;
            if unsafe { f(h, &mut proc_m, &mut native_m) } != 0 {
                arch = if proc_m == 0 {
                    match native_m {
                        0x8664 => "x64".to_string(),
                        0xAA64 => "ARM64".to_string(),
                        _ => "x86".to_string(),
                    }
                } else {
                    "x86".to_string()
                };
            }
        } else {
            let mut wow: i32 = 0;
            if unsafe { IsWow64Process(h, &mut wow) } != 0 && wow != 0 {
                arch = "x86".to_string();
            }
        }
    }

    unsafe { CloseHandle(h) };
    (path, arch)
}

pub fn list_running_processes() -> Vec<ProcessEntryInfo> {
    let mut out = Vec::new();
    let snap = unsafe { CreateToolhelp32Snapshot(TH32CS_SNAPPROCESS, 0) };
    if snap == INVALID_HANDLE || snap.is_null() {
        return out;
    }
    let mut pe: PROCESSENTRY32W = unsafe { zeroed() };
    pe.dwSize = size_of::<PROCESSENTRY32W>() as DWORD;
    if unsafe { Process32FirstW(snap, &mut pe) } != 0 {
        loop {
            let end = pe.szExeFile.iter().position(|&c| c == 0).unwrap_or(pe.szExeFile.len());
            let name = String::from_utf16_lossy(&pe.szExeFile[..end]);
            let pid = pe.th32ProcessID;
            let prot = is_protected_process(&name, pid);
            let (path, arch) = if pid > 4 {
                query_process_arch_and_path(pid)
            } else {
                (String::new(), "x64".to_string())
            };
            out.push(ProcessEntryInfo {
                pid,
                name,
                path,
                arch,
                is_protected: prot,
            });
            if unsafe { Process32NextW(snap, &mut pe) } == 0 {
                break;
            }
        }
    }
    unsafe { CloseHandle(snap) };
    out
}

fn find_remote_module_base(pid: u32, dll_path: &str) -> Option<(*mut c_void, usize)> {
    let target_name = Path::new(dll_path)
        .file_name()
        .and_then(|s| s.to_str())
        .unwrap_or("")
        .to_ascii_lowercase();
    let target_full = dll_path.to_ascii_lowercase();

    let snap = unsafe { CreateToolhelp32Snapshot(TH32CS_SNAPMODULE | TH32CS_SNAPMODULE32, pid) };
    if snap == INVALID_HANDLE || snap.is_null() {
        return None;
    }
    let mut me: MODULEENTRY32W = unsafe { zeroed() };
    me.dwSize = size_of::<MODULEENTRY32W>() as DWORD;
    let mut found = None;
    if unsafe { Module32FirstW(snap, &mut me) } != 0 {
        loop {
            let m_end = me.szModule.iter().position(|&c| c == 0).unwrap_or(me.szModule.len());
            let p_end = me.szExePath.iter().position(|&c| c == 0).unwrap_or(me.szExePath.len());
            let mname = String::from_utf16_lossy(&me.szModule[..m_end]).to_ascii_lowercase();
            let mpath = String::from_utf16_lossy(&me.szExePath[..p_end]).to_ascii_lowercase();
            if (!target_full.is_empty() && mpath == target_full) || (!target_name.is_empty() && mname == target_name) {
                found = Some((me.hModule, me.modBaseAddr as usize));
                break;
            }
            if unsafe { Module32NextW(snap, &mut me) } == 0 {
                break;
            }
        }
    }
    unsafe { CloseHandle(snap) };
    found
}

fn run_remote_call(h_proc: *mut c_void, fn_addr: *const c_void, param: *mut c_void) -> Result<DWORD, String> {
    let mut tid: DWORD = 0;
    let h_thread = unsafe {
        CreateRemoteThread(h_proc, ptr::null_mut(), 0, fn_addr, param, 0, &mut tid)
    };
    if h_thread.is_null() {
        return Err(format!("CreateRemoteThread ошибка (код {})", unsafe { GetLastError() }));
    }
    let wait = unsafe { WaitForSingleObject(h_thread, INFINITE_TIMEOUT_MS) };
    let mut exit_code: DWORD = 0;
    unsafe {
        GetExitCodeThread(h_thread, &mut exit_code);
        CloseHandle(h_thread);
    }
    if wait != WAIT_OBJECT_0 {
        return Err("Таймаут ожидания удалённого потока мода (5000 мс)".to_string());
    }
    Ok(exit_code)
}

fn write_mod_settings_to_registry(mod_id: &str, settings_json: &str) {
    let Ok(map) = serde_json::from_str::<BTreeMap<String, serde_json::Value>>(settings_json) else {
        return;
    };
    let subkey = format!("Software\\MyTweakerStudio\\Mods\\{mod_id}");
    for (k, v) in map {
        match v {
            serde_json::Value::Number(n) => {
                if let Some(u) = n.as_u64() {
                    let bytes = (u as u32).to_le_bytes();
                    let _ = reg_write(HKEY_CURRENT_USER, &subkey, &k, REG_DWORD, &bytes);
                }
            }
            serde_json::Value::Bool(b) => {
                let bytes = (if b { 1u32 } else { 0u32 }).to_le_bytes();
                let _ = reg_write(HKEY_CURRENT_USER, &subkey, &k, REG_DWORD, &bytes);
            }
            serde_json::Value::String(s) => {
                let bytes: Vec<u8> = s
                    .encode_utf16()
                    .chain(std::iter::once(0))
                    .flat_map(u16::to_le_bytes)
                    .collect();
                let _ = reg_write(HKEY_CURRENT_USER, &subkey, &k, REG_SZ, &bytes);
            }
            _ => {}
        }
    }
}

pub fn attach_native_mod(
    mod_id: &str,
    dll_path: &str,
    includes: &[String],
    excludes: &[String],
    settings_json: &str,
    target_pid: u32,
) -> AttachResult {
    if is_safe_mode_active() {
        return AttachResult {
            ok: false,
            message: "Безопасный режим (Safe Mode) активен — подключение нативных DLL-модов приостановлено.".to_string(),
            attached_pids: Vec::new(),
            skipped: Vec::new(),
            errors: Vec::new(),
        };
    }

    let val = validate_mod_dll(dll_path);
    if !val.ok {
        return AttachResult {
            ok: false,
            message: val.message,
            attached_pids: Vec::new(),
            skipped: Vec::new(),
            errors: Vec::new(),
        };
    }

    let abs_dll = fs::canonicalize(dll_path)
        .map(|p| {
            let s = p.to_string_lossy().to_string();
            s.strip_prefix("\\\\?\\").unwrap_or(&s).to_string()
        })
        .unwrap_or_else(|_| dll_path.to_string());

    write_mod_settings_to_registry(mod_id, settings_json);
    // Also mirror settings under DLL stem so Wts_ResolveModIdFromPath matches
    if let Some(stem) = Path::new(&abs_dll).file_stem().and_then(|s| s.to_str()) {
        if stem != mod_id {
            write_mod_settings_to_registry(stem, settings_json);
        }
    }

    let k32 = unsafe { GetModuleHandleW(wide("kernel32.dll").as_ptr()) };
    let load_lib = unsafe { GetProcAddress(k32, b"LoadLibraryW\0".as_ptr()) };
    let free_lib = unsafe { GetProcAddress(k32, b"FreeLibrary\0".as_ptr()) };
    if load_lib.is_null() || free_lib.is_null() {
        return AttachResult {
            ok: false,
            message: "Не удалось найти LoadLibraryW/FreeLibrary в kernel32.dll".to_string(),
            attached_pids: Vec::new(),
            skipped: Vec::new(),
            errors: Vec::new(),
        };
    }

    let procs = list_running_processes();
    let mut targets = Vec::new();
    let mut skipped = Vec::new();

    for p in procs {
        if target_pid != 0 && p.pid != target_pid {
            continue;
        }
        if target_pid == 0 && !matches_filters(&p.name, &p.path, includes, excludes) {
            continue;
        }
        if p.is_protected {
            skipped.push(format!("{} (PID {}): защищённый системный процесс", p.name, p.pid));
            continue;
        }
        if p.arch != "x64" {
            skipped.push(format!("{} (PID {}): архитектура {} (ожидается x64)", p.name, p.pid, p.arch));
            continue;
        }
        targets.push(p);
    }

    if targets.is_empty() {
        return AttachResult {
            ok: false,
            message: if target_pid != 0 {
                format!("Целевой процесс PID {target_pid} не найден или не прошёл проверку безопасности/архитектуры")
            } else {
                "Нет запущенных процессов x64, подходящих под правила @include/@exclude".to_string()
            },
            attached_pids: Vec::new(),
            skipped,
            errors: Vec::new(),
        };
    }

    let mut attached_pids = Vec::new();
    let mut errors = Vec::new();
    let wide_dll = wide(&abs_dll);
    let byte_len = wide_dll.len() * size_of::<u16>();

    for proc_info in targets {
        if find_remote_module_base(proc_info.pid, &abs_dll).is_some() {
            attached_pids.push(proc_info.pid);
            continue;
        }

        let h_proc = unsafe {
            OpenProcess(
                PROCESS_CREATE_THREAD
                    | PROCESS_QUERY_INFORMATION
                    | PROCESS_VM_OPERATION
                    | PROCESS_VM_WRITE
                    | PROCESS_VM_READ,
                0,
                proc_info.pid,
            )
        };
        if h_proc.is_null() {
            errors.push(format!(
                "{} (PID {}): OpenProcess отказано (код {})",
                proc_info.name,
                proc_info.pid,
                unsafe { GetLastError() }
            ));
            continue;
        }

        let remote_mem = unsafe {
            VirtualAllocEx(h_proc, ptr::null_mut(), byte_len, MEM_COMMIT | MEM_RESERVE, PAGE_READWRITE)
        };
        if remote_mem.is_null() {
            errors.push(format!("{} (PID {}): VirtualAllocEx failed", proc_info.name, proc_info.pid));
            unsafe { CloseHandle(h_proc) };
            continue;
        }

        let mut written = 0usize;
        let wr = unsafe {
            WriteProcessMemory(
                h_proc,
                remote_mem,
                wide_dll.as_ptr() as *const c_void,
                byte_len,
                &mut written,
            )
        };
        if wr == 0 {
            errors.push(format!("{} (PID {}): WriteProcessMemory failed", proc_info.name, proc_info.pid));
            unsafe {
                VirtualFreeEx(h_proc, remote_mem, 0, MEM_RELEASE);
                CloseHandle(h_proc);
            }
            continue;
        }

        let load_res = run_remote_call(h_proc, load_lib, remote_mem);
        unsafe { VirtualFreeEx(h_proc, remote_mem, 0, MEM_RELEASE) };

        if let Err(e) = load_res {
            errors.push(format!("{} (PID {}): {e}", proc_info.name, proc_info.pid));
            unsafe { CloseHandle(h_proc) };
            continue;
        }

        let Some((h_mod, base_addr)) = find_remote_module_base(proc_info.pid, &abs_dll) else {
            errors.push(format!(
                "{} (PID {}): LoadLibraryW не загрузил модуль в процесс",
                proc_info.name, proc_info.pid
            ));
            unsafe { CloseHandle(h_proc) };
            continue;
        };

        // Call Wts_EngineInit (preferred) or Wh_ModInit outside loader lock
        let init_rva = val
            .export_rvas
            .get("Wts_EngineInit")
            .or_else(|| val.export_rvas.get("Wh_ModInit"))
            .copied();

        if let Some(rva) = init_rva {
            let remote_fn = (base_addr + rva as usize) as *const c_void;
            match run_remote_call(h_proc, remote_fn, ptr::null_mut()) {
                Ok(code) if code != 0 => {
                    attached_pids.push(proc_info.pid);
                }
                Ok(_) => {
                    let _ = run_remote_call(h_proc, free_lib, h_mod);
                    errors.push(format!(
                        "{} (PID {}): Wh_ModInit вернул FALSE, мод безопасно выгружен",
                        proc_info.name, proc_info.pid
                    ));
                }
                Err(e) => {
                    let _ = run_remote_call(h_proc, free_lib, h_mod);
                    errors.push(format!("{} (PID {}): ошибка инициализации ({e})", proc_info.name, proc_info.pid));
                }
            }
        } else {
            attached_pids.push(proc_info.pid);
        }

        unsafe { CloseHandle(h_proc) };
    }

    let ok = !attached_pids.is_empty();
    AttachResult {
        ok,
        message: if ok {
            format!("Мод «{mod_id}» подключён к {} проц.", attached_pids.len())
        } else if !errors.is_empty() {
            errors[0].clone()
        } else {
            "Не удалось подключить мод ни к одному процессу".to_string()
        },
        attached_pids,
        skipped,
        errors,
    }
}

pub fn detach_native_mod(dll_path: &str, target_pid: u32) -> DetachResult {
    let val = validate_mod_dll(dll_path);
    let abs_dll = fs::canonicalize(dll_path)
        .map(|p| {
            let s = p.to_string_lossy().to_string();
            s.strip_prefix("\\\\?\\").unwrap_or(&s).to_string()
        })
        .unwrap_or_else(|_| dll_path.to_string());

    let k32 = unsafe { GetModuleHandleW(wide("kernel32.dll").as_ptr()) };
    let free_lib = unsafe { GetProcAddress(k32, b"FreeLibrary\0".as_ptr()) };

    let procs = list_running_processes();
    let mut detached_pids = Vec::new();
    let mut errors = Vec::new();

    for p in procs {
        if target_pid != 0 && p.pid != target_pid {
            continue;
        }
        if p.is_protected || p.arch != "x64" {
            continue;
        }
        let Some((h_mod, base_addr)) = find_remote_module_base(p.pid, &abs_dll) else {
            continue;
        };

        let h_proc = unsafe {
            OpenProcess(
                PROCESS_CREATE_THREAD
                    | PROCESS_QUERY_INFORMATION
                    | PROCESS_VM_OPERATION
                    | PROCESS_VM_READ,
                0,
                p.pid,
            )
        };
        if h_proc.is_null() {
            errors.push(format!("{} (PID {}): OpenProcess отказано", p.name, p.pid));
            continue;
        }

        if val.ok {
            if let Some(&rva) = val.export_rvas.get("Wts_EngineBeforeUnload") {
                let _ = run_remote_call(h_proc, (base_addr + rva as usize) as *const c_void, ptr::null_mut());
            } else {
                if let Some(&rva) = val.export_rvas.get("Wh_ModBeforeUninit") {
                    let _ = run_remote_call(h_proc, (base_addr + rva as usize) as *const c_void, ptr::null_mut());
                }
                if let Some(&rva) = val.export_rvas.get("Wh_ModUninit") {
                    let _ = run_remote_call(h_proc, (base_addr + rva as usize) as *const c_void, ptr::null_mut());
                }
            }
        }

        match run_remote_call(h_proc, free_lib, h_mod) {
            Ok(_) => detached_pids.push(p.pid),
            Err(e) => errors.push(format!("{} (PID {}): FreeLibrary error ({e})", p.name, p.pid)),
        }
        unsafe { CloseHandle(h_proc) };
    }

    DetachResult {
        ok: errors.is_empty(),
        message: format!("Отключено от {} проц.", detached_pids.len()),
        detached_pids,
        errors,
    }
}

pub fn get_native_mod_logs(mod_id: &str, dll_path: &str) -> ModLogsResult {
    let mut logs = Vec::new();
    if let Ok(local) = std::env::var("LOCALAPPDATA") {
        let dir = PathBuf::from(local).join("MyTweakerStudio").join("mod_logs");
        let mut candidates = vec![dir.join(format!("{mod_id}.log"))];
        if !dll_path.is_empty() {
            if let Some(stem) = Path::new(dll_path).file_stem().and_then(|s| s.to_str()) {
                let p2 = dir.join(format!("{stem}.log"));
                if !candidates.contains(&p2) {
                    candidates.push(p2);
                }
            }
        }
        for path in candidates {
            if let Ok(text) = fs::read_to_string(&path) {
                for line in text.lines().rev().take(150).collect::<Vec<_>>().into_iter().rev() {
                    logs.push(ModLogLine {
                        line: line.to_string(),
                    });
                }
            }
        }
    }

    let mut active_pids = Vec::new();
    if !dll_path.is_empty() && Path::new(dll_path).exists() {
        for p in list_running_processes() {
            if !p.is_protected && p.arch == "x64" && find_remote_module_base(p.pid, dll_path).is_some() {
                active_pids.push(p.pid);
            }
        }
    }

    ModLogsResult {
        ok: true,
        logs,
        active_pids,
    }
}

fn find_vcvars64() -> Option<PathBuf> {
    let candidates = [
        r"C:\Program Files\Microsoft Visual Studio\2022\Community\VC\Auxiliary\Build\vcvars64.bat",
        r"C:\Program Files\Microsoft Visual Studio\2022\Professional\VC\Auxiliary\Build\vcvars64.bat",
        r"C:\Program Files\Microsoft Visual Studio\2022\Enterprise\VC\Auxiliary\Build\vcvars64.bat",
        r"C:\Program Files (x86)\Microsoft Visual Studio\2022\BuildTools\VC\Auxiliary\Build\vcvars64.bat",
        r"C:\Program Files (x86)\Microsoft Visual Studio\2019\BuildTools\VC\Auxiliary\Build\vcvars64.bat",
    ];
    candidates.iter().map(PathBuf::from).find(|p| p.exists())
}

fn find_sdk_dir() -> Option<PathBuf> {
    if let Ok(exe) = std::env::current_exe() {
        let mut cur = exe.parent().map(Path::to_path_buf);
        for _ in 0..6 {
            if let Some(d) = cur {
                let cand = d.join("native-mod-sdk");
                if cand.join("wts_mod_sdk.h").exists() {
                    return Some(cand);
                }
                cur = d.parent().map(Path::to_path_buf);
            }
        }
    }
    if let Ok(cwd) = std::env::current_dir() {
        let cand = cwd.join("native-mod-sdk");
        if cand.join("wts_mod_sdk.h").exists() {
            return Some(cand);
        }
    }
    None
}

pub fn compile_mod_cpp(
    source_code: &str,
    mod_id: &str,
    out_dll_path: &str,
    compiler_opts: &str,
) -> CompileResult {
    let Some(vcvars) = find_vcvars64() else {
        return CompileResult {
            ok: false,
            message: "Локальный компилятор C++ (Visual Studio BuildTools vcvars64.bat) не найден. Вы можете импортировать готовый .dll.".to_string(),
            dll_path: String::new(),
            compiler_log: String::new(),
        };
    };

    let stage = std::env::temp_dir().join("MyTweakerStudio_compile").join(mod_id);
    if let Err(e) = fs::create_dir_all(&stage) {
        return CompileResult {
            ok: false,
            message: format!("Не удалось создать папку компиляции: {e}"),
            dll_path: String::new(),
            compiler_log: String::new(),
        };
    }

    let sdk_header = include_str!("../../native-mod-sdk/wts_mod_sdk.h");
    let _ = fs::write(stage.join("wts_mod_sdk.h"), sdk_header);

    let cpp_path = stage.join(format!("{mod_id}.cpp"));
    let wrapped_src = if source_code.contains("WTS_MOD_DEFINE_ENGINE_EXPORTS") || source_code.contains("DllMain") {
        source_code.to_string()
    } else {
        format!("#define WTS_MOD_DEFINE_ENGINE_EXPORTS\n#include \"wts_mod_sdk.h\"\n{source_code}")
    };
    if let Err(e) = fs::write(&cpp_path, wrapped_src) {
        return CompileResult {
            ok: false,
            message: format!("Не удалось записать исходник .cpp: {e}"),
            dll_path: String::new(),
            compiler_log: String::new(),
        };
    }

    if let Some(parent) = Path::new(out_dll_path).parent() {
        let _ = fs::create_dir_all(parent);
    }

    let sdk_inc = find_sdk_dir()
        .map(|p| format!("/I \"{}\" /I \"{}\"", stage.display(), p.display()))
        .unwrap_or_else(|| format!("/I \"{}\"", stage.display()));
    let bat_path = stage.join("build_mod.bat");
    let cmd_script = format!(
        "@echo off\r\ncall \"{}\" >nul\r\ncl.exe /nologo /LD /O2 /EHsc {} {} \"{}\" /Fe:\"{}\" Advapi32.lib User32.lib\r\n",
        vcvars.display(),
        sdk_inc,
        compiler_opts,
        cpp_path.display(),
        out_dll_path
    );
    let _ = fs::write(&bat_path, cmd_script);

    let out = Command::new("cmd.exe")
        .args(["/c", &bat_path.to_string_lossy()])
        .current_dir(&stage)
        .creation_flags(CREATE_NO_WINDOW)
        .output();

    match out {
        Ok(o) => {
            let log = format!(
                "{}\n{}",
                String::from_utf8_lossy(&o.stdout),
                String::from_utf8_lossy(&o.stderr)
            )
            .trim()
            .to_string();

            if o.status.success() && Path::new(out_dll_path).exists() {
                let val = validate_mod_dll(out_dll_path);
                CompileResult {
                    ok: val.ok,
                    message: if val.ok {
                        format!("Мод скомпилирован и проверен: {out_dll_path}")
                    } else {
                        val.message
                    },
                    dll_path: out_dll_path.to_string(),
                    compiler_log: log,
                }
            } else {
                CompileResult {
                    ok: false,
                    message: "Ошибка компиляции C++ мода".to_string(),
                    dll_path: String::new(),
                    compiler_log: log,
                }
            }
        }
        Err(e) => CompileResult {
            ok: false,
            message: format!("Не удалось запустить компилятор: {e}"),
            dll_path: String::new(),
            compiler_log: String::new(),
        },
    }
}
