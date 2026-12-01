#![allow(non_snake_case, non_camel_case_types)]

use crate::memory_file::MemoryFile;
use crate::win32::{
    get_memory_status, get_os_version, is_admin, reg_enum_subkeys, reg_read_sz, reg_read_u32,
    reg_read_u64, wide, DWORD, HKEY_LOCAL_MACHINE,
};
use serde::Serialize;
use std::ffi::c_void;
use std::fs;
use std::mem::{size_of, zeroed};
use std::path::Path;
use std::ptr;

const DRIVE_FIXED: DWORD = 3;
const COMPUTER_NAME_DNS_HOSTNAME: DWORD = 1;
const COMPUTER_NAME_NETBIOS: DWORD = 0;
const RELATION_PROCESSOR_CORE: DWORD = 0;
const ERROR_INSUFFICIENT_BUFFER: DWORD = 122;
const SM_CLEANBOOT: i32 = 67;
const DXGI_ADAPTER_FLAG_SOFTWARE: u32 = 2;

#[repr(C)]
struct SYSTEM_INFO {
    wProcessorArchitecture: u16,
    wReserved: u16,
    dwPageSize: DWORD,
    lpMinimumApplicationAddress: *mut c_void,
    lpMaximumApplicationAddress: *mut c_void,
    dwActiveProcessorMask: usize,
    dwNumberOfProcessors: DWORD,
    dwProcessorType: DWORD,
    dwAllocationGranularity: DWORD,
    wProcessorLevel: u16,
    wProcessorRevision: u16,
}

#[repr(C)]
#[derive(Clone, Copy)]
struct GROUP_AFFINITY {
    Mask: usize,
    Group: u16,
    Reserved: [u16; 3],
}

#[repr(C)]
struct GUID {
    data1: u32,
    data2: u16,
    data3: u16,
    data4: [u8; 8],
}

const IID_IDXGIFACTORY1: GUID = GUID {
    data1: 0x770aae78,
    data2: 0xf26f,
    data3: 0x4dba,
    data4: [0xa8, 0x29, 0x25, 0x3c, 0x83, 0xd1, 0xb3, 0x87],
};

#[repr(C)]
struct LUID {
    low_part: u32,
    high_part: i32,
}

#[repr(C)]
struct DXGI_ADAPTER_DESC1 {
    description: [u16; 128],
    vendor_id: u32,
    device_id: u32,
    sub_sys_id: u32,
    revision: u32,
    dedicated_video_memory: usize,
    dedicated_system_memory: usize,
    shared_system_memory: usize,
    adapter_luid: LUID,
    flags: u32,
}

#[repr(C)]
struct IDXGIFactory1 {
    lp_vtbl: *const IDXGIFactory1Vtbl,
}

#[repr(C)]
struct IDXGIFactory1Vtbl {
    query_interface: *const c_void,
    add_ref: *const c_void,
    release: unsafe extern "system" fn(*mut IDXGIFactory1) -> u32,
    _padding: [*const c_void; 9],
    enum_adapters1:
        unsafe extern "system" fn(*mut IDXGIFactory1, u32, *mut *mut IDXGIAdapter1) -> i32,
    is_current: *const c_void,
}

#[repr(C)]
struct IDXGIAdapter1 {
    lp_vtbl: *const IDXGIAdapter1Vtbl,
}

#[repr(C)]
struct IDXGIAdapter1Vtbl {
    query_interface: *const c_void,
    add_ref: *const c_void,
    release: unsafe extern "system" fn(*mut IDXGIAdapter1) -> u32,
    _padding: [*const c_void; 7],
    get_desc1: unsafe extern "system" fn(*mut IDXGIAdapter1, *mut DXGI_ADAPTER_DESC1) -> i32,
}

type CreateDXGIFactory1Fn = unsafe extern "system" fn(*const GUID, *mut *mut c_void) -> i32;

