use crate::core;
use std::{
    fs, io,
    path::{Path, PathBuf},
};
use yeguo_storage_fs::{atomic, paths as safe};
pub fn decode_text(bytes: &[u8]) -> String {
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
pub fn read_text(path: &Path) -> io::Result<String> {
    Ok(decode_text(&fs::read(path)?))
}
fn invalid(s: &str) -> io::Error {
    io::Error::new(io::ErrorKind::InvalidData, s)
}
pub fn manifest_path(project: &Path) -> PathBuf {
    project.with_extension("yeguo.json")
}
pub fn exported_layers(project: &Path) -> io::Result<Vec<(usize, String)>> {
    let v: serde_json::Value =
        serde_json::from_str(&read_text(&manifest_path(project))?).map_err(io::Error::other)?;
    let layers = v["layers"]
        .as_array()
        .ok_or_else(|| invalid("Missing template layers"))?;
    let mut out = vec![];
    for (i, layer) in layers.iter().enumerate() {
        let enabled = layer["export"]
            .as_bool()
            .ok_or_else(|| invalid("Invalid layer export flag"))?;
        if enabled {
            out.push((
                i,
                layer["name"]
                    .as_str()
                    .ok_or_else(|| invalid("Missing exported layer name"))?
                    .into(),
            ))
        }
    }
    Ok(out)
}
pub fn discover(app: &Path, source: &Path) -> Option<PathBuf> {
    [app, source]
        .iter()
        .map(|root| root.join("ThirdParty/LibreSprite/libresprite.exe"))
        .find(|p| p.is_file())
}
pub fn prepare(
    bundled: &Path,
    workshop: &Path,
    project: &Path,
    native_editor: &Path,
    reference_only: bool,
) -> io::Result<PathBuf> {
    let bundled = safe::absolute(bundled)?;
    let runtime = bundled
        .parent()
        .ok_or_else(|| invalid("Runtime directory missing"))?;
    if !runtime.to_str().is_some_and(str::is_ascii) {
        return Err(invalid(
            "绘图内核暂不支持中文等非英文安装路径。请移动软件后重新打开。",
        ));
    }
    if !bundled.is_file()
        || !runtime
            .join("InProcessDeps/yeguo-editor-host.dll")
            .is_file()
    {
        return Err(io::Error::new(
            io::ErrorKind::NotFound,
            "绘图内核或 YeGuo 原生桥接组件不完整。",
        ));
    }
    safe::reject_link_ancestors(native_editor)?;
    fs::create_dir_all(native_editor)?;
    let config = native_editor.join("libresprite.ini");
    safe::reject_link_ancestors(&config)?;
    let previous = workshop.join("EmbeddedEditor/libresprite.ini");
    if !config.is_file() && previous.is_file() {
        fs::copy(previous, &config)?;
    }
    if !config.is_file() {
        atomic::write(&config, core::DEFAULT_INI, false)?;
    }
    let newline = if cfg!(windows) { "\r\n" } else { "\n" };
    atomic::write(
        &config,
        &core::chinese_ini(&read_text(&config)?, newline),
        false,
    )?;
    let pref = native_editor
        .join("files")
        .join(core::preference_filename(&project.to_string_lossy()));
    if !reference_only && (!pref.is_file() || fs::metadata(&pref)?.len() == 0) {
        let layers = exported_layers(project)?;
        let first = layers
            .first()
            .ok_or_else(|| invalid("No exported layer"))?
            .0;
        safe::reject_link_ancestors(&pref)?;
        fs::create_dir_all(
            pref.parent()
                .ok_or_else(|| invalid("Invalid preference path"))?,
        )?;
        atomic::write(
            &pref,
            &format!("[site]\nframe = 0\nlayer = {first}\n"),
            false,
        )?;
    }
    Ok(bundled)
}
