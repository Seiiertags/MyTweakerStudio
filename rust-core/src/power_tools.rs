#![allow(non_snake_case, non_camel_case_types)]

use crate::win32::{wide, DWORD, HANDLE, HKEY_CURRENT_USER};
use serde::{Deserialize, Serialize};
use std::ffi::c_void;
use std::mem::{size_of, zeroed};
use std::ptr;

const TOKEN_ADJUST_PRIVILEGES: DWORD = 0x0020;
const TOKEN_QUERY: DWORD = 0x0008;
const TOKEN_DUPLICATE: DWORD = 0x0002;
const TOKEN_ASSIGN_PRIMARY: DWORD = 0x0001;
const SE_PRIVILEGE_ENABLED: DWORD = 0x0000_0002;
const SC_MANAGER_CONNECT: DWORD = 0x0001;
const SERVICE_START: DWORD = 0x0010;
const SERVICE_QUERY_STATUS: DWORD = 0x0004;
const PROCESS_QUERY_INFORMATION: DWORD = 0x0400;
const CREATE_NO_WINDOW: DWORD = 0x0800_0000;
const STARTF_USESTDHANDLES: DWORD = 0x0100;
const HANDLE_FLAG_INHERIT: DWORD = 0x0000_0001;

#[repr(C)]
struct LUID {
    LowPart: DWORD,
    HighPart: i32,
}

#[repr(C)]
struct LUID_AND_ATTRIBUTES {
    Luid: LUID,
    Attributes: DWORD,
}

#[repr(C)]
struct TOKEN_PRIVILEGES {
    PrivilegeCount: DWORD,
    Privileges: [LUID_AND_ATTRIBUTES; 1],
}

#[repr(C)]
struct SECURITY_ATTRIBUTES {
    nLength: DWORD,
    lpSecurityDescriptor: *mut c_void,
    bInheritHandle: i32,
}

#[repr(C)]
struct STARTUPINFOW {
    cb: DWORD,
    lpReserved: *mut u16,
    lpDesktop: *mut u16,
    lpTitle: *mut u16,
    dwX: DWORD,
    dwY: DWORD,
    dwXSize: DWORD,
    dwYSize: DWORD,
    dwXCountChars: DWORD,
    dwYCountChars: DWORD,
    dwFillAttribute: DWORD,
    dwFlags: DWORD,
    wShowWindow: u16,
    cbReserved2: u16,
    lpReserved2: *mut u8,
    hStdInput: HANDLE,
    hStdOutput: HANDLE,
    hStdError: HANDLE,
}

#[repr(C)]
struct PROCESS_INFORMATION {
    hProcess: HANDLE,
    hThread: HANDLE,
    dwProcessId: DWORD,
    dwThreadId: DWORD,
}

#[repr(C)]
struct SERVICE_STATUS {
    dwServiceType: DWORD,
    dwCurrentState: DWORD,
    dwControlsAccepted: DWORD,
    dwWin32ExitCode: DWORD,
    dwServiceSpecificExitCode: DWORD,
    dwCheckPoint: DWORD,
    dwWaitHint: DWORD,
}

#[link(name = "Kernel32")]
unsafe extern "system" {
    fn GetCurrentProcess() -> HANDLE;
    fn OpenProcess(dwDesiredAccess: DWORD, bInheritHandle: i32, dwProcessId: DWORD) -> HANDLE;
    fn CloseHandle(hObject: HANDLE) -> i32;
    fn Sleep(dwMilliseconds: DWORD);
    fn SwitchToThread() -> i32;
    fn QueryPerformanceFrequency(lpFrequency: *mut i64) -> i32;
    fn QueryPerformanceCounter(lpPerformanceCount: *mut i64) -> i32;
    fn GetModuleHandleW(lpModuleName: *const u16) -> HANDLE;
    fn GetProcAddress(hModule: HANDLE, lpProcName: *const u8) -> *const c_void;
    fn CreatePipe(
        hReadPipe: *mut HANDLE,
        hWritePipe: *mut HANDLE,
        lpPipeAttributes: *const SECURITY_ATTRIBUTES,
        nSize: DWORD,
    ) -> i32;
    fn SetHandleInformation(hObject: HANDLE, dwMask: DWORD, dwFlags: DWORD) -> i32;
    fn ReadFile(
        hFile: HANDLE,
        lpBuffer: *mut u8,
        nNumberOfBytesToRead: DWORD,
        lpNumberOfBytesRead: *mut DWORD,
        lpOverlapped: *mut c_void,
    ) -> i32;
    fn WaitForSingleObject(hHandle: HANDLE, dwMilliseconds: DWORD) -> DWORD;
    fn GetExitCodeProcess(hProcess: HANDLE, lpExitCode: *mut DWORD) -> i32;
    fn GetLastError() -> DWORD;
}