#[link(name = "Kernel32")]
unsafe extern "system" {
    fn GetLastError() -> DWORD;
    fn GetNativeSystemInfo(lpSystemInfo: *mut SYSTEM_INFO);
    fn GetComputerNameExW(NameType: DWORD, lpBuffer: *mut u16, nSize: *mut DWORD) -> i32;
    fn GetTickCount64() -> u64;
    fn GetLogicalProcessorInformationEx(
        RelationshipType: DWORD,
        Buffer: *mut u8,
        ReturnedLength: *mut DWORD,
    ) -> i32;
    fn GetLogicalDriveStringsW(nBufferLength: DWORD, lpBuffer: *mut u16) -> DWORD;
    fn GetDriveTypeW(lpRootPathName: *const u16) -> DWORD;
    fn GetDiskFreeSpaceExW(
        lpDirectoryName: *const u16,
        lpFreeBytesAvailableToCaller: *mut u64,
        lpTotalNumberOfBytes: *mut u64,
        lpTotalNumberOfFreeBytes: *mut u64,
    ) -> i32;
    fn GetVolumeInformationW(
        lpRootPathName: *const u16,
        lpVolumeNameBuffer: *mut u16,
        nVolumeNameSize: DWORD,
        lpVolumeSerialNumber: *mut DWORD,
        lpMaximumComponentLength: *mut DWORD,
        lpFileSystemFlags: *mut DWORD,
        lpFileSystemNameBuffer: *mut u16,
        nFileSystemNameSize: DWORD,
    ) -> i32;
    fn LoadLibraryW(lpLibFileName: *const u16) -> *mut c_void;
    fn GetProcAddress(hModule: *mut c_void, lpProcName: *const u8) -> *const c_void;
    fn FreeLibrary(hLibModule: *mut c_void) -> i32;
}

#[link(name = "User32")]
unsafe extern "system" {
    fn GetSystemMetrics(nIndex: i32) -> i32;
}

#[derive(Debug, Clone, Serialize, PartialEq, Eq)]
pub struct GpuInfo {
    pub name: String,
    pub vram_mb: u64,
    pub driver_version: String,
}

#[derive(Debug, Clone, Serialize, PartialEq)]
pub struct DiskInfo {
    pub drive: String,
    pub label: String,
    pub fs: String,
    pub total_gb: f64,
    pub free_gb: f64,
}

#[derive(Debug, Clone, Serialize)]
pub struct SystemDetails {
    pub ok: bool,
    pub os_name: String,
    pub os_display_version: String,
    pub os_build: String,
    pub os_arch: String,
    pub hostname: String,
    pub uptime_seconds: u64,
    pub is_admin: bool,
    pub uac_status: String,
    pub cpu_name: String,
    pub cpu_cores: u32,
    pub cpu_threads: u32,
    pub cpu_mhz: u32,
    pub gpus: Vec<GpuInfo>,
    pub ram_total_mb: u64,
    pub ram_available_mb: u64,
    pub ram_used_percent: u32,
    pub disks: Vec<DiskInfo>,
    pub app_version: String,
    pub core_dll_version: String,
    pub memory_path: String,
    pub memory_valid: bool,
    pub memory_size_bytes: u64,
    pub baselines_count: usize,
    pub mods_count: usize,
    pub safe_mode: bool,
    #[serde(default, skip_serializing_if = "Option::is_none")]
    pub message: Option<String>,
}

impl SystemDetails {
    pub fn error(msg: String) -> Self {
        let ver = env!("CARGO_PKG_VERSION").to_string();
        Self {
            ok: false,
            os_name: String::new(),
            os_display_version: String::new(),
            os_build: String::new(),
            os_arch: String::new(),
            hostname: String::new(),
            uptime_seconds: 0,
            is_admin: false,
            uac_status: String::new(),
            cpu_name: String::new(),
            cpu_cores: 0,
            cpu_threads: 0,
            cpu_mhz: 0,
            gpus: Vec::new(),
            ram_total_mb: 0,
            ram_available_mb: 0,
            ram_used_percent: 0,
            disks: Vec::new(),
            app_version: ver.clone(),
            core_dll_version: ver,
            memory_path: String::new(),
            memory_valid: false,
            memory_size_bytes: 0,
            baselines_count: 0,
            mods_count: 0,
            safe_mode: false,
            message: Some(msg),
        }
    }
}

