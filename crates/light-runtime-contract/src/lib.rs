//! Runtime settings plan, without loading CEF/Flash or mutating process environment.
use sha2::{Digest, Sha256};
use std::{
    collections::BTreeMap,
    io,
    path::{Path, PathBuf},
};
#[derive(Debug, Clone, PartialEq, Eq)]
pub struct InstanceNames {
    pub mutex: String,
    pub activation: String,
}
/// Accepts the Windows host's normalized full path, just as Program.InstanceSuffix does.
/// Use Unicode simple uppercase (do not expand ß or ligatures).
pub fn instance_names(full_path: &str) -> InstanceNames {
    let normalized: String = full_path
        .trim_end_matches('\\')
        .chars()
        .map(|c| {
            // .NET invariant case maps dotless i to itself and uses simple Greek titlecase.
            match c as u32 {
                0x0131 => return c,
                x @ (0x1f80..=0x1f87 | 0x1f90..=0x1f97 | 0x1fa0..=0x1fa7) => {
                    return char::from_u32(x + 8).unwrap();
                }
                0x1fb3 => return '\u{1fbc}',
                0x1fc3 => return '\u{1fcc}',
                0x1ff3 => return '\u{1ffc}',
                _ => {}
            }
            let mut caps = c.to_uppercase();
            let first = caps.next().unwrap_or(c);
            if caps.next().is_none() { first } else { c }
        })
        .collect();
    let suffix = format!("{:X}", Sha256::digest(normalized.as_bytes()));
    let suffix = &suffix[..20];
    InstanceNames {
        mutex: format!("Local\\YeGuo.Light.Desktop.Primary.{suffix}"),
        activation: format!("Local\\YeGuo.Light.Desktop.Activate.{suffix}"),
    }
}
#[derive(Clone, Debug, PartialEq, Eq)]
pub struct FlashPlan {
    pub flash: PathBuf,
    pub quiet_shell: Option<PathBuf>,
    pub cache: PathBuf,
    pub log_file: PathBuf,
    pub browser_subprocess: PathBuf,
    pub resources: PathBuf,
    pub locales: PathBuf,
    pub background_color: u32,
    pub remote_debugging_port: u16,
    pub command_line_args: BTreeMap<String, String>,
}
pub fn flash_plan(
    base: &Path,
    browser_cache: &Path,
    logs: &Path,
    subprocess: &Path,
    version: impl FnOnce(&Path) -> io::Result<String>,
) -> io::Result<FlashPlan> {
    let joined = |s: &str| s.split('/').fold(base.to_owned(), |p, c| p.join(c));
    let choose = |a: &str, b: &str| [joined(a), joined(b)].into_iter().find(|p| p.is_file());
    let flash = choose(
        "Assets/Plugins/pepflashplayer.dll",
        "Runtime/Flash/pepflashplayer.dll",
    )
    .ok_or(io::ErrorKind::NotFound)?;
    let quiet_shell = choose(
        "Assets/Helpers/Yeguo.EmptyExe.exe",
        "Runtime/Helpers/Yeguo.EmptyExe.exe",
    );
    let resource = joined("Assets/CefSharp");
    let (resources, locales) = if resource.is_dir() {
        (resource.clone(), resource.join("locales"))
    } else {
        (base.to_owned(), base.join("locales"))
    };
    let args = BTreeMap::from([
        ("enable-system-flash".into(), "0".into()),
        (
            "ppapi-flash-path".into(),
            flash.to_string_lossy().into_owned(),
        ),
        (
            "ppapi-flash-version".into(),
            version(&flash)?.replace(',', "."),
        ),
        ("autoplay-policy".into(), "no-user-gesture-required".into()),
    ]);
    Ok(FlashPlan {
        flash,
        quiet_shell,
        cache: browser_cache.to_owned(),
        log_file: logs.join("cef.log"),
        browser_subprocess: subprocess.to_owned(),
        resources,
        locales,
        background_color: 0xFF222230,
        remote_debugging_port: 9222,
        command_line_args: args,
    })
}
#[cfg(windows)]
pub mod windows;
