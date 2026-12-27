//! Pure player resource identity and import routing policy.
pub const PARTS: [&str; 10] = [
    "cset", "hair", "clot", "pant", "coat", "hats", "bear", "glas", "mask", "wing",
];
pub const MAX_ZIP: u64 = 128 * 1024 * 1024;
pub const MAX_FILE: u64 = 64 * 1024 * 1024;
pub const MAX_ENTRIES: usize = 2048;

pub fn infer_code(text: &str) -> Option<(String, String)> {
    let lower = text.to_ascii_lowercase();
    let bytes = lower.as_bytes();
    for (i, _) in lower.char_indices() {
        if bytes.len() < i + 2 || !matches!(bytes[i], b'm' | b'f' | b'u') || bytes[i + 1] != b'_' {
            continue;
        }
        for part in PARTS {
            let Some(after) = lower[i + 2..].strip_prefix(part) else {
                continue;
            };
            let n = after.bytes().take_while(|b| b.is_ascii_digit()).count();
            if n >= 3 {
                return Some((lower[i..i + 2 + part.len() + n].into(), part.into()));
            }
        }
    }
    None
}
pub fn valid_code(code: &str) -> bool {
    infer_code(code).is_some_and(|(c, _)| c.eq_ignore_ascii_case(code))
}
pub fn identity_code(part: &str, sex: i32, serial: i32) -> String {
    format!(
        "{}_{}{:03}",
        match sex {
            1 => "m",
            2 => "f",
            _ => "u",
        },
        part,
        serial
    )
}
#[derive(Clone, Debug, PartialEq, Eq)]
pub struct RegistryRecord {
    pub id: i32,
    pub part: String,
    pub sex: i32,
    pub serial: i32,
    pub logical: String,
}
impl RegistryRecord {
    pub fn code(&self) -> String {
        identity_code(&self.part, self.sex, self.serial)
    }
}
#[derive(Clone, Copy, Debug, Default, PartialEq, Eq)]
pub struct Registration {
    pub id: Option<i32>,
    pub sex: Option<i32>,
    pub serial: Option<i32>,
}
#[derive(Debug, PartialEq, Eq)]
pub enum IdentityError {
    Code,
    Part,
    PartialRegistration,
    Range,
    Mismatch,
    Conflict,
}
pub fn validate(
    code: &str,
    part: &str,
    r: Registration,
    records: &[RegistryRecord],
) -> Result<(), IdentityError> {
    if !valid_code(code) {
        return Err(IdentityError::Code);
    }
    if !infer_code(code).is_some_and(|(_, p)| p.eq_ignore_ascii_case(part)) {
        return Err(IdentityError::Part);
    }
    let (id, sex, serial) = match (r.id, r.sex, r.serial) {
        (None, None, None) => return Ok(()),
        (Some(t), Some(s), Some(n)) => (t, s, n),
        _ => return Err(IdentityError::PartialRegistration),
    };
    if id <= 0 || !(0..=2).contains(&sex) || serial <= 0 {
        return Err(IdentityError::Range);
    }
    if !identity_code(part, sex, serial).eq_ignore_ascii_case(code) {
        return Err(IdentityError::Mismatch);
    }
    if records
        .iter()
        .any(|item| (item.id == id) != item.code().eq_ignore_ascii_case(code))
    {
        return Err(IdentityError::Conflict);
    }
    Ok(())
}
pub fn bridge_name(name: &str) -> bool {
    name.len() == 32 && name.bytes().all(|b| b.is_ascii_hexdigit())
}
pub fn marker_pid(value: &str) -> Option<i32> {
    let s = value.trim();
    if s.is_empty() || !s.bytes().all(|b| b.is_ascii_digit()) {
        return None;
    }
    s.parse::<i32>().ok().filter(|n| *n > 0)
}
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub enum ImportType {
    Zip,
    Image,
    Manifest,
    Unsupported,
}
pub fn import_type(ext: &str) -> ImportType {
    match ext.to_ascii_lowercase().as_str() {
        "zip" => ImportType::Zip,
        "png" | "jpg" | "jpeg" => ImportType::Image,
        "json" => ImportType::Manifest,
        _ => ImportType::Unsupported,
    }
}
