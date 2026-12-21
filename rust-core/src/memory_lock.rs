//! Serializes complete read/modify/write operations, including across app processes.
use std::ffi::c_void;

#[link(name = "kernel32")]
unsafe extern "system" {
    fn CreateMutexW(attributes: *const c_void, initial_owner: i32, name: *const u16) -> *mut c_void;
    fn WaitForSingleObject(handle: *mut c_void, timeout: u32) -> u32;
    fn ReleaseMutex(handle: *mut c_void) -> i32;
    fn CloseHandle(handle: *mut c_void) -> i32;
}

pub struct MemoryLock(*mut c_void);

impl MemoryLock {
    pub fn acquire() -> Result<Self, String> {
        // Keep this name identical to MemoryTransaction.MutexName in the host.
        let name: Vec<u16> = "Global\\MyTweakerStudio.MemoryTransactions.v1\0".encode_utf16().collect();
        let handle = unsafe { CreateMutexW(std::ptr::null(), 0, name.as_ptr()) };
        if handle.is_null() {
            return Err(format!("Cannot open memory transaction lock: {}", std::io::Error::last_os_error()));
        }
        match unsafe { WaitForSingleObject(handle, 30_000) } {
            0 | 0x80 => Ok(Self(handle)), // An abandoned mutex is acquired by this thread.
            status => {
                unsafe { CloseHandle(handle) };
                Err(format!("Memory transaction lock unavailable (status {status:#x}); retry the operation"))
            }
        }
    }
}

impl Drop for MemoryLock {
    fn drop(&mut self) {
        unsafe {
            ReleaseMutex(self.0);
            CloseHandle(self.0);
        }
    }
}