pub fn normalize_os_name(product_name: &str, edition_id: &str, major: u32, build: u32) -> String {
    let is_win11 = major > 10 || (major == 10 && build >= 22000);
    let trimmed = product_name.trim();
    if trimmed.is_empty() {
        let ver_num = if is_win11 { 11 } else { 10 };
        if edition_id.trim().is_empty() {
            format!("Windows {ver_num}")
        } else {
            format!("Windows {ver_num} {}", edition_id.trim())
        }
    } else if is_win11 && !trimmed.contains("Server") && trimmed.contains("Windows 10") {
        trimmed.replacen("Windows 10", "Windows 11", 1)
    } else {
        trimmed.to_string()
    }
}

fn read_os_arch_and_cpus_fallback() -> (String, u32) {
    let mut si: SYSTEM_INFO = unsafe { zeroed() };
    unsafe { GetNativeSystemInfo(&mut si) };
    let arch = match si.wProcessorArchitecture {
        9 => "x64",
        12 => "ARM64",
        0 => "x86",
        5 => "ARM",
        6 => "IA64",
        _ => "unknown",
    }
    .to_string();
    (arch, si.dwNumberOfProcessors.max(1))
}

fn read_hostname() -> String {
    for name_type in [COMPUTER_NAME_DNS_HOSTNAME, COMPUTER_NAME_NETBIOS] {
        let mut len: DWORD = 0;
        unsafe { GetComputerNameExW(name_type, ptr::null_mut(), &mut len) };
        if len > 0 {
            let mut buf = vec![0u16; len as usize];
            if unsafe { GetComputerNameExW(name_type, buf.as_mut_ptr(), &mut len) } != 0 {
                let s = String::from_utf16_lossy(&buf[..len as usize]).trim().to_string();
                if !s.is_empty() {
                    return s;
                }
            }
        }
    }
    std::env::var("COMPUTERNAME").unwrap_or_else(|_| "localhost".to_string())
}

fn read_cpu_topology(fallback_threads: u32) -> (u32, u32) {
    let mut len: DWORD = 0;
    let first = unsafe {
        GetLogicalProcessorInformationEx(RELATION_PROCESSOR_CORE, ptr::null_mut(), &mut len)
    };
    if first == 0 && unsafe { GetLastError() } == ERROR_INSUFFICIENT_BUFFER && len > 0 {
        let mut buf = vec![0u8; len as usize];
        if unsafe {
            GetLogicalProcessorInformationEx(
                RELATION_PROCESSOR_CORE,
                buf.as_mut_ptr(),
                &mut len,
            )
        } != 0
        {
            let total = (len as usize).min(buf.len());
            let mut offset = 0usize;
            let mut cores = 0u32;
            let mut threads = 0u32;
            while offset + 32 <= total {
                let rel = u32::from_le_bytes([
                    buf[offset],
                    buf[offset + 1],
                    buf[offset + 2],
                    buf[offset + 3],
                ]);
                let size = u32::from_le_bytes([
                    buf[offset + 4],
                    buf[offset + 5],
                    buf[offset + 6],
                    buf[offset + 7],
                ]) as usize;
                if size < 32 || offset + size > total {
                    break;
                }
                if rel == RELATION_PROCESSOR_CORE {
                    cores += 1;
                    let group_count = u16::from_le_bytes([buf[offset + 30], buf[offset + 31]]) as usize;
                    let ga_size = size_of::<GROUP_AFFINITY>();
                    for g in 0..group_count {
                        let ga_off = offset + 32 + g * ga_size;
                        if ga_off + ga_size > offset + size {
                            break;
                        }
                        let ga = unsafe {
                            ptr::read_unaligned(buf.as_ptr().add(ga_off) as *const GROUP_AFFINITY)
                        };
                        threads += ga.Mask.count_ones();
                    }
                }
                offset += size;
            }
            if cores > 0 && threads > 0 {
                return (cores, threads);
            }
        }
    }
    (fallback_threads, fallback_threads)
}

