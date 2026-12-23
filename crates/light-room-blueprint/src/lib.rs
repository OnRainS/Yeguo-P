//! Headless room-blueprint export boundary. The payload originates only in a host-supplied source.
use std::{
    fs::{self, OpenOptions},
    io::{self, Write},
    path::{Path, PathBuf},
};

#[derive(Clone, Debug, PartialEq, Eq)]
pub struct RoomBlueprint {
    pub room_type: i32,
    pub furniture_count: i32,
    pub code: Option<String>,
    pub status: String,
}
pub trait RoomBlueprintSource {
    fn get_room_blueprint(&self) -> RoomBlueprint;
}
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub enum ExportError {
    InvalidName,
    NoBlueprint,
    Exists,
    Io,
}
pub fn file_label(name: &str) -> Result<&str, ExportError> {
    let label = name.trim().trim_end_matches('.');
    if label.is_empty()
        || label
            .chars()
            .any(|c| c <= '\u{1f}' || "<>:\"/\\|?*".contains(c))
    {
        return Err(ExportError::InvalidName);
    }
    let first = label
        .split('.')
        .next()
        .unwrap_or_default()
        .trim_end()
        .to_ascii_uppercase();
    if matches!(
        first.as_str(),
        "CON" | "PRN" | "AUX" | "NUL" | "CONIN$" | "CONOUT$"
    ) || (first.starts_with("COM") || first.starts_with("LPT"))
        && matches!(
            &first[3..],
            "1" | "2" | "3" | "4" | "5" | "6" | "7" | "8" | "9" | "¹" | "²" | "³"
        )
    {
        return Err(ExportError::InvalidName);
    }
    Ok(label)
}
pub fn save(
    personal: &Path,
    name: &str,
    blueprint: &RoomBlueprint,
) -> Result<PathBuf, ExportError> {
    let code = blueprint.code.as_ref().ok_or(ExportError::NoBlueprint)?;
    let label = file_label(name)?;
    let dir = personal.join("RoomBlueprints");
    fs::create_dir_all(&dir).map_err(|_| ExportError::Io)?;
    let path = dir.join(format!("{label}.ygr"));
    let mut file = OpenOptions::new()
        .write(true)
        .create_new(true)
        .open(&path)
        .map_err(|e| {
            if e.kind() == io::ErrorKind::AlreadyExists {
                ExportError::Exists
            } else {
                ExportError::Io
            }
        })?;
    file.write_all(code.as_bytes())
        .map_err(|_| ExportError::Io)?;
    Ok(path)
}
#[cfg(test)]
mod tests {
    use super::*;
    #[test]
    fn invalid_names() {
        for n in ["", "..", "x/..", "COM1", "NUL.txt", "A:stream"] {
            assert_eq!(file_label(n), Err(ExportError::InvalidName));
        }
    }
    #[test]
    fn valid_name() {
        assert_eq!(file_label("  房间 01..  "), Ok("房间 01"));
    }
}