#[link(name = "Advapi32")]
unsafe extern "system" {
    fn OpenProcessToken(ProcessHandle: HANDLE, DesiredAccess: DWORD, TokenHandle: *mut HANDLE) -> i32;
    fn LookupPrivilegeValueW(lpSystemName: *const u16, lpName: *const u16, lpLuid: *mut LUID) -> i32;
    fn AdjustTokenPrivileges(
        TokenHandle: HANDLE,
        DisableAllPrivileges: i32,
        NewState: *const TOKEN_PRIVILEGES,
        BufferLength: DWORD,
        PreviousState: *mut c_void,
        ReturnLength: *mut DWORD,
    ) -> i32;
    fn DuplicateTokenEx(
        hExistingToken: HANDLE,
        dwDesiredAccess: DWORD,
        lpTokenAttributes: *const SECURITY_ATTRIBUTES,
        ImpersonationLevel: i32,
        TokenType: i32,
        phNewToken: *mut HANDLE,
    ) -> i32;
    fn CreateProcessWithTokenW(
        hToken: HANDLE,
        dwLogonFlags: DWORD,
        lpApplicationName: *const u16,
        lpCommandLine: *mut u16,
        dwCreationFlags: DWORD,
        lpEnvironment: *mut c_void,
        lpCurrentDirectory: *const u16,
        lpStartupInfo: *const STARTUPINFOW,
        lpProcessInformation: *mut PROCESS_INFORMATION,
    ) -> i32;
    fn OpenSCManagerW(lpMachineName: *const u16, lpDatabaseName: *const u16, dwDesiredAccess: DWORD) -> HANDLE;
    fn OpenServiceW(hSCManager: HANDLE, lpServiceName: *const u16, dwDesiredAccess: DWORD) -> HANDLE;
    fn StartServiceW(hService: HANDLE, dwNumServiceArgs: DWORD, lpServiceArgVectors: *const *const u16) -> i32;
    fn QueryServiceStatus(hService: HANDLE, lpServiceStatus: *mut SERVICE_STATUS) -> i32;
    fn CloseServiceHandle(hSCObject: HANDLE) -> i32;
}

type NtQueryTimerResFn = unsafe extern "system" fn(*mut DWORD, *mut DWORD, *mut DWORD) -> i32;

#[derive(Debug, Clone, Serialize, Deserialize, Default)]
#[serde(default)]
pub struct LatencySnapshot {
    pub ok: bool,
    pub timestamp_unix: u64,
    pub timer_resolution_ms: f64,
    pub sleep_avg_ms: f64,
    pub sleep_p95_ms: f64,
    pub jitter_us: f64,
    pub dispatch_ns: f64,
    pub reg_read_us: f64,
    pub mem_alloc_us: f64,
    pub score: u32,
    pub grade: String,
    pub message: String,
}

#[derive(Debug, Clone, Serialize)]
pub struct TrustedInstallerResult {
    pub ok: bool,
    pub action: String,
    pub target: String,
    pub elevated_as: String,
    pub exit_code: i32,
    pub output: String,
    pub message: String,
}