fn clean_cpu_name(raw: &str) -> String {
    raw.split_whitespace().collect::<Vec<_>>().join(" ")
}

#[derive(Debug, Clone)]
pub struct RegistryGpuEntry {
    pub driver_desc: String,
    pub driver_version: String,
    pub matching_device_id: String,
    pub vram_mb: u64,
}

pub fn match_gpu_registry_entry<'a>(
    vendor_id: u32,
    device_id: u32,
    dxgi_name: &str,
    reg_entries: &'a [RegistryGpuEntry],
) -> Option<&'a RegistryGpuEntry> {
    if vendor_id != 0 || device_id != 0 {
        let ven = format!("ven_{vendor_id:04x}");
        let dev = format!("dev_{device_id:04x}");
        if let Some(entry) = reg_entries.iter().find(|entry| {
            let lower_id = entry.matching_device_id.to_ascii_lowercase();
            lower_id.contains(&ven) && lower_id.contains(&dev) && !entry.driver_version.is_empty()
        }) {
            return Some(entry);
        }
        if let Some(entry) = reg_entries.iter().find(|entry| {
            let lower_id = entry.matching_device_id.to_ascii_lowercase();
            lower_id.contains(&ven) && lower_id.contains(&dev)
        }) {
            return Some(entry);
        }
    }

    let dxgi_lower = dxgi_name.trim().to_ascii_lowercase();
    if dxgi_lower.is_empty() {
        return None;
    }

    if let Some(entry) = reg_entries.iter().find(|entry| {
        let desc_lower = entry.driver_desc.to_ascii_lowercase();
        !desc_lower.is_empty()
            && (dxgi_lower.contains(&desc_lower) || desc_lower.contains(&dxgi_lower))
            && !entry.driver_version.is_empty()
    }) {
        return Some(entry);
    }

    reg_entries.iter().find(|entry| {
        let desc_lower = entry.driver_desc.to_ascii_lowercase();
        !desc_lower.is_empty()
            && (dxgi_lower.contains(&desc_lower) || desc_lower.contains(&dxgi_lower))
    })
}

#[cfg(test)]
pub fn match_gpu_driver(
    vendor_id: u32,
    device_id: u32,
    dxgi_name: &str,
    reg_entries: &[RegistryGpuEntry],
) -> String {
    match_gpu_registry_entry(vendor_id, device_id, dxgi_name, reg_entries)
        .map(|e| e.driver_version.clone())
        .unwrap_or_default()
}

pub fn resolve_dxgi_gpu_info(
    name: String,
    vendor_id: u32,
    device_id: u32,
    dedicated_video_memory: usize,
    reg_entries: &[RegistryGpuEntry],
) -> GpuInfo {
    let matched = match_gpu_registry_entry(vendor_id, device_id, &name, reg_entries);
    let mut vram_mb = (dedicated_video_memory as u64) / (1024 * 1024);
    if vram_mb == 0 {
        if let Some(entry) = matched {
            if entry.vram_mb > 0 {
                vram_mb = entry.vram_mb;
            }
        }
    }
    let driver_version = matched
        .map(|e| e.driver_version.clone())
        .unwrap_or_default();
    GpuInfo {
        name,
        vram_mb,
        driver_version,
    }
}

