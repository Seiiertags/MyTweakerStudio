#![allow(non_snake_case, non_camel_case_types, dead_code)]

use serde::Serialize;
use std::ffi::{c_void, OsStr};
use std::mem::{size_of, zeroed};
use std::os::windows::ffi::OsStrExt;
use std::os::windows::process::CommandExt;
use std::path::Path;
use std::process::Command;
use std::ptr;

pub type HKEY = *mut c_void;
pub type HANDLE = *mut c_void;
pub type DWORD = u32;
pub type LSTATUS = i32;

pub const HKEY_CURRENT_USER: HKEY = 0x8000_0001usize as HKEY;
pub const HKEY_LOCAL_MACHINE: HKEY = 0x8000_0002usize as HKEY;

const KEY_QUERY_VALUE: DWORD = 0x0001;
const KEY_SET_VALUE: DWORD = 0x0002;
const KEY_CREATE_SUB_KEY: DWORD = 0x0004;
const KEY_ENUMERATE_SUB_KEYS: DWORD = 0x0008;
const KEY_WOW64_64KEY: DWORD = 0x0100;

pub const REG_SZ: DWORD = 1;
pub const REG_EXPAND_SZ: DWORD = 2;
pub const REG_BINARY: DWORD = 3;
pub const REG_DWORD: DWORD = 4;
pub const REG_MULTI_SZ: DWORD = 7;
pub const REG_QWORD: DWORD = 11;

const ERROR_SUCCESS: LSTATUS = 0;
const ERROR_FILE_NOT_FOUND: LSTATUS = 2;
const ERROR_PATH_NOT_FOUND: LSTATUS = 3;
const ERROR_MORE_DATA: LSTATUS = 234;
const ERROR_NO_MORE_ITEMS: LSTATUS = 259;

const MOVEFILE_REPLACE_EXISTING: DWORD = 0x0000_0001;
const MOVEFILE_WRITE_THROUGH: DWORD = 0x0000_0008;
const CP_OEMCP: u32 = 1;

const TOKEN_QUERY: DWORD = 0x0008;
const TOKEN_ELEVATION_CLASS: DWORD = 20;
const TH32CS_SNAPPROCESS: DWORD = 0x0000_0002;
const PROCESS_TERMINATE: DWORD = 0x0001;
const PROCESS_QUERY_INFORMATION: DWORD = 0x0400;
const PROCESS_SET_QUOTA: DWORD = 0x0100;
const INVALID_HANDLE_VALUE: HANDLE = -1isize as HANDLE;
const CREATE_NO_WINDOW: DWORD = 0x0800_0000;

const HWND_BROADCAST: *mut c_void = 0xFFFFusize as *mut c_void;
const WM_SETTINGCHANGE: u32 = 0x001A;
const SMTO_ABORTIFHUNG: u32 = 0x0002;
const SHCNE_ASSOCCHANGED: i32 = 0x0800_0000;
const SHCNF_IDLIST: u32 = 0x0000;

#[repr(C)]
struct OSVERSIONINFOW {
    dwOSVersionInfoSize: DWORD,
    dwMajorVersion: DWORD,
    dwMinorVersion: DWORD,
    dwBuildNumber: DWORD,
    dwPlatformId: DWORD,
    szCSDVersion: [u16; 128],
}

#[repr(C)]
struct MEMORYSTATUSEX {
    dwLength: DWORD,
    dwMemoryLoad: DWORD,
    ullTotalPhys: u64,
    ullAvailPhys: u64,
    ullTotalPageFile: u64,
    ullAvailPageFile: u64,
    ullTotalVirtual: u64,
    ullAvailVirtual: u64,
    ullAvailExtendedVirtual: u64,
}

#[repr(C)]
struct TOKEN_ELEVATION {
    TokenIsElevated: DWORD,
}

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

#[link(name = "ntdll")]
unsafe extern "system" {
    fn RtlGetVersion(lpVersionInformation: *mut OSVERSIONINFOW) -> i32;
}

