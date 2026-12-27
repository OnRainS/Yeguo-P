use serde_json::Value;
use std::collections::{HashMap, HashSet};
use yeguo_appearance::Outfit;
pub use yeguo_diy_core::{Garment as Diy, RenderSettings};
use yeguo_diy_core::{PARTS, runtime_code};
use yeguo_studio_core::motion::Step;
#[derive(Clone, Debug, PartialEq, Eq)]
pub struct Garment {
    pub id: i32,
    pub serial: i32,
    pub sex: i32,
    pub part: String,
    pub name: String,
    pub path: String,
    pub unavailable: bool,
    pub unverified: bool,
}
impl yeguo_catalog::Entry for Garment {
    fn id(&self) -> i32 {
        self.id
    }
    fn sex(&self) -> i32 {
        self.sex
    }
    fn name(&self) -> &str {
        &self.name
    }
    fn part(&self) -> &str {
        &self.part
    }
}
pub trait Sources {
    fn index(&self) -> Option<Value>;
    fn roots(&self) -> Vec<String>;
    fn directories(&self, root: &str) -> Vec<String>;
    fn loose_catalog(&self, root: &str, code: &str) -> String;
    fn virtual_catalog(&self, code: &str) -> String;
    fn exists(&self, p: &str) -> bool;
    fn packed_codes(&self) -> Vec<String>;
    /// None means no verified snapshot; Some(false) is explicit unavailable online.
    fn can_download(&self, code: &str) -> Option<bool>;
}
fn int(v: &Value) -> Option<i32> {
    v.as_i64().and_then(|n| i32::try_from(n).ok())
}
pub fn official(s: &impl Sources) -> Vec<Garment> {
    let Some(index) = s.index() else {
        return vec![];
    };
    let Some(items) = index.get("items").and_then(Value::as_array) else {
        return vec![];
    };
    let roots = s.roots();
    let mut seen = HashSet::new();
    let mut paths: HashMap<String, String> = HashMap::new();
    let mut local_confirmed: HashSet<String> = HashSet::new();
    for (i, root) in roots.iter().enumerate() {
        if !seen.insert(root.to_ascii_lowercase()) {
            continue;
        }
        for code in s.directories(root) {
            let key = code.to_ascii_lowercase();
            let resolved = if i == 0 {
                s.virtual_catalog(&code)
            } else {
                s.loose_catalog(root, &code)
            };
            if i == 0 && s.can_download(&code) == Some(true) {
                paths.entry(key).or_insert(resolved);
                continue;
            }
            if local_confirmed.contains(&key) {
                continue;
            }
            if s.exists(&resolved) {
                local_confirmed.insert(key.clone());
                paths.insert(key, resolved);
            }
        }
    }
    for code in s.packed_codes() {
        let key = code.to_ascii_lowercase();
        if let std::collections::hash_map::Entry::Vacant(e) = paths.entry(key.clone()) {
            e.insert(s.virtual_catalog(&code));
            local_confirmed.insert(key);
        }
    }
    items
        .iter()
        .filter_map(|v| {
            let part = v.get("part")?.as_str()?;
            let serial = int(v.get("serial")?)?;
            let id = int(v.get("type")?)?;
            if part.trim().is_empty() || serial < 0 {
                return None;
            }
            let sex = v.get("sex").and_then(int).unwrap_or(0);
            let code = runtime_code(sex, part, serial);
            let key = code.to_ascii_lowercase();
            let (path, local) = match paths.get(&key) {
                Some(p) => (p.clone(), local_confirmed.contains(&key) || s.exists(p)),
                None => (s.virtual_catalog(&code), false),
            };
            let online = s.can_download(&code);
            let name = v
                .get("name")
                .and_then(Value::as_str)
                .filter(|v| !v.trim().is_empty())
                .unwrap_or(&code)
                .to_owned();
            Some(Garment {
                id,
                serial,
                sex,
                part: part.into(),
                name,
                path,
                unavailable: !local && online == Some(false),
                unverified: !local && online.is_none(),
            })
        })
        .collect()
}
pub fn append_diy(
    entries: &mut Vec<Garment>,
    items: &[Diy],
    path: impl Fn(&str) -> String,
    exists: impl Fn(&str) -> bool,
) -> HashMap<i32, RenderSettings> {
    let mut metadata = HashMap::new();
    for item in items {
        let png = path(&runtime_code(item.sex, &item.part, item.serial));
        if !exists(&png)
            || entries
                .iter()
                .any(|g| g.id == item.id || g.part == item.part && g.serial == item.serial)
        {
            continue;
        }
        entries.push(Garment {
            id: item.id,
            serial: item.serial,
            sex: item.sex,
            part: item.part.clone(),
            name: item.name.clone(),
            path: png,
            unavailable: false,
            unverified: false,
        });
        metadata.insert(item.id, item.render.clone());
    }
    metadata
}
pub fn resolve_equipped<'a>(state: &Outfit, all: &'a [Garment]) -> [Option<&'a Garment>; 10] {
    std::array::from_fn(|i| {
        if state.slots[i] == 0 {
            return None;
        }
        let candidates = || {
            all.iter()
                .filter(|g| g.part == PARTS[i] && g.serial == state.slots[i])
        };
        candidates()
            .find(|g| g.sex == state.variants[i])
            .or_else(|| {
                (state.variants[i] == 0)
                    .then(|| candidates().min_by_key(|g| (g.sex, g.id)))
                    .flatten()
            })
    })
}
pub fn apply_constraints(outfit: &mut Outfit) {
    if outfit.slots[0] != 0 {
        for i in [2, 3, 4] {
            outfit.slots[i] = 0;
            outfit.variants[i] = 0;
        }
    }
}
pub fn wear(state: &Outfit, item: &Garment) -> Option<Outfit> {
    let i = PARTS.iter().position(|p| *p == item.part)?;
    let mut next = state.clone();
    if next.slots[i] == item.serial && next.variants[i] == item.sex {
        next.slots[i] = 0;
        next.variants[i] = 0
    } else {
        if i == 0 {
            for j in [2, 3, 4] {
                next.slots[j] = 0;
                next.variants[j] = 0;
            }
        }
        if [2, 3, 4].contains(&i) {
            next.slots[0] = 0;
            next.variants[0] = 0
        }
        next.slots[i] = item.serial;
        next.variants[i] = item.sex;
    }
    apply_constraints(&mut next);
    Some(next)
}
pub fn load_favorites(bytes: &[u8]) -> HashSet<i32> {
    serde_json::from_slice::<Vec<i32>>(bytes)
        .unwrap_or_default()
        .into_iter()
        .collect()
}
pub fn save_favorites(ids: &HashSet<i32>) -> String {
    let mut v: Vec<_> = ids.iter().copied().collect();
    v.sort();
    serde_json::to_string(&v).expect("integer json")
}
pub fn add_diy_motion(timing: &mut HashMap<String, Vec<Step>>, items: &[Diy]) {
    for item in items {
        let Some(name) = item
            .render
            .motion_name
            .as_deref()
            .filter(|n| !n.trim().is_empty())
        else {
            continue;
        };
        let Some(durations) = item.animation_durations.as_ref().filter(|d| d.len() > 1) else {
            continue;
        };
        timing.insert(
            name.to_owned(),
            durations
                .iter()
                .enumerate()
                .map(|(i, &duration)| Step {
                    frame: i as i32 + 1,
                    duration: duration.clamp(100, 60000),
                })
                .collect(),
        );
    }
}