fn read_gpu_registry_entries() -> Vec<RegistryGpuEntry> {
    const CLASS_PATH: &str =
        "SYSTEM\\CurrentControlSet\\Control\\Class\\{4d36e968-e325-11ce-bfc1-08002be10318}";
    let Ok(subkeys) = reg_enum_subkeys(HKEY_LOCAL_MACHINE, CLASS_PATH) else {
        return Vec::new();
    };
    let mut list = Vec::new();
    for sub in subkeys {
        if !sub.chars().all(|c| c.is_ascii_digit()) {
            continue;
        }
        let full = format!("{CLASS_PATH}\\{sub}");
        let Some(desc) = reg_read_sz(HKEY_LOCAL_MACHINE, &full, "DriverDesc") else {
            continue;
        };
        let driver_version =
            reg_read_sz(HKEY_LOCAL_MACHINE, &full, "DriverVersion").unwrap_or_default();
        let matching_device_id =
            reg_read_sz(HKEY_LOCAL_MACHINE, &full, "MatchingDeviceId").unwrap_or_default();
        let bytes = reg_read_u64(HKEY_LOCAL_MACHINE, &full, "HardwareInformation.qwMemorySize")
            .or_else(|| reg_read_u64(HKEY_LOCAL_MACHINE, &full, "HardwareInformation.MemorySize"))
            .unwrap_or(0);
        list.push(RegistryGpuEntry {
            driver_desc: desc,
            driver_version,
            matching_device_id,
            vram_mb: bytes / (1024 * 1024),
        });
    }
    list
}

fn read_gpus() -> Vec<GpuInfo> {
    let reg_entries = read_gpu_registry_entries();
    let mut hw_gpus = Vec::new();
    let mut sw_gpus = Vec::new();

    let dxgi_wide = wide("dxgi.dll");
    let dxgi = unsafe { LoadLibraryW(dxgi_wide.as_ptr()) };
    if !dxgi.is_null() {
        let proc = unsafe { GetProcAddress(dxgi, b"CreateDXGIFactory1\0".as_ptr()) };
        if !proc.is_null() {
            let create_factory: CreateDXGIFactory1Fn = unsafe { std::mem::transmute(proc) };
            let mut factory_raw: *mut c_void = ptr::null_mut();
            let hr = unsafe { create_factory(&IID_IDXGIFACTORY1, &mut factory_raw) };
            if hr >= 0 && !factory_raw.is_null() {
                let factory = factory_raw as *mut IDXGIFactory1;
                let mut idx = 0u32;
                loop {
                    let mut adapter: *mut IDXGIAdapter1 = ptr::null_mut();
                    let enum_hr =
                        unsafe { ((*(*factory).lp_vtbl).enum_adapters1)(factory, idx, &mut adapter) };
                    if enum_hr < 0 || adapter.is_null() {
                        break;
                    }
                    let mut desc: DXGI_ADAPTER_DESC1 = unsafe { zeroed() };
                    let desc_hr = unsafe { ((*(*adapter).lp_vtbl).get_desc1)(adapter, &mut desc) };
                    unsafe { ((*(*adapter).lp_vtbl).release)(adapter) };

                    if desc_hr >= 0 {
                        let end = desc
                            .description
                            .iter()
                            .position(|&c| c == 0)
                            .unwrap_or(desc.description.len());
                        let name = String::from_utf16_lossy(&desc.description[..end])
                            .trim()
                            .to_string();
                        let info = resolve_dxgi_gpu_info(
                            name,
                            desc.vendor_id,
                            desc.device_id,
                            desc.dedicated_video_memory,
                            &reg_entries,
                        );
                        if (desc.flags & DXGI_ADAPTER_FLAG_SOFTWARE) != 0 {
                            sw_gpus.push(info);
                        } else {
                            hw_gpus.push(info);
                        }
                    }
                    idx += 1;
                }
                unsafe { ((*(*factory).lp_vtbl).release)(factory) };
            }
        }
        unsafe { FreeLibrary(dxgi) };
    }

    if !hw_gpus.is_empty() {
        return hw_gpus;
    }
    if !reg_entries.is_empty() {
        return reg_entries
            .into_iter()
            .map(|e| GpuInfo {
                name: e.driver_desc,
                vram_mb: e.vram_mb,
                driver_version: e.driver_version,
            })
            .collect();
    }
    sw_gpus
}

