use serde_json::{Value, json};
use std::{
    fs, io,
    path::{Component, Path, PathBuf},
};
use yeguo_studio_format::document::{Document, Layer};

pub fn sidecar_directory(project: &Path) -> PathBuf {
    let mut p = project.as_os_str().to_os_string();
    p.push(".yeguo.native");
    PathBuf::from(p)
}
fn invalid() -> io::Error {
    io::Error::new(io::ErrorKind::InvalidData, "invalid Studio sidecar")
}
pub fn load_snapshot(
    folder: &Path,
    layer_names: &[String],
    width: usize,
    height: usize,
) -> io::Result<Document> {
    let len = width
        .checked_mul(height)
        .and_then(|n| n.checked_mul(4))
        .ok_or_else(invalid)?;
    let mut layers = vec![];
    for (i, name) in layer_names.iter().enumerate() {
        let p = folder.join(format!("{i}.bgra"));
        if !p.is_file() {
            continue;
        }
        let data = fs::read(p)?;
        if data.len() != len {
            return Err(invalid());
        }
        layers.push(Layer::from_frames(name.clone(), true, true, vec![data]));
    }
    Document::from_parts(width, height, layers, vec![100], 0, 0, None).ok_or_else(invalid)
}
fn write_atomic(path: &Path, data: &[u8]) -> io::Result<()> {
    let mut t = path.as_os_str().to_os_string();
    t.push(format!(".{}.tmp", uuid::Uuid::new_v4().simple()));
    let temp = PathBuf::from(t);
    let result = fs::write(&temp, data).and_then(|()| fs::rename(&temp, path));
    if result.is_err() {
        let _ = fs::remove_file(temp);
    }
    result
}
pub fn save_sidecar(project: &Path, d: &mut Document) -> io::Result<()> {
    let directory = sidecar_directory(project);
    fs::create_dir_all(&directory)?;
    let mut expected = std::collections::HashSet::from(["reference.bgra".to_owned()]);
    let mut manifest_layers = vec![];
    for (index, l) in d.layers().iter().enumerate() {
        let mut files = vec![];
        for (frame, pixels) in l.frames().iter().enumerate() {
            let name = format!("{index}.{frame}.bgra");
            write_atomic(&directory.join(&name), pixels)?;
            expected.insert(name.clone());
            files.push(name);
        }
        manifest_layers.push(json!({"index":index,"Name":l.name,"Visible":l.visible,"Editable":l.editable,"frames":files}));
    }
    if let Some(pixels) = d.reference_pixels() {
        write_atomic(&directory.join("reference.bgra"), pixels)?
    }
    let manifest = json!({"version":2,"width":d.width(),"height":d.height(),"activeLayer":d.active_layer(),"activeFrame":d.active_frame(),"durations":d.frame_durations(),"reference":d.reference_pixels().map(|_|"reference.bgra"),"layers":manifest_layers});
    write_atomic(
        &directory.join("manifest.json"),
        &serde_json::to_vec_pretty(&manifest)?,
    )?;
    for entry in fs::read_dir(&directory)? {
        let path = entry?.path();
        if !path.is_file()
            || !path
                .extension()
                .and_then(|s| s.to_str())
                .is_some_and(|s| s.eq_ignore_ascii_case("bgra"))
        {
            continue;
        }
        if !path
            .file_name()
            .and_then(|s| s.to_str())
            .is_some_and(|name| expected.contains(&name.to_ascii_lowercase()))
        {
            fs::remove_file(path)?
        }
    }
    d.mark_clean();
    Ok(())
}
fn read_pixels(directory: &Path, file: &str, len: usize) -> io::Result<Option<Vec<u8>>> {
    let rel = Path::new(file);
    // The original loader accepts absolute and parent paths; intentionally constrain the file port.
    if file.is_empty() || rel.components().any(|c| !matches!(c, Component::Normal(_))) {
        return Ok(None);
    }
    let path = directory.join(rel);
    if !path.is_file() {
        return Ok(None);
    }
    let canonical = fs::canonicalize(&path)?;
    if !canonical.starts_with(fs::canonicalize(directory)?) {
        return Ok(None);
    }
    if fs::metadata(&canonical)?.len() != len as u64 {
        return Ok(None);
    }
    let data = fs::read(canonical)?;
    Ok((data.len() == len).then_some(data))
}
pub fn try_load_sidecar(project: &Path) -> io::Result<Option<Document>> {
    let directory = sidecar_directory(project);
    let path = directory.join("manifest.json");
    if !path.is_file() {
        return Ok(None);
    }
    let bytes = fs::read(path)?;
    let v: Value =
        serde_json::from_slice(bytes.strip_prefix(&[0xef, 0xbb, 0xbf]).unwrap_or(&bytes))?;
    let version = v
        .get("version")
        .and_then(Value::as_i64)
        .ok_or_else(invalid)?;
    if !matches!(version, 1 | 2) {
        return Ok(None);
    }
    let dim = |k: &str| {
        v.get(k)
            .and_then(Value::as_i64)
            .and_then(|n| usize::try_from(n).ok())
            .filter(|&n| n > 0)
            .ok_or_else(invalid)
    };
    let (w, h) = (dim("width")?, dim("height")?);
    let len = w
        .checked_mul(h)
        .and_then(|n| n.checked_mul(4))
        .filter(|&n| n <= i32::MAX as usize)
        .ok_or_else(invalid)?;
    let mut durations = vec![];
    if version == 2
        && let Some(d) = v.get("durations").and_then(Value::as_array)
    {
        for n in d {
            durations.push(
                n.as_i64()
                    .and_then(|x| i32::try_from(x).ok())
                    .ok_or_else(invalid)?
                    .clamp(1, 60000) as u32,
            )
        }
    }
    if durations.is_empty() {
        durations.push(100)
    }
    let active_frame = if version == 2 {
        v.get("activeFrame")
            .map(|n| {
                n.as_i64()
                    .and_then(|x| i32::try_from(x).ok())
                    .ok_or_else(invalid)
            })
            .transpose()?
            .unwrap_or(0)
            .max(0) as usize
    } else {
        0
    };
    let active_layer = v
        .get("activeLayer")
        .and_then(Value::as_i64)
        .and_then(|x| i32::try_from(x).ok())
        .ok_or_else(invalid)?
        .max(0) as usize;
    let mut layers = vec![];
    for item in v
        .get("layers")
        .and_then(Value::as_array)
        .ok_or_else(invalid)?
    {
        let mut frames = vec![];
        let files: Vec<&Value> = if version == 2 {
            item.get("frames")
                .and_then(Value::as_array)
                .ok_or_else(invalid)?
                .iter()
                .collect()
        } else {
            vec![item.get("file").ok_or_else(invalid)?]
        };
        if files.len() != durations.len() {
            return Ok(None);
        }
        for file in files {
            let f = file.as_str().unwrap_or_default();
            let Some(data) = read_pixels(&directory, f, len)? else {
                return Ok(None);
            };
            frames.push(data)
        }
        let name = item
            .get("Name")
            .ok_or_else(invalid)?
            .as_str()
            .unwrap_or("图层");
        let visible = item
            .get("Visible")
            .and_then(Value::as_bool)
            .ok_or_else(invalid)?;
        let editable = item
            .get("Editable")
            .and_then(Value::as_bool)
            .ok_or_else(invalid)?;
        layers.push(Layer::from_frames(
            name.to_owned(),
            visible,
            editable,
            frames,
        ));
    }
    let reference = read_pixels(&directory, "reference.bgra", len)?;
    Ok(Document::from_parts(
        w,
        h,
        layers,
        durations,
        active_layer,
        active_frame,
        reference,
    ))
}
