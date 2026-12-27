use crate::{
    core::{self, ImportType, Registration, RegistryRecord},
    overrides::{self, PackPort},
    paths::{ResourcePaths, copy_tree},
};
use chrono::Local;
use serde_json::Value;
use std::{
    collections::HashSet,
    fs,
    io::{self, Read},
    path::{Path, PathBuf},
};
use uuid::Uuid;
use yeguo_storage_fs::{self as storage, core as storage_core, paths as safe};
use zip::ZipArchive;
fn invalid(s: &str) -> io::Error {
    io::Error::new(io::ErrorKind::InvalidData, s)
}
#[derive(Default, Debug)]
pub struct ImportResult {
    pub imported: usize,
    pub registered: usize,
    pub failed: usize,
    pub messages: Vec<String>,
}
#[derive(Clone, Debug, Default)]
pub struct Manifest {
    pub code: Option<String>,
    pub part: Option<String>,
    pub name: Option<String>,
    pub registration: Registration,
    pub use_mask: bool,
    pub format: Option<String>,
    pub image: Option<String>,
    pub preview: Option<String>,
}
impl Manifest {
    fn parse(v: &Value) -> io::Result<Self> {
        if !v.is_object() {
            return Err(invalid("Expected manifest object"));
        }
        let s = |key: &str| -> io::Result<Option<String>> {
            match v.get(key) {
                None | Some(Value::Null) => Ok(None),
                Some(Value::String(s)) => Ok(Some(s.clone())),
                _ => Err(invalid("Malformed manifest string field")),
            }
        };
        let n = |key: &str| -> io::Result<Option<i32>> {
            match v.get(key) {
                None | Some(Value::Null) => Ok(None),
                Some(_) => overrides::int(v, key)
                    .map(Some)
                    .ok_or_else(|| invalid("Malformed registration field")),
            }
        };
        let use_mask = match v.get("useMask") {
            None | Some(Value::Null) => false,
            Some(Value::Bool(v)) => *v,
            Some(Value::String(v)) if v.eq_ignore_ascii_case("true") => true,
            Some(Value::String(v)) if v.eq_ignore_ascii_case("false") => false,
            _ => return Err(invalid("Malformed mask field")),
        };
        Ok(Self {
            code: s("code")?,
            part: s("part")?,
            name: s("name")?,
            format: s("format")?,
            image: s("image")?,
            preview: s("preview")?,
            registration: Registration {
                id: n("type")?,
                sex: n("sex")?,
                serial: n("serial")?,
            },
            use_mask,
        })
    }
}
/// Ports owned by the H5/rendering and DIY crates, not duplicate codecs.
pub trait Processor {
    fn image(
        &mut self,
        input: &Path,
        code: &str,
        part: &str,
        output: &Path,
        mask: bool,
    ) -> io::Result<()>;
    fn zip(
        &mut self,
        input: &Path,
        code: &str,
        part: &str,
        output: &Path,
        mask: bool,
    ) -> io::Result<()>;
    fn diy_h5(
        &mut self,
        input: &Path,
        manifest: &Manifest,
        paths: &ResourcePaths,
        official: &[RegistryRecord],
    ) -> io::Result<String>;
    fn diy_bundle(
        &mut self,
        input: &Path,
        paths: &ResourcePaths,
        official: &[RegistryRecord],
    ) -> io::Result<BundleResult>;
}
pub struct BundleResult {
    pub imported: usize,
    pub skipped: usize,
    pub scanned: usize,
    pub messages: Vec<String>,
}
fn file_type(file: &Path) -> ImportType {
    core::import_type(file.extension().and_then(|v| v.to_str()).unwrap_or(""))
}
fn filename_code(file: &Path) -> Option<(String, String)> {
    core::infer_code(file.file_stem()?.to_str()?)
}
fn save_copy(paths: &ResourcePaths, file: &Path) -> io::Result<()> {
    paths.ensure()?;
    let filename = file
        .file_name()
        .ok_or_else(|| invalid("Missing filename"))?
        .to_string_lossy();
    let output = paths.imported().join(format!(
        "{}_{}_{filename}",
        Local::now().format("%Y%m%d_%H%M%S%3f"),
        Uuid::new_v4().simple()
    ));
    fs::copy(file, output)?;
    Ok(())
}
fn zip_open(path: &Path) -> io::Result<ZipArchive<fs::File>> {
    let z = ZipArchive::new(fs::File::open(path)?).map_err(io::Error::other)?;
    if z.len() > core::MAX_ENTRIES {
        return Err(invalid("ZIP has too many entries"));
    }
    Ok(z)
}
fn zip_entry(z: &mut ZipArchive<fs::File>, name: &str) -> io::Result<Option<Vec<u8>>> {
    let mut e = match z.by_name(name) {
        Ok(v) => v,
        Err(zip::result::ZipError::FileNotFound) => return Ok(None),
        Err(v) => return Err(io::Error::other(v)),
    };
    if e.size() > core::MAX_FILE {
        return Err(invalid("ZIP entry exceeds limit"));
    }
    let mut data = vec![];
    e.by_ref().take(core::MAX_FILE + 1).read_to_end(&mut data)?;
    if data.len() as u64 > core::MAX_FILE {
        return Err(invalid("ZIP entry exceeds limit"));
    }
    Ok(Some(data))
}
fn zip_json(z: &mut ZipArchive<fs::File>, name: &str) -> io::Result<Option<Value>> {
    zip_entry(z, name)?
        .map(|b| serde_json::from_slice(&b).map_err(io::Error::other))
        .transpose()
}
fn symbols_code(data: &Value) -> Option<(String, String)> {
    data["symbols"]
        .as_array()?
        .iter()
        .filter_map(|v| overrides::string(v, "className"))
        .find_map(core::infer_code)
}
fn guess_code(file: &Path) -> io::Result<Option<String>> {
    match file_type(file) {
        ImportType::Manifest => {
            Ok(overrides::string(&overrides::read_json(file)?, "code").map(str::to_owned))
        }
        ImportType::Zip => {
            let mut z = zip_open(file)?;
            if let Some(v) = zip_json(&mut z, "yeguo_resource.json")? {
                if overrides::string(&v, "format") == Some("YeGuo.H5Costume") {
                    return Ok(None);
                }
                return Ok(overrides::string(&v, "code").map(str::to_owned));
            }
            Ok(filename_code(file)
                .or_else(|| {
                    zip_json(&mut z, "data.json")
                        .ok()
                        .flatten()
                        .as_ref()
                        .and_then(symbols_code)
                })
                .map(|(c, _)| c))
        }
        _ => Ok(filename_code(file).map(|(c, _)| c)),
    }
}
pub fn preview_conflicts(
    paths: &ResourcePaths,
    pack: &impl PackPort,
    files: &[PathBuf],
) -> Vec<(String, bool)> {
    let mut seen = HashSet::new();
    let mut out = vec![];
    for file in files {
        if let Ok(Some(code)) = guess_code(file)
            && core::valid_code(&code)
        {
            let target = paths.costume_cache().join(&code);
            let override_exists = target.join("player_override.flag").is_file();
            let official = pack.contains(&code, "asset.zip") || pack.contains(&code, "catalog.png");
            if (target.is_dir() || official) && seen.insert((code.clone(), override_exists)) {
                out.push((code, override_exists))
            }
        }
    }
    out
}
/// The host serializes resource mutations. Prepare official backup first; all
/// processing writes to a new sibling, never an official pack or live folder.
fn processed(
    paths: &ResourcePaths,
    pack: &mut impl PackPort,
    manifest: &Manifest,
    code: &str,
    part: &str,
    process: impl FnOnce(&Path) -> io::Result<()>,
) -> io::Result<bool> {
    overrides::validate_registration(paths, code, part, manifest.registration)?;
    overrides::prepare(paths, pack, code)?;
    let target = paths.costume_cache().join(code);
    safe::reject_link_ancestors(&target)?;
    let stage =
        storage::atomic::suffixed(&target, &format!(".importing-{}", Uuid::new_v4().simple()));
    let old = storage::atomic::suffixed(&target, &format!(".previous-{}", Uuid::new_v4().simple()));
    let result = (|| {
        if target.is_dir() {
            copy_tree(&target, &stage, false, false)?
        } else {
            fs::create_dir_all(&stage)?;
        }
        process(&stage)?;
        storage::atomic::write(
            &stage.join("player_override.flag"),
            &Local::now().format("%Y-%m-%dT%H:%M:%S").to_string(),
            false,
        )?;
        if target.is_dir() {
            fs::rename(&target, &old)?;
        }
        if let Err(e) = fs::rename(&stage, &target) {
            if old.exists() {
                fs::rename(&old, &target)?;
            }
            return Err(e);
        }
        match overrides::register(
            paths,
            code,
            part,
            manifest.registration,
            manifest.name.as_deref(),
        ) {
            Ok(registered) => {
                if old.exists() {
                    let _ = storage::managed::delete_tree(&old);
                }
                Ok(registered)
            }
            Err(e) => {
                if !storage::managed::delete_tree(&target)? {
                    return Err(invalid("Unable to roll back linked target"));
                }
                if old.exists() {
                    fs::rename(&old, &target)?;
                }
                Err(e)
            }
        }
    })();
    if stage.exists() {
        let _ = storage::managed::delete_tree(&stage);
    }
    result
}
fn manifest_code(m: &Manifest, fallback: Option<(String, String)>) -> Option<(String, String)> {
    let code = m
        .code
        .clone()
        .filter(|s| !s.is_empty())
        .or_else(|| fallback.map(|(c, _)| c))?;
    let part = m
        .part
        .clone()
        .or_else(|| core::infer_code(&code).map(|(_, p)| p))?;
    Some((code, part))
}
fn allowed_image(image: &Path, manifest: &Path, external_roots: &[PathBuf]) -> io::Result<PathBuf> {
    let base = manifest
        .parent()
        .ok_or_else(|| invalid("Missing manifest parent"))?;
    let base = safe::absolute(base)?;
    let full = storage_core::full(image, &base).ok_or_else(|| invalid("Ambiguous image path"))?;
    if !storage_core::inside(&full, &base)
        && !external_roots
            .iter()
            .any(|root| storage_core::inside(&full, root))
    {
        return Err(invalid("Image outside authorized roots"));
    }
    safe::reject_link_ancestors(&full)?;
    Ok(full)
}
fn import_one(
    paths: &ResourcePaths,
    pack: &mut impl PackPort,
    processor: &mut impl Processor,
    file: &Path,
    external_roots: &[PathBuf],
    result: &mut ImportResult,
) -> io::Result<bool> {
    let ty = file_type(file);
    let max = if ty == ImportType::Zip {
        core::MAX_ZIP
    } else {
        core::MAX_FILE
    };
    if fs::metadata(file)?.len() > max {
        return Err(invalid("Input exceeds size limit"));
    }
    match ty {
        ImportType::Unsupported => {
            result.messages.push(format!(
                "不支持的文件：{}",
                file.file_name().unwrap_or_default().to_string_lossy()
            ));
            Ok(false)
        }
        ImportType::Image => {
            save_copy(paths, file)?;
            let Some((code, part)) = filename_code(file) else {
                result.messages.push(
                    "图片已保存到玩家资源库；文件名需包含如 f_hair001 才能自动生成服装缓存。"
                        .into(),
                );
                return Ok(true);
            };
            let m = Manifest::default();
            let added = processed(paths, pack, &m, &code, &part, |out| {
                processor.image(file, &code, &part, out, false)
            })?;
            result.registered += usize::from(added);
            result.messages.push(format!("玩家图片已处理：{code}"));
            Ok(true)
        }
        ImportType::Manifest => {
            let m = Manifest::parse(&overrides::read_json(file)?)?;
            let Some(image) = m
                .image
                .as_deref()
                .or(m.preview.as_deref())
                .filter(|s| !s.is_empty())
            else {
                save_copy(paths, file)?;
                result
                    .messages
                    .push("JSON 已保存；缺少 image/preview 字段。".into());
                return Ok(true);
            };
            let image = allowed_image(Path::new(image), file, external_roots)?;
            if !image.is_file() {
                result
                    .messages
                    .push(format!("清单引用的图片不存在：{}", image.display()));
                return Ok(false);
            }
            if fs::metadata(&image)?.len() > core::MAX_FILE {
                return Err(invalid("Referenced image exceeds limit"));
            }
            let Some((code, part)) = manifest_code(&m, filename_code(&image)) else {
                result
                    .messages
                    .push("清单缺少 code/part，无法加入服装缓存。".into());
                return Ok(false);
            };
            let added = processed(paths, pack, &m, &code, &part, |out| {
                processor.image(&image, &code, &part, out, m.use_mask)
            })?;
            result.registered += usize::from(added);
            save_copy(paths, file)?;
            result.messages.push(format!("玩家清单已处理：{code}"));
            Ok(true)
        }
        ImportType::Zip => {
            let mut z = zip_open(file)?;
            if z.index_for_name("yeguo_bundle.json").is_some() {
                let official = overrides::records(&overrides::read_index(paths)?);
                let bundle = processor.diy_bundle(file, paths, &official)?;
                result.registered += bundle.imported;
                if bundle.imported > 0 {
                    save_copy(paths, file)?
                }
                result.messages.push(format!(
                    "自制部件合集：成功 {} 件，跳过 {} 件。",
                    bundle.imported, bundle.skipped
                ));
                result.messages.extend(bundle.messages.into_iter().take(12));
                return Ok(bundle.imported > 0 || bundle.scanned == 0);
            }
            let manifest = zip_json(&mut z, "yeguo_resource.json")?;
            let mut m = manifest
                .as_ref()
                .map(Manifest::parse)
                .transpose()?
                .unwrap_or_default();
            let fallback = if m.code.as_deref().is_none_or(str::is_empty) {
                if let Some(v) = filename_code(file) {
                    Some(v)
                } else {
                    zip_json(&mut z, "data.json")?
                        .as_ref()
                        .and_then(symbols_code)
                }
            } else {
                None
            };
            let code_part = manifest_code(&m, fallback);
            if code_part.is_none()
                && (m.code.as_deref().is_some_and(|s| !s.is_empty()) || m.part.is_some())
            {
                return Err(invalid("Invalid or incomplete manifest identity"));
            }

            if m.format.as_deref() == Some("YeGuo.H5Costume") && m.registration.id.is_none() {
                let Some((code, part)) = code_part else {
                    return Err(invalid("DIY H5 missing code/part"));
                };
                m.code = Some(code);
                m.part = Some(part);
                let official = overrides::records(&overrides::read_index(paths)?);
                let name = processor.diy_h5(file, &m, paths, &official)?;
                save_copy(paths, file)?;
                result.registered += 1;
                result
                    .messages
                    .push(format!("H5 自制部件已加入图鉴：{name}"));
                return Ok(true);
            }
            let Some((code, part)) = code_part else {
                save_copy(paths, file)?;
                result.messages.push(
                    "ZIP 已保存到玩家资源库，但无法识别服装码；请加入 yeguo_resource.json。".into(),
                );
                return Ok(true);
            };
            overrides::validate_registration(paths, &code, &part, m.registration)?;
            if manifest.is_some() && z.index_for_name("data.json").is_none() {
                let name = m.preview.as_deref().unwrap_or("preview.png");
                if let Some(bytes) = zip_entry(&mut z, name)? {
                    let ext = Path::new(name)
                        .extension()
                        .and_then(|v| v.to_str())
                        .filter(|s| {
                            matches!(s.to_ascii_lowercase().as_str(), "png" | "jpg" | "jpeg")
                        })
                        .unwrap_or("png");
                    let temp =
                        paths
                            .imported()
                            .join(format!("{}.{}", Uuid::new_v4().simple(), ext));
                    fs::write(&temp, bytes)?;
                    let processed = processed(paths, pack, &m, &code, &part, |out| {
                        processor.image(&temp, &code, &part, out, m.use_mask)
                    });
                    let _ = fs::remove_file(temp);
                    result.registered += usize::from(processed?);
                    save_copy(paths, file)?;
                    result.messages.push(format!("自制包已导入：{code}"));
                    return Ok(true);
                }
            }
            drop(z);
            let processed = processed(paths, pack, &m, &code, &part, |out| {
                processor.zip(file, &code, &part, out, m.use_mask)
            });
            save_copy(paths, file)?;
            result.registered += usize::from(processed?);
            result.messages.push(format!("H5/玩家 ZIP 已处理：{code}"));
            Ok(true)
        }
    }
}
pub fn import_files(
    paths: &ResourcePaths,
    pack: &mut impl PackPort,
    processor: &mut impl Processor,
    files: &[PathBuf],
    external_roots: &[PathBuf],
) -> io::Result<ImportResult> {
    paths.ensure()?;
    let mut result = ImportResult::default();
    for f in files {
        match import_one(paths, pack, processor, f, external_roots, &mut result) {
            Ok(true) => result.imported += 1,
            Ok(false) => result.failed += 1,
            Err(e) => {
                result.failed += 1;
                result.messages.push(format!("{}: {e}", f.display()));
            }
        }
    }
    Ok(result)
}