pub fn measure_latency() -> LatencySnapshot {
    let mut freq: i64 = 1;
    unsafe { QueryPerformanceFrequency(&mut freq) };
    let freq_f = (freq.max(1)) as f64;

    // 1. Hardware timer resolution (NtQueryTimerResolution)
    let mut timer_res_ms = 15.625f64;
    let ntdll = unsafe { GetModuleHandleW(wide("ntdll.dll").as_ptr()) };
    if !ntdll.is_null() {
        let p = unsafe { GetProcAddress(ntdll, b"NtQueryTimerResolution\0".as_ptr()) };
        if !p.is_null() {
            let fn_ptr: NtQueryTimerResFn = unsafe { std::mem::transmute(p) };
            let (mut min_r, mut max_r, mut cur_r) = (0u32, 0u32, 0u32);
            if unsafe { fn_ptr(&mut min_r, &mut max_r, &mut cur_r) } == 0 && cur_r > 0 {
                timer_res_ms = cur_r as f64 / 10_000.0;
            }
        }
    }

    // 2. Sleep(1) timer jitter over 35 samples
    let mut sleep_samples_ms = Vec::with_capacity(35);
    for _ in 0..35 {
        let mut t0 = 0i64;
        let mut t1 = 0i64;
        unsafe {
            QueryPerformanceCounter(&mut t0);
            Sleep(1);
            QueryPerformanceCounter(&mut t1);
        }
        let elapsed_ms = ((t1 - t0) as f64 * 1000.0) / freq_f;
        sleep_samples_ms.push(elapsed_ms);
    }
    sleep_samples_ms.sort_by(|a, b| a.partial_cmp(b).unwrap_or(std::cmp::Ordering::Equal));
    let sleep_avg_ms = sleep_samples_ms.iter().sum::<f64>() / sleep_samples_ms.len() as f64;
    let p95_idx = ((sleep_samples_ms.len() * 95) / 100).min(sleep_samples_ms.len() - 1);
    let sleep_p95_ms = sleep_samples_ms[p95_idx];
    let jitter_us = ((sleep_p95_ms - sleep_samples_ms[0]).max(0.0)) * 1000.0;

    // 3. Thread dispatch latency (800 yields)
    let mut d0 = 0i64;
    let mut d1 = 0i64;
    unsafe {
        QueryPerformanceCounter(&mut d0);
        for _ in 0..800 {
            SwitchToThread();
        }
        QueryPerformanceCounter(&mut d1);
    }
    let dispatch_ns = (((d1 - d0) as f64 * 1_000_000_000.0) / freq_f) / 800.0;

    // 4. Registry query latency (250 reads)
    let mut r0 = 0i64;
    let mut r1 = 0i64;
    unsafe { QueryPerformanceCounter(&mut r0) };
    for _ in 0..250 {
        let _ = crate::win32::reg_read_u32(
            HKEY_CURRENT_USER,
            "Software\\Microsoft\\Windows\\CurrentVersion\\Themes\\Personalize",
            "EnableTransparency",
        );
    }
    unsafe { QueryPerformanceCounter(&mut r1) };
    let reg_read_us = (((r1 - r0) as f64 * 1_000_000.0) / freq_f) / 250.0;

    // 5. Memory commit & stride touch latency (2 MB)
    let mut m0 = 0i64;
    let mut m1 = 0i64;
    unsafe { QueryPerformanceCounter(&mut m0) };
    let mut buf = vec![0u8; 2 * 1024 * 1024];
    for idx in (0..buf.len()).step_by(4096) {
        buf[idx] = 1;
    }
    std::hint::black_box(&buf);
    unsafe { QueryPerformanceCounter(&mut m1) };
    let mem_alloc_us = ((m1 - m0) as f64 * 1_000_000.0) / freq_f;

    // Score calculation (higher = better responsiveness & lower jitter)
    let mut score: f64 = 100.0;
    score -= (sleep_avg_ms - 1.5).max(0.0) * 2.2;
    score -= (jitter_us / 600.0).min(24.0);
    score -= ((dispatch_ns - 350.0).max(0.0) / 140.0).min(18.0);
    score -= ((reg_read_us - 12.0).max(0.0) / 8.0).min(12.0);
    score -= ((mem_alloc_us - 450.0).max(0.0) / 220.0).min(10.0);
    let score_u32 = score.round().clamp(10.0, 100.0) as u32;

    let grade = if score_u32 >= 86 {
        "Ultra Low Latency"
    } else if score_u32 >= 70 {
        "Optimal"
    } else if score_u32 >= 50 {
        "Moderate Jitter"
    } else {
        "High Latency"
    }
    .to_string();

    LatencySnapshot {
        ok: true,
        timestamp_unix: crate::memory_file::now_unix(),
        timer_resolution_ms: (timer_res_ms * 1000.0).round() / 1000.0,
        sleep_avg_ms: (sleep_avg_ms * 100.0).round() / 100.0,
        sleep_p95_ms: (sleep_p95_ms * 100.0).round() / 100.0,
        jitter_us: jitter_us.round(),
        dispatch_ns: dispatch_ns.round(),
        reg_read_us: (reg_read_us * 10.0).round() / 10.0,
        mem_alloc_us: mem_alloc_us.round(),
        score: score_u32,
        grade: grade.clone(),
        message: format!(
            "Score {score_u32}/100 ({grade}) · Timer {timer_res_ms:.2}ms · Sleep {sleep_avg_ms:.2}ms · Jitter {jitter_us:.0}µs"
        ),
    }
}

