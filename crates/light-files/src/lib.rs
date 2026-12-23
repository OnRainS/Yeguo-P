use std::{
    fs,
    io::{self, Write},
    path::{Path, PathBuf},
};
use uuid::Uuid;
use yeguo_appearance::{Slots, dress};

fn invalid() -> io::Error {
    io::Error::new(
        io::ErrorKind::InvalidInput,
        "invalid blueprint name or actor",
    )
}
fn invalid_data() -> io::Error {
    io::Error::new(io::ErrorKind::InvalidData, "invalid outfit blueprint")
}
pub fn scoped_directory(root: &Path, actor: i64) -> io::Result<PathBuf> {
    if actor <= 0 || root.as_os_str().to_string_lossy().trim().is_empty() {
        return Err(invalid());
    }
    Ok(std::path::absolute(root)?
        .join("characters")
        .join(actor.to_string()))
}
pub fn file(root: &Path, actor: i64, name: &str) -> io::Result<PathBuf> {
    let name = name.trim();
    if name.is_empty()
        || name.encode_utf16().count() > 60
        || matches!(name, "." | "..")
        || name
            .chars()
            .any(|c| c < '\u{20}' || "<>:\"/\\|?*".contains(c))
    {
        return Err(invalid());
    }
    Ok(scoped_directory(root, actor)?
        .join("dress")
        .join(format!("{name}.txt")))
}
fn write_atomic(path: &Path, text: &str) -> io::Result<()> {
    fs::create_dir_all(path.parent().ok_or_else(invalid)?)?;
    let tmp = path.with_file_name(format!(
        "{}.{}.tmp",
        path.file_name().ok_or_else(invalid)?.to_string_lossy(),
        Uuid::new_v4().simple()
    ));
    let result = (|| {
        let mut f = fs::OpenOptions::new()
            .write(true)
            .create_new(true)
            .open(&tmp)?;
        f.write_all(text.as_bytes())?;
        drop(f);
        fs::rename(&tmp, path)
    })();
    if result.is_err() {
        let _ = fs::remove_file(&tmp);
    }
    result
}
fn read(path: &Path) -> io::Result<String> {
    Ok(String::from_utf8_lossy(&fs::read(path)?)
        .trim_start_matches('\u{feff}')
        .into())
}
pub fn save(root: &Path, actor: i64, name: &str, slots: &[i32]) -> io::Result<()> {
    let path = file(root, actor, name)?;
    write_atomic(&path, &dress::serialize(slots).ok_or_else(invalid)?)
}
pub fn save_share(root: &Path, actor: i64, name: &str, share: &str) -> io::Result<()> {
    let share = dress::validate_share(share).ok_or_else(invalid_data)?;
    write_atomic(&file(root, actor, name)?, share)
}
pub fn load(root: &Path, actor: i64, name: &str) -> io::Result<Slots> {
    dress::parse(&read(&file(root, actor, name)?)?).ok_or_else(invalid_data)
}
pub fn load_share(root: &Path, actor: i64, name: &str) -> io::Result<String> {
    dress::load_share(&read(&file(root, actor, name)?)?).ok_or_else(invalid_data)
}
pub fn list(root: &Path, actor: i64) -> io::Result<Vec<String>> {
    let dir = scoped_directory(root, actor)?.join("dress");
    let entries = match fs::read_dir(dir) {
        Ok(e) => e,
        Err(e) if e.kind() == io::ErrorKind::NotFound => return Ok(vec![]),
        Err(e) => return Err(e),
    };
    let mut names = vec![];
    for entry in entries {
        let entry = entry?;
        if entry.file_type()?.is_file()
            && entry
                .path()
                .extension()
                .is_some_and(|x| x.eq_ignore_ascii_case("txt"))
            && let Some(name) = entry.path().file_stem()
        {
            names.push(name.to_string_lossy().into_owned());
        }
    }
    names.sort_by(|a, b| a.encode_utf16().cmp(b.encode_utf16()));
    Ok(names)
}
