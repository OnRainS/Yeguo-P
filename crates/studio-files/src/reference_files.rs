use std::{
    fs, io,
    path::{Path, PathBuf},
};
use yeguo_studio_format::reference;

#[derive(Clone, Debug, PartialEq, Eq)]
pub struct ReferenceCopy {
    pub path: PathBuf,
    pub name: String,
    pub sex: i32,
}
// Image decoding is an outer port. No source/cache file is modified by this adapter.
pub fn prepare_reference_from_rgba(
    workspace: &Path,
    name: &str,
    sex: i32,
    width: i32,
    height: i32,
    rgba: &[u8],
) -> io::Result<ReferenceCopy> {
    if name.chars().any(|c| matches!(c, '/' | '\\' | '\0')) {
        return Err(io::Error::new(
            io::ErrorKind::InvalidInput,
            "invalid source file name",
        ));
    }
    let bytes = reference::encode(width, height, rgba)
        .map_err(|e| io::Error::new(io::ErrorKind::InvalidData, format!("{e:?}")))?;
    let folder = workspace
        .join("ImportedAssets")
        .join(uuid::Uuid::new_v4().simple().to_string());
    fs::create_dir_all(&folder)?;
    let mut count = 0;
    let stem = name
        .chars()
        .take_while(|c| {
            count += c.len_utf16();
            count <= 60
        })
        .collect::<String>();
    let path = folder.join(format!("底模_{stem}.ase"));
    fs::write(&path, bytes)?;
    Ok(ReferenceCopy {
        path,
        name: name.to_owned(),
        sex,
    })
}