#[link(name = "Advapi32")]
unsafe extern "system" {
    fn RegOpenKeyExW(
        hKey: HKEY,
        lpSubKey: *const u16,
        ulOptions: DWORD,
        samDesired: DWORD,
        phkResult: *mut HKEY,
    ) -> LSTATUS;
    fn RegCreateKeyExW(
        hKey: HKEY,
        lpSubKey: *const u16,
        Reserved: DWORD,
        lpClass: *mut u16,
        dwOptions: DWORD,
        samDesired: DWORD,
        lpSecurityAttributes: *mut c_void,
        phkResult: *mut HKEY,
        lpdwDisposition: *mut DWORD,
    ) -> LSTATUS;
    fn RegQueryValueExW(
        hKey: HKEY,
        lpValueName: *const u16,
        lpReserved: *mut DWORD,
        lpType: *mut DWORD,
        lpData: *mut u8,
        lpcbData: *mut DWORD,
    ) -> LSTATUS;
    fn RegSetValueExW(
        hKey: HKEY,
        lpValueName: *const u16,
        Reserved: DWORD,
        dwType: DWORD,
        lpData: *const u8,
        cbData: DWORD,
    ) -> LSTATUS;
    fn RegDeleteValueW(hKey: HKEY, lpValueName: *const u16) -> LSTATUS;
    fn RegDeleteTreeW(hKey: HKEY, lpSubKey: *const u16) -> LSTATUS;
    fn RegEnumKeyExW(
        hKey: HKEY,
        dwIndex: DWORD,
        lpName: *mut u16,
        lpcchName: *mut DWORD,
        lpReserved: *mut DWORD,
        lpClass: *mut u16,
        lpcchClass: *mut DWORD,
        lpftLastWriteTime: *mut c_void,
    ) -> LSTATUS;
    fn RegEnumValueW(
        hKey: HKEY,
        dwIndex: DWORD,
        lpValueName: *mut u16,
        lpcchValueName: *mut DWORD,
        lpReserved: *mut DWORD,
        lpType: *mut DWORD,
        lpData: *mut u8,
        lpcbData: *mut DWORD,
    ) -> LSTATUS;
    fn RegCloseKey(hKey: HKEY) -> LSTATUS;
    fn OpenProcessToken(
        ProcessHandle: HANDLE,
        DesiredAccess: DWORD,
        TokenHandle: *mut HANDLE,
    ) -> i32;
    fn GetTokenInformation(
        TokenHandle: HANDLE,
        TokenInformationClass: DWORD,
        TokenInformation: *mut c_void,
        TokenInformationLength: DWORD,
        ReturnLength: *mut DWORD,
    ) -> i32;
}

#[link(name = "Kernel32")]
unsafe extern "system" {
    fn GetCurrentProcess() -> HANDLE;
    fn CloseHandle(hObject: HANDLE) -> i32;
    fn GlobalMemoryStatusEx(lpBuffer: *mut MEMORYSTATUSEX) -> i32;
    fn OpenProcess(dwDesiredAccess: DWORD, bInheritHandle: i32, dwProcessId: DWORD) -> HANDLE;
    fn TerminateProcess(hProcess: HANDLE, uExitCode: u32) -> i32;
    fn CreateToolhelp32Snapshot(dwFlags: DWORD, th32ProcessID: DWORD) -> HANDLE;
    fn Process32FirstW(hSnapshot: HANDLE, lppe: *mut PROCESSENTRY32W) -> i32;
    fn Process32NextW(hSnapshot: HANDLE, lppe: *mut PROCESSENTRY32W) -> i32;
    fn K32EnumProcesses(lpidProcess: *mut DWORD, cb: DWORD, lpcbNeeded: *mut DWORD) -> i32;
    fn K32EmptyWorkingSet(hProcess: HANDLE) -> i32;
    fn MoveFileExW(lpExistingFileName: *const u16, lpNewFileName: *const u16, dwFlags: DWORD) -> i32;
    fn MultiByteToWideChar(
        CodePage: u32,
        dwFlags: DWORD,
        lpMultiByteStr: *const u8,
        cbMultiByte: i32,
        lpWideCharStr: *mut u16,
        cchWideChar: i32,
    ) -> i32;
}