fn round_gb(bytes: u64) -> f64 {
    let gb = (bytes as f64) / 1_073_741_824.0;
    (gb * 10.0).round() / 10.0
}

fn read_disks() -> Vec<DiskInfo> {
    let needed = unsafe { GetLogicalDriveStringsW(0, ptr::null_mut()) };
    if needed == 0 {
        return Vec::new();
    }
    let mut buf = vec![0u16; needed as usize + 1];
    let written = unsafe { GetLogicalDriveStringsW(needed + 1, buf.as_mut_ptr()) };
    if written == 0 {
        return Vec::new();
    }

    let mut disks = Vec::new();
    let mut pos = 0usize;
    let max = written as usize;
    while pos < max {
        let len = buf[pos..max].iter().position(|&c| c == 0).unwrap_or(0);
        if len == 0 {
            break;
        }
        let root_slice = &buf[pos..pos + len + 1];
        pos += len + 1;

        if unsafe { GetDriveTypeW(root_slice.as_ptr()) } != DRIVE_FIXED {
            continue;
        }
        let drive = String::from_utf16_lossy(&root_slice[..len]);

        let mut free_avail: u64 = 0;
        let mut total_bytes: u64 = 0;
        let mut total_free: u64 = 0;
        if unsafe {
            GetDiskFreeSpaceExW(
                root_slice.as_ptr(),
                &mut free_avail,
                &mut total_bytes,
                &mut total_free,
            )
        } == 0
            || total_bytes == 0
        {
            continue;
        }

        let mut vol_name = [0u16; 260];
        let mut fs_name = [0u16; 64];
        let ok_vol = unsafe {
            GetVolumeInformationW(
                root_slice.as_ptr(),
                vol_name.as_mut_ptr(),
                vol_name.len() as DWORD,
                ptr::null_mut(),
                ptr::null_mut(),
                ptr::null_mut(),
                fs_name.as_mut_ptr(),
                fs_name.len() as DWORD,
            )
        };

        let (label, fs) = if ok_vol != 0 {
            let v_end = vol_name.iter().position(|&c| c == 0).unwrap_or(vol_name.len());
            let f_end = fs_name.iter().position(|&c| c == 0).unwrap_or(fs_name.len());
            (
                String::from_utf16_lossy(&vol_name[..v_end]).trim().to_string(),
                String::from_utf16_lossy(&fs_name[..f_end]).trim().to_string(),
            )
        } else {
            (String::new(), String::new())
        };

        disks.push(DiskInfo {
            drive,
            label,
            fs,
            total_gb: round_gb(total_bytes),
            free_gb: round_gb(total_free),
        });
    }
    disks
}

pub fn inspect_memory_file_readonly(path: &Path) -> (bool, u64, usize, usize) {
    let size = fs::metadata(path).map(|m| m.len()).unwrap_or(0);
    let Ok(bytes) = fs::read(path) else {
        return (false, size, 0, 0);
    };
    let clean = bytes.strip_prefix(&[0xEF, 0xBB, 0xBF]).unwrap_or(&bytes);
    match serde_json::from_slice::<MemoryFile>(clean) {
        Ok(mem) => (true, size, mem.baselines.len(), mem.mods.len()),
        Err(_) => (false, size, 0, 0),
    }
}

fn detect_safe_mode() -> bool {
    if unsafe { GetSystemMetrics(SM_CLEANBOOT) } != 0 {
        return true;
    }
    if std::env::var("WTS_SAFE_MODE")
        .map(|v| v == "1" || v.eq_ignore_ascii_case("true"))
        .unwrap_or(false)
    {
        return true;
    }
    std::env::args().any(|a| a.eq_ignore_ascii_case("--safemode") || a.eq_ignore_ascii_case("/safemode"))
}

