use serde_json::{Value, json};
use std::{
    fs, io,
    path::{Path, PathBuf},
};
use uuid::Uuid;
use yeguo_editor_fs::{
    exchange::{self, ExitProtocol},
    runtime,
};
#[derive(Clone)]
struct Doc {
    id: i32,
    project: PathBuf,
    dirty: bool,
    generation: i64,
}
struct Engine {
    docs: Vec<Doc>,
    active: i32,
    commands: Vec<(String, String)>,
    mappings: Vec<(i32, PathBuf)>,
    alter_generation: bool,
    fail_save: bool,
}
impl Engine {
    fn doc(&self) -> &Doc {
        self.docs.iter().find(|d| d.id == self.active).unwrap()
    }
    fn current(&mut self) -> &mut Doc {
        self.docs.iter_mut().find(|d| d.id == self.active).unwrap()
    }
    fn decode(s: &str) -> PathBuf {
        let bytes = (0..s.len())
            .step_by(2)
            .map(|i| u8::from_str_radix(&s[i..i + 2], 16).unwrap())
            .collect::<Vec<_>>();
        String::from_utf8(bytes).unwrap().into()
    }
}
impl ExitProtocol for Engine {
    fn send(&mut self, command: &str, arg: &str) -> io::Result<()> {
        self.commands.push((command.into(), arg.into()));
        match command {
            "exit-prepare" => {}
            "exit-select" => {
                self.active = arg.parse().unwrap();
                if self.alter_generation {
                    self.docs[0].generation += 1;
                }
            }
            "save-document-as" => {
                let p = Self::decode(arg);
                if !self.fail_save {
                    fs::write(&p, "saved synthetic")?;
                    let d = self.current();
                    d.project = p;
                    d.dirty = false;
                    d.generation += 1;
                }
            }
            "exit-close-saved" => {
                let values: Vec<i64> = arg.split_whitespace().map(|s| s.parse().unwrap()).collect();
                assert_eq!(values.len(), self.docs.len() * 2);
                for pair in values.chunks(2) {
                    let d = self.docs.iter().find(|d| d.id as i64 == pair[0]).unwrap();
                    assert!(!d.dirty);
                    assert_eq!(d.generation, pair[1]);
                }
                self.docs.clear();
            }
            "shutdown-empty" => assert!(self.docs.is_empty()),
            "exit-cancel" => {}
            _ => panic!("unexpected command {command}"),
        }
        Ok(())
    }
    fn read_exit_state(&mut self) -> io::Result<Value> {
        let rows: Vec<_> = self
            .docs
            .iter()
            .map(|d| json!({"id":d.id,"dirty":d.dirty,"generation":d.generation}))
            .collect();
        if self.docs.is_empty() {
            return Ok(json!({"documents":rows,"documentId":0}));
        }
        let current = self.doc();
        Ok(
            json!({"documentId":current.id,"project":current.project.to_string_lossy(),"editGeneration":current.generation,"documents":rows,"views":self.docs.iter().map(|d|json!({"documentId":d.id})).collect::<Vec<_>>()}),
        )
    }
    fn sync_mapping(&mut self, id: i32, project: &Path) -> io::Result<()> {
        self.mappings.push((id, project.to_owned()));
        Ok(())
    }
}
fn fixture() -> (PathBuf, Engine) {
    let root = std::env::temp_dir().join(format!("yeguo-editor-test-{}", Uuid::new_v4().simple()));
    fs::create_dir_all(&root).unwrap();
    let a = root.join("a.ase");
    let b = root.join("b.ase");
    let c = root.join("c.png");
    for p in [&a, &b, &c] {
        fs::write(p, "original").unwrap();
    }
    fs::write(runtime::manifest_path(&c), "mapping").unwrap();
    let docs = vec![
        Doc {
            id: 1,
            project: a,
            dirty: false,
            generation: 10,
        },
        Doc {
            id: 2,
            project: b,
            dirty: true,
            generation: 20,
        },
        Doc {
            id: 3,
            project: c,
            dirty: false,
            generation: 30,
        },
    ];
    (
        root,
        Engine {
            docs,
            active: 1,
            commands: vec![],
            mappings: vec![],
            alter_generation: false,
            fail_save: false,
        },
    )
}
#[test]
fn save_all_before_close_and_restore_pointer() {
    let (root, mut engine) = fixture();
    let saved = exchange::save_workspace(&mut engine, &root).unwrap();
    assert_eq!(engine.docs.len(), 3);
    assert_eq!(saved.close_argument, "1 10 2 21 3 31");
    assert!(engine.commands.iter().all(|(c, _)| c != "exit-close-saved"));
    assert_eq!(saved.session.active_project.as_deref(), Some("a.ase"));
    assert_eq!(engine.mappings.len(), 2);
    let new = &engine.docs[2].project;
    assert!(new.extension().is_some_and(|x| x == "ase"));
    assert_eq!(
        fs::read_to_string(runtime::manifest_path(new)).unwrap(),
        "mapping"
    );
    assert_eq!(fs::read_to_string(root.join("c.png")).unwrap(), "original");
    let resume = exchange::read_resume(&root);
    assert_eq!(resume.projects.len(), 3);
    assert_eq!(
        resume.active_project.as_deref(),
        Some(root.join("a.ase").to_string_lossy().as_ref())
    );
    exchange::close_saved(&mut engine, &saved).unwrap();
    assert!(engine.docs.is_empty());
}
#[test]
fn generation_change_blocks_close_without_persisting_session() {
    let (root, mut engine) = fixture();
    engine.alter_generation = true;
    assert!(exchange::save_workspace(&mut engine, &root).is_err());
    assert_eq!(engine.docs.len(), 3);
    assert!(!root.join("last-session.json").exists());
    exchange::cancel_exit(&mut engine).unwrap();
    assert_eq!(engine.commands.last().unwrap().0, "exit-cancel");
}
#[test]
fn unsuccessful_save_keeps_tabs_and_no_resume_pointer() {
    let (root, mut engine) = fixture();
    engine.fail_save = true;
    assert!(exchange::save_workspace(&mut engine, &root).is_err());
    assert_eq!(engine.docs.len(), 3);
    assert!(!root.join("last-session.json").exists());
    assert!(engine.commands.iter().all(|(c, _)| c != "exit-close-saved"));
}
#[test]
fn fresh_template_duration_only_updates_copy() {
    let (root, _) = fixture();
    let app = root.join("app");
    let source = root.join("source");
    fs::create_dir_all(app.join("PicaTemplate")).unwrap();
    let stem = exchange::template_stem("hair", 0, 2).unwrap();
    let p = app.join("PicaTemplate").join(format!("{stem}.ase"));
    let mut bytes = [0u8; 144];
    bytes[4..6].copy_from_slice(&0xa5e0u16.to_le_bytes());
    bytes[6..8].copy_from_slice(&1u16.to_le_bytes());
    bytes[132..134].copy_from_slice(&0xf1fau16.to_le_bytes());
    fs::write(&p, bytes).unwrap();
    fs::write(runtime::manifest_path(&p), "meta").unwrap();
    let a = exchange::copy_template(&app, &source, &root, "hair", 0, 2).unwrap();
    let b = exchange::copy_template(&app, &source, &root, "hair", 0, 2).unwrap();
    assert_ne!(a, b);
    assert_eq!(
        u16::from_le_bytes(fs::read(a.clone()).unwrap()[136..138].try_into().unwrap()),
        100
    );
    assert_eq!(fs::read(&p).unwrap(), bytes);
    assert_eq!(
        fs::read_to_string(runtime::manifest_path(&a)).unwrap(),
        "meta"
    );
}