#[link(name = "User32")]
unsafe extern "system" {
    fn SendMessageTimeoutW(
        hWnd: *mut c_void,
        Msg: u32,
        wParam: usize,
        lParam: isize,
        fuFlags: u32,
        uTimeout: u32,
        lpdwResult: *mut usize,
    ) -> isize;
}

#[link(name = "Shell32")]
unsafe extern "system" {
    fn SHChangeNotify(wEventId: i32, uFlags: u32, dwItem1: *const c_void, dwItem2: *const c_void);
}

pub fn wide(s: &str) -> Vec<u16> {
    s.encode_utf16().chain(std::iter::once(0)).collect()
}

pub fn wide_os(s: &OsStr) -> Vec<u16> {
    s.encode_wide().chain(std::iter::once(0)).collect()
}

pub fn decode_utf16_le_bytes(bytes: &[u8]) -> String {
    let units: Vec<u16> = bytes
        .chunks_exact(2)
        .map(|c| u16::from_le_bytes([c[0], c[1]]))
        .collect();
    let end = units.iter().position(|&c| c == 0).unwrap_or(units.len());
    String::from_utf16_lossy(&units[..end]).trim().to_string()
}

pub fn decode_utf16_le_multi_sz(bytes: &[u8]) -> Vec<String> {
    let units: Vec<u16> = bytes
        .chunks_exact(2)
        .map(|c| u16::from_le_bytes([c[0], c[1]]))
        .collect();
    units
        .split(|&c| c == 0)
        .map(|slice| String::from_utf16_lossy(slice).trim().to_string())
        .filter(|s| !s.is_empty())
        .collect()
}

pub fn decode_console_bytes(bytes: &[u8]) -> String {
    if bytes.is_empty() {
        return String::new();
    }
    if let Ok(s) = std::str::from_utf8(bytes) {
        return s.trim().to_string();
    }
    let len = unsafe {
        MultiByteToWideChar(
            CP_OEMCP,
            0,
            bytes.as_ptr(),
            bytes.len() as i32,
            ptr::null_mut(),
            0,
        )
    };
    if len > 0 {
        let mut wide_buf = vec![0u16; len as usize];
        let written = unsafe {
            MultiByteToWideChar(
                CP_OEMCP,
                0,
                bytes.as_ptr(),
                bytes.len() as i32,
                wide_buf.as_mut_ptr(),
                len,
            )
        };
        if written > 0 {
            return String::from_utf16_lossy(&wide_buf[..written as usize])
                .trim()
                .to_string();
        }
    }
    String::from_utf8_lossy(bytes).trim().to_string()
}

pub fn move_file_replace(src: &Path, dst: &Path) -> Result<(), String> {
    let wsrc = wide_os(src.as_os_str());
    let wdst = wide_os(dst.as_os_str());
    let ok = unsafe {
        MoveFileExW(
            wsrc.as_ptr(),
            wdst.as_ptr(),
            MOVEFILE_REPLACE_EXISTING | MOVEFILE_WRITE_THROUGH,
        )
    };
    if ok != 0 {
        Ok(())
    } else {
        let err = std::io::Error::last_os_error();
        Err(format!("Не удалось обновить файл памяти: {err}"))
    }
}

#[derive(Debug, Clone, Serialize)]
pub struct SystemInfo {
    pub os_family: String,
    pub os_display: String,
    pub major: u32,
    pub minor: u32,
    pub build: u32,
    pub is_windows_11: bool,
    pub is_admin: bool,
    pub total_ram_mb: u64,
    pub available_ram_mb: u64,
    pub memory_load_percent: u32,
    pub total_pagefile_mb: u64,
    pub available_pagefile_mb: u64,
}

#[derive(Debug, Clone, Serialize)]
pub struct RamOptimizeResult {
    pub before_available_mb: u64,
    pub after_available_mb: u64,
    pub freed_mb: i64,
    pub processes_trimmed: u32,
    pub memory_load_before: u32,
    pub memory_load_after: u32,
}

pub fn get_os_version() -> (u32, u32, u32) {
    unsafe {
        let mut info: OSVERSIONINFOW = zeroed();
        info.dwOSVersionInfoSize = size_of::<OSVERSIONINFOW>() as DWORD;
        if RtlGetVersion(&mut info) == 0 {
            (info.dwMajorVersion, info.dwMinorVersion, info.dwBuildNumber)
        } else {
            (10, 0, 19045)
        }
    }
}

