use std::collections::HashMap;
use yeguo_resource_manifest_core::*;
const HASH: &str = "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa";
fn sample(name: &str) -> Snapshot {
    Snapshot::from_live(
        name.into(),
        [IndexItem {
            part: "hair".into(),
            serial: 1,
            sex: 1,
            logical: "actorCostume/m_hair001.zip".into(),
        }],
        &HashMap::new(),
        &Manifest::parse(&format!("actorCostume/m_hair001.zip,{HASH}")),
        100,
    )
}
#[test]
fn manifest_overwrite() {
    let m = Manifest::parse("a,first\r\nA,last\nempty,\nx,y,z\n");
    assert_eq!(
        m.entries().collect::<Vec<_>>(),
        vec![("a", "last"), ("x", "y,z")]
    );
    assert_eq!(m.get("A"), Some("last"));
}
#[test]
fn freshness_exact() {
    let s = sample("resource_list_a.txt");
    assert!(!s.is_fresh(99));
    assert!(s.is_fresh(100));
    assert!(s.is_fresh(100 + 864_000_000_000 - 1));
    assert!(!s.is_fresh(100 + 864_000_000_000));
}
#[test]
fn safe_restore_rejects_bad_authority() {
    let s = sample("resource_list_a.txt");
    let mut r = s.records()[0].clone();
    assert!(valid_record(&r));
    r.url = r
        .url
        .replace("web.picatown.com", "web.picatown.com.evil.invalid");
    assert!(!valid_record(&r));
    r = s.records()[0].clone();
    r.url = r.url.replace("actorCostume/", "actorCostume/a/../");
    assert!(!valid_record(&r));
}
#[test]
fn audit_distinct_defaults() {
    let s = sample("resource_list_a.txt");
    let current = sample("resource_list_b.txt");
    let a = AuditState {
        manifest: s.manifest_name.clone(),
        unique_costumes: Some(1),
        failed: Some(0),
        checked_ticks: Some(100),
        complete: Some(1),
        ..Default::default()
    };
    assert!(!can_reuse_full_audit(&s, &a, false, 100));
    assert_eq!(
        incremental_audit(&s, &current, &a, false, 100, FULL_AUDIT_INTERVAL_TICKS),
        Some(vec![])
    );
    assert!(incremental_audit(&s, &current, &a, true, 100, FULL_AUDIT_INTERVAL_TICKS).is_none());
}
