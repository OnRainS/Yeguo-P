use std::{
    collections::HashMap,
    fs::{self, OpenOptions},
    io,
    path::{Path, PathBuf},
};
use yeguo_editor_core::project_file;
use yeguo_editor_fs::runtime::manifest_path;
#[derive(Debug, Clone, Copy, Eq, PartialEq)]
pub enum Outcome {
    Ignored,
    Tracked,
    Copied,
    DeferredDirty,
}
#[derive(Default)]
pub struct Tracker {
    bridge: Option<u64>,
    paths: HashMap<i32, PathBuf>,
}
impl Tracker {
    pub fn sync(
        &mut self,
        bridge: u64,
        id: i32,
        path: &Path,
        dirty: bool,
        comparison: &impl yeguo_text::TextComparison,
    ) -> io::Result<Outcome> {
        if self.bridge != Some(bridge) {
            self.paths.clear();
            self.bridge = Some(bridge)
        }
        if id == 0
            || !project_file(path.extension().and_then(|x| x.to_str()).unwrap_or(""))
            || !path.is_file()
        {
            return Ok(Outcome::Ignored);
        }
        let mut outcome = Outcome::Tracked;
        if let Some(previous) = self.paths.get(&id)
            && !comparison.ordinal_eq(&previous.to_string_lossy(), &path.to_string_lossy())
        {
            if dirty {
                return Ok(Outcome::DeferredDirty);
            }
            let source = manifest_path(previous);
            let target = manifest_path(path);
            if source.is_file() && !target.exists() {
                // Use create_new rather than fs::copy (which otherwise overwrites a race).
                let mut input = fs::File::open(source)?;
                let mut output = OpenOptions::new()
                    .write(true)
                    .create_new(true)
                    .open(&target)?;
                if let Err(e) = io::copy(&mut input, &mut output) {
                    drop(output);
                    let _ = fs::remove_file(&target);
                    return Err(e);
                }
                outcome = Outcome::Copied;
            }
        }
        self.paths.insert(id, path.to_owned());
        Ok(outcome)
    }
}