pub fn is_admin() -> bool {
    unsafe {
        let mut token: HANDLE = ptr::null_mut();
        if OpenProcessToken(GetCurrentProcess(), TOKEN_QUERY, &mut token) == 0 {
            return false;
        }
        let mut elevation = TOKEN_ELEVATION { TokenIsElevated: 0 };
        let mut len: DWORD = 0;
        let ok = GetTokenInformation(
            token,
            TOKEN_ELEVATION_CLASS,
            &mut elevation as *mut _ as *mut c_void,
            size_of::<TOKEN_ELEVATION>() as DWORD,
            &mut len,
        );
        CloseHandle(token);
        ok != 0 && elevation.TokenIsElevated != 0
    }
}

pub fn get_memory_status() -> (u64, u64, u32, u64, u64) {
    unsafe {
        let mut ms: MEMORYSTATUSEX = zeroed();
        ms.dwLength = size_of::<MEMORYSTATUSEX>() as DWORD;
        if GlobalMemoryStatusEx(&mut ms) != 0 {
            let mb = 1024 * 1024;
            (
                ms.ullTotalPhys / mb,
                ms.ullAvailPhys / mb,
                ms.dwMemoryLoad,
                ms.ullTotalPageFile / mb,
                ms.ullAvailPageFile / mb,
            )
        } else {
            (0, 0, 0, 0, 0)
        }
    }
}

pub fn get_system_info() -> SystemInfo {
    let (major, minor, build) = get_os_version();
    let is_win11 = major > 10 || (major == 10 && build >= 22000);
    let os_family = if is_win11 {
        "win11".to_string()
    } else {
        "win10".to_string()
    };
    let os_display = if is_win11 {
        format!("Windows 11 (Build {build})")
    } else {
        format!("Windows 10 (Build {build})")
    };
    let (total_ram_mb, available_ram_mb, memory_load_percent, total_pagefile_mb, available_pagefile_mb) =
        get_memory_status();
    SystemInfo {
        os_family,
        os_display,
        major,
        minor,
        build,
        is_windows_11: is_win11,
        is_admin: is_admin(),
        total_ram_mb,
        available_ram_mb,
        memory_load_percent,
        total_pagefile_mb,
        available_pagefile_mb,
    }
}

pub fn reg_read(hive: HKEY, path: &str, name: &str) -> Result<Option<(DWORD, Vec<u8>)>, String> {
    let mut key: HKEY = ptr::null_mut();
    let wpath = wide(path);
    let status = unsafe {
        RegOpenKeyExW(
            hive,
            wpath.as_ptr(),
            0,
            KEY_QUERY_VALUE | KEY_WOW64_64KEY,
            &mut key,
        )
    };
    if status == ERROR_FILE_NOT_FOUND || status == ERROR_PATH_NOT_FOUND {
        return Ok(None);
    }
    if status != ERROR_SUCCESS {
        return Err(format!("Ошибка открытия ключа '{path}' (код {status})"));
    }

    let wname = wide(name);
    let mut typ: DWORD = 0;
    let mut len: DWORD = 0;
    let first = unsafe {
        RegQueryValueExW(
            key,
            wname.as_ptr(),
            ptr::null_mut(),
            &mut typ,
            ptr::null_mut(),
            &mut len,
        )
    };
    if first == ERROR_FILE_NOT_FOUND {
        unsafe { RegCloseKey(key) };
        return Ok(None);
    }
    if first != ERROR_SUCCESS && first != ERROR_MORE_DATA {
        unsafe { RegCloseKey(key) };
        return Err(format!("Ошибка чтения '{name}' (код {first})"));
    }

    let mut data = vec![0u8; len as usize];
    let mut actual = len;
    let status = unsafe {
        RegQueryValueExW(
            key,
            wname.as_ptr(),
            ptr::null_mut(),
            &mut typ,
            data.as_mut_ptr(),
            &mut actual,
        )
    };
    unsafe { RegCloseKey(key) };
    if status != ERROR_SUCCESS {
        return Err(format!("Ошибка чтения '{name}' (код {status})"));
    }
    data.truncate(actual as usize);
    Ok(Some((typ, data)))
}

