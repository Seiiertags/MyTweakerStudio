use super::*;

#[test]
fn failed_rollback_preserves_recovery_snapshot() {
    let tweak = tweaks::TWEAKS.iter().find(|t| t.ops.len() > 1 && t.side_effect.is_none()).unwrap();
    let mut memory = MemoryFile::default();
    memory.baselines.insert(tweak.id.to_string(), memory_file::BaselineRecord {
        tweak_id: tweak.id.to_string(),
        entries: vec![memory_file::BaselineEntry {
            hive: "HKCU".to_string(),
            path: "Software\\MyTweakerStudio.Tests\\InvalidSnapshot".to_string(),
            value_name: "Test".to_string(),
            existed: true,
            reg_type: win32::REG_DWORD,
            // Decoding fails before any registry write.
            data_hex: "ZZ".to_string(),
            ..Default::default()
        }],
        ..Default::default()
    });
    rollback_failed_new_baseline(&mut memory, tweak);
    assert!(memory.baselines.contains_key(tweak.id));
}

#[test]
#[ignore = "worker process for concurrent_processes_preserve_all_updates"]
fn memory_writer_child() {
    let path = CString::new(std::env::var("MTS_REGRESSION_MEMORY").expect("worker memory path")).unwrap();
    let worker = std::env::var("MTS_REGRESSION_WORKER").expect("worker ID");
    for index in 0..25 {
        let id = CString::new(format!("worker-{worker}-{index}")).unwrap();
        let pointer = unsafe { wts_toggle_favorite(path.as_ptr(), id.as_ptr()) };
        let json = unsafe { CStr::from_ptr(pointer) }.to_str().unwrap().to_owned();
        unsafe { wts_free_cstr(pointer) };
        let result: serde_json::Value = serde_json::from_str(&json).unwrap();
        assert_eq!(result["ok"], true, "{json}");
    }
}

#[test]
fn concurrent_processes_preserve_all_updates() {
    let nonce = std::time::SystemTime::now().duration_since(std::time::UNIX_EPOCH).unwrap().as_nanos();
    let folder = std::env::temp_dir().join(format!("mts-multiprocess-{}-{nonce}", std::process::id()));
    fs::create_dir_all(&folder).unwrap();
    let memory = folder.join("memory.mts");
    let executable = std::env::current_exe().unwrap();
    let mut children = Vec::new();
    for worker in 0..4 {
        children.push(std::process::Command::new(&executable)
            .args(["--exact", "regression_tests::memory_writer_child", "--ignored"])
            .env("MTS_REGRESSION_MEMORY", &memory)
            .env("MTS_REGRESSION_WORKER", worker.to_string())
            .spawn().unwrap());
    }
    let statuses: Vec<_> = children.iter_mut().map(|child| child.wait().unwrap()).collect();
    assert!(statuses.iter().all(|status| status.success()), "{statuses:?}");
    let loaded = load_memory(&memory).unwrap();
    for worker in 0..4 {
        for index in 0..25 {
            assert!(loaded.favorites.contains(&format!("worker-{worker}-{index}")));
        }
    }
    assert_eq!(loaded.favorites.len(), 100);
    fs::remove_dir_all(folder).unwrap();
}
