use yeguo_resource_manifest_json::*;
#[test]
fn cache_round_trip() {
    let text = r#"{"schema":1,"manifest":"resource_list_a.txt","verifiedUtc":"2026-12-24T00:00:00.0000001Z","records":[{"Code":"m_hair001","Part":"hair","Url":"https://web.picatown.com/release/res/actorCostume/aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa_m_hair001.zip","Hash":"aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa","UseMask":true}]}"#;
    let s = load_cache_json(text).unwrap();
    assert_eq!(s, load_cache_json(&save_cache_json(&s).unwrap()).unwrap());
}
#[test]
fn malformed_cache_rejected() {
    assert!(load_cache_json(r#"{"schema":1,"manifest":"resource_list_a.txt","verifiedUtc":"2026-12-24T00:00:00Z","records":[null]}"#).is_none());
}
#[test]
fn timezone_and_ticks() {
    assert_eq!(
        datetime_ticks("2026-12-24T08:00:00.0000001+08:00"),
        datetime_ticks("2026-12-24T00:00:00.0000001Z")
    );
    assert_eq!(
        datetime_ticks("2026-12-24T00:00:00.0000001Z").unwrap()
            - datetime_ticks("2026-12-24T00:00:00Z").unwrap(),
        1
    );
}