pub fn reg_key_exists(hive: HKEY, path: &str) -> bool {
    let mut key: HKEY = ptr::null_mut();
    let wpath = wide(path);
    let status = unsafe {
        RegOpenKeyExW(
            hive,
            wpath.as_ptr(),
            0,
            KEY_QUERY_VALUE | KEY_WOW64_64KEY,
            &mut key,
        )
    };
    if status == ERROR_SUCCESS {
        unsafe { RegCloseKey(key) };
        true
    } else {
        false
    }
}

pub fn reg_create_key(hive: HKEY, path: &str) -> Result<(), String> {
    let wpath = wide(path);
    let mut key: HKEY = ptr::null_mut();
    let mut disp: DWORD = 0;
    let status = unsafe {
        RegCreateKeyExW(
            hive,
            wpath.as_ptr(),
            0,
            ptr::null_mut(),
            0,
            KEY_CREATE_SUB_KEY | KEY_QUERY_VALUE | KEY_WOW64_64KEY,
            ptr::null_mut(),
            &mut key,
            &mut disp,
        )
    };
    if status != ERROR_SUCCESS {
        return Err(format!(
            "Не удалось создать ключ '{path}' (код {status}). Проверьте права администратора."
        ));
    }
    unsafe { RegCloseKey(key) };
    Ok(())
}

pub fn reg_enum_subkeys(hive: HKEY, path: &str) -> Result<Vec<String>, String> {
    let wpath = wide(path);
    let mut key: HKEY = ptr::null_mut();
    let status = unsafe {
        RegOpenKeyExW(
            hive,
            wpath.as_ptr(),
            0,
            KEY_ENUMERATE_SUB_KEYS | KEY_QUERY_VALUE | KEY_WOW64_64KEY,
            &mut key,
        )
    };
    if status == ERROR_FILE_NOT_FOUND || status == ERROR_PATH_NOT_FOUND {
        return Ok(Vec::new());
    }
    if status != ERROR_SUCCESS {
        return Err(format!("Ошибка открытия ключа '{path}' (код {status})"));
    }

    let mut subkeys = Vec::new();
    let mut index: DWORD = 0;
    let mut buf = vec![0u16; 260];
    loop {
        let mut len = buf.len() as DWORD;
        let res = unsafe {
            RegEnumKeyExW(
                key,
                index,
                buf.as_mut_ptr(),
                &mut len,
                ptr::null_mut(),
                ptr::null_mut(),
                ptr::null_mut(),
                ptr::null_mut(),
            )
        };
        if res == ERROR_NO_MORE_ITEMS {
            break;
        }
        if res == ERROR_MORE_DATA {
            buf.resize(buf.len() * 2, 0);
            continue;
        }
        if res != ERROR_SUCCESS {
            unsafe { RegCloseKey(key) };
            return Err(format!("Ошибка перечисления подключей '{path}' (код {res})"));
        }
        subkeys.push(String::from_utf16_lossy(&buf[..len as usize]));
        index += 1;
    }
    unsafe { RegCloseKey(key) };
    Ok(subkeys)
}

pub fn reg_enum_value_names(hive: HKEY, path: &str) -> Result<Vec<String>, String> {
    let wpath = wide(path);
    let mut key: HKEY = ptr::null_mut();
    let status = unsafe {
        RegOpenKeyExW(
            hive,
            wpath.as_ptr(),
            0,
            KEY_QUERY_VALUE | KEY_WOW64_64KEY,
            &mut key,
        )
    };
    if status == ERROR_FILE_NOT_FOUND || status == ERROR_PATH_NOT_FOUND {
        return Ok(Vec::new());
    }
    if status != ERROR_SUCCESS {
        return Err(format!("Ошибка открытия ключа '{path}' (код {status})"));
    }

    let mut names = Vec::new();
    let mut index: DWORD = 0;
    let mut buf = vec![0u16; 512];
    loop {
        let mut len = buf.len() as DWORD;
        let res = unsafe {
            RegEnumValueW(
                key,
                index,
                buf.as_mut_ptr(),
                &mut len,
                ptr::null_mut(),
                ptr::null_mut(),
                ptr::null_mut(),
                ptr::null_mut(),
            )
        };
        if res == ERROR_NO_MORE_ITEMS {
            break;
        }
        if res == ERROR_MORE_DATA {
            buf.resize(buf.len() * 2, 0);
            continue;
        }
        if res != ERROR_SUCCESS {
            unsafe { RegCloseKey(key) };
            return Err(format!("Ошибка перечисления значений '{path}' (код {res})"));
        }
        names.push(String::from_utf16_lossy(&buf[..len as usize]));
        index += 1;
    }
    unsafe { RegCloseKey(key) };
    Ok(names)
}