#[cfg(test)]
mod tests {
    use super::*;
    use serde_json::json;
    struct Fake(Value);
    impl Sources for Fake {
        fn index(&self) -> Option<Value> {
            Some(self.0.clone())
        }
        fn roots(&self) -> Vec<String> {
            vec!["root".into()]
        }
        fn directories(&self, _: &str) -> Vec<String> {
            vec![]
        }
        fn loose_catalog(&self, r: &str, c: &str) -> String {
            format!("{r}/{c}/catalog.png")
        }
        fn virtual_catalog(&self, c: &str) -> String {
            format!("asset:{c}/catalog.png")
        }
        fn exists(&self, _: &str) -> bool {
            false
        }
        fn packed_codes(&self) -> Vec<String> {
            vec![]
        }
        fn can_download(&self, _: &str) -> Option<bool> {
            Some(false)
        }
    }
    #[test]
    fn malformed_index_row_does_not_abort_catalog() {
        let f = Fake(
            json!({"items":[{"part":"hair","serial":"1","type":1},{"part":"hair","serial":1,"type":"x"},{"part":"hair","serial":2,"type":3,"sex":"x"},{"part":"clot","serial":3,"type":4,"sex":1},{"part":" ","serial":1,"type":5}]}),
        );
        let g = official(&f);
        assert_eq!(g.len(), 2);
        assert_eq!(g[0].sex, 0);
        assert!(g[0].unavailable);
        assert_eq!(g[1].id, 4);
    }
    #[test]
    fn no_variant_borrowing_unless_legacy_zero() {
        let garment = Garment {
            id: 1,
            serial: 1,
            sex: 2,
            part: "hair".into(),
            name: "a".into(),
            path: "x".into(),
            unavailable: false,
            unverified: false,
        };
        let all = [garment];
        let mut outfit = Outfit::default();
        outfit.slots[1] = 1;
        outfit.variants[1] = 1;
        assert!(resolve_equipped(&outfit, &all)[1].is_none());
        outfit.variants[1] = 0;
        assert_eq!(resolve_equipped(&outfit, &all)[1].unwrap().id, 1);
    }
}
