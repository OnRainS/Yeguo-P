use yeguo_resource_update_core::*;
#[test]
fn version_first_match_and_exact_marker() {
    assert_eq!(main_js_name("x Main_22.js MAIN_33.JS"), Some("Main_22.js"));
    assert_eq!(
        resource_manifest_name("resource_list_abc-2.txt"),
        Some("resource_list_abc-2.txt")
    );
    let v = VersionMarker {
        main: "Main_22.js".into(),
        manifest: "resource_list_abc-2.txt".into(),
    };
    assert_eq!(
        cached_manifest("Main_22.js", Some(&v)),
        Some("resource_list_abc-2.txt")
    );
    assert_eq!(cached_manifest("MAIN_22.JS", Some(&v)), None);
}
#[test]
fn joins_never_start_when_observe_only() {
    let check = RunMode {
        download: false,
        full_audit: false,
    };
    let repair = RunMode {
        download: true,
        full_audit: true,
    };
    assert_eq!(join_decision(None, repair, true), JoinDecision::None);
    assert_eq!(join_decision(None, repair, false), JoinDecision::Start);
    assert_eq!(
        join_decision(Some(check), repair, false),
        JoinDecision::WaitThenRepair
    );
    assert_eq!(join_decision(Some(check), repair, true), JoinDecision::Join);
}
#[test]
fn state_full_and_delta_distinguish_overrides() {
    let old = SavedState::checked(
        "v1".into(),
        100,
        10,
        10,
        AuditCounts {
            complete: 8,
            overrides: 2,
            ..Default::default()
        },
    );
    let counts = BulkCounts {
        downloaded: 1,
        skipped: 2,
        failed: 1,
        retry_attempts: 3,
        recovered: 2,
        ..Default::default()
    };
    let full = old.clone().updated(&counts, None);
    assert_eq!(full.counts.complete, 3);
    assert_eq!(full.counts.overrides, 0);
    assert_eq!(full.counts.failed, 1);
    let delta = old.updated(
        &counts,
        Some(AuditCounts {
            complete: 1,
            preview: 1,
            overrides: 1,
            ..Default::default()
        }),
    );
    assert_eq!(delta.counts.complete, 9);
    assert_eq!(delta.counts.overrides, 3);
    assert_eq!(delta.counts.preview, 1);
    assert_eq!(delta.counts.failed, 1);
}