pub fn reg_read_sz(hive: HKEY, path: &str, name: &str) -> Option<String> {
    let (typ, bytes) = reg_read(hive, path, name).ok().flatten()?;
    match typ {
        REG_SZ | REG_EXPAND_SZ | REG_BINARY => {
            let s = decode_utf16_le_bytes(&bytes);
            if s.is_empty() {
                None
            } else {
                Some(s)
            }
        }
        _ => None,
    }
}

pub fn reg_read_u32(hive: HKEY, path: &str, name: &str) -> Option<u32> {
    let (typ, bytes) = reg_read(hive, path, name).ok().flatten()?;
    if (typ == REG_DWORD || typ == REG_BINARY) && bytes.len() >= 4 {
        Some(u32::from_le_bytes([bytes[0], bytes[1], bytes[2], bytes[3]]))
    } else {
        None
    }
}

pub fn reg_read_u64(hive: HKEY, path: &str, name: &str) -> Option<u64> {
    let (typ, bytes) = reg_read(hive, path, name).ok().flatten()?;
    if (typ == REG_QWORD || typ == REG_BINARY) && bytes.len() >= 8 {
        Some(u64::from_le_bytes([
            bytes[0], bytes[1], bytes[2], bytes[3], bytes[4], bytes[5], bytes[6], bytes[7],
        ]))
    } else if (typ == REG_DWORD || typ == REG_BINARY) && bytes.len() >= 4 {
        Some(u32::from_le_bytes([bytes[0], bytes[1], bytes[2], bytes[3]]) as u64)
    } else {
        None
    }
}

pub fn reg_write(hive: HKEY, path: &str, name: &str, typ: DWORD, bytes: &[u8]) -> Result<(), String> {
    let wpath = wide(path);
    let mut key: HKEY = ptr::null_mut();
    let mut disp: DWORD = 0;
    let status = unsafe {
        RegCreateKeyExW(
            hive,
            wpath.as_ptr(),
            0,
            ptr::null_mut(),
            0,
            KEY_SET_VALUE | KEY_QUERY_VALUE | KEY_CREATE_SUB_KEY | KEY_WOW64_64KEY,
            ptr::null_mut(),
            &mut key,
            &mut disp,
        )
    };
    if status != ERROR_SUCCESS {
        return Err(format!(
            "Не удалось создать/открыть ключ '{path}' (код {status}). Проверьте права администратора."
        ));
    }
    let wname = wide(name);
    let result = unsafe {
        RegSetValueExW(
            key,
            wname.as_ptr(),
            0,
            typ,
            bytes.as_ptr(),
            bytes.len() as DWORD,
        )
    };
    unsafe { RegCloseKey(key) };
    if result == ERROR_SUCCESS {
        Ok(())
    } else {
        Err(format!("Не удалось записать значение '{name}' (код {result})"))
    }
}

