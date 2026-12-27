use base64::{Engine, engine::general_purpose::STANDARD};
use serde_json::{Value, json};
use std::{
    fs, io,
    path::{Path, PathBuf},
    sync::OnceLock,
};
use yeguo_hair_rig_adapter::actor::ActorReferences;
use yeguo_raster::{decode_image, decode_studio, encode_png};
use yeguo_studio_format::{
    pose, reference,
    template::{self, ImportedTemplate},
};
#[derive(Debug, Clone, PartialEq, Eq)]
pub struct AssetCopy {
    pub path: PathBuf,
    pub name: String,
    pub part: Option<String>,
    pub sex: i32,
    pub is_template: bool,
}
fn invalid(e: impl std::fmt::Debug) -> io::Error {
    io::Error::new(io::ErrorKind::InvalidData, format!("{e:?}"))
}
fn stem(p: &Path) -> String {
    p.file_stem()
        .unwrap_or_default()
        .to_string_lossy()
        .into_owned()
}
fn text_path(p: &Path) -> String {
    p.to_string_lossy().into_owned()
}
fn sidecar(p: &Path) -> PathBuf {
    p.with_extension("yeguo.json")
}
fn supports_part(p: &str) -> bool {
    yeguo_diy_core::PARTS.contains(&p)
}
pub fn animation_code(path: &Path) -> Option<String> {
    static REG: OnceLock<regex::Regex> = OnceLock::new();
    REG.get_or_init(|| {
        regex::Regex::new(r"(?i)[mfu]_(?:cset|hair|clot|pant|coat|hats|bear|glas|mask|wing)\d+")
            .unwrap()
    })
    .find_iter(&text_path(path).replace('\\', "/"))
    .last()
    .map(|m| m.as_str().to_lowercase())
}
fn clean_stem(name: &str) -> String {
    let s: String = name
        .chars()
        .map(|c| {
            if c.is_control() || "<>:\"/\\|?*".contains(c) {
                '_'
            } else {
                c
            }
        })
        .collect();
    let s = s.trim().trim_end_matches('.');
    let mut count = 0;
    let s: String = s
        .chars()
        .take_while(|c| {
            count += c.len_utf16();
            count <= 60
        })
        .collect();
    if s.is_empty() { "素材".into() } else { s }
}
fn load_doc(p: &Path) -> io::Result<ImportedTemplate> {
    Ok(ImportedTemplate {
        ase: fs::read(p)?,
        manifest: serde_json::from_slice(&fs::read(sidecar(p))?).map_err(invalid)?,
    })
}
fn store_doc(p: &Path, doc: ImportedTemplate) -> io::Result<()> {
    fs::write(p, doc.ase)?;
    fs::write(
        sidecar(p),
        serde_json::to_vec_pretty(&doc.manifest).map_err(invalid)?,
    )?;
    Ok(())
}
/// Animation decoding is an explicit port; None means the implementation determined there is no animation.
/// A missing/unconnected implementation must return Unsupported for an uninspected source, not silently flatten it.
pub trait AnimationSource {
    fn try_create(
        &mut self,
        source: &Path,
        primary: &Path,
        code: Option<&str>,
        part: &str,
        sex: i32,
    ) -> io::Result<Option<ImportedTemplate>>;
}
pub mod animation;
pub struct TemplateEngine<'a, A> {
    pub app: &'a Path,
    pub source_root: &'a Path,
    pub actor: Option<&'a ActorReferences>,
    pub animation: A,
}
impl<A: AnimationSource> TemplateEngine<'_, A> {
    fn static_template(
        &self,
        primary: &Path,
        part: &str,
        sex: i32,
    ) -> io::Result<ImportedTemplate> {
        let name = format!(
            "yeguo_{part}_{}_compact.ase",
            if sex == 1 { "m" } else { "f" }
        );
        let paths = [
            self.app.join("PicaTemplate").join(&name),
            self.source_root
                .join("Tools/PicaTemplate/output")
                .join(&name),
        ];
        let template = paths.iter().find(|p| p.is_file()).ok_or_else(|| {
            io::Error::new(io::ErrorKind::NotFound, "classified template unavailable")
        })?;
        let old = load_doc(template)?;
        let bytes = fs::read(primary)?;
        let atlas = decode_image(&bytes)?;
        template::import_template(
            &old.ase,
            old.manifest,
            part,
            atlas.width() as usize,
            atlas.height() as usize,
            atlas.as_raw(),
            &bytes,
        )
        .map_err(invalid)
    }
    fn append(&self, doc: ImportedTemplate) -> io::Result<ImportedTemplate> {
        let part = doc.manifest["part"].as_str().unwrap_or("");
        if !matches!(part, "clot" | "coat" | "cset" | "pant")
            || !doc.manifest["poseFrames"].is_null()
        {
            return Ok(doc);
        }
        let png = STANDARD
            .decode(
                doc.manifest["baseAtlasPng"]
                    .as_str()
                    .ok_or_else(|| invalid("base atlas missing"))?,
            )
            .map_err(invalid)?;
        let img = decode_image(&png)?;
        pose::append_poses(doc, img.as_raw()).map_err(invalid)
    }
    fn finish(&self, doc: ImportedTemplate) -> io::Result<ImportedTemplate> {
        let doc = if doc.manifest["poseFrames"]
            .as_array()
            .is_some_and(|v| !v.is_empty())
            && doc.manifest["actorPoseReferenceVersion"].as_i64() != Some(1)
        {
            let actor = self.actor.ok_or_else(|| {
                io::Error::new(io::ErrorKind::NotFound, "actor reference port missing")
            })?;
            yeguo_hair_rig_workflow::refresh(doc, actor).map_err(invalid)?
        } else {
            doc
        };
        pose::share_portrait_cels(doc).map_err(invalid)
    }
}
pub fn prepare<A: AnimationSource>(
    source: &Path,
    workspace: &Path,
    name: Option<&str>,
    part: Option<&str>,
    mut sex: i32,
    engine: &mut TemplateEngine<'_, A>,
) -> io::Result<AssetCopy> {
    if !source.is_file() {
        return Err(io::Error::new(
            io::ErrorKind::NotFound,
            "source file missing",
        ));
    }
    let ext = source
        .extension()
        .and_then(|s| s.to_str())
        .unwrap_or("")
        .to_ascii_lowercase();
    if !reference::supports(&text_path(source)) {
        return Err(invalid("unsupported asset extension"));
    }
    let folder = workspace
        .join("ImportedAssets")
        .join(uuid::Uuid::new_v4().simple().to_string());
    fs::create_dir_all(&folder)?;
    let mut part = part.map(str::to_owned);
    let explicit = part.is_some();
    let mut name = name.map(str::to_owned);
    let result = (|| {
        let standard = if ext == "png" {
            let img = decode_image(&fs::read(source)?)?;
            img.dimensions() == (700, 840)
        } else {
            false
        };
        let mut code = animation_code(source);
        if part.is_none() && standard {
            let (p, s) = yeguo_diy_manage_batch::infer(&text_path(source));
            part = p;
            sex = s.unwrap_or(sex);
            if part.is_none()
                && let Some(c) = &code
            {
                let (p, s) = yeguo_diy_manage_batch::infer(&format!("{c}.png"));
                part = p;
                sex = s.unwrap_or(sex);
            }
        }
        let mut target = folder.join(format!("material.{ext}"));
        let mut doc = None;
        if ext == "zip" {
            target = folder.join("material.png");
            let info = yeguo_h5_package::extract_primary_png(source, &target)?;
            code = Some(info.code.clone());
            if name.is_none() {
                name = Some(info.name.unwrap_or(info.code));
            }
            if part.is_none() {
                part = info.part;
            }
            if let Some(s) = info.sex.filter(|s| matches!(s, 1 | 2)) {
                sex = s;
            }
        } else {
            if matches!(ext.as_str(), "jpg" | "jpeg" | "bmp" | "webp") {
                target = folder.join("material.png");
                fs::write(&target, encode_png(&decode_image(&fs::read(source)?)?)?)?;
            } else {
                fs::copy(source, &target)?;
            }
            if matches!(ext.as_str(), "ase" | "aseprite") && sidecar(source).is_file() {
                let manifest: Value =
                    serde_json::from_slice(&fs::read(sidecar(source))?).map_err(invalid)?;
                if let Some((p, s)) = reference::template_kind(&manifest, supports_part) {
                    part = Some(p);
                    sex = i32::from(s);
                    doc = Some(ImportedTemplate {
                        ase: fs::read(&target)?,
                        manifest,
                    });
                }
            }
        }
        if doc.is_none()
            && matches!(ext.as_str(), "zip" | "png")
            && let Some(p) = part.as_deref().filter(|p| supports_part(p))
        {
            let converted = (|| {
                let mut out = if ext == "zip" || explicit {
                    engine
                        .animation
                        .try_create(source, &target, code.as_deref(), p, sex)?
                } else {
                    None
                };
                if out.is_none() && (ext == "zip" || standard) {
                    out = Some(engine.static_template(&target, p, sex)?);
                }
                out.map(|d| engine.append(d)).transpose()
            })();
            match converted {
                Ok(v) => doc = v,
                Err(e)
                    if ext == "png"
                        && !explicit
                        && matches!(
                            e.kind(),
                            io::ErrorKind::InvalidData | io::ErrorKind::NotFound
                        ) => {}
                Err(e) => return Err(e),
            }
        }
        let is_template = doc.is_some();
        let name = name.unwrap_or_else(|| stem(source));
        let final_ext = if is_template {
            "ase"
        } else {
            target.extension().and_then(|s| s.to_str()).unwrap_or("png")
        };
        let named = folder.join(format!("素材_{}.{final_ext}", clean_stem(&name)));
        if let Some(d) = doc {
            store_doc(&named, engine.finish(d)?)?;
            if matches!(ext.as_str(), "ase" | "aseprite") {
                fs::remove_file(&target)?;
            }
        } else {
            fs::rename(&target, &named)?;
        }
        fs::write(folder.join("source.json"),serde_json::to_vec_pretty(&json!({"version":1,"source":text_path(&std::path::absolute(source)?),"name":name,"part":part,"sex":sex,"scope":if is_template{"yeguo-template"}else{"source-image"},"originalUnchanged":true})).map_err(invalid)?)?;
        Ok(AssetCopy {
            path: named,
            name,
            part,
            sex,
            is_template,
        })
    })();
    if result.is_err() {
        let _ = fs::remove_dir_all(&folder);
    }
    result
}
pub fn prepare_reference(source: &Path, workspace: &Path, sex: i32) -> io::Result<AssetCopy> {
    if !reference::supports_reference(&text_path(source)) {
        return Err(invalid("unsupported reference extension"));
    }
    let img = decode_studio(&fs::read(source)?)?;
    let copy = yeguo_studio_files::reference_files::prepare_reference_from_rgba(
        workspace,
        &stem(source),
        sex,
        img.width() as i32,
        img.height() as i32,
        img.as_raw(),
    )?;
    Ok(AssetCopy {
        path: copy.path,
        name: copy.name,
        part: None,
        sex: copy.sex,
        is_template: false,
    })
}
