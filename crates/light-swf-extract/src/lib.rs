use serde_json::Value;
use std::{
    fs, io,
    io::Write,
    path::{Path, PathBuf},
    sync::atomic::{AtomicU64, Ordering},
};
use yeguo_light_swf as swf;
use yeguo_light_swf_tables as tables;
const FAMILIES: [(&str, &str, &str); 14] = [
    ("propConfig.swf", "prop", "propConfig"),
    ("itemConfig.swf", "item", "itemConfig"),
    ("goodsConfig.swf", "goods", "goodsConfig"),
    ("fishConfig9.swf", "fish", "fishConfig9"),
    ("vehicleConfig39.swf", "vehicle", "vehicleConfig39"),
    ("furniConfig.swf", "furniture", "furniConfig"),
    ("decoConfig.swf", "decoration", "decoConfig"),
    ("foodConfig8.swf", "food", "foodConfig8"),
    ("ingredientConfig3.swf", "ingredient", "ingredientConfig3"),
    ("dishConfig12.swf", "dish", "dishConfig12"),
    ("petConfig.swf", "pet", "petConfig"),
    ("animalConfig5.swf", "animal", "animalConfig5"),
    ("flowerConfig4.swf", "flower", "flowerConfig4"),
    ("cropConfig.swf", "crop", "cropConfig"),
];
#[derive(Clone, Debug, Default, PartialEq, Eq)]
pub struct Outcome {
    pub prop_rows: usize,
    pub item_rows: usize,
    pub category_rows: usize,
    pub fish_text_candidates: usize,
    pub fish_rows: usize,
    pub vehicle_rows: usize,
    pub furniture_object_candidates: usize,
    pub furniture_rows: usize,
    pub report_path: PathBuf,
}
impl Outcome {
    pub fn success(&self) -> bool {
        self.prop_rows > 0 && self.item_rows > 0
    }
}
static STAGE: AtomicU64 = AtomicU64::new(0);
fn atomic(path: &Path, data: &[u8]) -> io::Result<()> {
    let mut owned = false;
    let id = STAGE.fetch_add(1, Ordering::Relaxed);
    let temp = path.with_file_name(format!(
        "{}.{}.{}.tmp",
        path.file_name().unwrap_or_default().to_string_lossy(),
        std::process::id(),
        id
    ));
    let result = (|| {
        let mut f = fs::OpenOptions::new()
            .write(true)
            .create_new(true)
            .open(&temp)?;
        owned = true;
        f.write_all(data)?;
        f.flush()?;
        drop(f);
        fs::rename(&temp, path)
    })();
    if owned && result.is_err() {
        let _ = fs::remove_file(temp);
    }
    result
}
fn read_family(remote: &Path, name: &str, report: &mut Vec<String>) -> (Vec<Value>, Vec<String>) {
    let path = remote.join(name);
    if !path.is_file() {
        report.push(format!("{name}: missing"));
        return (vec![], vec![]);
    }
    let data = match fs::read(&path) {
        Ok(d) => d,
        Err(e) => {
            report.push(format!("{name}: ERROR {e}"));
            return (vec![], vec![]);
        }
    };
    let objects = match swf::abc::swf_objects(&data) {
        Ok(v) => v,
        Err(e) => {
            report.push(format!("{name} AVM2 parser ERROR: {e:?}"));
            vec![]
        }
    };
    let text = match swf::text::extract(&data) {
        Ok(t) => {
            let mut sorted = t.iter().collect::<Vec<_>>();
            sorted.sort_by_key(|s| std::cmp::Reverse(s.encode_utf16().count()));
            let mut bytes = String::new();
            for s in sorted {
                bytes.push_str(s);
                bytes.push_str("\r\n");
            }
            let sidecar = path.with_file_name(format!("{name}.strings.txt"));
            if let Err(e) = atomic(&sidecar, bytes.as_bytes()) {
                report.push(format!("{name}: ERROR {e}"));
            }
            t
        }
        Err(e) => {
            report.push(format!("{name}: ERROR {e:?}"));
            vec![]
        }
    };
    report.push(format!(
        "{name}: {} bytes, {} AVM2 objects, {} text candidates",
        data.len(),
        objects.len(),
        text.len()
    ));
    (objects, text)
}
fn write_table(dir: &Path, name: &str, t: tables::Table) -> io::Result<usize> {
    if !t.rows.is_empty() {
        atomic(&dir.join(name), t.csv().as_bytes())?
    }
    Ok(t.rows.len())
}
const FURNITURE_CANDIDATE: &str = include_str!("candidate.txt");
pub fn extract(remote: &Path, import: &Path, generated: &str) -> io::Result<Outcome> {
    fs::create_dir_all(import)?;
    let mut result = Outcome::default();
    let mut report = vec![
        "Yeguo SWF catalog extraction report".to_owned(),
        format!("Generated: {generated}"),
    ];
    let mut core = vec![];
    for (i, (name, kind, source)) in FAMILIES.iter().enumerate() {
        let (objects, text) = read_family(remote, name, &mut report);
        let raw = serde_json::to_vec_pretty(&objects).map_err(io::Error::other)?;
        atomic(&import.join(format!("picatown_{kind}_objects.json")), &raw)?;
        if i < 6 {
            core.push((objects, text))
        } else {
            write_table(
                import,
                &format!("picatown_{kind}_config.csv"),
                tables::domain(&objects, kind, source),
            )?;
        }
    }
    result.furniture_object_candidates = core[5].0.len();
    result.fish_text_candidates = core[3].1.len();
    atomic(
        &import.join("flash-furniture-config-candidates.txt"),
        FURNITURE_CANDIDATE.as_bytes(),
    )?;
    result.furniture_rows = write_table(
        import,
        "picatown_furni_config.csv",
        tables::furniture(&core[5].0),
    )?;
    result.prop_rows = write_table(
        import,
        "picatown_prop_records.csv",
        tables::props(&core[0].0, &core[0].1),
    )?;
    result.item_rows = write_table(
        import,
        "picatown_item_config.csv",
        tables::items(&core[1].0, &core[1].1),
    )?;
    result.category_rows = write_table(
        import,
        "picatown_goods_categories.csv",
        tables::categories(&core[2].0, &core[2].1),
    )?;
    if !core[3].0.is_empty() {
        write_table(
            import,
            "picatown_fish_config.csv",
            tables::domain(&core[3].0, "fish", "fishConfig9"),
        )?;
        result.fish_rows = core[3].0.len()
    } else {
        result.fish_rows = write_table(
            import,
            "picatown_fish_config.csv",
            tables::fish(&core[3].0, &core[3].1),
        )?
    }
    result.vehicle_rows = write_table(
        import,
        "picatown_vehicle_config.csv",
        tables::vehicles(&core[4].0, &core[4].1),
    )?;
    report.extend([
        String::new(),
        "Parsed rows:".into(),
        format!("  propConfig: {}", result.prop_rows),
        format!("  itemConfig: {}", result.item_rows),
        format!("  goodsConfig categories: {}", result.category_rows),
        format!("  fishConfig9 records: {}", result.fish_rows),
        format!(
            "  fishConfig9 text candidates: {}",
            result.fish_text_candidates
        ),
        format!("  vehicleConfig39 records: {}", result.vehicle_rows),
        format!(
            "  furniConfig AVM2 object candidates: {}",
            result.furniture_object_candidates
        ),
        format!("  furniConfig text candidates: {}", core[5].1.len()),
    ]);
    report.push(if result.success() {
        "Result: usable import files generated.".to_owned()
    } else {
        "Result: incomplete. No existing CSV was overwritten for a table that parsed zero rows."
            .to_owned()
    });
    result.report_path = import.join("swf-extraction-report.txt");
    atomic(
        &result.report_path,
        (report.join("\r\n") + "\r\n").as_bytes(),
    )?;
    Ok(result)
}