pub fn collect_system_details(memory_path: &Path, memory_path_str: &str) -> SystemDetails {
    const NT_CV: &str = "SOFTWARE\\Microsoft\\Windows NT\\CurrentVersion";
    const UAC_POL: &str = "SOFTWARE\\Microsoft\\Windows\\CurrentVersion\\Policies\\System";
    const CPU0: &str = "HARDWARE\\DESCRIPTION\\System\\CentralProcessor\\0";

    let (major, _minor, build) = get_os_version();
    let product_name = reg_read_sz(HKEY_LOCAL_MACHINE, NT_CV, "ProductName").unwrap_or_default();
    let edition_id = reg_read_sz(HKEY_LOCAL_MACHINE, NT_CV, "EditionID").unwrap_or_default();
    let os_name = normalize_os_name(&product_name, &edition_id, major, build);
    let os_display_version = reg_read_sz(HKEY_LOCAL_MACHINE, NT_CV, "DisplayVersion")
        .or_else(|| reg_read_sz(HKEY_LOCAL_MACHINE, NT_CV, "ReleaseId"))
        .unwrap_or_default();
    let build_str = reg_read_sz(HKEY_LOCAL_MACHINE, NT_CV, "CurrentBuildNumber")
        .unwrap_or_else(|| build.to_string());
    let os_build = match reg_read_u32(HKEY_LOCAL_MACHINE, NT_CV, "UBR") {
        Some(ubr) => format!("{build_str}.{ubr}"),
        None => build_str,
    };

    let (os_arch, fallback_threads) = read_os_arch_and_cpus_fallback();
    let hostname = read_hostname();
    let uptime_seconds = unsafe { GetTickCount64() } / 1000;
    let admin = is_admin();
    let enable_lua = reg_read_u32(HKEY_LOCAL_MACHINE, UAC_POL, "EnableLUA").unwrap_or(1);
    let uac_status = match (enable_lua != 0, admin) {
        (false, true) => "UAC Disabled (Administrator)",
        (false, false) => "UAC Disabled (Standard User)",
        (true, true) => "Elevated (Administrator)",
        (true, false) => "Standard User (UAC Enabled)",
    }
    .to_string();

    let raw_cpu = reg_read_sz(HKEY_LOCAL_MACHINE, CPU0, "ProcessorNameString")
        .unwrap_or_else(|| "Unknown CPU".to_string());
    let cpu_name = clean_cpu_name(&raw_cpu);
    let (cpu_cores, cpu_threads) = read_cpu_topology(fallback_threads);
    let cpu_mhz = reg_read_u32(HKEY_LOCAL_MACHINE, CPU0, "~MHz").unwrap_or(0);

    let gpus = read_gpus();
    let (ram_total_mb, ram_available_mb, ram_used_percent, _, _) = get_memory_status();
    let disks = read_disks();

    let (memory_valid, memory_size_bytes, baselines_count, mods_count) =
        inspect_memory_file_readonly(memory_path);
    let ver = env!("CARGO_PKG_VERSION").to_string();

    SystemDetails {
        ok: true,
        os_name,
        os_display_version,
        os_build,
        os_arch,
        hostname,
        uptime_seconds,
        is_admin: admin,
        uac_status,
        cpu_name,
        cpu_cores,
        cpu_threads,
        cpu_mhz,
        gpus,
        ram_total_mb,
        ram_available_mb,
        ram_used_percent,
        disks,
        app_version: ver.clone(),
        core_dll_version: ver,
        memory_path: memory_path_str.to_string(),
        memory_valid,
        memory_size_bytes,
        baselines_count,
        mods_count,
        safe_mode: detect_safe_mode(),
        message: None,
    }
}
