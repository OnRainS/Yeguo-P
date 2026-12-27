use std::{fs, path::PathBuf};
use yeguo_resource_update_core::*;
use yeguo_resource_update_io::*;
fn root(name: &str) -> PathBuf {
    let p = std::env::temp_dir()
        .join("yeguo-unit-fixtures")
        .join(format!(
            "{name}-{}-{}",
            std::process::id(),
            std::time::SystemTime::now()
                .duration_since(std::time::UNIX_EPOCH)
                .unwrap()
                .as_nanos()
        ));
    fs::create_dir_all(&p).unwrap();
    p
}
#[test]
fn spool_preserves_memory_spill_digest_and_cleanup() {
    let root = root("spool");
    let mut s = Spool::new(&root);
    s.append(b"ab").unwrap();
    assert!(!s.is_spilled());
    s.spill().unwrap();
    let path = s.spilled_path().unwrap().to_path_buf();
    s.append(b"c").unwrap();
    s.flush().unwrap();
    assert_eq!(s.md5().unwrap(), "900150983cd24fb0d6963f7d28e17f72");
    assert!(path.is_file());
    s.cleanup();
    assert!(!path.exists());
    fs::remove_dir_all(&root).unwrap();
}
#[test]
fn state_summary_schema_and_best_effort_failure() {
    let p = root("persist");
    let mut fsport = StateFiles {
        state: p.join("state.json"),
        failures: p.join("not-existing-folder").join("failures.json"),
    };
    let ticks = 621355968000000000;
    let r = BulkResult {
        counts: BulkCounts {
            failed: 1,
            retry_attempts: 3,
            ..Default::default()
        },
        failures: vec![FailedItem {
            code: "m_hair001".into(),
            failure: classify(RetryError::Timeout),
            attempts: 4,
        }],
    };
    let s = SavedState::checked(
        "resource_list_a.txt".into(),
        ticks,
        1,
        1,
        AuditCounts::default(),
    )
    .updated(&r.counts, None);
    assert!(!persist_bulk(&mut fsport, &r, &s).unwrap());
    assert!(fsport.state.exists());
    fsport.failures = p.join("failures.json");
    assert!(persist_bulk(&mut fsport, &r, &s).unwrap());
    let summary = fs::read_to_string(fsport.failures).unwrap();
    let j: serde_json::Value = serde_json::from_str(&summary).unwrap();
    assert_eq!(j["failures"][0]["reason"], "timeout");
    assert_eq!(j["failures"][0]["attempts"], 4);
    assert_eq!(j["failures"][0].as_object().unwrap().len(), 5);
    assert!(j["failures"][0]["httpStatus"].is_null());
    assert!(!summary.contains("URL"));
    fs::remove_dir_all(&p).unwrap();
}