pub fn reg_delete_value(hive: HKEY, path: &str, name: &str) -> Result<(), String> {
    let wpath = wide(path);
    let mut key: HKEY = ptr::null_mut();
    let status = unsafe {
        RegOpenKeyExW(
            hive,
            wpath.as_ptr(),
            0,
            KEY_SET_VALUE | KEY_WOW64_64KEY,
            &mut key,
        )
    };
    if status == ERROR_FILE_NOT_FOUND || status == ERROR_PATH_NOT_FOUND {
        return Ok(());
    }
    if status != ERROR_SUCCESS {
        return Err(format!("Не удалось открыть ключ '{path}' (код {status})"));
    }
    let wname = wide(name);
    let result = unsafe { RegDeleteValueW(key, wname.as_ptr()) };
    unsafe { RegCloseKey(key) };
    if result == ERROR_SUCCESS || result == ERROR_FILE_NOT_FOUND {
        Ok(())
    } else {
        Err(format!("Не удалось удалить параметр '{name}' (код {result})"))
    }
}

pub fn reg_delete_tree(hive: HKEY, path: &str) -> Result<(), String> {
    let wpath = wide(path);
    let result = unsafe { RegDeleteTreeW(hive, wpath.as_ptr()) };
    if result == ERROR_SUCCESS || result == ERROR_FILE_NOT_FOUND || result == ERROR_PATH_NOT_FOUND {
        Ok(())
    } else {
        Err(format!("Не удалось удалить ветку '{path}' (код {result})"))
    }
}

pub fn notify_shell_change() {
    unsafe {
        let param = wide("Environment");
        let mut res: usize = 0;
        SendMessageTimeoutW(
            HWND_BROADCAST,
            WM_SETTINGCHANGE,
            0,
            param.as_ptr() as isize,
            SMTO_ABORTIFHUNG,
            150,
            &mut res,
        );
        let imm = wide("ImmersiveColorSet");
        SendMessageTimeoutW(
            HWND_BROADCAST,
            WM_SETTINGCHANGE,
            0,
            imm.as_ptr() as isize,
            SMTO_ABORTIFHUNG,
            150,
            &mut res,
        );
        SHChangeNotify(SHCNE_ASSOCCHANGED, SHCNF_IDLIST, ptr::null(), ptr::null());
    }
}

pub fn optimize_ram() -> RamOptimizeResult {
    let (_, before_avail, load_before, _, _) = get_memory_status();
    let mut pids = vec![0u32; 4096];
    let mut needed: u32 = 0;
    let mut trimmed = 0u32;

    unsafe {
        if K32EnumProcesses(
            pids.as_mut_ptr(),
            (pids.len() * size_of::<u32>()) as DWORD,
            &mut needed,
        ) != 0
        {
            let count = (needed as usize) / size_of::<u32>();
            for &pid in &pids[..count] {
                if pid <= 4 {
                    continue;
                }
                let h = OpenProcess(PROCESS_QUERY_INFORMATION | PROCESS_SET_QUOTA, 0, pid);
                if !h.is_null() {
                    if K32EmptyWorkingSet(h) != 0 {
                        trimmed += 1;
                    }
                    CloseHandle(h);
                }
            }
        }
    }

    let (_, after_avail, load_after, _, _) = get_memory_status();
    RamOptimizeResult {
        before_available_mb: before_avail,
        after_available_mb: after_avail,
        freed_mb: (after_avail as i64) - (before_avail as i64),
        processes_trimmed: trimmed,
        memory_load_before: load_before,
        memory_load_after: load_after,
    }
}

pub fn restart_explorer() -> Result<(), String> {
    unsafe {
        let snap = CreateToolhelp32Snapshot(TH32CS_SNAPPROCESS, 0);
        if snap != INVALID_HANDLE_VALUE && !snap.is_null() {
            let mut pe: PROCESSENTRY32W = zeroed();
            pe.dwSize = size_of::<PROCESSENTRY32W>() as DWORD;
            if Process32FirstW(snap, &mut pe) != 0 {
                loop {
                    let end = pe.szExeFile.iter().position(|&c| c == 0).unwrap_or(pe.szExeFile.len());
                    let name = String::from_utf16_lossy(&pe.szExeFile[..end]);
                    if name.eq_ignore_ascii_case("explorer.exe") {
                        let proc_h = OpenProcess(PROCESS_TERMINATE, 0, pe.th32ProcessID);
                        if !proc_h.is_null() {
                            TerminateProcess(proc_h, 0);
                            CloseHandle(proc_h);
                        }
                    }
                    if Process32NextW(snap, &mut pe) == 0 {
                        break;
                    }
                }
            }
            CloseHandle(snap);
        }
    }
    std::thread::sleep(std::time::Duration::from_millis(350));
    Command::new("explorer.exe")
        .spawn()
        .map_err(|e| format!("Не удалось перезапустить explorer.exe: {e}"))?;
    Ok(())
}

