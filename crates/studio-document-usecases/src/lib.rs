use serde_json::Value;
use std::{
    fs, io,
    path::{Path, PathBuf},
};
use uuid::Uuid;
use yeguo_editor_core::{hex_utf8, project_file};
use yeguo_editor_fs::{
    bridge::{Bridge, read_shared},
    runtime,
};
use yeguo_studio_format::reference::template_kind;
fn invalid(s: &str) -> io::Error {
    io::Error::new(io::ErrorKind::InvalidData, s)
}
#[derive(Debug, Clone)]
pub struct Document {
    pub id: i32,
    pub dirty: bool,
    pub name: String,
}
#[derive(Debug, Clone)]
pub struct Interface {
    pub id: i32,
    pub generation: i64,
    pub project: PathBuf,
    pub session_project: bool,
    pub documents: Vec<Document>,
}
fn num(v: &Value, k: &str) -> io::Result<i64> {
    v[k].as_i64()
        .ok_or_else(|| invalid("missing integer field"))
}
fn id(v: &Value, k: &str) -> io::Result<i32> {
    i32::try_from(num(v, k)?).map_err(io::Error::other)
}
impl Interface {
    pub fn parse(text: &str) -> io::Result<Self> {
        let v: Value = serde_json::from_str(text).map_err(io::Error::other)?;
        let docs = v["documents"]
            .as_array()
            .ok_or_else(|| invalid("missing documents"))?;
        let documents = docs
            .iter()
            .map(|d| {
                Ok(Document {
                    id: id(d, "id")?,
                    dirty: d["dirty"]
                        .as_bool()
                        .ok_or_else(|| invalid("missing dirty"))?,
                    name: d["name"].as_str().unwrap_or("未命名工程").into(),
                })
            })
            .collect::<io::Result<Vec<_>>>()?;
        Ok(Self {
            id: id(&v, "documentId")?,
            generation: num(&v, "editGeneration")?,
            project: PathBuf::from(v["project"].as_str().unwrap_or("")),
            session_project: v["sessionProject"].as_bool().unwrap_or(false),
            documents,
        })
    }
    fn doc(&self, i: i32) -> io::Result<&Document> {
        self.documents
            .iter()
            .find(|d| d.id == i)
            .ok_or_else(|| invalid("document missing"))
    }
}
pub trait SessionPort {
    fn directory(&self) -> &Path;
    fn state(&mut self) -> io::Result<Interface>;
    fn send(&mut self, c: &str, a: &str) -> io::Result<()>;
    fn is_current(&self) -> bool;
}
/// Real editor transport already owned by editor-fs; callback checks host session identity.
pub struct Live<'a, F> {
    pub bridge: &'a Bridge,
    pub current: F,
}
impl<F: Fn() -> bool> SessionPort for Live<'_, F> {
    fn directory(&self) -> &Path {
        self.bridge.directory()
    }
    fn state(&mut self) -> io::Result<Interface> {
        Interface::parse(&read_shared(
            &self.bridge.directory().join("interface.json"),
        )?)
    }
    fn send(&mut self, c: &str, a: &str) -> io::Result<()> {
        if !self.is_current() {
            return Err(invalid("session changed"));
        }
        self.bridge.send(c, a, None)
    }
    fn is_current(&self) -> bool {
        (self.current)()
    }
}
fn ase(p: &Path) -> bool {
    project_file(p.extension().and_then(|x| x.to_str()).unwrap_or(""))
}
fn matching(p: &mut impl SessionPort, i: i32, g: i64) -> io::Result<bool> {
    if !p.is_current() {
        return Ok(false);
    }
    let s = p.state()?;
    Ok(s.id == i && s.generation == g)
}
#[derive(Debug, Clone, PartialEq, Eq)]
pub struct Binding {
    pub project: PathBuf,
    pub part: String,
    pub sex: u8,
}
#[derive(Debug, Clone, PartialEq, Eq)]
pub enum BindOutcome {
    Skipped,
    Bound(Binding),
}
pub fn bind_template(
    port: &mut impl SessionPort,
    busy: bool,
    reference_session: bool,
    valid_part: impl Fn(&str) -> bool,
) -> io::Result<BindOutcome> {
    if busy {
        return Ok(BindOutcome::Skipped);
    }
    let s = port.state()?;
    if !ase(&s.project) || !s.project.is_file() || (!reference_session && s.session_project) {
        return Ok(BindOutcome::Skipped);
    }
    let manifest = runtime::manifest_path(&s.project);
    if !manifest.is_file() {
        return Ok(BindOutcome::Skipped);
    }
    let v: Value =
        serde_json::from_str(&runtime::read_text(&manifest)?).map_err(io::Error::other)?;
    if v["canvas"]["width"].as_i64() != Some(240) || v["canvas"]["height"].as_i64() != Some(250) {
        return Ok(BindOutcome::Skipped);
    }
    let Some((part, sex)) = template_kind(&v, valid_part) else {
        return Ok(BindOutcome::Skipped);
    };
    let layers = runtime::exported_layers(&s.project)?;
    let matches = |now: &Interface, generation: bool| {
        now.id == s.id
            && now.project == s.project
            && (!generation || now.generation == s.generation)
    };
    if !port.is_current() || !matches(&port.state()?, true) {
        return Ok(BindOutcome::Skipped);
    }
    let job = Uuid::new_v4().simple().to_string();
    let file = port.directory().join(format!("binding-{job}.txt"));
    let newline = if cfg!(windows) { "\r\n" } else { "\n" };
    let mut text = format!("{}{newline}", s.project.display());
    for (_, layer) in layers {
        if layer.contains(['\n', '\r']) {
            return Err(invalid("invalid layer name"));
        }
        text.push_str(&layer);
        text.push_str(newline)
    }
    let result = (|| {
        fs::write(&file, text)?;
        port.send("bind-template", &format!("{} {} {job}", s.id, s.generation))?;
        if !port.is_current() || !matches(&port.state()?, false) {
            return Ok(BindOutcome::Skipped);
        }
        Ok(BindOutcome::Bound(Binding {
            project: s.project.clone(),
            part,
            sex,
        }))
    })();
    let _ = fs::remove_file(&file);
    result
}
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub enum Decision {
    Cancel,
    Save,
    Discard,
}
pub trait CloseHost {
    fn decide(&mut self, port: &mut impl SessionPort, doc: &Document) -> io::Result<Decision>;
    fn save_path(
        &mut self,
        port: &mut impl SessionPort,
        doc: &Document,
        project: &Path,
    ) -> io::Result<Option<PathBuf>>;
    fn begin_shutdown(&mut self);
    fn cancel_shutdown(&mut self);
    fn shutdown_empty(&mut self, port: &mut impl SessionPort) -> io::Result<()>;
    fn sync(&mut self);
}
#[derive(Debug, PartialEq, Eq)]
pub enum CloseOutcome {
    Closed,
    Stopped,
    Empty,
    Skipped,
}
pub fn close_documents(
    port: &mut impl SessionPort,
    host: &mut impl CloseHost,
    requested: Option<i32>,
    all: bool,
    automatic: bool,
    busy: bool,
) -> io::Result<CloseOutcome> {
    if busy || !port.is_current() {
        return Ok(CloseOutcome::Skipped);
    }
    let initial = port.state()?;
    let targets = if all {
        initial.documents.iter().map(|x| x.id).collect()
    } else {
        vec![requested.unwrap_or(initial.id)]
    };
    let mut last_started = false;
    let mut empty_confirmed = false;
    let mut stopped = false;
    let result = (|| {
        for id in targets {
            if id == 0 || !port.is_current() {
                stopped = true;
                break;
            }
            if port.state()?.id != id {
                port.send("document", &id.to_string())?
            }
            let selected = port.state()?;
            if selected.id != id {
                stopped = true;
                break;
            }
            let mut generation = selected.generation;
            let doc = selected.doc(id)?.clone();
            if automatic && doc.dirty {
                return Err(invalid("document changed after save"));
            }
            let choice = if doc.dirty {
                host.decide(port, &doc)?
            } else {
                Decision::Discard
            };
            if choice == Decision::Cancel || !port.is_current() || !matching(port, id, generation)?
            {
                stopped = true;
                break;
            }
            if choice == Decision::Save {
                let path = if selected.project.is_file() && ase(&selected.project) {
                    selected.project.clone()
                } else {
                    let Some(path) = host.save_path(port, &doc, &selected.project)? else {
                        stopped = true;
                        break;
                    };
                    if path.as_os_str().is_empty() || !matching(port, id, generation)? {
                        stopped = true;
                        break;
                    }
                    path
                };
                port.send("save-document-as", &hex_utf8(&path.to_string_lossy()))?;
                let saved = port.state()?;
                if saved.id != id || saved.doc(id)?.dirty {
                    stopped = true;
                    break;
                }
                generation = saved.generation;
            }
            if port.state()?.documents.len() == 1 {
                last_started = true;
                host.begin_shutdown()
            }
            port.send(
                "close-document",
                &format!(
                    "{id} {generation} {}",
                    i32::from(choice == Decision::Discard && doc.dirty)
                ),
            )?;
            if port.state()?.documents.is_empty() {
                empty_confirmed = true;
                host.shutdown_empty(port)?;
                return Ok(CloseOutcome::Empty);
            }
            if last_started {
                host.cancel_shutdown();
                last_started = false
            }
            if !automatic {
                host.sync()
            }
        }
        if port.is_current() && port.state()?.documents.is_empty() {
            empty_confirmed = true;
            host.shutdown_empty(port)?;
            return Ok(CloseOutcome::Empty);
        }
        Ok(if stopped {
            CloseOutcome::Stopped
        } else {
            CloseOutcome::Closed
        })
    })();
    if last_started
        && !empty_confirmed
        && port.is_current()
        && let Ok(s) = port.state()
    {
        if s.documents.is_empty() {
            let _ = host.shutdown_empty(port);
        } else {
            host.cancel_shutdown()
        }
    }
    result
}
