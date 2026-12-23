use crate::invalid;
use serde_json::Value;
use std::{
    collections::HashSet,
    fs,
    io::{self, Read, Seek, SeekFrom},
    path::{Path, PathBuf},
};
use uuid::Uuid;
use yeguo_text::{TextComparison, decode_bom};
#[derive(Debug, Clone, PartialEq, Eq)]
pub struct Template {
    pub name: String,
    pub project: PathBuf,
    pub part: String,
    pub sex: String,
}
fn map_path(project: &Path) -> PathBuf {
    project.with_extension("yeguo.json")
}
fn invalid_char(c: char) -> bool {
    matches!(c, '<' | '>' | ':' | '"' | '/' | '\\' | '|' | '?' | '*') || c < '\u{20}'
}
fn u16_read(r: &mut impl Read) -> io::Result<u16> {
    let mut b = [0; 2];
    r.read_exact(&mut b)?;
    Ok(u16::from_le_bytes(b))
}
fn u32_read(r: &mut impl Read) -> io::Result<u32> {
    let mut b = [0; 4];
    r.read_exact(&mut b)?;
    Ok(u32::from_le_bytes(b))
}
pub fn validate(project: &Path, name: &str) -> io::Result<Template> {
    let data: Value = serde_json::from_str(&decode_bom(&fs::read(map_path(project))?))
        .map_err(io::Error::other)?;
    let part = data["part"].as_str().ok_or_else(|| invalid("part"))?;
    let sex = data["sex"].as_str().ok_or_else(|| invalid("sex"))?;
    if !yeguo_diy_core::PARTS.contains(&part)
        || !matches!(sex, "m" | "f")
        || data["canvas"]["width"].as_i64() != Some(240)
        || data["canvas"]["height"].as_i64() != Some(250)
    {
        return Err(invalid("standard template dimensions/part/sex"));
    }
    let mut mapped = HashSet::new();
    for l in data["layers"].as_array().ok_or_else(|| invalid("layers"))? {
        if l["export"]
            .as_bool()
            .ok_or_else(|| invalid("export flag"))?
        {
            let n = l["name"].as_str().ok_or_else(|| invalid("name"))?;
            if n.trim().is_empty() || !mapped.insert(n) {
                return Err(invalid("empty/duplicate mapped name"));
            }
        }
    }
    let regions = data["regions"]
        .as_array()
        .ok_or_else(|| invalid("regions"))?;
    if mapped.is_empty()
        || regions.is_empty()
        || regions
            .iter()
            .any(|r| !r["name"].as_str().is_some_and(|s| mapped.contains(s)))
    {
        return Err(invalid("invalid region mapping"));
    }
    let mut f = fs::File::open(project)?;
    let len = f.metadata()?.len();
    if len < 144 {
        return Err(invalid("incomplete ASE"));
    }
    f.seek(SeekFrom::Start(4))?;
    if u16_read(&mut f)? != 0xA5E0
        || u16_read(&mut f)? == 0
        || u16_read(&mut f)? != 240
        || u16_read(&mut f)? != 250
        || u16_read(&mut f)? != 32
    {
        return Err(invalid("ASE header"));
    }
    f.seek(SeekFrom::Start(128))?;
    let end = 128 + u64::from(u32_read(&mut f)?);
    if end > len || end < 144 || u16_read(&mut f)? != 0xF1FA {
        return Err(invalid("frame header"));
    }
    f.seek(SeekFrom::Start(144))?;
    let mut counts = std::collections::HashMap::new();
    while f.stream_position()? < end {
        let at = f.stream_position()?;
        if end - at < 6 {
            return Err(invalid("chunk"));
        }
        let size = u64::from(u32_read(&mut f)?);
        let kind = u16_read(&mut f)?;
        if size < 6 || size > end - at {
            return Err(invalid("chunk size"));
        }
        if kind == 0x2004 {
            if size < 24 {
                return Err(invalid("layer chunk"));
            }
            f.seek(SeekFrom::Start(at + 22))?;
            let n = u16_read(&mut f)? as usize;
            if n as u64 > at + size - f.stream_position()? {
                return Err(invalid("layer name length"));
            }
            let mut b = vec![0; n];
            f.read_exact(&mut b)?;
            *counts
                .entry(String::from_utf8_lossy(&b).into_owned())
                .or_insert(0u32) += 1;
        }
        f.seek(SeekFrom::Start(at + size))?;
    }
    if mapped.iter().any(|n| counts.get(*n) != Some(&1)) {
        return Err(invalid("required ASE layer absent or repeated"));
    }
    Ok(Template {
        name: name.into(),
        project: project.into(),
        part: part.into(),
        sex: sex.into(),
    })
}
pub fn save(root: &Path, project: &Path, name: &str) -> io::Result<Template> {
    let name = name.trim();
    if name.is_empty() || name.encode_utf16().count() > 48 || name.chars().any(invalid_char) {
        return Err(invalid("invalid template name"));
    }
    let mut t = validate(project, name)?;
    fs::create_dir_all(root)?;
    let id = Uuid::new_v4().simple().to_string();
    let dest = root.join(&id);
    let stage = root.join(format!("{id}.tmp"));
    fs::create_dir(&stage)?;
    let result = (|| {
        fs::copy(project, stage.join("template.ase"))?;
        fs::copy(map_path(project), stage.join("template.yeguo.json"))?;
        fs::write(stage.join("name.txt"), name)?;
        // Revalidate the copied pair to guard against source mutations during copy.
        validate(&stage.join("template.ase"), name)?;
        fs::rename(&stage, &dest)?;
        t.project = dest.join("template.ase");
        Ok(t)
    })();
    if result.is_err() {
        let _ = fs::remove_dir_all(stage);
    }
    result
}
pub fn list(root: &Path, compare: &impl TextComparison) -> io::Result<Vec<Template>> {
    if !root.is_dir() {
        return Ok(Vec::new());
    }
    let mut out = Vec::new();
    for e in fs::read_dir(root)? {
        let e = e?;
        let path = e.path();
        let name = e.file_name();
        if !e.file_type()?.is_dir()
            || name
                .to_str()
                .is_none_or(|s| s.len() != 32 || Uuid::parse_str(s).is_err())
        {
            continue;
        }
        if let Ok(b) = fs::read(path.join("name.txt"))
            && let Ok(t) = validate(&path.join("template.ase"), decode_bom(&b).trim())
        {
            out.push(t)
        }
    }
    out.sort_by(|a, b| compare.name_order(&a.name, &b.name));
    Ok(out)
}
fn copy_new(from: &Path, to: &Path) -> io::Result<()> {
    let mut src = fs::File::open(from)?;
    let mut dst = fs::OpenOptions::new()
        .write(true)
        .create_new(true)
        .open(to)?;
    if let Err(e) = io::copy(&mut src, &mut dst) {
        drop(dst);
        let _ = fs::remove_file(to);
        return Err(e);
    }
    Ok(())
}
pub fn working_copy(template: &Template, workshop: &Path) -> io::Result<PathBuf> {
    validate(&template.project, &template.name)?;
    fs::create_dir_all(workshop)?;
    let stem: String = template
        .name
        .chars()
        .map(|c| if invalid_char(c) { '_' } else { c })
        .collect();
    let stem = stem.trim().trim_end_matches('.');
    let stem = if stem.trim().is_empty() {
        "自制模板"
    } else {
        stem
    };
    let target = workshop.join(format!(
        "{}_{}.ase",
        stem,
        &Uuid::new_v4().simple().to_string()[..8]
    ));
    copy_new(&template.project, &target)?;
    if let Err(e) = copy_new(&map_path(&template.project), &map_path(&target)) {
        let _ = fs::remove_file(&target);
        return Err(e);
    }
    Ok(target)
}
