use crate::invalid;
use serde_json::{Value, json};
use std::{
    fs, io,
    path::{Path, PathBuf},
};
use uuid::Uuid;
use yeguo_diy_core::{self as core, CostumeKey, Garment, RenderSettings};
use yeguo_diy_files::{
    self as files,
    import::{Processor, Request as ImportRequest},
};
use yeguo_h5_package as h5;
use yeguo_pica_export_raster as raster;
#[derive(Debug, Clone, PartialEq, Eq)]
pub struct AnimationPlan {
    pub frame_count: i32,
    pub durations: Vec<i32>,
    pub original_frame: i32,
}
fn int(v: &Value) -> io::Result<i32> {
    v.as_i64()
        .and_then(|n| i32::try_from(n).ok())
        .ok_or_else(|| invalid("expected int32"))
}
impl AnimationPlan {
    pub fn parse(state: &Value) -> io::Result<Option<Self>> {
        let n = int(&state["frames"])?;
        if n <= 1 {
            return Ok(None);
        }
        // Bounded editor command count, explicitly fail rather than silently truncate.
        if n > 10000 {
            return Err(invalid("too many animation frames"));
        }
        let mut durations = if let Some(v) = state.get("durations") {
            v.as_array()
                .ok_or_else(|| invalid("durations"))?
                .iter()
                .take(n as usize)
                .map(|v| int(v).map(|x| x.clamp(100, 60000)))
                .collect::<io::Result<Vec<_>>>()?
        } else {
            vec![]
        };
        durations.resize(n as usize, 100);
        durations.truncate(n as usize);
        let original_frame = state
            .get("frame")
            .map(int)
            .transpose()?
            .unwrap_or(1)
            .clamp(1, n);
        Ok(Some(Self {
            frame_count: n,
            durations,
            original_frame,
        }))
    }
}
pub trait Bridge {
    fn directory(&self) -> &Path;
    fn select_frame(&mut self, one_based: i32) -> io::Result<()>;
    fn snapshot(&mut self) -> io::Result<()>;
    fn revision(&mut self) -> io::Result<i64>;
}
pub trait References {
    fn mask(&mut self, relative: &str) -> io::Result<h5::RgbaImage>;
    fn actor(&mut self, part: &str) -> io::Result<h5::RgbaImage>;
}
pub fn export_snapshot(
    meta: &Value,
    dir: &Path,
    mut index: i32,
    refs: &mut impl References,
) -> io::Result<Vec<u8>> {
    if dir.join("frame.txt").is_file() {
        index = fs::read_to_string(dir.join("frame.txt"))?
            .trim()
            .parse()
            .map_err(|_| invalid("invalid snapshot frame"))?;
    }
    let plan =
        yeguo_pica_export_plan::plan(meta, index, false).map_err(|e| invalid(&format!("{e:?}")))?;
    let layers = (0..plan.layer_names.len())
        .map(|i| {
            raster::snapshot_bgra(
                &fs::read(dir.join(format!("{i}.bgra")))?,
                plan.source_width,
                plan.source_height,
            )
        })
        .collect::<io::Result<Vec<_>>>()?;
    let refs = std::cell::RefCell::new(refs);
    raster::export_png(
        &plan,
        &layers,
        |relative| refs.borrow_mut().mask(relative),
        |img, part| {
            if yeguo_pica_export_plan::requires_action_reference(part) {
                let actor = refs.borrow_mut().actor(part)?;
                raster::action::expand_action_poses(img, part, &actor)?;
            }
            Ok(())
        },
    )
}
struct Alpha<'a>(&'a h5::RgbaImage);
impl yeguo_diy_atlas::AlphaImage for Alpha<'_> {
    fn dimensions(&self) -> (u32, u32) {
        self.0.dimensions()
    }
    fn alpha(&self, x: u32, y: u32) -> u8 {
        self.0.get_pixel(x, y).0[3]
    }
}
pub struct H5Processor;
impl Processor for H5Processor {
    fn supported_image(&mut self, png: &Path, part: &str) -> io::Result<bool> {
        Ok(h5::is_supported_image(&fs::read(png)?, part))
    }
    fn process_loose(
        &mut self,
        png: &Path,
        code: &str,
        part: &str,
        dest: &Path,
        use_mask: bool,
    ) -> io::Result<()> {
        h5::process_loose_image(png, code, part, dest, use_mask)
    }
    fn process_package(
        &mut self,
        zip: &Path,
        code: &str,
        part: &str,
        dest: &Path,
        use_mask: bool,
        source_code: Option<&str>,
    ) -> io::Result<()> {
        h5::process_official_zip_to_dir(zip, code, part, dest, use_mask, source_code)
    }
    fn create_single_package(
        &mut self,
        e: &Garment,
        costumes: &Path,
        dest: &Path,
    ) -> io::Result<()> {
        let item = h5::BundleItem {
            id: e.id,
            serial: e.serial,
            sex: e.sex,
            part: e.part.clone(),
            name: e.name.clone(),
            yg_code: e.yg_code.clone(),
            cover_head: e.render.cover_head,
            display_template: e.render.display_template,
            use_mask: e.render.use_mask,
            motion_name: e.render.motion_name.clone(),
            animation_durations: e.animation_durations.clone(),
            auto_generated_action_poses: e.auto_generated_action_poses,
            code: core::code(e),
            workshop_yg_code: core::public_code(e),
        };
        h5::create_single_package(&item, costumes, dest)
    }
}
pub struct PublishRequest<'a> {
    pub name: &'a str,
    pub part: &'a str,
    pub sex: i32,
    pub manifest: &'a Path,
    pub source_project: &'a Path,
    pub workshop: &'a Path,
    pub data: &'a Path,
    pub costumes: &'a Path,
    pub reserved: &'a [CostumeKey],
    pub state: &'a Value,
    pub session_open: bool,
}
#[derive(Debug)]
pub struct Outcome {
    pub garment: Garment,
    pub frame_count: i32,
    pub incomplete_frames: i32,
    pub export_dir: PathBuf,
    pub restore_error: Option<String>,
    pub cleanup_error: Option<String>,
}
#[derive(Debug)]
pub struct Failure {
    pub primary: io::Error,
    pub rollback_errors: Vec<String>,
    pub restore_error: Option<String>,
    pub cleanup_error: Option<String>,
}
impl From<io::Error> for Failure {
    fn from(primary: io::Error) -> Self {
        Self {
            primary,
            rollback_errors: vec![],
            restore_error: None,
            cleanup_error: None,
        }
    }
}
// Caller serializes mutations of DIY library and workshop across processes, same requirement as DIY import.
pub fn publish(
    req: PublishRequest<'_>,
    bridge: &mut impl Bridge,
    refs: &mut impl References,
) -> Result<Option<Outcome>, Failure> {
    if !req.session_open {
        return Ok(None);
    }
    let Some(plan) = AnimationPlan::parse(req.state)? else {
        return Ok(None);
    };
    let meta: Value = serde_json::from_slice(&fs::read(req.manifest)?).map_err(io::Error::other)?;
    let approximate = meta["motionExpansion"].as_str() == Some("auto-reference-poses-v1");
    let source = req
        .source_project
        .file_name()
        .and_then(|n| n.to_str())
        .ok_or_else(|| invalid("source project name"))?;
    let stem = req
        .source_project
        .file_stem()
        .and_then(|n| n.to_str())
        .ok_or_else(|| invalid("source project stem"))?;
    fs::create_dir_all(req.workshop)?;
    let work = req
        .workshop
        .join(format!(".animation-publish-{}", Uuid::new_v4().simple()));
    fs::create_dir(&work)?;
    let atlas_dir = work.join("atlases");
    let export_dir = req.workshop.join(format!("{stem}_animation_frames"));
    let mut created: Option<Garment> = None;
    let mut previous = None;
    let mut exported: Vec<(PathBuf, Option<PathBuf>)> = vec![];
    let mut export_dir_created = false;
    let result = (|| -> io::Result<Outcome> {
        fs::create_dir(&atlas_dir)?;
        let mut atlas = Vec::new();
        let mut any = false;
        let mut incomplete = 0;
        let mut revision = 0;
        for i in 0..plan.frame_count {
            bridge.select_frame(i + 1)?;
            bridge.snapshot()?;
            let current = bridge.revision()?;
            if current <= 0 || current <= revision {
                return Err(invalid("missing or stale snapshot revision"));
            }
            revision = current;
            let snapshot = bridge.directory().join(format!("snapshot-{current}"));
            if !snapshot.is_dir() {
                return Err(invalid("missing snapshot directory"));
            }
            let bytes = export_snapshot(&meta, &snapshot, i, refs)?;
            let image = h5::decode_image(&bytes)?;
            let check = yeguo_diy_atlas::inspect(&Alpha(&image), req.part, bytes.len() as u64)
                .map_err(|e| invalid(&format!("{e:?}")))?;
            if !check.valid_format {
                return Err(invalid("invalid frame atlas"));
            }
            any |= check.has_art;
            if !check.can_wear_in_simulator {
                incomplete += 1;
            }
            let p = atlas_dir.join(format!("{i:02}.png"));
            fs::write(&p, bytes)?;
            atlas.push(p);
        }
        if !any {
            return Err(invalid("all frames blank"));
        }
        previous = Some(files::load(req.data)?);
        let motion = format!("yg_motion_{}", Uuid::new_v4().simple());
        let g = files::import::import(
            &mut H5Processor,
            ImportRequest {
                png: &atlas[0],
                name: req.name,
                part: req.part,
                sex: req.sex,
                data: req.data,
                costumes: req.costumes,
                official: req.reserved,
                source_package: None,
                source_symbol: None,
                source_yg: None,
                render: Some(RenderSettings {
                    cover_head: false,
                    display_template: true,
                    use_mask: false,
                    motion_name: Some(motion.clone()),
                }),
                auto_generated_action_poses: approximate,
            },
        )?;
        created = Some(g.clone());
        let dest = req.costumes.join(core::code(&g));
        for (i, p) in atlas.iter().enumerate() {
            let cropped = h5::extract_animation_frame(&fs::read(p)?, req.part)?;
            fs::write(
                dest.join(yeguo_studio_core::motion::frame_file_name(i as i32 + 1)),
                h5::encode_png(&cropped)?,
            )?;
        }
        let mut items = files::load(req.data)?;
        let saved = items
            .iter_mut()
            .find(|x| x.id == g.id)
            .ok_or_else(|| invalid("new item missing in index"))?;
        saved.render.motion_name = Some(motion.clone());
        saved.animation_durations = Some(plan.durations.clone());
        let garment = saved.clone();
        files::save(req.data, &items)?;
        fs::write(dest.join("animation.json"),serde_json::to_vec_pretty(&json!({"motionName":motion,"frameCount":plan.frame_count,"durations":plan.durations,"sourceProject":source})).map_err(io::Error::other)?)?;
        if !export_dir.exists() {
            fs::create_dir(&export_dir)?;
            export_dir_created = true;
        }
        for (i, p) in atlas.iter().enumerate() {
            let target = export_dir.join(format!("{i:02}.png"));
            let backup = if target.exists() {
                if !fs::symlink_metadata(&target)?.file_type().is_file() {
                    return Err(invalid("existing export is not a regular file"));
                }
                let backup = work.join(format!("backup-{i}.png"));
                fs::rename(&target, &backup)?;
                Some(backup)
            } else {
                None
            };
            exported.push((target.clone(), backup));
            fs::copy(p, target)?;
        }
        files::refresh(req.data, req.costumes)?;
        Ok(Outcome {
            garment,
            frame_count: plan.frame_count,
            incomplete_frames: incomplete,
            export_dir: export_dir.clone(),
            restore_error: None,
            cleanup_error: None,
        })
    })();
    let mut rollback_errors = vec![];
    if result.is_err() {
        for (target, backup) in exported.into_iter().rev() {
            if target.exists()
                && let Err(e) = fs::remove_file(&target)
            {
                rollback_errors.push(e.to_string())
            }
            if let Some(backup) = backup
                && let Err(e) = fs::rename(backup, &target)
            {
                rollback_errors.push(e.to_string())
            }
        }
        if export_dir_created && let Err(e) = fs::remove_dir(&export_dir) {
            rollback_errors.push(e.to_string())
        }
        if let Some(g) = created {
            if let Err(e) = fs::remove_dir_all(req.costumes.join(core::code(&g))) {
                rollback_errors.push(e.to_string())
            }
            if let Some(old) = previous
                && let Err(e) = files::save(req.data, &old)
            {
                rollback_errors.push(e.to_string())
            }
            if let Err(e) = files::refresh(req.data, req.costumes) {
                rollback_errors.push(e.to_string())
            }
        }
    }
    let restore_error = bridge
        .select_frame(plan.original_frame)
        .err()
        .map(|e| e.to_string());
    // Keep recovery evidence when rollback was incomplete; never delete backup needed for user recovery.
    let cleanup_error = if rollback_errors.is_empty() {
        fs::remove_dir_all(&work).err().map(|e| e.to_string())
    } else {
        Some(format!("rollback evidence retained: {}", work.display()))
    };
    match result {
        Ok(mut o) => {
            o.restore_error = restore_error;
            o.cleanup_error = cleanup_error;
            Ok(Some(o))
        }
        Err(primary) => Err(Failure {
            primary,
            rollback_errors,
            restore_error,
            cleanup_error,
        }),
    }
}
