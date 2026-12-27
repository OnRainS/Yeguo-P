use chrono::{DateTime, NaiveDateTime, Utc};
use serde_json::{Map, Value, json};
use std::{
    fs,
    io::{self, Read},
    path::{Path, PathBuf},
};
use uuid::Uuid;
use yeguo_appearance::Outfit;
use yeguo_text::TextComparison;
use yeguo_wardrobe as w;

#[derive(Debug)]
pub enum Error {
    Io(io::Error),
    Json(serde_json::Error),
    Invalid(&'static str),
}
impl From<io::Error> for Error {
    fn from(e: io::Error) -> Self {
        Self::Io(e)
    }
}
impl From<serde_json::Error> for Error {
    fn from(e: serde_json::Error) -> Self {
        Self::Json(e)
    }
}
pub type Result<T> = std::result::Result<T, Error>;
fn invalid<T>(msg: &'static str) -> Result<T> {
    Err(Error::Invalid(msg))
}
fn field<'a>(obj: &'a Map<String, Value>, name: &str) -> Option<&'a Value> {
    obj.iter()
        .find(|(k, _)| k.eq_ignore_ascii_case(name))
        .map(|(_, v)| v)
}
fn text(obj: &Map<String, Value>, name: &str, default: &str) -> Result<String> {
    match field(obj, name) {
        None => Ok(default.to_owned()),
        Some(Value::Null) => Ok(String::new()),
        Some(Value::String(s)) => Ok(s.clone()),
        _ => invalid("invalid text field"),
    }
}
fn integer(obj: &Map<String, Value>, name: &str, default: i32) -> Result<i32> {
    match field(obj, name) {
        None => Ok(default),
        Some(v) => v
            .as_i64()
            .and_then(|n| i32::try_from(n).ok())
            .ok_or(Error::Invalid("invalid integer")),
    }
}
fn array(obj: &Map<String, Value>, name: &str) -> Result<Option<Vec<i32>>> {
    match field(obj, name) {
        None => Ok(Some(vec![0; 10])),
        Some(Value::Null) => Ok(None),
        Some(Value::Array(items)) => items
            .iter()
            .map(|v| {
                v.as_i64()
                    .and_then(|n| i32::try_from(n).ok())
                    .ok_or(Error::Invalid("invalid array item"))
            })
            .collect::<Result<Vec<_>>>()
            .map(Some),
        _ => invalid("invalid array"),
    }
}
fn date(value: &str) -> Result<i64> {
    let d = DateTime::parse_from_rfc3339(value)
        .map(|d| d.with_timezone(&Utc))
        .or_else(|_| {
            NaiveDateTime::parse_from_str(value, "%Y-%m-%dT%H:%M:%S%.f").map(|d| d.and_utc())
        })
        .map_err(|_| Error::Invalid("invalid date"))?;
    Ok(d.timestamp() * 10_000_000 + i64::from(d.timestamp_subsec_nanos() / 100))
}
struct Raw {
    id: String,
    name: String,
    slots: Option<Vec<i32>>,
    variants: Option<Vec<i32>>,
    sex: i32,
    face: i32,
    saved: String,
    ticks: i64,
}
impl Raw {
    fn decode(value: &Value) -> Result<Self> {
        let obj = value
            .as_object()
            .ok_or(Error::Invalid("invalid wardrobe entry"))?;
        let saved = text(obj, "SavedAtUtc", "0001-01-01T00:00:00")?;
        Ok(Self {
            id: text(obj, "Id", "")?,
            name: text(obj, "Name", "")?,
            slots: array(obj, "Slots")?,
            variants: array(obj, "CostumeSexes")?,
            sex: integer(obj, "Sex", 2)?,
            face: integer(obj, "FaceType", 1)?,
            ticks: date(&saved)?,
            saved,
        })
    }
    fn outfit(&self) -> Option<Outfit> {
        let state = Outfit {
            slots: self.slots.as_deref().unwrap_or(&[0; 10]).try_into().ok()?,
            variants: self
                .variants
                .as_deref()
                .unwrap_or(&[0; 10])
                .try_into()
                .ok()?,
            sex: self.sex,
            face: self.face,
        };
        state.valid().then_some(state)
    }
    fn entry(self) -> Option<w::Entry> {
        Uuid::parse_str(&self.id).ok()?;
        if self.name.trim().is_empty() {
            return None;
        }
        Some(w::Entry {
            id: self.id.clone(),
            name: self.name.clone(),
            outfit: self.outfit()?,
            saved_at_utc: self.saved,
            order_ticks: self.ticks,
            slots_null: self.slots.is_none(),
            variants_null: self.variants.is_none(),
        })
    }
}
fn encode(entry: &w::Entry) -> Value {
    json!({"Id":entry.id,"Name":entry.name,"Slots":if entry.slots_null {Value::Null} else {json!(entry.outfit.slots)},"CostumeSexes":if entry.variants_null {Value::Null} else {json!(entry.outfit.variants)},
        "Sex":entry.outfit.sex,"FaceType":entry.outfit.face,"SavedAtUtc":entry.saved_at_utc})
}
fn read_value(path: &Path) -> Result<Value> {
    let data = fs::read_to_string(path)?;
    Ok(serde_json::from_str(data.trim_start_matches('\u{feff}'))?)
}
fn suffix(path: &Path, ext: &str) -> PathBuf {
    let mut name = path.as_os_str().to_os_string();
    name.push(ext);
    PathBuf::from(name)
}
fn replace(path: &Path, bytes: &[u8]) -> Result<()> {
    let temp = suffix(path, ".new");
    fs::write(&temp, bytes)?;
    if path.exists() {
        fs::copy(path, suffix(path, ".bak"))?;
    }
    fs::rename(temp, path)?;
    Ok(())
}

