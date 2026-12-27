use std::{
    fs::{self, OpenOptions},
    io::{self, Write},
    path::{Path, PathBuf},
};
pub use yeguo_studio_format::{ase, layer_manifest, session};
pub fn create_blank(
    directory: &Path,
    width: i32,
    height: i32,
    mode: i32,
    background: i32,
) -> io::Result<PathBuf> {
    let doc = ase::BlankDocument::new(width, height, mode, background).ok_or_else(|| {
        io::Error::new(
            io::ErrorKind::InvalidInput,
            "canvas dimensions or color parameters exceed bounds",
        )
    })?;
    let bytes = doc.encode()?;
    fs::create_dir_all(directory)?;
    let path = directory.join(format!(
        "Untitled_{}_{}.ase",
        chrono::Local::now().format("%Y%m%d_%H%M%S"),
        uuid::Uuid::new_v4().simple()
    ));
    let mut f = OpenOptions::new()
        .write(true)
        .create_new(true)
        .open(&path)?;
    f.write_all(&bytes)?;
    Ok(path)
}

pub mod layer_manifest_files;
pub mod session_files;

pub mod document_files;

pub mod reference_files;
