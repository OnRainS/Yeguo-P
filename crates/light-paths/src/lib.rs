use std::{
    fs, io,
    path::{Path, PathBuf},
    sync::atomic::{AtomicU64, Ordering},
};
#[derive(Clone, Debug, PartialEq, Eq)]
pub struct LightDirectories {
    pub data: PathBuf,
    pub personal: PathBuf,
    pub cache: PathBuf,
    pub browser: PathBuf,
    pub logs: PathBuf,
    pub runtime_temp: PathBuf,
}
impl LightDirectories {
    pub fn from_data(data: PathBuf) -> Self {
        let personal = data.join("Light");
        let cache = data.join("Cache").join("Light");
        let browser = cache.join("CefCache");
        let logs = data.join("Logs").join("Light");
        let runtime_temp = cache.join("Runtime");
        Self {
            data,
            personal,
            cache,
            browser,
            logs,
            runtime_temp,
        }
    }
    // Child processes receive both keys. Host must configure temporary environment
    // before starting libraries that observe it; do not mutate global environment concurrently.
    pub fn runtime_environment(&self) -> [(&str, &Path); 2] {
        [("TEMP", &self.runtime_temp), ("TMP", &self.runtime_temp)]
    }
}
fn name_is(p: &Path, n: &str) -> bool {
    p.file_name()
        .and_then(|x| x.to_str())
        .is_some_and(|x| x.eq_ignore_ascii_case(n))
}
fn decode_text(bytes: &[u8]) -> String {
    for (bom, big, width) in [
        (&[0xffu8, 0xfe, 0, 0][..], false, 4),
        (&[0, 0, 0xfe, 0xff][..], true, 4),
        (&[0xff, 0xfe][..], false, 2),
        (&[0xfe, 0xff][..], true, 2),
    ] {
        if let Some(data) = bytes.strip_prefix(bom) {
            if width == 4 {
                let (chunks, tail) = data.as_chunks::<4>();
                let mut s = chunks
                    .iter()
                    .map(|&b| {
                        char::from_u32(if big {
                            u32::from_be_bytes(b)
                        } else {
                            u32::from_le_bytes(b)
                        })
                        .unwrap_or(char::REPLACEMENT_CHARACTER)
                    })
                    .collect::<String>();
                if !tail.is_empty() {
                    s.push(char::REPLACEMENT_CHARACTER)
                }
                return s;
            }
            let (chunks, tail) = data.as_chunks::<2>();
            let mut units = chunks
                .iter()
                .map(|&b| {
                    if big {
                        u16::from_be_bytes(b)
                    } else {
                        u16::from_le_bytes(b)
                    }
                })
                .collect::<Vec<_>>();
            if !tail.is_empty() {
                units.push(0xfffd)
            }
            return String::from_utf16_lossy(&units);
        }
    }
    String::from_utf8_lossy(bytes.strip_prefix(&[0xef, 0xbb, 0xbf]).unwrap_or(bytes)).into_owned()
}
pub fn resolve_data_root(content: &Path) -> io::Result<PathBuf> {
    let mut p = std::path::absolute(content)?;
    if name_is(&p, "YeGuoLight")
        && p.parent().is_some_and(|q| name_is(q, "Components"))
        && let Some(q) = p.parent().and_then(Path::parent)
    {
        p = q.to_owned();
    }
    if name_is(&p, "current")
        && let Some(parent) = p.parent()
        && parent.join("Update.exe").is_file()
        && p.join("sq.version").is_file()
    {
        p = parent.to_owned();
        if name_is(&p, "App")
            && let Some(q) = p.parent()
            && q.join(".yeguo-install").is_file()
        {
            p = q.to_owned();
        }
    }
    let pointer = p.join("UserData.location.json");
    if pointer.is_file() {
        let bytes = fs::read(&pointer)?;
        let json: serde_json::Value =
            serde_json::from_str(&decode_text(&bytes)).map_err(io::Error::other)?;
        let object = json.as_object().ok_or_else(|| {
            io::Error::new(
                io::ErrorKind::InvalidData,
                "UserData pointer must be an object",
            )
        })?;
        let active = match object.get("ActiveRoot") {
            None | Some(serde_json::Value::Null) => String::new(),
            Some(serde_json::Value::String(s)) => s.clone(),
            Some(serde_json::Value::Number(n)) => n.to_string(),
            Some(serde_json::Value::Bool(b)) => {
                if *b {
                    "True".into()
                } else {
                    "False".into()
                }
            }
            _ => {
                return Err(io::Error::new(
                    io::ErrorKind::InvalidData,
                    "Invalid ActiveRoot",
                ));
            }
        };
        if !active.trim().is_empty() {
            let active = PathBuf::from(active);
            // .NET IsPathRooted includes drive-relative paths; an absolute active pointer
            // is required by the production data-location contract. No relative fallback.
            if !active.is_absolute() || !active.is_dir() {
                return Err(io::Error::new(
                    io::ErrorKind::NotFound,
                    "UserData directory unavailable",
                ));
            }
            return Ok(active);
        }
    }
    Ok(p.join("UserData"))
}
pub fn component_directory(base: &Path) -> PathBuf {
    let component = base.join("Components").join("YeGuoLight");
    if component.is_dir() {
        component
    } else {
        base.to_owned()
    }
}
static STAGE: AtomicU64 = AtomicU64::new(0);
fn reparse(metadata: &fs::Metadata) -> bool {
    #[cfg(windows)]
    {
        use std::os::windows::fs::MetadataExt;
        metadata.file_attributes() & 0x400 != 0
    }
    #[cfg(not(windows))]
    {
        metadata.file_type().is_symlink()
    }
}
#[cfg(windows)]
fn move_no_replace(source: &Path, target: &Path) -> io::Result<()> {
    use std::os::windows::ffi::OsStrExt;
    #[link(name = "kernel32")]
    unsafe extern "system" {
        fn MoveFileW(old: *const u16, new: *const u16) -> i32;
    }
    let src = source
        .as_os_str()
        .encode_wide()
        .chain(Some(0))
        .collect::<Vec<_>>();
    let dst = target
        .as_os_str()
        .encode_wide()
        .chain(Some(0))
        .collect::<Vec<_>>();
    // Both strings are UTF-16 NUL-terminated and alive across the non-retaining Win32 call.
    if unsafe { MoveFileW(src.as_ptr(), dst.as_ptr()) } == 0 {
        Err(io::Error::last_os_error())
    } else {
        Ok(())
    }
}
#[cfg(not(windows))]
fn move_no_replace(source: &Path, target: &Path) -> io::Result<()> {
    fs::hard_link(source, target)?;
    fs::remove_file(source)
}
fn copy_one(source: &Path, target: &Path) -> io::Result<()> {
    use std::io::Write;
    let suffix = STAGE.fetch_add(1, Ordering::Relaxed);
    let stage = target.with_file_name(format!(
        "{}.{}.{}.tmp",
        target.file_name().unwrap_or_default().to_string_lossy(),
        std::process::id(),
        suffix
    ));
    let mut owned = false;
    let result = (|| {
        let mut input = fs::File::open(source)?;
        let mut output = fs::OpenOptions::new()
            .create_new(true)
            .write(true)
            .open(&stage)?;
        owned = true;
        io::copy(&mut input, &mut output)?;
        output.flush()?;
        drop(output);
        move_no_replace(&stage, target)
    })();
    if result.is_err() && owned {
        let _ = fs::remove_file(&stage);
    }
    result
}
pub fn import_personal(from: &Path, to: &Path, extension: &str) -> io::Result<usize> {
    if !from.is_dir() {
        return Ok(0);
    }
    fs::create_dir_all(to)?;
    let mut copied = 0;
    for entry in fs::read_dir(from)? {
        let entry = entry?;
        let path = entry.path();
        let metadata = fs::symlink_metadata(&path)?;
        if !metadata.is_file()
            || reparse(&metadata)
            || !path
                .extension()
                .and_then(|x| x.to_str())
                .is_some_and(|x| x.eq_ignore_ascii_case(extension))
        {
            continue;
        }
        let target = to.join(entry.file_name());
        if target.exists() {
            continue;
        }
        copy_one(&path, &target)?;
        copied += 1;
    }
    Ok(copied)
}
pub fn initialize(data: &Path, legacy_local: &Path) -> io::Result<LightDirectories> {
    let dirs = LightDirectories::from_data(data.to_owned());
    for p in [
        &dirs.logs,
        &dirs.runtime_temp,
        &dirs.browser,
        &dirs.personal,
    ] {
        fs::create_dir_all(p)?;
    }
    let marker = dirs.personal.join(".imported-v1");
    if marker.is_file() {
        return Ok(dirs);
    }
    let characters = legacy_local.join("YeGuo Light").join("characters");
    if characters.is_dir() {
        for entry in fs::read_dir(characters)? {
            let entry = entry?;
            if !entry.file_type()?.is_dir() {
                continue;
            }
            let n = entry.file_name();
            if !n
                .to_str()
                .and_then(|x| x.trim().parse::<i64>().ok())
                .is_some_and(|i| i > 0)
            {
                continue;
            }
            import_personal(
                &entry.path().join("dress"),
                &dirs.personal.join("characters").join(&n).join("dress"),
                "txt",
            )?;
        }
    }
    import_personal(
        &legacy_local.join("YeGuo").join("RoomBlueprints"),
        &dirs.personal.join("RoomBlueprints"),
        "ygr",
    )?;
    fs::write(marker, b"1")?;
    Ok(dirs)
}
#[derive(Debug, PartialEq, Eq)]
pub enum LaunchMode<'a> {
    CefSubprocess,
    Interactive {
        channel: Option<&'a str>,
        embedded: bool,
    },
}
fn starts_ci(a: &str, b: &str) -> bool {
    a.get(..b.len()).is_some_and(|v| v.eq_ignore_ascii_case(b))
}
pub fn launch_mode<'a>(args: &[&'a str]) -> LaunchMode<'a> {
    if args.iter().any(|v| starts_ci(v, "--type=")) {
        return LaunchMode::CefSubprocess;
    }
    LaunchMode::Interactive {
        channel: args
            .iter()
            .find(|v| starts_ci(v, "--channel="))
            .map(|s| &s["--channel=".len()..]),
        embedded: args.iter().any(|v| v.eq_ignore_ascii_case("--embedded")),
    }
}
pub fn subprocess_helper(base: &Path) -> Option<PathBuf> {
    let helper = base
        .join("Assets")
        .join("Helpers")
        .join("Yeguo.EmptyExe.exe");
    if helper.is_file() {
        Some(helper)
    } else {
        let helper = base
            .join("Runtime")
            .join("Helpers")
            .join("Yeguo.EmptyExe.exe");
        helper.is_file().then_some(helper)
    }
}
#[cfg(test)]
mod tests {
    use super::*;
    #[test]
    fn dispatch_child_before_ui() {
        assert_eq!(
            launch_mode(&["--channel=qq", "--TYPE=renderer", "--embedded"]),
            LaunchMode::CefSubprocess
        );
        assert_eq!(
            launch_mode(&["--CHANNEL=4399", "--channel=qq", "--EMBEDDED"]),
            LaunchMode::Interactive {
                channel: Some("4399"),
                embedded: true
            }
        );
    }
}
