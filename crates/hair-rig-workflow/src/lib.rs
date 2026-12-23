use serde_json::Value;
use std::{
    fs, io,
    path::{Path, PathBuf},
};
use uuid::Uuid;
use yeguo_h5_package::RgbaImage;
use yeguo_hair_rig_adapter::{
    actor::{ActorPose, ActorReferences, decode_reference_canvas, encode_reference_canvas},
    encode_skia_png, generate_atlas,
};
use yeguo_hair_rig_core::{
    rig::ClothingRig,
    workflow::{self, Completion, GenerationToken},
};
use yeguo_studio_format::{
    pose,
    template::{self, ImportError, ImportedTemplate},
};
fn invalid(e: impl std::fmt::Debug) -> io::Error {
    io::Error::new(io::ErrorKind::InvalidData, format!("{e:?}"))
}
pub fn refresh(
    doc: ImportedTemplate,
    actor: &ActorReferences,
) -> Result<ImportedTemplate, ImportError> {
    pose::refresh_actor_references(
        doc,
        |body| {
            let img = decode_reference_canvas(body)?;
            Ok((
                actor.reference_mask(&img, 181, 86, 3)?,
                actor.reference_mask(&img, 181, 172, 7)?,
            ))
        },
        |body, front, back, p| {
            let pose = ActorPose {
                component: p.component.into(),
                x: u32::try_from(p.x).map_err(invalid)?,
                front_row: u32::try_from(p.front_row).map_err(invalid)?,
                back_row: u32::try_from(p.back_row).map_err(invalid)?,
            };
            let mut image = decode_reference_canvas(body)?;
            actor.replace_reference(&mut image, front, 181, 86, 3, &pose)?;
            actor.replace_reference(&mut image, back, 181, 172, 7, &pose)?;
            Ok(encode_reference_canvas(body, &image)?)
        },
    )
}
pub struct Draft {
    pub project: PathBuf,
    pub generated_frames: u32,
}
pub struct TemplateInput {
    pub ase: Vec<u8>,
    pub manifest: Value,
}
/// The host provides canonical asset/template selection and shared legacy-decoded neutral RGBA.
pub fn create(
    neutral: &RgbaImage,
    workspace: &Path,
    source_manifest: &Path,
    name: &str,
    preset: &ClothingRig,
    actor: &ActorReferences,
    load_template: impl FnOnce(&str, i32) -> io::Result<TemplateInput>,
) -> io::Result<Draft> {
    let source: Value =
        serde_json::from_slice(&fs::read(source_manifest)?).map_err(io::Error::other)?;
    let part = source["part"]
        .as_str()
        .ok_or_else(|| invalid("missing part"))?;
    let sex = if source["sex"].as_str() == Some("m") {
        1
    } else {
        2
    };
    let (atlas, count) = generate_atlas(neutral, part, preset)?;
    let png = encode_skia_png(&atlas)?;
    let t = load_template(part, sex)?;
    let imported =
        template::import_template(&t.ase, t.manifest, part, 700, 840, atlas.as_raw(), &png)
            .map_err(invalid)?;
    let appended = pose::append_poses(imported, atlas.as_raw()).map_err(invalid)?;
    let mut doc = refresh(appended, actor).map_err(invalid)?;
    let absolute = std::path::absolute(source_manifest)?;
    doc.manifest["generatedActions"] =
        workflow::generated_actions_metadata(name, &absolute.to_string_lossy());
    // Prepare complete valid outputs before publishing to a unique new directory.
    let base = workspace.join("GeneratedActions");
    fs::create_dir_all(&base)?;
    let id = Uuid::new_v4().simple().to_string();
    let temp = base.join(format!(".{id}.tmp"));
    let folder = base.join(id);
    fs::create_dir(&temp)?;
    let result = (|| {
        fs::write(temp.join("生成动作图集.png"), png)?;
        fs::write(temp.join("动作草稿.ase"), doc.ase)?;
        fs::write(
            temp.join("动作草稿.yeguo.json"),
            serde_json::to_vec_pretty(&doc.manifest).map_err(io::Error::other)?,
        )?;
        fs::rename(&temp, &folder)?;
        Ok(Draft {
            project: folder.join("动作草稿.ase"),
            generated_frames: count,
        })
    })();
    if result.is_err() {
        let _ = fs::remove_dir_all(&temp);
    }
    result
}
#[derive(Debug, Clone)]
pub struct EditorState {
    pub bridge_id: u64,
    pub document_id: i64,
    pub generation: i64,
    pub frame: i32,
    pub session_project: bool,
    pub project: PathBuf,
}
impl EditorState {
    fn token(&self) -> GenerationToken {
        GenerationToken {
            bridge_id: self.bridge_id,
            document_id: self.document_id,
            edit_generation: self.generation,
            source_frame: self.frame,
        }
    }
}
pub trait EditorPort {
    fn state(&mut self) -> io::Result<EditorState>;
    fn command(&mut self, cmd: &str, arg: &str) -> io::Result<()>;
    fn immutable_snapshot(&mut self) -> io::Result<PathBuf>;
    fn export_neutral(&mut self, manifest: &Path, snapshot: &Path) -> io::Result<PathBuf>;
    fn create_draft(&mut self, neutral: &Path, manifest: &Path, title: &str) -> io::Result<Draft>;
    fn cleanup_snapshot(&mut self, snapshot: &Path);
    fn bind_and_sync(&mut self) -> io::Result<()>;
    fn final_sync(&mut self);
}
pub enum Generated {
    Open(Draft),
    Retained(Draft),
}
fn same(token: GenerationToken, s: &EditorState) -> bool {
    token.still_matches(s.bridge_id, s.document_id, s.generation)
}
pub fn generate(port: &mut impl EditorPort) -> io::Result<Generated> {
    let result = generate_inner(port);
    port.final_sync();
    result
}
fn generate_inner(port: &mut impl EditorPort) -> io::Result<Generated> {
    port.command("stop", "")?;
    port.command("transform-commit", "")?;
    let initial = port.state()?;
    let token = initial.token();
    let manifest = initial.project.with_extension("yeguo.json");
    if !initial.session_project || !manifest.is_file() {
        return Err(invalid("no template mapping"));
    }
    let mut snapshot = None;
    let result = (|| {
        port.command("frame", "1")?;
        port.command("snapshot", "")?;
        if !same(token, &port.state()?) {
            return Err(invalid("project changed"));
        }
        let copy = port.immutable_snapshot()?;
        snapshot = Some(copy.clone());
        let neutral = port.export_neutral(&manifest, &copy)?;
        let draft = port.create_draft(
            &neutral,
            &manifest,
            &initial
                .project
                .file_stem()
                .unwrap_or_default()
                .to_string_lossy(),
        )?;
        let now = port.state()?;
        if token.completed(now.bridge_id, now.document_id, now.generation)
            == Completion::KeepDraftWithoutSwitch
        {
            return Ok(Generated::Retained(draft));
        }
        port.command("frame", &token.source_frame.to_string())?;
        let hex = draft
            .project
            .to_string_lossy()
            .as_bytes()
            .iter()
            .map(|x| format!("{x:02X}"))
            .collect::<String>();
        port.command("open-document", &hex)?;
        port.bind_and_sync()?;
        port.command("zoom", "fit")?;
        Ok(Generated::Open(draft))
    })();
    if let Some(p) = snapshot {
        port.cleanup_snapshot(&p)
    }
    if result.is_err()
        && let Ok(s) = port.state()
        && let Some(f) = token.restore_frame_on_error(s.bridge_id, s.document_id, s.generation)
    {
        let _ = port.command("frame", &f.to_string());
    }
    result
}