pub struct JsonRepository {
    folder: PathBuf,
}
impl JsonRepository {
    pub fn new(folder: PathBuf) -> Self {
        Self { folder }
    }
    fn path(&self, id: &str, ext: &str) -> Result<PathBuf> {
        let id = Uuid::parse_str(id).map_err(|_| Error::Invalid("invalid wardrobe id"))?;
        Ok(self.folder.join(format!("{}.{ext}", id.simple())))
    }
    pub fn thumbnail_path(&self, entry: &w::Entry) -> Result<PathBuf> {
        self.path(&entry.id, "png")
    }
}
impl w::Repository for JsonRepository {
    type Error = Error;
    fn list(&self) -> Result<Vec<w::Entry>> {
        fs::create_dir_all(&self.folder)?;
        let mut entries = vec![];
        for item in fs::read_dir(&self.folder)? {
            let path = item?.path();
            if !path
                .extension()
                .is_some_and(|e| e.eq_ignore_ascii_case("json"))
            {
                continue;
            }
            if let Ok(raw) = read_value(&path).and_then(|v| Raw::decode(&v))
                && let Some(entry) = raw.entry()
            {
                entries.push(entry);
            }
        }
        Ok(entries)
    }
    fn get(&self, id: &str) -> Result<w::Entry> {
        Raw::decode(&read_value(&self.path(id, "json")?)?)?
            .entry()
            .ok_or(Error::Invalid("invalid entry"))
    }
    fn metadata(&self, existing: Option<&str>) -> Result<w::Metadata> {
        let id = match existing {
            Some(id) => Uuid::parse_str(id).map_err(|_| Error::Invalid("invalid id"))?,
            None => Uuid::new_v4(),
        };
        let now = Utc::now();
        Ok(w::Metadata {
            id: id.simple().to_string(),
            saved_at_utc: now.to_rfc3339_opts(chrono::SecondsFormat::Micros, true),
            order_ticks: now.timestamp() * 10_000_000
                + i64::from(now.timestamp_subsec_nanos() / 100),
        })
    }
    fn put(&self, entry: &w::Entry) -> Result<()> {
        fs::create_dir_all(&self.folder)?;
        replace(
            &self.path(&entry.id, "json")?,
            &serde_json::to_vec_pretty(&encode(entry))?,
        )
    }
    fn put_thumbnail(&self, id: &str, png: &[u8]) -> Result<()> {
        if !self.path(id, "json")?.is_file() {
            return invalid("missing wardrobe entry");
        }
        replace(&self.path(id, "png")?, png)
    }
    fn remove(&self, id: &str) -> Result<()> {
        for ext in ["json", "png"] {
            let path = self.path(id, ext)?;
            for file in [path.clone(), suffix(&path, ".bak"), suffix(&path, ".new")] {
                match fs::remove_file(file) {
                    Ok(()) => {}
                    Err(e) if e.kind() == io::ErrorKind::NotFound => {}
                    Err(e) => return Err(e.into()),
                }
            }
        }
        Ok(())
    }
}
pub fn export(
    service: &w::Service<'_, JsonRepository, impl TextComparison>,
) -> std::result::Result<Vec<u8>, w::Error<Error>> {
    let outfits: Vec<_> = service.list()?.iter().map(encode).collect();
    serde_json::to_vec_pretty(&json!({"Format":w::FORMAT,"Version":w::VERSION,"ExportedAtUtc":Utc::now().to_rfc3339_opts(chrono::SecondsFormat::Micros,true),"Outfits":outfits}))
        .map_err(|e|w::Error::Backend(Error::Json(e)))
}
fn decode_batch(input: impl Read) -> Result<Vec<Option<w::ImportCandidate>>> {
    let mut bytes = vec![];
    input
        .take((w::MAX_BATCH_BYTES + 1) as u64)
        .read_to_end(&mut bytes)?;
    if bytes.len() > w::MAX_BATCH_BYTES {
        return invalid("batch too large");
    }
    let value: Value = serde_json::from_slice(&bytes)?;
    let obj = value.as_object().ok_or(Error::Invalid("invalid batch"))?;
    if text(obj, "Format", w::FORMAT)? != w::FORMAT
        || integer(obj, "Version", w::VERSION)? != w::VERSION
    {
        return invalid("unsupported format");
    }
    let empty = vec![];
    let outfits = match field(obj, "Outfits") {
        None => &empty,
        Some(Value::Array(v)) => v,
        _ => return invalid("invalid outfits"),
    };
    if outfits.len() > w::MAX_OUTFITS {
        return invalid("too many outfits");
    }
    // Original System.Text.Json deserializes the complete document before any save.
    outfits
        .iter()
        .map(|v| {
            if v.is_null() {
                Ok(None)
            } else {
                Raw::decode(v).map(|raw| {
                    Some(w::ImportCandidate {
                        name: raw.name.clone(),
                        outfit: raw.outfit(),
                    })
                })
            }
        })
        .collect()
}
pub fn import(
    service: &w::Service<'_, JsonRepository, impl TextComparison>,
    input: impl Read,
) -> std::result::Result<w::ImportResult, w::Error<Error>> {
    service.import_candidates(decode_batch(input).map_err(w::Error::Backend)?)
}
