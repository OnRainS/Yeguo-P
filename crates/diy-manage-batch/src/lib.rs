use regex::Regex;
use std::{
    collections::HashSet,
    fs,
    io::{self, Read},
    path::{Path, PathBuf},
    sync::OnceLock,
};
use uuid::Uuid;
use yeguo_diy_core::{Garment, RenderSettings};
use yeguo_diy_files as files;
pub const MAX_FILES: usize = 500;
pub const MAX_PNG_BYTES: u64 = 16 * 1024 * 1024;
pub const MAX_ZIP_ENTRIES: usize = 1024;
pub const MAX_ZIP_BYTES: u64 = 128 * 1024 * 1024;

fn invalid(msg: impl Into<String>) -> io::Error {
    io::Error::new(io::ErrorKind::InvalidData, msg.into())
}

#[derive(Debug, Clone, PartialEq, Eq)]
pub struct BatchCandidate {
    pub path: PathBuf,
    pub name: String,
    pub part: Option<String>,
    pub sex: Option<i32>,
    pub source: String,
    pub package_path: Option<PathBuf>,
    pub package_code: Option<String>,
    pub yg_code: Option<String>,
    pub render_settings: Option<RenderSettings>,
    pub auto_generated_action_poses: bool,
}
fn stem(filename: &str) -> &str {
    let f = filename.rsplit(['/', '\\']).next().unwrap_or("");
    f.rsplit_once('.').map_or(f, |(s, _)| s)
}
fn pattern() -> &'static Regex {
    static RE: OnceLock<Regex> = OnceLock::new();
    RE.get_or_init(|| Regex::new(r"(?i)(?:^|[_\s\-])(?<sex>[mfu])[_\-](?<part>cset|hair|clot|pant|coat|hats|bear|glas|mask|wing)(?<serial>[\p{Nd}&&\u{0000}-\u{FFFF}]+)(?:$|[_\s\-])").expect("fixed regex"))
}
pub fn infer(filename: &str) -> (Option<String>, Option<i32>) {
    let padded = format!("_{}_", stem(filename));
    if let Some(m) = pattern().captures(&padded) {
        (
            Some(m["part"].to_ascii_lowercase()),
            Some(match m["sex"].to_ascii_lowercase().as_str() {
                "m" => 1,
                "f" => 2,
                _ => 0,
            }),
        )
    } else {
        (None, None)
    }
}
pub fn display_name(filename: &str) -> String {
    let s = stem(filename);
    let padded = format!("_{s}_");
    if let Some(m) = pattern().captures(&padded).and_then(|c| c.name("serial")) {
        let i = m.end() - 1;
        if i < s.len() {
            let n = s[i..].trim_start_matches(['_', ' ', '-']);
            if !n.trim().is_empty() {
                return n.into();
            }
        }
    }
    s.into()
}
fn loose_candidate(path: PathBuf, name: String, filename: &str, source: String) -> BatchCandidate {
    let (part, sex) = infer(filename);
    BatchCandidate {
        path,
        name,
        part,
        sex,
        source,
        package_path: None,
        package_code: None,
        yg_code: None,
        render_settings: None,
        auto_generated_action_poses: false,
    }
}
fn check_limit(size: usize) -> io::Result<()> {
    if size > MAX_FILES {
        Err(invalid("一次最多导入500个素材。"))
    } else {
        Ok(())
    }
}
/// Package ZIPs are delegated to the single H5/bundle scanner provided by the application adapter.
/// Its max count is enforced here across mixed inputs; no duplicate H5 metadata implementation.
pub fn scan(
    files: impl IntoIterator<Item = PathBuf>,
    temp: &Path,
    mut scan_packages: impl FnMut(&Path, &Path) -> io::Result<Vec<BatchCandidate>>,
) -> io::Result<Vec<BatchCandidate>> {
    fs::create_dir_all(temp)?;
    let mut result = vec![];
    let mut seen = HashSet::new();
    for file in files {
        let label = file.to_string_lossy();
        if !seen.insert(label.to_lowercase()) || !file.is_file() {
            continue;
        }
        let name = file.file_name().unwrap_or_default().to_string_lossy();
        match file
            .extension()
            .unwrap_or_default()
            .to_string_lossy()
            .to_ascii_lowercase()
            .as_str()
        {
            "png" => result.push(loose_candidate(
                file.clone(),
                display_name(&name),
                &name,
                label.into_owned(),
            )),
            "zip" => {
                if fs::metadata(&file)?.len() > MAX_ZIP_BYTES {
                    return Err(invalid(format!("ZIP 素材包不能超过 128MB：{name}")));
                }
                let mut zip = zip::ZipArchive::new(fs::File::open(&file)?)
                    .map_err(|e| invalid(e.to_string()))?;
                if zip.len() > MAX_ZIP_ENTRIES {
                    return Err(invalid(format!("ZIP 文件条目过多：{name}")));
                }
                if zip
                    .file_names()
                    .any(|n| n == "data.json" || n == "yeguo_bundle.json")
                {
                    drop(zip);
                    result.extend(scan_packages(&file, temp)?);
                } else {
                    for i in 0..zip.len() {
                        let mut entry = zip.by_index(i).map_err(|e| invalid(e.to_string()))?;
                        let rel = entry.name().to_owned();
                        let entry_name = rel.rsplit(['/', '\\']).next().unwrap_or("");
                        if !entry_name.to_ascii_lowercase().ends_with(".png") {
                            continue;
                        }
                        if entry.size() > MAX_PNG_BYTES {
                            return Err(invalid(format!("素材图片超过16MB：{entry_name}")));
                        }
                        check_limit(result.len() + 1)?;
                        let target = temp.join(format!("{}.png", Uuid::new_v4().simple()));
                        let mut out = fs::OpenOptions::new()
                            .create_new(true)
                            .write(true)
                            .open(&target)?;
                        let count =
                            io::copy(&mut entry.by_ref().take(MAX_PNG_BYTES + 1), &mut out)?;
                        if count > MAX_PNG_BYTES {
                            drop(out);
                            let _ = fs::remove_file(&target);
                            return Err(invalid("ZIP 解压图片超过16MB。"));
                        }
                        result.push(loose_candidate(
                            target,
                            stem(entry_name).into(),
                            entry_name,
                            format!("{label} / {rel}"),
                        ));
                    }
                }
            }
            "psc" => {
                return Err(invalid(
                    "不支持 .psc 专有容器。请上传皮卡堂官方 H5 ZIP 或符合标准尺寸的 PNG 图集。",
                ));
            }
            _ => {
                return Err(invalid(
                    "文件格式不受支持。请上传 PNG 图集、官方 H5 ZIP，或 YeGuo 自制合集 ZIP。",
                ));
            }
        }
        check_limit(result.len())?;
    }
    Ok(result)
}
fn head_part(part: Option<&str>) -> bool {
    part.is_some_and(|p| {
        ["hair", "hats", "bear", "glas", "mask"]
            .iter()
            .any(|x| x.eq_ignore_ascii_case(p))
    })
}
fn dimensions(path: &Path) -> Option<(u32, u32)> {
    let b = fs::read(path).ok()?;
    let img = yeguo_h5_package::decode_image(&b).ok()?;
    Some(img.dimensions())
}
pub fn describe_format(path: &Path, part: Option<&str>) -> String {
    let Some((w, h)) = dimensions(path) else {
        return "无法解码 PNG 图片".into();
    };
    let description = match (w, h) {
        (700, 780..=1024) => "标准 H5 分层图集，可导入",
        (160, 60) if head_part(part) => "四方向头部图集，可导入",
        (160, 60) => "四方向头部图集，请先选择发型、帽子、发饰、眼饰或面饰",
        (100, 150) => "单帧角色图，不是完整分层图集；需要原始素材",
        (40, 60) => "单张方向帧，请提供对应的其他方向及图层",
        _ => "不是已支持的 H5 标准图集，请使用原始分层 PNG 或 H5 ZIP",
    };
    format!("{w}×{h}：{description}")
}
pub fn valid_atlas(path: &Path, part: Option<&str>) -> bool {
    if !fs::metadata(path).is_ok_and(|m| m.len() <= MAX_PNG_BYTES) {
        return false;
    }
    match dimensions(path) {
        Some((700, 780..=1024)) => true,
        Some((160, 60)) => part.is_none() || head_part(part),
        _ => false,
    }
}
#[derive(Debug, Clone, PartialEq, Eq)]
pub struct ManageResult {
    pub item: Garment,
    /// Local ID removed from favorites and the rendered DIY catalog only after commit.
    pub removed_id: Option<i32>,
    pub backup: Option<PathBuf>,
    pub manifest_warning: Option<String>,
}
fn refresh(data: &Path, costumes: &Path) -> Option<String> {
    files::refresh(data, costumes)
        .err()
        .map(|e| format!("；但自制资源映射刷新失败：{e}"))
}
/// The application serializes writes to DIY state. Index refresh failure is non-fatal.
pub fn rename(
    data: &Path,
    costumes: &Path,
    id: i32,
    name: &str,
) -> io::Result<Option<ManageResult>> {
    let mut items = files::load(data)?;
    let Some(item) = items.iter_mut().find(|x| x.id == id) else {
        return Ok(None);
    };
    let name = name.trim();
    if name.is_empty() || name.encode_utf16().count() > 60 {
        return Err(invalid("名称必须为 1～60 个字符"));
    }
    item.name = name.into();
    let item = item.clone();
    files::save(data, &items)?;
    Ok(Some(ManageResult {
        item,
        removed_id: None,
        backup: None,
        manifest_warning: refresh(data, costumes),
    }))
}
/// Timestamp comes from the clock adapter in the original UTC yyyyMMddHHmmssfff form.
pub fn delete(
    data: &Path,
    costumes: &Path,
    id: i32,
    timestamp: &str,
) -> io::Result<Option<ManageResult>> {
    let mut items = files::load(data)?;
    let Some(index) = items.iter().position(|x| x.id == id) else {
        return Ok(None);
    };
    if timestamp.len() != 17 || !timestamp.bytes().all(|b| b.is_ascii_digit()) {
        return Err(invalid("invalid UTC backup timestamp"));
    }
    let item = items.remove(index);
    let code = yeguo_diy_core::code(&item);
    let original = costumes.join(&code);
    let backups = data.join("diy_deleted_backups");
    fs::create_dir_all(&backups)?;
    let moved = backups.join(format!("{code}_{timestamp}"));
    let backup = if original.is_dir() {
        if moved.exists() {
            return Err(io::Error::new(
                io::ErrorKind::AlreadyExists,
                "backup already exists",
            ));
        }
        fs::rename(&original, &moved)?;
        Some(moved)
    } else {
        None
    };
    if let Err(e) = files::save(data, &items) {
        if let Some(p) = &backup {
            fs::rename(p, &original)?
        }
        return Err(e);
    }
    Ok(Some(ManageResult {
        item,
        removed_id: Some(id),
        backup,
        manifest_warning: refresh(data, costumes),
    }))
}

