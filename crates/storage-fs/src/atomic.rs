use crate::core::{Location, Preferences};
use serde_json::{Map, Value};
use std::{
    fs::{self, OpenOptions},
    io::{self, Write},
    path::{Path, PathBuf},
    sync::Mutex,
    time::Duration,
};
use uuid::Uuid;

static CONFIG_GATE: Mutex<()> = Mutex::new(());
pub fn suffixed(path: &Path, suffix: &str) -> PathBuf {
    let mut p = path.as_os_str().to_owned();
    p.push(suffix);
    p.into()
}
fn temp(path: &Path, suffix: &str) -> PathBuf {
    suffixed(path, &format!(".{}.{suffix}", Uuid::new_v4().simple()))
}
#[cfg(windows)]
fn replace_backup(source: &Path, dest: &Path, backup: &Path) -> io::Result<()> {
    use std::os::windows::ffi::OsStrExt;
    #[link(name = "kernel32")]
    unsafe extern "system" {
        fn ReplaceFileW(
            dest: *const u16,
            src: *const u16,
            bak: *const u16,
            flags: u32,
            exclude: *mut std::ffi::c_void,
            reserved: *mut std::ffi::c_void,
        ) -> i32;
    }
    fn wide(p: &Path) -> Vec<u16> {
        p.as_os_str().encode_wide().chain(Some(0)).collect()
    }
    let (a, b, c) = (wide(dest), wide(source), wide(backup));
    // Windows path buffers are live, terminated, and flags correspond to ignoreMetadataErrors.
    let result = unsafe {
        ReplaceFileW(
            a.as_ptr(),
            b.as_ptr(),
            c.as_ptr(),
            2,
            std::ptr::null_mut(),
            std::ptr::null_mut(),
        )
    };
    if result == 0 {
        Err(io::Error::last_os_error())
    } else {
        Ok(())
    }
}
#[cfg(not(windows))]
fn replace_backup(source: &Path, dest: &Path, backup: &Path) -> io::Result<()> {
    // POSIX lacks Windows' one-call ReplaceFileW; distinct host contract.
    let staged = temp(backup, "tmp");
    let result = (|| {
        fs::copy(dest, &staged)?;
        fs::rename(&staged, backup)?;
        fs::rename(source, dest)
    })();
    let _ = fs::remove_file(staged);
    result
}
pub fn write(path: &Path, value: &str, backup: bool) -> io::Result<()> {
    let tmp = temp(path, "tmp");
    let result = (|| {
        let mut output = OpenOptions::new().write(true).create_new(true).open(&tmp)?;
        output.write_all(value.as_bytes())?;
        if backup {
            output.sync_all()?;
        } else {
            output.flush()?;
        }
        drop(output);
        if backup && path.exists() {
            replace_backup(&tmp, path, &suffixed(path, ".bak"))
        } else if backup {
            // Create-only semantics: a racing creator cannot lose a file.
            fs::hard_link(&tmp, path)?;
            fs::remove_file(&tmp)
        } else {
            fs::rename(&tmp, path)
        }
    })();
    let _ = fs::remove_file(tmp);
    result
}
pub fn write_protocol(path: &Path, value: &str) -> io::Result<()> {
    for attempt in 0..8 {
        match write(path, value, false) {
            Ok(()) => return Ok(()),
            Err(e) if attempt == 7 => return Err(e),
            Err(_) => std::thread::sleep(Duration::from_millis(20 * (attempt + 1))),
        }
    }
    unreachable!()
}
#[derive(Debug)]
pub enum ConfigError {
    Io(io::Error),
    Damaged,
}
impl From<io::Error> for ConfigError {
    fn from(e: io::Error) -> Self {
        Self::Io(e)
    }
}
impl std::fmt::Display for ConfigError {
    fn fmt(&self, f: &mut std::fmt::Formatter<'_>) -> std::fmt::Result {
        match self {
            Self::Io(e) => write!(f, "{e}"),
            Self::Damaged => write!(
                f,
                "Configuration is damaged and no valid backup is available."
            ),
        }
    }
}
impl std::error::Error for ConfigError {}
pub trait Config: Default + Sized {
    fn decode(value: Value) -> Option<Self>;
    fn encode(&self) -> Value;
}
fn object(value: Value) -> Option<Map<String, Value>> {
    if let Value::Object(m) = value {
        Some(m)
    } else {
        None
    }
}
fn key(m: &Map<String, Value>, name: &str) -> Option<Value> {
    m.iter()
        .find(|(k, _)| k.eq_ignore_ascii_case(name))
        .map(|(_, v)| v.clone())
}
fn string(m: &Map<String, Value>, name: &str) -> Option<Option<String>> {
    match key(m, name) {
        None | Some(Value::Null) => Some(None),
        Some(Value::String(s)) => Some(Some(s)),
        _ => None,
    }
}
fn flag(m: &Map<String, Value>, name: &str, default: bool) -> Option<bool> {
    match key(m, name) {
        None => Some(default),
        Some(Value::Bool(v)) => Some(v),
        _ => None,
    }
}
impl Config for Preferences {
    fn decode(value: Value) -> Option<Self> {
        let m = object(value)?;
        Some(Self {
            resource_root: string(&m, "ResourceRoot")?,
            resource_source: string(&m, "ResourceSource")?,
            runtime_root: string(&m, "RuntimeRoot")?,
            session_source: string(&m, "SessionSource")?,
            clear_official_archives: flag(&m, "ClearOfficialArchives", false)?,
            auto_clean: flag(&m, "AutoClean", true)?,
        })
    }
    fn encode(&self) -> Value {
        serde_json::json!({"ResourceRoot":self.resource_root,"ResourceSource":self.resource_source,"RuntimeRoot":self.runtime_root,"SessionSource":self.session_source,"ClearOfficialArchives":self.clear_official_archives,"AutoClean":self.auto_clean})
    }
}
impl Config for Location {
    fn decode(value: Value) -> Option<Self> {
        let m = object(value)?;
        Some(Self {
            active_root: string(&m, "ActiveRoot")?,
            pending_root: string(&m, "PendingRoot")?,
            message: string(&m, "Message")?,
        })
    }
    fn encode(&self) -> Value {
        serde_json::json!({"ActiveRoot":self.active_root,"PendingRoot":self.pending_root,"Message":self.message})
    }
}
fn serialize<T: Config>(value: &T, pretty: bool) -> String {
    if pretty {
        serde_json::to_string_pretty(&value.encode()).expect("JSON value serializable")
    } else {
        value.encode().to_string()
    }
}
// Decode map entries in their source order; case-insensitive duplicate keys
// match System.Text.Json's last-property-wins binding.
struct CaseMap;
impl<'de> serde_core::de::Visitor<'de> for CaseMap {
    type Value = Map<String, Value>;
    fn expecting(&self, f: &mut std::fmt::Formatter<'_>) -> std::fmt::Result {
        f.write_str("JSON object")
    }
    fn visit_map<A: serde_core::de::MapAccess<'de>>(
        self,
        mut map: A,
    ) -> Result<Self::Value, A::Error> {
        let mut out = Map::new();
        while let Some((key, value)) = map.next_entry::<String, Value>()? {
            out.insert(key.to_ascii_lowercase(), value);
        }
        Ok(out)
    }
}
fn decode_config<T: Config>(bytes: &[u8]) -> Option<T> {
    use serde_core::Deserializer;
    let mut deserializer = serde_json::Deserializer::from_slice(bytes);
    let object = deserializer.deserialize_map(CaseMap).ok()?;
    deserializer.end().ok()?;
    T::decode(Value::Object(object))
}
fn read<T: Config>(path: &Path) -> Result<Option<T>, ConfigError> {
    let bytes = match fs::read(path) {
        Ok(b) => b,
        Err(e) if e.kind() == io::ErrorKind::NotFound => return Ok(None),
        Err(e) => return Err(e.into()),
    };
    let bytes = bytes.strip_prefix(&[0xef, 0xbb, 0xbf]).unwrap_or(&bytes);
    decode_config::<T>(bytes)
        .map(Some)
        .ok_or(ConfigError::Damaged)
}
pub fn save<T: Config>(path: &Path, value: &T) -> Result<(), ConfigError> {
    let _guard = CONFIG_GATE.lock().unwrap_or_else(|e| e.into_inner());
    Ok(write(path, &serialize(value, true), true)?)
}
pub fn load<T: Config>(path: &Path, allow_default_on_corrupt: bool) -> Result<T, ConfigError> {
    let _guard = CONFIG_GATE.lock().unwrap_or_else(|e| e.into_inner());
    let mut corrupt = false;
    match read(path) {
        Ok(Some(v)) => return Ok(v),
        Ok(None) => {}
        Err(ConfigError::Damaged) => {
            corrupt = true;
            fs::copy(
                path,
                suffixed(path, &format!(".corrupt-{}", Uuid::new_v4().simple())),
            )?;
        }
        Err(e) => return Err(e),
    }
    match read(&suffixed(path, ".bak")) {
        Ok(Some(restored)) => {
            write(path, &serialize(&restored, false), false)?;
            return Ok(restored);
        }
        Ok(None) => {}
        Err(ConfigError::Damaged) => corrupt = true,
        Err(e) => return Err(e),
    }
    if corrupt && !allow_default_on_corrupt {
        return Err(ConfigError::Damaged);
    }
    let fallback = T::default();
    if corrupt {
        write(path, &serialize(&fallback, false), false)?;
    }
    Ok(fallback)
}
// Location pointer and legacy-migration preferences are read with
// JsonSerializer.Deserialize(File.ReadAllText(..)): BOM-aware and case sensitive.
fn decode_text(bytes: &[u8]) -> String {
    if let Some(b) = bytes.strip_prefix(&[0xff, 0xfe, 0, 0]) {
        return b
            .chunks(4)
            .map(|x| {
                <[u8; 4]>::try_from(x)
                    .ok()
                    .and_then(|a| char::from_u32(u32::from_le_bytes(a)))
                    .unwrap_or(char::REPLACEMENT_CHARACTER)
            })
            .collect();
    }
    if let Some(b) = bytes.strip_prefix(&[0, 0, 0xfe, 0xff]) {
        return b
            .chunks(4)
            .map(|x| {
                <[u8; 4]>::try_from(x)
                    .ok()
                    .and_then(|a| char::from_u32(u32::from_be_bytes(a)))
                    .unwrap_or(char::REPLACEMENT_CHARACTER)
            })
            .collect();
    }
    for (bom, little) in [([0xff, 0xfe], true), ([0xfe, 0xff], false)] {
        if let Some(b) = bytes.strip_prefix(&bom) {
            let units = b.chunks(2).map(|x| {
                <[u8; 2]>::try_from(x)
                    .ok()
                    .map(|a| {
                        if little {
                            u16::from_le_bytes(a)
                        } else {
                            u16::from_be_bytes(a)
                        }
                    })
                    .unwrap_or(0xfffd)
            });
            return char::decode_utf16(units)
                .map(|c| c.unwrap_or(char::REPLACEMENT_CHARACTER))
                .collect();
        }
    }
    String::from_utf8_lossy(bytes.strip_prefix(&[0xef, 0xbb, 0xbf]).unwrap_or(bytes)).into_owned()
}
fn decode_exact<T: Config>(bytes: &[u8], fields: &[&str]) -> Result<T, ConfigError> {
    let v: Value = serde_json::from_str(&decode_text(bytes)).map_err(|_| ConfigError::Damaged)?;
    let mut m = object(v).ok_or(ConfigError::Damaged)?;
    m.retain(|k, _| fields.contains(&k.as_str()));
    T::decode(Value::Object(m)).ok_or(ConfigError::Damaged)
}
pub fn read_location(path: &Path) -> Result<Location, ConfigError> {
    match fs::read(path) {
        Ok(b) => decode_exact(&b, &["ActiveRoot", "PendingRoot", "Message"]),
        Err(e) if e.kind() == io::ErrorKind::NotFound => Ok(Location::default()),
        Err(e) => Err(e.into()),
    }
}
pub fn read_legacy_preferences(path: &Path) -> Result<Preferences, ConfigError> {
    match fs::read(path) {
        Ok(b) => {
            // Historical null preference object used defaults, unlike corrupt JSON.
            if serde_json::from_str::<Value>(&decode_text(&b)).is_ok_and(|v| v.is_null()) {
                return Ok(Preferences::default());
            }
            decode_exact(
                &b,
                &[
                    "ResourceRoot",
                    "ResourceSource",
                    "RuntimeRoot",
                    "SessionSource",
                    "ClearOfficialArchives",
                    "AutoClean",
                ],
            )
        }
        Err(e) if e.kind() == io::ErrorKind::NotFound => Ok(Preferences::default()),
        Err(e) => Err(e.into()),
    }
}
pub fn write_location(path: &Path, value: &Location) -> Result<(), ConfigError> {
    Ok(write(path, &serialize(value, false), false)?)
}