pub fn is_critical_os_target(kind: &str, target: &str) -> Option<&'static str> {
    let norm = target.trim().replace('/', "\\").to_ascii_lowercase();
    let trimmed = norm.trim_end_matches('\\');
    if trimmed.is_empty() {
        return Some("Пустая цель недопустима.");
    }
    match kind {
        "delete_file" => {
            let blocked_roots = [
                "c:",
                "c:\\windows",
                "c:\\windows\\system32",
                "c:\\windows\\syswow64",
                "c:\\windows\\winsxs",
                "c:\\users",
                "c:\\program files",
                "c:\\windows\\system32\\ntoskrnl.exe",
                "c:\\windows\\system32\\hal.dll",
                "c:\\windows\\system32\\kernel32.dll",
                "c:\\windows\\system32\\user32.dll",
                "c:\\windows\\system32\\winload.efi",
                "c:\\windows\\explorer.exe",
            ];
            if blocked_roots.iter().any(|b| trimmed == *b) {
                return Some("Заблокировано: критический системный путь Windows.");
            }
        }
        "delete_reg_key" => {
            let blocked = [
                "hklm",
                "hkcu",
                "hklm\\system",
                "hklm\\system\\currentcontrolset",
                "hklm\\system\\currentcontrolset\\services",
                "hklm\\software",
                "hklm\\software\\microsoft\\windows nt",
                "hklm\\sam",
                "hklm\\security",
            ];
            if blocked.iter().any(|b| trimmed == *b) {
                return Some("Заблокировано: корневая ветка реестра Windows.");
            }
        }
        "disable_service" => {
            let blocked = [
                "rpcss",
                "dcomlaunch",
                "lsm",
                "samss",
                "eventlog",
                "bfe",
                "mpssvc",
                "trustedinstaller",
                "plugplay",
                "power",
            ];
            if blocked.iter().any(|s| trimmed == *s) {
                return Some("Заблокировано: критическая служба ядра Windows.");
            }
        }
        _ => {}
    }
    None
}

fn enable_privilege(name: &str) -> Result<(), String> {
    unsafe {
        let mut h_token: HANDLE = ptr::null_mut();
        if OpenProcessToken(
            GetCurrentProcess(),
            TOKEN_ADJUST_PRIVILEGES | TOKEN_QUERY,
            &mut h_token,
        ) == 0
        {
            return Err(format!("OpenProcessToken failed ({})", GetLastError()));
        }
        let mut luid: LUID = zeroed();
        if LookupPrivilegeValueW(ptr::null(), wide(name).as_ptr(), &mut luid) == 0 {
            CloseHandle(h_token);
            return Err(format!("LookupPrivilegeValueW({name}) failed ({})", GetLastError()));
        }
        let tp = TOKEN_PRIVILEGES {
            PrivilegeCount: 1,
            Privileges: [LUID_AND_ATTRIBUTES {
                Luid: luid,
                Attributes: SE_PRIVILEGE_ENABLED,
            }],
        };
        let ok = AdjustTokenPrivileges(h_token, 0, &tp, size_of::<TOKEN_PRIVILEGES>() as DWORD, ptr::null_mut(), ptr::null_mut());
        let err = GetLastError();
        CloseHandle(h_token);
        if ok == 0 || err == 1300 {
            return Err(format!("Требуются права Администратора для {name} (код {err})"));
        }
        Ok(())
    }
}

