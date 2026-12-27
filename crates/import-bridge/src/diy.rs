//! Actual DIY routing, with all allocation, image validation, processing and
//! serialization delegated to the existing DIY library/Processor.
use crate::DiyRoutes;
use batch::BatchCandidate;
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
use yeguo_diy_manage_batch as batch;
use yeguo_import_fs::{
    core::RegistryRecord,
    import::{BundleResult, Manifest},
    paths::ResourcePaths,
};
use yeguo_storage_fs::{managed, paths as safe};
use zip::ZipArchive;
const MAX_ITEMS: usize = batch::MAX_FILES;
const MAX_PACKAGE: u64 = batch::MAX_ZIP_BYTES;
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
}
fn scratch_file(scratch: &Path, ext: &str) -> PathBuf {
    scratch.join(format!("{}.{}", Uuid::new_v4().simple(), ext))
}
fn extract_primary(
    input: &Path,
    scratch: &Path,
) -> io::Result<(PathBuf, yeguo_h5_package::PackageImage)> {
    let png = scratch_file(scratch, "png");
    let info = yeguo_h5_package::extract_primary_png(input, &png)?;
    Ok((png, info))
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
fn scan_bundle(
    path: &Path,
    scratch: &Path,
    paths: &ResourcePaths,
) -> io::Result<Vec<BatchCandidate>> {
    if fs::metadata(path)?.len() > MAX_PACKAGE {
        return Err(invalid("Bundle exceeds 128 MiB"));
    }
    let mut archive = ZipArchive::new(fs::File::open(path)?)?;
    if archive.len() > batch::MAX_ZIP_ENTRIES {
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
        let package = scratch_file(scratch, "zip");
        let mut f = fs::File::create_new(&package)?;
        let n = io::copy(&mut entry.by_ref().take(MAX_PACKAGE + 1), &mut f)?;
        if n > MAX_PACKAGE || n != entry.size() {
            return Err(invalid("Nested package length mismatch"));
        }
        drop(f);
        let (png, info) = extract_primary(&package, scratch)?;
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
        candidates.push(BatchCandidate {
            package_path: Some(package),
            path: png,
            source: format!("{} / {}", path.display(), rel),
            name: text(item, "name").unwrap_or_else(|| fallback_name(paths, &info)),
            part: text(item, "part").or(info.part),
            sex: int(item, "sex").or(info.sex),
            package_code: Some(info.code),
            yg_code: text(item, "ygCode").or(info.yg_code),
            render_settings: render,
            auto_generated_action_poses: item["autoGeneratedActionPoses"]
                .as_bool()
                .unwrap_or(false),
        });
    }
    Ok(candidates)
}
/// Authoritative H5/DIY package preview scanner. The caller owns `scratch`
/// for the entire preview/import lifetime; never removes unrelated files.
pub fn scan_packages(
    input: &Path,
    scratch: &Path,
    paths: &ResourcePaths,
) -> io::Result<Vec<BatchCandidate>> {
    safe::reject_link_ancestors(scratch)?;
    fs::create_dir_all(scratch)?;
    if fs::metadata(input)?.len() > MAX_PACKAGE {
        return Err(invalid("Package exceeds 128 MiB"));
    }
    let archive = ZipArchive::new(fs::File::open(input)?)?;
    if archive.len() > batch::MAX_ZIP_ENTRIES {
        return Err(invalid("Package has too many entries"));
    }
    let bundle = archive.file_names().any(|name| name == "yeguo_bundle.json");
    let h5 = archive.file_names().any(|name| name == "data.json");
    drop(archive);
    if bundle {
        return scan_bundle(input, scratch, paths);
    }
    if !h5 {
        return Err(invalid("H5 package missing data.json"));
    }
    let (png, info) = extract_primary(input, scratch)?;
    let name = fallback_name(paths, &info);
    Ok(vec![BatchCandidate {
        path: png,
        name,
        part: info.part,
        sex: info.sex,
        source: input.display().to_string(),
        package_path: Some(input.to_path_buf()),
        package_code: Some(info.code),
        yg_code: info.yg_code,
        render_settings: None,
        auto_generated_action_poses: false,
    }])
}

/// Preview owns its private temporary directory through actual import and drops it
/// when the catalog closes. Files may be edited in-place only for metadata selection.
pub struct CatalogPreview {
    root: PathBuf,
    _scratch: Scratch,
    candidates: Vec<BatchCandidate>,
}
impl CatalogPreview {
    pub fn candidates(&self) -> &[BatchCandidate] {
        &self.candidates
    }
    /// Only selection metadata is editable. Package identity, paths, render and pose
    /// metadata are never reconstructed or dropped by the UI.
    pub fn edit_candidate(
        &mut self,
        index: usize,
        name: String,
        part: Option<String>,
        sex: Option<i32>,
    ) -> io::Result<()> {
        let item = self
            .candidates
            .get_mut(index)
            .ok_or_else(|| invalid("Invalid preview selection"))?;
        item.name = name;
        item.part = part;
        item.sex = sex;
        Ok(())
    }
}
impl<F: crate::MigrationFence, P: Processor> crate::ResourceImport<F, DiyRoutesImpl<P>> {
    /// Unified mixed PNG/H5/DIY bundle preview, using only the one H5 scanner.
    pub fn scan_diy_catalog(&self, files: &[PathBuf]) -> io::Result<CatalogPreview> {
        let scratch = Scratch::new(&self.paths)?;
        let candidates = batch::scan(files.iter().cloned(), &scratch.0, |path, temp| {
            scan_packages(path, temp, &self.paths)
        })?;
        Ok(CatalogPreview {
            root: self.paths.root.clone(),
            _scratch: scratch,
            candidates,
        })
    }
    /// The same exclusive mutable import service owns catalog changes and startup fence.
    pub fn import_diy_catalog(
        &mut self,
        preview: &CatalogPreview,
        selected: &[usize],
        fallback_part: Option<&str>,
        fallback_sex: Option<i32>,
        official: &[RegistryRecord],
    ) -> io::Result<batch::BatchResult> {
        self.pack.fence.wait()?;
        if preview.root != self.paths.root {
            return Err(invalid("Preview belongs to another catalog"));
        }
        let mut seen = std::collections::HashSet::new();
        if !selected.iter().all(|i| seen.insert(*i)) {
            return Err(invalid("Duplicate preview selection"));
        }
        let candidates = selected
            .iter()
            .map(|i| {
                preview
                    .candidates
                    .get(*i)
                    .cloned()
                    .ok_or_else(|| invalid("Invalid preview selection"))
            })
            .collect::<io::Result<Vec<_>>>()?;
        Ok(batch::import_candidates_with(
            &mut self.processor.diy.processor,
            &candidates,
            fallback_part,
            fallback_sex,
            &self.paths.data(),
            &self.paths.costume_cache(),
            &reserved(official),
        ))
    }
    pub fn rename_diy_catalog(
        &mut self,
        id: i32,
        name: &str,
    ) -> io::Result<Option<batch::ManageResult>> {
        self.pack.fence.wait()?;
        batch::rename(&self.paths.data(), &self.paths.costume_cache(), id, name)
    }
    pub fn delete_diy_catalog(
        &mut self,
        id: i32,
        timestamp: &str,
    ) -> io::Result<Option<batch::ManageResult>> {
        self.pack.fence.wait()?;
        batch::delete(
            &self.paths.data(),
            &self.paths.costume_cache(),
            id,
            timestamp,
        )
    }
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
        let (png, info) = extract_primary(input, &scratch.0)?;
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
        let candidates = scan_bundle(input, &scratch.0, paths)?;
        let scanned = candidates.len();
        let result = batch::import_candidates_with(
            &mut self.processor,
            &candidates,
            None,
            None,
            &paths.data(),
            &paths.costume_cache(),
            &reserved(official),
        );
        Ok(BundleResult {
            imported: result.imported,
            skipped: result.skipped,
            scanned,
            messages: result.messages,
        })
    }
    fn drain_warnings(&mut self) -> Vec<String> {
        std::mem::take(&mut self.warnings)
    }
}
