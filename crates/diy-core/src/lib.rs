use std::collections::{HashMap, HashSet};
pub mod related;
pub const FIRST_SERIAL: i32 = 800_000;
pub const FIRST_ID: i32 = 1_800_000_000;
pub const PARTS: [&str; 10] = [
    "cset", "hair", "clot", "pant", "coat", "hats", "bear", "glas", "mask", "wing",
];
pub const WORKSHOP_LIMIT: &str = "十槽 Dress 只接收数字。这里的 LocalDressSlot 仅用于本地模拟；Flash/H5 要展示它还需完成自制资源加载及 URL/类名映射，不会提交给官方服务器。";
#[derive(Debug, Clone, PartialEq, Eq, Default)]
pub struct RenderSettings {
    pub cover_head: bool,
    pub display_template: bool,
    pub use_mask: bool,
    pub motion_name: Option<String>,
}
#[derive(Debug, Clone, PartialEq, Eq)]
pub struct Garment {
    pub id: i32,
    pub serial: i32,
    pub sex: i32,
    pub part: String,
    pub name: String,
    pub yg_code: String,
    pub render: RenderSettings,
    pub animation_durations: Option<Vec<i32>>,
    pub auto_generated_action_poses: bool,
}
impl Default for Garment {
    fn default() -> Self {
        Self {
            id: 0,
            serial: 0,
            sex: 0,
            part: String::new(),
            name: String::new(),
            yg_code: String::new(),
            render: RenderSettings {
                display_template: true,
                ..Default::default()
            },
            animation_durations: None,
            auto_generated_action_poses: false,
        }
    }
}
#[derive(Debug, Clone, PartialEq, Eq)]
pub struct CostumeKey {
    pub id: i32,
    pub serial: i32,
    pub part: String,
    pub sex: i32,
}
pub fn part_slot(part: &str) -> Option<usize> {
    PARTS.iter().position(|p| *p == part)
}
pub fn runtime_code(sex: i32, part: &str, serial: i32) -> String {
    let prefix = match sex {
        1 => "m",
        2 => "f",
        _ => "u",
    };
    if serial < 0 {
        format!("{prefix}_{part}-{:03}", -(serial as i64))
    } else {
        format!("{prefix}_{part}{serial:03}")
    }
}
pub fn code(item: &Garment) -> String {
    runtime_code(item.sex, &item.part, item.serial)
}
pub fn valid_yg_code(code: &str, part: &str) -> bool {
    code.strip_prefix(&format!("yg_{part}_")).is_some_and(|s| {
        s.len() == 32
            && s.bytes()
                .all(|b| b.is_ascii_digit() || matches!(b, b'a'..=b'f'))
    })
}
pub fn public_code(item: &Garment) -> String {
    if valid_yg_code(&item.yg_code, &item.part) {
        item.yg_code.clone()
    } else if item.serial < 0 {
        format!("yg_legacy_{}_-{:06}", item.part, -(item.serial as i64))
    } else {
        format!("yg_legacy_{}_{:06}", item.part, item.serial)
    }
}
pub fn valid_item(item: &Garment) -> bool {
    item.id >= FIRST_ID
        && item.serial >= FIRST_SERIAL
        && (0..=2).contains(&item.sex)
        && part_slot(&item.part).is_some()
        && !item.name.trim().is_empty()
}
pub fn filter_items(items: impl IntoIterator<Item = Garment>) -> Vec<Garment> {
    let mut ids = HashSet::new();
    items
        .into_iter()
        .filter(|x| valid_item(x) && ids.insert(x.id))
        .collect()
}
#[derive(Debug, Clone, PartialEq, Eq)]
pub enum ImportError {
    Name,
    Part,
    Sex,
    Format,
    ImageSize,
    ImageUnsupported,
    IdExhausted,
    SerialExhausted,
    DuplicateCode,
    GeneratedCodeInvalid,
}
pub struct ImportRequest<'a> {
    pub name: &'a str,
    pub part: &'a str,
    pub sex: i32,
    pub extension: &'a str,
    pub image_bytes: u64,
    pub image_supported: bool,
    pub source_yg_code: Option<&'a str>,
    pub generated_hex: &'a str,
    pub render: Option<RenderSettings>,
    pub auto_generated_action_poses: bool,
}
pub fn allocate(
    req: ImportRequest<'_>,
    items: &[Garment],
    official: &[CostumeKey],
    mut exists: impl FnMut(&str) -> bool,
) -> Result<Garment, ImportError> {
    let name = req.name.trim();
    if name.is_empty() || name.encode_utf16().count() > 60 {
        return Err(ImportError::Name);
    }
    if part_slot(req.part).is_none() {
        return Err(ImportError::Part);
    }
    if !(0..=2).contains(&req.sex) {
        return Err(ImportError::Sex);
    }
    if !req.extension.eq_ignore_ascii_case(".png") {
        return Err(ImportError::Format);
    }
    if req.image_bytes > 16 * 1024 * 1024 {
        return Err(ImportError::ImageSize);
    }
    if !req.image_supported {
        return Err(ImportError::ImageUnsupported);
    }
    let mut serial = FIRST_SERIAL;
    while items
        .iter()
        .any(|x| x.part == req.part && x.serial == serial)
        || official
            .iter()
            .any(|x| x.part == req.part && x.serial == serial)
        || (0..=2).any(|sex| exists(&runtime_code(sex, req.part, serial)))
    {
        serial = serial.checked_add(1).ok_or(ImportError::SerialExhausted)?;
    }
    let mut id = FIRST_ID;
    while items.iter().any(|x| x.id == id) || official.iter().any(|x| x.id == id) {
        id = id.checked_add(1).ok_or(ImportError::IdExhausted)?;
    }
    let desired = req
        .source_yg_code
        .filter(|x| valid_yg_code(x, req.part))
        .map(str::to_owned)
        .unwrap_or_else(|| format!("yg_{}_{}", req.part, req.generated_hex));
    if !valid_yg_code(&desired, req.part) {
        return Err(ImportError::GeneratedCodeInvalid);
    }
    if items.iter().any(|x| public_code(x) == desired) {
        return Err(ImportError::DuplicateCode);
    }
    Ok(Garment {
        id,
        serial,
        sex: req.sex,
        part: req.part.into(),
        name: name.into(),
        yg_code: desired,
        render: req.render.unwrap_or(RenderSettings {
            display_template: true,
            ..Default::default()
        }),
        animation_durations: None,
        auto_generated_action_poses: req.auto_generated_action_poses,
    })
}
pub fn placeholder_name(name: &str) -> bool {
    name.get(..2)
        .is_some_and(|p| ["m_", "f_", "u_"].iter().any(|x| p.eq_ignore_ascii_case(x)))
}
pub fn fill_names(
    items: &mut [Garment],
    mut package_code: impl FnMut(&Garment) -> Option<String>,
    mut official_name: impl FnMut(&str) -> Option<String>,
) -> usize {
    let mut changed = 0;
    for item in items {
        if placeholder_name(&item.name)
            && let Some(actual) = package_code(item)
            && item.name.eq_ignore_ascii_case(&actual)
            && let Some(name) = official_name(&actual)
            && !name.trim().is_empty()
        {
            item.name = name;
            changed += 1;
        }
    }
    changed
}
#[derive(Debug, Clone, PartialEq, Eq)]
pub struct NameRow {
    pub name: String,
    pub logical: String,
    pub serial: Option<i32>,
    pub sex: Option<i32>,
    pub part: Option<String>,
}
pub fn is_costume_code(code: &str) -> bool {
    if code.encode_utf16().count() < 7 {
        return false;
    }
    let Some((prefix, stem)) = code.split_once('_') else {
        return false;
    };
    if !matches!(prefix.to_ascii_lowercase().as_str(), "m" | "f" | "u") {
        return false;
    }
    let stem = stem.to_ascii_lowercase();
    PARTS.iter().any(|part| {
        stem.strip_prefix(part).is_some_and(|rest| {
            !rest.is_empty()
                && rest
                    .chars()
                    .all(|c| c.is_ascii_digit() || is_decimal_digit(c))
        })
    })
}
// Unicode Nd ranges used by .NET Char.IsDigit; non-BMP digits represented by surrogate halves in C# are rejected.
fn is_decimal_digit(c: char) -> bool {
    let n = c as u32;
    [
        0x0660, 0x06f0, 0x07c0, 0x0966, 0x09e6, 0x0a66, 0x0ae6, 0x0b66, 0x0be6, 0x0c66, 0x0ce6,
        0x0d66, 0x0de6, 0x0e50, 0x0ed0, 0x0f20, 0x1040, 0x1090, 0x17e0, 0x1810, 0x1946, 0x19d0,
        0x1a80, 0x1a90, 0x1b50, 0x1bb0, 0x1c40, 0x1c50, 0xa620, 0xa8d0, 0xa900, 0xa9d0, 0xa9f0,
        0xaa50, 0xabf0, 0xff10,
    ]
    .into_iter()
    .any(|start| (start..=start + 9).contains(&n))
}
fn logical_key(logical: &str) -> String {
    let stem = logical.rsplit(['/', '\\']).next().unwrap_or("");
    stem.rsplit_once('.').map_or(stem, |(s, _)| s).to_owned()
}
pub fn resolve_names(rows: impl IntoIterator<Item = NameRow>) -> HashMap<String, String> {
    let mut options: HashMap<String, HashSet<String>> = HashMap::new();
    for row in rows {
        let mut key = logical_key(&row.logical);
        if !is_costume_code(&key)
            && row.logical.trim().is_empty()
            && let (Some(part), Some(serial), Some(sex)) = (row.part, row.serial, row.sex)
            && serial > 0
            && (0..=2).contains(&sex)
        {
            key = runtime_code(sex, &part, serial);
        }
        if !is_costume_code(&key) {
            continue;
        }
        let name = row.name.trim();
        if name.is_empty() || name.encode_utf16().count() > 60 {
            continue;
        }
        options
            .entry(key.to_ascii_lowercase())
            .or_default()
            .insert(name.to_owned());
    }
    options
        .into_iter()
        .filter_map(|(key, names)| {
            let normal = names
                .iter()
                .filter(|n| !n.ends_with("(租)") && !n.ends_with("（租）"))
                .collect::<Vec<_>>();
            let selected = if normal.len() == 1 {
                Some(normal[0].clone())
            } else if normal.is_empty() && names.len() == 1 {
                names.into_iter().next()
            } else {
                None
            };
            selected.map(|name| (key, name))
        })
        .collect()
}
#[derive(Debug, Clone, PartialEq, Eq)]
pub struct WorkshopAsset {
    pub yg_code: String,
    pub part: String,
    pub sex: i32,
    pub name: String,
    pub local_dress_slot: i32,
    pub runtime_code: String,
    pub relative_asset_path: String,
    pub sha256: String,
}
pub fn workshop_assets<E>(
    items: &[Garment],
    mut digest: impl FnMut(&str, &str) -> Result<Option<String>, E>,
) -> Result<Vec<WorkshopAsset>, E> {
    let mut result = vec![];
    for item in items {
        let code = code(item);
        for name in ["source.png", "asset.zip", "catalog.png"] {
            if let Some(hash) = digest(&code, name)? {
                result.push(WorkshopAsset {
                    yg_code: public_code(item),
                    part: item.part.clone(),
                    sex: item.sex,
                    name: item.name.clone(),
                    local_dress_slot: item.serial,
                    runtime_code: code.clone(),
                    relative_asset_path: format!("{code}/{name}"),
                    sha256: hash,
                });
                break;
            }
        }
    }
    Ok(result)
}
pub fn find_asset<'a>(assets: &'a [WorkshopAsset], public_code: &str) -> Option<&'a WorkshopAsset> {
    if !public_code.starts_with("yg_") {
        return None;
    }
    assets.iter().find(|a| a.yg_code == public_code)
}