pub fn run_cmd_capture(exe: &str, args: &[&str]) -> Result<(i32, String, String), String> {
    let out = Command::new(exe)
        .args(args)
        .creation_flags(CREATE_NO_WINDOW)
        .output()
        .map_err(|e| format!("Не удалось запустить '{exe}': {e}"))?;
    let code = out.status.code().unwrap_or(-1);
    let stdout = decode_console_bytes(&out.stdout);
    let stderr = decode_console_bytes(&out.stderr);
    Ok((code, stdout, stderr))
}

pub fn run_powercfg(args: &[&str]) -> Result<String, String> {
    let (code, stdout, stderr) = run_cmd_capture("powercfg.exe", args)?;
    if code == 0 {
        Ok(stdout)
    } else {
        let detail = if !stderr.is_empty() {
            stderr
        } else if !stdout.is_empty() {
            stdout
        } else {
            format!("код выхода {code}")
        };
        Err(format!("powercfg {} завершился с ошибкой: {detail}", args.join(" ")))
    }
}

pub fn extract_guid(text: &str) -> Option<String> {
    let bytes = text.as_bytes();
    if bytes.len() < 36 {
        return None;
    }
    for i in 0..=bytes.len() - 36 {
        let w = &bytes[i..i + 36];
        if w[8] == b'-' && w[13] == b'-' && w[18] == b'-' && w[23] == b'-' {
            let valid = w
                .iter()
                .enumerate()
                .all(|(idx, &b)| matches!(idx, 8 | 13 | 18 | 23) || b.is_ascii_hexdigit());
            if valid {
                if let Ok(s) = std::str::from_utf8(w) {
                    return Some(s.to_ascii_lowercase());
                }
            }
        }
    }
    None
}

pub fn get_active_power_scheme_guid() -> Result<String, String> {
    if let Ok(stdout) = run_powercfg(&["/getactivescheme"]) {
        if let Some(guid) = extract_guid(&stdout) {
            return Ok(guid);
        }
    }
    if let Some(val) = reg_read_sz(
        HKEY_LOCAL_MACHINE,
        "SYSTEM\\CurrentControlSet\\Control\\Power\\User\\PowerSchemes",
        "ActivePowerScheme",
    ) {
        if let Some(guid) = extract_guid(&val) {
            return Ok(guid);
        }
    }
    Err("Не удалось определить текущую схему электропитания".to_string())
}

pub fn is_hibernation_enabled() -> bool {
    let power_path = "SYSTEM\\CurrentControlSet\\Control\\Power";
    if let Some(v) = reg_read_u32(HKEY_LOCAL_MACHINE, power_path, "HibernateEnabled") {
        return v != 0;
    }
    if let Some(v) = reg_read_u32(HKEY_LOCAL_MACHINE, power_path, "HibernateEnabledDefault") {
        return v != 0;
    }
    let sys_drive = std::env::var("SystemDrive").unwrap_or_else(|_| "C:".to_string());
    Path::new(&format!("{sys_drive}\\hiberfil.sys")).exists()
}

pub fn run_powershell_silent(script: &str) -> Result<String, String> {
    if script.trim().is_empty() {
        return Ok(String::new());
    }
    let out = Command::new("powershell.exe")
        .args(["-NoProfile", "-ExecutionPolicy", "Bypass", "-Command", script])
        .creation_flags(CREATE_NO_WINDOW)
        .output()
        .map_err(|e| format!("Не удалось запустить PowerShell: {e}"))?;
    if out.status.success() {
        Ok(String::from_utf8_lossy(&out.stdout).trim().to_string())
    } else {
        let err = String::from_utf8_lossy(&out.stderr).trim().to_string();
        Err(if err.is_empty() {
            format!("Скрипт завершился с кодом {:?}", out.status.code())
        } else {
            err
        })
    }
}
