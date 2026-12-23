//! Actual DIY routing, with all allocation, image validation, processing and
//! serialization delegated to the existing DIY library/Processor.
use crate::DiyRoutes;
use serde_json::Value;
use std::{
    fs,
    io::{self, Read},
    path::{Path, PathBuf},
};
use uuid::Uuid;
use yeguo_diy_core::{CostumeKey, RenderSettings};
use yeguo_diy_files::{
    self as files,
    import::{self as diy_import, Processor, Request},
};
use yeguo_import_fs::{
    core::RegistryRecord,
    import::{BundleResult, Manifest},
    paths::ResourcePaths,
};
use yeguo_storage_fs::{managed, paths as safe};
use zip::ZipArchive;
const MAX_ITEMS: usize = 500;
const MAX_PACKAGE: u64 = 128 * 1024 * 1024;
const MAX_TOTAL: u64 = 1024 * 1024 * 1024;
fn invalid(s: &str) -> io::Error {
    io::Error::new(io::ErrorKind::InvalidData, s)
}
pub struct DiyRoutesImpl<P> {
    pub processor: P,
    warnings: Vec<String>,
}
impl<P> DiyRoutesImpl<P> {
    pub fn new(processor: P) -> Self {
        Self {
            processor,
            warnings: vec![],
        }
    }
}
struct Scratch(PathBuf);
impl Scratch {
    fn new(paths: &ResourcePaths) -> io::Result<Self> {
        safe::reject_link_ancestors(&paths.temp())?;
        Ok(Self(managed::make_temporary(
            &paths.temp(),
            std::process::id(),
        )?))
    }
    fn file(&self, ext: &str) -> PathBuf {
        self.0.join(format!("{}.{}", Uuid::new_v4().simple(), ext))
    }
}
impl Drop for Scratch {
    fn drop(&mut self) {
        let _ = managed::delete_tree(&self.0);
    }
}
fn reserved(official: &[RegistryRecord]) -> Vec<CostumeKey> {
    official
        .iter()
        .map(|r| CostumeKey {
            id: r.id,
            serial: r.serial,
            part: r.part.clone(),
            sex: r.sex,
        })
        .collect()
}
fn text(v: &Value, key: &str) -> Option<String> {
    v[key].as_str().map(str::to_owned)
}
fn int(v: &Value, key: &str) -> Option<i32> {
    v[key]
        .as_i64()
        .and_then(|n| i32::try_from(n).ok())
        .or_else(|| v[key].as_str()?.parse().ok())
}
fn trunc_name(s: &str) -> String {
    let mut units = 0;
    s.chars()
        .take_while(|c| {
            units += c.len_utf16();
            units <= 60
        })
        .collect()
}
fn fallback_name(paths: &ResourcePaths, info: &yeguo_h5_package::PackageImage) -> String {
    info.name
        .clone()
        .or_else(|| {
            paths
                .data_file(Path::new("h5_costume_index.json"))
                .ok()
                .and_then(|p| files::resolve_name(&p, &info.code).ok().flatten())
        })
        .unwrap_or_else(|| info.code.clone())
}
#[derive(Debug)]
struct Candidate {
    package: PathBuf,
    png: PathBuf,
    name: String,
    part: Option<String>,
    sex: Option<i32>,
    code: String,
    yg: Option<String>,
    render: Option<RenderSettings>,
    auto_poses: bool,
}
fn scan_bundle(
    path: &Path,
    scratch: &Scratch,
    paths: &ResourcePaths,
) -> io::Result<Vec<Candidate>> {
    if fs::metadata(path)?.len() > MAX_PACKAGE {
        return Err(invalid("Bundle exceeds 128 MiB"));
    }
    let mut archive = ZipArchive::new(fs::File::open(path)?)?;
    if archive.len() > 1024 {
        return Err(invalid("Bundle has too many entries"));
    }
    let mut metadata = vec![];
    {
        let entry = archive.by_name("yeguo_bundle.json")?;
        if entry.size() > 4 * 1024 * 1024 {
            return Err(invalid("Bundle metadata too large"));
        }
        entry.take(4 * 1024 * 1024 + 1).read_to_end(&mut metadata)?;
        if metadata.len() > 4 * 1024 * 1024 {
            return Err(invalid("Bundle metadata too large"));
        }
    }
    let root: Value = serde_json::from_slice(&metadata).map_err(io::Error::other)?;
    if root["format"].as_str() != Some("YeGuo.DIY.Bundle")
        || !matches!(int(&root, "version"), Some(1 | 2))
    {
        return Err(invalid("不支持的自制部件合集版本。"));
    }
    let mut candidates = vec![];
    let mut total = 0u64;
    for item in root["items"]
        .as_array()
        .into_iter()
        .flatten()
        .filter(|v| v.is_object())
    {
        if candidates.len() >= MAX_ITEMS {
            return Err(invalid("一次最多导入500个素材。"));
        }
        let rel = item["package"]
            .as_str()
            .ok_or_else(|| invalid("Missing nested package"))?;
        if !yeguo_resource_pack::address::safe_entry(rel) {
            return Err(invalid("Unsafe nested package path"));
        }
        let mut entry = archive.by_name(rel)?;
        if entry.size() > MAX_PACKAGE {
            return Err(invalid("Nested package exceeds 128 MiB"));
        }
        total = total
            .checked_add(entry.size())
            .ok_or_else(|| invalid("Bundle size overflow"))?;
        // Prevent a small outer compressed archive from filling the user's disk.
        if total > MAX_TOTAL {
            return Err(invalid("Bundle exceeds 1 GiB extraction budget"));
        }
        let package = scratch.file("zip");
        let mut f = fs::File::create_new(&package)?;
        let n = io::copy(&mut entry.by_ref().take(MAX_PACKAGE + 1), &mut f)?;
        if n > MAX_PACKAGE || n != entry.size() {
            return Err(invalid("Nested package length mismatch"));
        }
        drop(f);
        let png = scratch.file("png");
        let info = yeguo_h5_package::extract_primary_png(&package, &png)?;
        let render = item["renderConfig"].as_object().map(|v| RenderSettings {
            cover_head: v.get("coverHead").and_then(Value::as_bool).unwrap_or(false),
            display_template: v
                .get("displaytemplate")
                .and_then(Value::as_bool)
                .unwrap_or(true),
            use_mask: v.get("useMask").and_then(Value::as_bool).unwrap_or(false),
            motion_name: v
                .get("motionName")
                .and_then(Value::as_str)
                .map(str::to_owned),
        });
        candidates.push(Candidate {
            package,
            png,
            name: text(item, "name").unwrap_or_else(|| fallback_name(paths, &info)),
            part: text(item, "part").or(info.part),
            sex: int(item, "sex").or(info.sex),
            code: info.code,
            yg: text(item, "ygCode").or(info.yg_code),
            render,
            auto_poses: item["autoGeneratedActionPoses"].as_bool().unwrap_or(false),
        });
    }
    Ok(candidates)
}
impl<P: Processor> DiyRoutes for DiyRoutesImpl<P> {
    fn single(
        &mut self,
        input: &Path,
        manifest: &Manifest,
        paths: &ResourcePaths,
        official: &[RegistryRecord],
    ) -> io::Result<String> {
        let code = manifest
            .code
            .as_deref()
            .filter(|s| !s.trim().is_empty())
            .ok_or_else(|| invalid("DIY H5 missing code"))?;
        let part = manifest
            .part
            .as_deref()
            .filter(|s| !s.trim().is_empty())
            .ok_or_else(|| invalid("DIY H5 missing part"))?;
        let scratch = Scratch::new(paths)?;
        let png = scratch.file("png");
        let info = yeguo_h5_package::extract_primary_png(input, &png)?;
        let sex = manifest.registration.sex.or(info.sex).unwrap_or(0);
        let name = manifest
            .name
            .as_deref()
            .filter(|s| !s.trim().is_empty())
            .or(info.name.as_deref())
            .unwrap_or(code);
        let keys = reserved(official);
        let g = diy_import::import(
            &mut self.processor,
            Request {
                png: &png,
                name,
                part,
                sex,
                data: &paths.data(),
                costumes: &paths.costume_cache(),
                official: &keys,
                source_package: Some(input),
                source_symbol: Some(code),
                source_yg: None,
                render: None,
                auto_generated_action_poses: false,
            },
        )?;
        if let Err(e) = files::refresh(&paths.data(), &paths.costume_cache()) {
            self.warnings
                .push(format!("自制部件已导入，但 yg 资源索引刷新失败：{e}"))
        }
        Ok(g.name)
    }
    fn bundle(
        &mut self,
        input: &Path,
        paths: &ResourcePaths,
        official: &[RegistryRecord],
    ) -> io::Result<BundleResult> {
        let scratch = Scratch::new(paths)?;
        let candidates = scan_bundle(input, &scratch, paths)?;
        let scanned = candidates.len();
        let mut imported = 0;
        let mut skipped = 0;
        let mut messages = vec![];
        let mut keys = reserved(official);
        for c in candidates {
            let (Some(part), Some(sex)) = (c.part, c.sex) else {
                skipped += 1;
                messages.push(format!(
                    "{}：未能识别部位或性别，请在导入前选择默认值。",
                    c.name
                ));
                continue;
            };
            let name = trunc_name(&c.name);
            let req = Request {
                png: &c.png,
                name: &name,
                part: &part,
                sex,
                data: &paths.data(),
                costumes: &paths.costume_cache(),
                official: &keys,
                source_package: Some(&c.package),
                source_symbol: Some(&c.code),
                source_yg: c.yg.as_deref(),
                render: c.render,
                auto_generated_action_poses: c.auto_poses,
            };
            match diy_import::import(&mut self.processor, req) {
                Ok(g) => {
                    keys.push(CostumeKey {
                        id: g.id,
                        serial: g.serial,
                        part: g.part,
                        sex: g.sex,
                    });
                    imported += 1
                }
                Err(e) => {
                    skipped += 1;
                    messages.push(format!("{}：{e}", c.name))
                }
            }
        }
        if imported > 0
            && let Err(e) = files::refresh(&paths.data(), &paths.costume_cache())
        {
            messages.push(format!("素材已加入本地图鉴，但 yg 资源索引导出失败：{e}"))
        }
        Ok(BundleResult {
            imported,
            skipped,
            scanned,
            messages,
        })
    }
    fn drain_warnings(&mut self) -> Vec<String> {
        std::mem::take(&mut self.warnings)
    }
}
