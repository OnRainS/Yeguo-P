use std::{cmp::Ordering, fs, path::PathBuf};
use yeguo_appearance::Outfit;
use yeguo_text::TextComparison;
use yeguo_wardrobe::Service;
use yeguo_wardrobe_json::{JsonRepository, export, import};
struct TestCollation;
impl TextComparison for TestCollation {
    fn ordinal_eq(&self, a: &str, b: &str) -> bool {
        a.eq_ignore_ascii_case(b)
    }
    fn ordinal_contains(&self, a: &str, b: &str) -> bool {
        a.to_ascii_lowercase().contains(&b.to_ascii_lowercase())
    }
    fn name_order(&self, a: &str, b: &str) -> Ordering {
        a.to_ascii_lowercase().cmp(&b.to_ascii_lowercase())
    }
}
fn check(label: &str, ok: bool) {
    assert!(ok, "{label}");
    println!("{label}=PASS");
}
fn describe(mut entries: Vec<yeguo_wardrobe::Entry>) -> String {
    entries.sort_by(|a, b| a.name.cmp(&b.name));
    entries
        .iter()
        .map(|e| format!("{}:{}", e.name, yeguo_appearance::numbers(&e.outfit.slots)))
        .collect::<Vec<_>>()
        .join(";")
}
fn main() {
    let args: Vec<_> = std::env::args().collect();
    let dir = PathBuf::from(&args[1]);
    let folder = dir.join("outfits");
    let repo = JsonRepository::new(folder.clone());
    let store = Service::new(&repo, &TestCollation);
    if args.get(2).is_some_and(|x| x == "import") {
        let result = import(&store, fs::File::open(&args[3]).unwrap()).unwrap();
        println!(
            "import={},{},{}",
            result.imported, result.duplicates, result.invalid
        );
        println!("{}", describe(store.list().unwrap()));
        return;
    }
    check("empty", store.list().unwrap().is_empty());
    let mut state = Outfit::default();
    state.slots[0] = 1;
    state.variants[0] = 1;
    let png = [137, 80, 78, 71, 13, 10, 26, 10];
    let first = store.save(" Alpha ", &state, Some(&png)).unwrap();
    state.slots[0] = 2;
    let trans = store.save("alpha", &state, None).unwrap();
    let entries = store.list().unwrap();
    check(
        "overwrite_id",
        first.id == trans.id
            && entries.len() == 1
            && entries[0].outfit.slots[0] == 2
            && fs::read(repo.thumbnail_path(&trans).unwrap()).unwrap() == png,
    );
    let other = store.save("Beta", &state, None).unwrap();
    check(
        "distinct",
        other.id != trans.id && store.list().unwrap().len() == 2,
    );
    check("duplicate_rename", store.rename(&trans, "Beta").is_err());
    store.rename(&trans, "Gamma").unwrap();
    let renamed = store
        .list()
        .unwrap()
        .into_iter()
        .find(|x| x.id == trans.id)
        .unwrap();
    check(
        "rename_preserves",
        renamed.name == "Gamma"
            && renamed.saved_at_utc == trans.saved_at_utc
            && renamed.outfit == trans.outfit
            && repo.thumbnail_path(&renamed).unwrap().exists(),
    );
    fs::write(folder.join("bad.json"), "{").unwrap();
    check("damaged_skipped", store.list().unwrap().len() == 2);
    fs::write(folder.join("11111111111111111111111111111111.json"),r#"{"ID":"11111111111111111111111111111111","NAME":"Legacy","SLOTS":[3,0,0,0,0,0,0,0,0,0],"CostumeSexes":null}"#).unwrap();
    check(
        "legacy_case_defaults",
        store
            .list()
            .unwrap()
            .into_iter()
            .find(|x| x.name == "Legacy")
            .unwrap()
            .outfit
            .variants
            == [0; 10],
    );
    let batch=br#"{"Format":"YeGuo.Wardrobe","Version":1,"Outfits":[{"Name":"New","Slots":[4,0,0,0,0,0,0,0,0,0]},{"Name":"GAMMA"},{"Name":"Bad","Slots":[-1,0,0,0,0,0,0,0,0,0]},null,{"Name":" "}]}"#;
    let result = import(&store, &batch[..]).unwrap();
    check(
        "batch",
        result.imported == 1 && result.duplicates == 1 && result.invalid == 3,
    );
    let before = store.list().unwrap().len();
    let bad = br#"{"Outfits":[{"Name":"WouldWrite"},{"Sex":"wrong"}]}"#;
    check(
        "atomic_decode",
        import(&store, &bad[..]).is_err() && store.list().unwrap().len() == before,
    );
    check(
        "invalid_thumb",
        store.save_thumbnail(&renamed, &[1, 2]).is_err(),
    );
    fs::write(dir.join("export.json"), export(&store).unwrap()).unwrap();
    println!("export={}", describe(store.list().unwrap()));
    let jpg = repo.thumbnail_path(&renamed).unwrap();
    let json = folder.join(format!("{}.json", renamed.id));
    store.delete(&renamed).unwrap();
    check(
        "delete_related",
        !json.exists()
            && !jpg.exists()
            && !PathBuf::from(format!("{}.bak", jpg.display())).exists()
            && !PathBuf::from(format!("{}.bak", json.display())).exists(),
    );
}
