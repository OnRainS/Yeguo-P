use super::{animation::*, templates};
use serde_json::json;
use std::{
    fs, io,
    path::{Path, PathBuf},
};
use uuid::Uuid;
use yeguo_h5_package as h5;
struct Temp(PathBuf);
impl Temp {
    fn new() -> Self {
        let p = std::env::temp_dir().join(Uuid::new_v4().to_string());
        fs::create_dir(&p).unwrap();
        Self(p)
    }
}
impl Drop for Temp {
    fn drop(&mut self) {
        let _ = fs::remove_dir_all(&self.0);
    }
}
fn meta() -> serde_json::Value {
    json!({"part":"hair","sex":"f","layout":"compact-hair","canvas":{"width":240,"height":250},"layers":[{"name":"Layer 1","export":true}],"regions":[{"name":"Layer 1","source":[0,0,100,150],"target":[600,0]},{"name":"Layer 1","source":[0,0,40,60],"target":[0,0]},{"name":"Layer 1","source":[0,0,40,60],"target":[0,420]}]})
}
#[test]
fn template_real_ase() {
    let t = Temp::new();
    let p = t.0.join("project.ase");
    fs::write(
        &p,
        yeguo_studio_format::ase::BlankDocument::new(240, 250, 0, 0)
            .unwrap()
            .encode()
            .unwrap(),
    )
    .unwrap();
    fs::write(p.with_extension("yeguo.json"), meta().to_string()).unwrap();
    let root = t.0.join("templates");
    let item = templates::save(&root, &p, " 涓枃 ").unwrap();
    assert_eq!(item.name, "涓枃");
    let c = yeguo_text_icu::IcuText::new("en-US").unwrap();
    assert_eq!(
        templates::list(&root, &c).unwrap(),
        std::slice::from_ref(&item)
    );
    let copy = templates::working_copy(&item, &t.0.join("work")).unwrap();
    assert_eq!(fs::read(copy).unwrap(), fs::read(p).unwrap());
    assert!(templates::save(&root, &item.project, "a/b").is_err());
}
struct FixtureBridge {
    root: PathBuf,
    frame: i32,
    rev: i64,
    log: Vec<String>,
    blank: bool,
    fail: Option<i32>,
}
impl Bridge for FixtureBridge {
    fn directory(&self) -> &Path {
        &self.root
    }
    fn select_frame(&mut self, n: i32) -> io::Result<()> {
        self.log.push(format!("frame:{n}"));
        self.frame = n;
        Ok(())
    }
    fn snapshot(&mut self) -> io::Result<()> {
        self.log.push("snapshot".into());
        if self.fail == Some(self.frame) {
            return Err(io::Error::other("snapshot error"));
        }
        self.rev += 1;
        let p = self.root.join(format!("snapshot-{}", self.rev));
        fs::create_dir_all(&p)?;
        let b = if self.blank {
            vec![0; 240 * 250 * 4]
        } else {
            [20, self.frame as u8, 120, 255].repeat(240 * 250)
        };
        fs::write(p.join("0.bgra"), b)?;
        fs::write(p.join("frame.txt"), (self.frame - 1).to_string())?;
        Ok(())
    }
    fn revision(&mut self) -> io::Result<i64> {
        Ok(self.rev)
    }
}
struct Refs;
impl References for Refs {
    fn mask(&mut self, _: &str) -> io::Result<h5::RgbaImage> {
        Err(io::Error::other("unexpected mask"))
    }
    fn actor(&mut self, _: &str) -> io::Result<h5::RgbaImage> {
        Err(io::Error::other("unexpected actor"))
    }
}
fn run_case(mode: &str) -> (Temp, FixtureBridge, Result<Option<Outcome>, Failure>) {
    let t = Temp::new();
    let manifest = t.0.join("project.yeguo.json");
    fs::write(&manifest, meta().to_string()).unwrap();
    let mut b = FixtureBridge {
        root: t.0.join("bridge"),
        frame: 0,
        rev: 0,
        log: vec![],
        blank: mode == "blank",
        fail: if mode == "snapshot_fail" {
            Some(2)
        } else {
            None
        },
    };
    let workshop = t.0.join("work");
    let data = t.0.join("data");
    let costumes = t.0.join("costumes");
    let source = t.0.join("project.ase");
    if mode == "rollback" {
        let exp = workshop.join("project_animation_frames");
        fs::create_dir_all(exp.join("01.png")).unwrap();
        fs::write(exp.join("00.png"), b"old").unwrap();
    }
    let result = publish(
        PublishRequest {
            name: "test garment",
            part: "hair",
            sex: 2,
            manifest: &manifest,
            source_project: &source,
            workshop: &workshop,
            data: &data,
            costumes: &costumes,
            reserved: &[],
            state: &json!({"frames":2,"durations":[90,99999],"frame":2}),
            session_open: true,
        },
        &mut b,
        &mut Refs,
    );
    (t, b, result)
}
#[test]
fn actual_publish_end_to_end() {
    let (t, b, res) = run_case("ok");
    let o = res.unwrap().unwrap();
    assert_eq!(
        b.log,
        ["frame:1", "snapshot", "frame:2", "snapshot", "frame:2"]
    );
    assert_eq!(o.garment.animation_durations, Some(vec![100, 60000]));
    assert_eq!(o.incomplete_frames, 0);
    assert_eq!(o.frame_count, 2);
    let dest = t.0.join("costumes").join(yeguo_diy_core::code(&o.garment));
    assert!(dest.join("asset.zip").is_file());
    for i in 1..=2 {
        let im = h5::decode_image(
            &fs::read(dest.join(yeguo_studio_core::motion::frame_file_name(i))).unwrap(),
        )
        .unwrap();
        assert_eq!(im.dimensions(), (100, 150));
        assert_eq!(im.get_pixel(0, 0).0, [120, i as u8, 20, 255]);
    }
    assert!(dest.join("animation.json").is_file());
    assert!(o.export_dir.join("00.png").is_file());
    assert!(o.export_dir.join("01.png").is_file());
    assert_eq!(yeguo_diy_files::load(&t.0.join("data")).unwrap().len(), 1);
    assert!(o.cleanup_error.is_none());
}
#[test]
fn blank_and_bridge_failure() {
    for mode in ["blank", "snapshot_fail"] {
        let (t, b, res) = run_case(mode);
        assert!(res.is_err());
        assert_eq!(b.log.last().unwrap(), "frame:2");
        assert!(!t.0.join("costumes").exists());
        assert!(res.unwrap_err().cleanup_error.is_none());
    }
}
#[test]
fn registration_rollback_preserves_prior_file() {
    let (t, b, res) = run_case("rollback");
    assert!(res.is_err());
    assert_eq!(b.log.last().unwrap(), "frame:2");
    let exp = t.0.join("work/project_animation_frames");
    assert_eq!(fs::read(exp.join("00.png")).unwrap(), b"old");
    assert!(exp.join("01.png").is_dir());
    assert!(yeguo_diy_files::load(&t.0.join("data")).unwrap().is_empty());
    assert_eq!(fs::read_dir(t.0.join("costumes")).unwrap().count(), 0);
}
#[test]
fn plan_defaults() {
    assert!(
        AnimationPlan::parse(&json!({"frames":1}))
            .unwrap()
            .is_none()
    );
    assert_eq!(
        AnimationPlan::parse(&json!({"frames":3,"durations":[1],"frame":9}))
            .unwrap()
            .unwrap(),
        AnimationPlan {
            frame_count: 3,
            durations: vec![100; 3],
            original_frame: 3
        }
    );
}

#[test]
fn animation_dispatch_contract() {
    let mut rows = vec![];
    for mode in ["ok", "blank", "snapshot_fail", "rollback"] {
        let (t, b, res) = run_case(mode);
        let durations = res
            .as_ref()
            .ok()
            .and_then(|x| x.as_ref())
            .and_then(|o| o.garment.animation_durations.clone());
        let resource = fs::read_dir(t.0.join("costumes"))
            .map(|v| v.count())
            .unwrap_or(0);
        let leftover = fs::read_dir(t.0.join("work"))
            .unwrap()
            .filter(|e| {
                e.as_ref()
                    .unwrap()
                    .file_name()
                    .to_string_lossy()
                    .starts_with(".animation-publish-")
            })
            .count();
        rows.push(json!({"mode":mode,"success":res.is_ok(),"log":b.log,"durations":durations,"leftover":leftover,"resource":resource}));
    }
    if let Ok(path) = std::env::var("STUDIO_ANIMATION_CONTRACT_OUTPUT") {
        fs::write(path, serde_json::to_string_pretty(&rows).unwrap()).unwrap();
    }
}