#[derive(Debug, Clone, PartialEq, Eq, Default)]
pub struct BatchResult {
    pub imported: usize,
    pub skipped: usize,
    pub messages: Vec<String>,
}
fn trunc_name(name: &str) -> String {
    String::from_utf16_lossy(&name.encode_utf16().take(60).collect::<Vec<_>>())
}
/// Shared application batch entry for both loose PNGs and real extracted H5 package candidates.
/// Callers must resolve the category selection explicitly (no implicit current-category fallback).
pub fn import_candidates_with(
    processor: &mut impl files::import::Processor,
    candidates: &[BatchCandidate],
    fallback_part: Option<&str>,
    fallback_sex: Option<i32>,
    data: &Path,
    costumes: &Path,
    official: &[yeguo_diy_core::CostumeKey],
) -> BatchResult {
    let mut result = BatchResult::default();
    let mut reserved = official.to_vec();
    for candidate in candidates {
        let (Some(part), Some(sex)) = (
            candidate.part.as_deref().or(fallback_part),
            candidate.sex.or(fallback_sex),
        ) else {
            result.skipped += 1;
            result.messages.push(format!(
                "{}：未能识别部位或性别，请在导入前选择默认值。",
                candidate.name
            ));
            continue;
        };
        if !valid_atlas(&candidate.path, Some(part)) {
            result.skipped += 1;
            result.messages.push(format!(
                "{}：{}，已跳过。",
                candidate.name,
                describe_format(&candidate.path, Some(part))
            ));
            continue;
        }
        let attempt = (|| {
            if candidate.package_path.is_none() {
                let inspect = yeguo_atlas_files::inspect(&candidate.path, part)?;
                if !inspect.can_import_locally() {
                    return Err(invalid(inspect.summary()));
                }
                if !inspect.can_wear_in_simulator {
                    result
                        .messages
                        .push(format!("{}：{}", candidate.name, inspect.summary()))
                }
            }
            let name = trunc_name(&candidate.name);
            files::import::import(
                processor,
                files::import::Request {
                    png: &candidate.path,
                    name: &name,
                    part,
                    sex,
                    data,
                    costumes,
                    official: &reserved,
                    source_package: candidate.package_path.as_deref(),
                    source_symbol: candidate.package_code.as_deref(),
                    source_yg: candidate.yg_code.as_deref(),
                    render: candidate.render_settings.clone(),
                    auto_generated_action_poses: candidate.auto_generated_action_poses,
                },
            )
        })();
        match attempt {
            Ok(item) => {
                reserved.push(yeguo_diy_core::CostumeKey {
                    id: item.id,
                    serial: item.serial,
                    part: item.part,
                    sex: item.sex,
                });
                result.imported += 1;
            }
            Err(e) => {
                result.skipped += 1;
                let text = match e.to_string().as_str() {
                    "name length" => "名称须为 1–60 个字符。".into(),
                    "unsupported part" => "不支持的部件类型。".into(),
                    "invalid sex" => "性别设置无效。".into(),
                    "PNG required" => "首版只接受 PNG 图集。".into(),
                    "image >16MB" => "图片不能超过 16 MB。".into(),
                    "DuplicateCode" => {
                        "这个 yg 素材编号已存在。请不要重复导入同一个自制部件。".into()
                    }
                    "missing wearable frames" => "图集中未能提取可穿戴方向帧。".into(),
                    other => other.to_owned(),
                };
                result
                    .messages
                    .push(format!("{}：{}", candidate.name, text));
            }
        }
    }
    if result.imported > 0
        && let Err(e) = files::refresh(data, costumes)
    {
        result
            .messages
            .push(format!("素材已加入本地图鉴，但 yg 资源索引导出失败：{e}"))
    }
    result
}

pub fn import_candidates(
    candidates: &[BatchCandidate],
    fallback_part: Option<&str>,
    fallback_sex: Option<i32>,
    data: &Path,
    costumes: &Path,
    official: &[yeguo_diy_core::CostumeKey],
) -> BatchResult {
    import_candidates_with(
        &mut yeguo_diy_h5_bridge::H5Processor,
        candidates,
        fallback_part,
        fallback_sex,
        data,
        costumes,
        official,
    )
}
// Preserve callers of the previous loose-only entry without duplicating business rules.
pub use import_candidates as import_loose_candidates;
