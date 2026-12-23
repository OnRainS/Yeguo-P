use crate::layer_manifest::{self, Binding};
use std::{fs, io, path::Path};
pub fn update(path: &Path, bindings: &[Binding]) -> io::Result<bool> {
    let content = fs::read(path)?;
    let mut root: serde_json::Value = serde_json::from_slice(
        content
            .strip_prefix(&[0xef, 0xbb, 0xbf])
            .unwrap_or(&content),
    )?;
    let changed = layer_manifest::update(&mut root, bindings)
        .map_err(|e| io::Error::new(io::ErrorKind::InvalidData, format!("{e:?}")))?;
    if changed {
        let mut temp = path.as_os_str().to_os_string();
        temp.push(".tmp");
        let data = serde_json::to_vec_pretty(&root)?;
        fs::write(&temp, data)?;
        fs::rename(&temp, path)?;
    }
    Ok(changed)
}