fn start_and_find_trusted_installer_pid() -> Result<DWORD, String> {
    unsafe {
        let scm = OpenSCManagerW(ptr::null(), ptr::null(), SC_MANAGER_CONNECT);
        if scm.is_null() {
            return Err(format!("OpenSCManagerW failed ({})", GetLastError()));
        }
        let svc = OpenServiceW(
            scm,
            wide("TrustedInstaller").as_ptr(),
            SERVICE_START | SERVICE_QUERY_STATUS,
        );
        if svc.is_null() {
            CloseServiceHandle(scm);
            return Err(format!("OpenServiceW(TrustedInstaller) failed ({})", GetLastError()));
        }

        let mut status: SERVICE_STATUS = zeroed();
        let _ = QueryServiceStatus(svc, &mut status);
        if status.dwCurrentState != 4 {
            let _ = StartServiceW(svc, 0, ptr::null());
        }

        let mut ti_pid: DWORD = 0;
        for _ in 0..25 {
            ti_pid = find_pid_by_name("trustedinstaller.exe").unwrap_or(0);
            if ti_pid != 0 {
                break;
            }
            Sleep(120);
        }
        CloseServiceHandle(svc);
        CloseServiceHandle(scm);

        if ti_pid == 0 {
            Err("Не удалось запустить процесс TrustedInstaller.exe".to_string())
        } else {
            Ok(ti_pid)
        }
    }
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

#[link(name = "Kernel32")]
unsafe extern "system" {
    fn Process32FirstW(hSnapshot: HANDLE, lppe: *mut PROCESSENTRY32W) -> i32;
    fn Process32NextW(hSnapshot: HANDLE, lppe: *mut PROCESSENTRY32W) -> i32;
    fn CreateToolhelp32Snapshot(dwFlags: DWORD, th32ProcessID: DWORD) -> HANDLE;
}

fn find_pid_by_name(target_lower: &str) -> Option<DWORD> {
    let snap = unsafe { CreateToolhelp32Snapshot(0x0000_0002, 0) };
    if snap.is_null() || snap == (-1isize as HANDLE) {
        return None;
    }
    let mut pe: PROCESSENTRY32W = unsafe { zeroed() };
    pe.dwSize = size_of::<PROCESSENTRY32W>() as DWORD;
    let mut result = None;
    if unsafe { Process32FirstW(snap, &mut pe) } != 0 {
        loop {
            let end = pe.szExeFile.iter().position(|&c| c == 0).unwrap_or(pe.szExeFile.len());
            let name = String::from_utf16_lossy(&pe.szExeFile[..end]).to_ascii_lowercase();
            if name == target_lower {
                result = Some(pe.th32ProcessID);
                break;
            }
            if unsafe { Process32NextW(snap, &mut pe) } == 0 {
                break;
            }
        }
    }
    unsafe { CloseHandle(snap) };
    result
}

fn execute_command_as_trusted_installer(cmdline: &str) -> Result<(i32, String), String> {
    enable_privilege("SeDebugPrivilege")?;
    enable_privilege("SeImpersonatePrivilege").ok();
    let ti_pid = start_and_find_trusted_installer_pid()?;

    unsafe {
        let h_ti = OpenProcess(PROCESS_QUERY_INFORMATION, 0, ti_pid);
        if h_ti.is_null() {
            return Err(format!("OpenProcess(TrustedInstaller) failed ({})", GetLastError()));
        }
        let mut h_ti_tok: HANDLE = ptr::null_mut();
        if OpenProcessToken(h_ti, TOKEN_DUPLICATE | TOKEN_QUERY, &mut h_ti_tok) == 0 {
            CloseHandle(h_ti);
            return Err(format!("OpenProcessToken(TrustedInstaller) failed ({})", GetLastError()));
        }

        let mut h_dup_tok: HANDLE = ptr::null_mut();
        let sa_tok = SECURITY_ATTRIBUTES {
            nLength: size_of::<SECURITY_ATTRIBUTES>() as DWORD,
            lpSecurityDescriptor: ptr::null_mut(),
            bInheritHandle: 0,
        };
        let dup_ok = DuplicateTokenEx(
            h_ti_tok,
            TOKEN_ASSIGN_PRIMARY | TOKEN_DUPLICATE | TOKEN_QUERY | 0x0020 | 0x0008,
            &sa_tok,
            2, // SecurityImpersonation
            1, // TokenPrimary
            &mut h_dup_tok,
        );
        CloseHandle(h_ti_tok);
        CloseHandle(h_ti);
        if dup_ok == 0 {
            return Err(format!("DuplicateTokenEx failed ({})", GetLastError()));
        }

        let sa_pipe = SECURITY_ATTRIBUTES {
            nLength: size_of::<SECURITY_ATTRIBUTES>() as DWORD,
            lpSecurityDescriptor: ptr::null_mut(),
            bInheritHandle: 1,
        };
        let mut h_read: HANDLE = ptr::null_mut();
        let mut h_write: HANDLE = ptr::null_mut();
        if CreatePipe(&mut h_read, &mut h_write, &sa_pipe, 0) == 0 {
            CloseHandle(h_dup_tok);
            return Err("CreatePipe failed".to_string());
        }
        SetHandleInformation(h_read, HANDLE_FLAG_INHERIT, 0);

        let mut si: STARTUPINFOW = zeroed();
        si.cb = size_of::<STARTUPINFOW>() as DWORD;
        si.dwFlags = STARTF_USESTDHANDLES;
        si.hStdOutput = h_write;
        si.hStdError = h_write;

        let mut pi: PROCESS_INFORMATION = zeroed();
        let mut cmd_w = wide(cmdline);
        let ok = CreateProcessWithTokenW(
            h_dup_tok,
            0,
            ptr::null(),
            cmd_w.as_mut_ptr(),
            CREATE_NO_WINDOW,
            ptr::null_mut(),
            ptr::null(),
            &si,
            &mut pi,
        );
        let err = GetLastError();
        CloseHandle(h_write);
        CloseHandle(h_dup_tok);

        if ok == 0 {
            CloseHandle(h_read);
            return Err(format!("CreateProcessWithTokenW failed ({err})"));
        }

        let mut raw_out = Vec::new();
        let mut chunk = [0u8; 4096];
        loop {
            let mut got: DWORD = 0;
            if ReadFile(h_read, chunk.as_mut_ptr(), chunk.len() as DWORD, &mut got, ptr::null_mut()) == 0 || got == 0 {
                break;
            }
            raw_out.extend_from_slice(&chunk[..got as usize]);
        }
        CloseHandle(h_read);

        WaitForSingleObject(pi.hProcess, 15_000);
        let mut exit_code: DWORD = 0;
        GetExitCodeProcess(pi.hProcess, &mut exit_code);
        CloseHandle(pi.hThread);
        CloseHandle(pi.hProcess);

        let text = String::from_utf8_lossy(&raw_out).trim().to_string();
        Ok((exit_code as i32, text))
    }
}

pub fn run_trusted_installer(action: &str, target: &str) -> TrustedInstallerResult {
    let act = action.trim();
    let tgt = target.trim();

    if act == "status" {
        let admin = crate::win32::is_admin();
        return TrustedInstallerResult {
            ok: admin,
            action: "status".to_string(),
            target: String::new(),
            elevated_as: if admin { "Admin + TrustedInstaller Ready" } else { "Standard User (Требуются права Администратора)" }.to_string(),
            exit_code: 0,
            output: String::new(),
            message: if admin {
                "Режим TrustedInstaller готов к работе.".to_string()
            } else {
                "Запустите MyTweakerStudio от имени Администратора для использования TrustedInstaller.".to_string()
            },
        };
    }

    if let Some(reason) = is_critical_os_target(act, tgt) {
        return TrustedInstallerResult {
            ok: false,
            action: act.to_string(),
            target: tgt.to_string(),
            elevated_as: "GuardBlocked".to_string(),
            exit_code: -1,
            output: String::new(),
            message: reason.to_string(),
        };
    }

    let escaped = tgt.replace('"', "");
    let cmd = match act {
        "delete_file" => format!(
            "cmd.exe /c if exist \"{escaped}\\\" (rmdir /s /q \"{escaped}\") else (del /f /q \"{escaped}\")"
        ),
        "delete_reg_key" => format!("reg.exe delete \"{escaped}\" /f"),
        "disable_service" => format!("cmd.exe /c sc stop \"{escaped}\" & sc config \"{escaped}\" start= disabled"),
        "remove_appx" => {
            let ps_safe = tgt.replace('\'', "''");
            format!("powershell.exe -NoProfile -NonInteractive -Command \"Get-AppxPackage -AllUsers '*{ps_safe}*' | Remove-AppxPackage -AllUsers -ErrorAction SilentlyContinue\"")
        }
        "run_cmd" => format!("cmd.exe /c {tgt}"),
        _ => {
            return TrustedInstallerResult {
                ok: false,
                action: act.to_string(),
                target: tgt.to_string(),
                elevated_as: String::new(),
                exit_code: -1,
                output: String::new(),
                message: format!("Неизвестное действие TrustedInstaller: {act}"),
            }
        }
    };

    match execute_command_as_trusted_installer(&cmd) {
        Ok((code, out)) => TrustedInstallerResult {
            ok: code == 0,
            action: act.to_string(),
            target: tgt.to_string(),
            elevated_as: "NT SERVICE\\TrustedInstaller".to_string(),
            exit_code: code,
            output: out.clone(),
            message: if code == 0 {
                format!("Выполнено с правами TrustedInstaller ({act}): {tgt}")
            } else {
                format!("TrustedInstaller завершил с кодом {code}: {out}")
            },
        },
        Err(e) => TrustedInstallerResult {
            ok: false,
            action: act.to_string(),
            target: tgt.to_string(),
            elevated_as: "Error".to_string(),
            exit_code: -1,
            output: e.clone(),
            message: e,
        },
    }
}
