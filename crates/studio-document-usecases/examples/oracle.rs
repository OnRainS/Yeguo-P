use serde_json::{Value, json};
use std::{
    cell::RefCell,
    fs,
    io::{self, Read},
    path::{Path, PathBuf},
    rc::Rc,
};
use yeguo_studio_document_usecases::*;
struct Model {
    state: Interface,
    trace: Vec<String>,
    binding: Vec<String>,
    mode: String,
    choice: i32,
    root: PathBuf,
}
type Shared = Rc<RefCell<Model>>;
struct Port {
    m: Shared,
    root: PathBuf,
}
impl SessionPort for Port {
    fn directory(&self) -> &Path {
        &self.root
    }
    fn is_current(&self) -> bool {
        true
    }
    fn state(&mut self) -> io::Result<Interface> {
        Ok(self.m.borrow().state.clone())
    }
    fn send(&mut self, c: &str, a: &str) -> io::Result<()> {
        let mut m = self.m.borrow_mut();
        if c == "bind-template" {
            let args = a.split_whitespace().collect::<Vec<_>>();
            m.trace.push(format!("{c}:{} {}", args[0], args[1]));
            m.binding = fs::read_to_string(self.root.join(format!("binding-{}.txt", args[2])))?
                .lines()
                .map(str::to_owned)
                .collect();
            if m.mode == "bind-fail" {
                return Err(io::Error::other("fixture fail"));
            }
            m.state.generation += 1;
            if m.mode == "bind-switch" {
                m.state.id += 1
            }
            m.state.session_project = true;
            return Ok(());
        }
        m.trace.push(if a.is_empty() {
            c.into()
        } else {
            format!("{c}:{a}")
        });
        if c == "document" && m.mode != "select-fail" {
            m.state.id = a.parse().unwrap()
        }
        if c == "save-document-as" && m.mode != "save-dirty" {
            m.state.generation += 1;
            let id = m.state.id;
            for d in &mut m.state.documents {
                if d.id == id {
                    d.dirty = false
                }
            }
        }
        if c == "close-document" {
            if m.mode == "close-fail" {
                return Err(io::Error::other("fixture fail"));
            }
            let id = m.state.id;
            m.state.documents.retain(|d| d.id != id);
            m.state.id = m.state.documents.first().map_or(0, |d| d.id);
            if m.mode == "close-fail-after" {
                return Err(io::Error::other("fixture fail after"));
            }
        }
        Ok(())
    }
}
struct Host(Shared);
impl CloseHost for Host {
    fn decide(&mut self, _: &mut impl SessionPort, doc: &Document) -> io::Result<Decision> {
        let mut m = self.0.borrow_mut();
        m.trace.push(format!("decision:{}", doc.name));
        if m.mode == "decision-change" {
            m.state.generation += 1
        }
        Ok(match m.choice {
            0 => Decision::Cancel,
            1 => Decision::Save,
            _ => Decision::Discard,
        })
    }
    fn save_path(
        &mut self,
        _: &mut impl SessionPort,
        _: &Document,
        _: &Path,
    ) -> io::Result<Option<PathBuf>> {
        let mut m = self.0.borrow_mut();
        m.trace.push("picker".into());
        if m.mode == "picker-change" {
            m.state.generation += 1
        }
        Ok((m.mode != "picker-cancel").then(|| m.root.join("picked.ase")))
    }
    fn begin_shutdown(&mut self) {
        self.0.borrow_mut().trace.push("begin".into())
    }
    fn cancel_shutdown(&mut self) {
        self.0.borrow_mut().trace.push("cancel-shutdown".into())
    }
    fn shutdown_empty(&mut self, p: &mut impl SessionPort) -> io::Result<()> {
        self.begin_shutdown();
        p.send("shutdown-empty", "")?;
        self.0
            .borrow_mut()
            .trace
            .extend(["shutdown-owned".into(), "reset".into()]);
        Ok(())
    }
    fn sync(&mut self) {
        self.0.borrow_mut().trace.push("sync".into())
    }
}
fn main() {
    let mut s = String::new();
    io::stdin().read_to_string(&mut s).unwrap();
    for l in s.lines() {
        let q: Value = serde_json::from_str(l).unwrap();
        let root = PathBuf::from(q["path"].as_str().unwrap());
        let mode = q["mode"].as_str().unwrap().to_owned();
        let b = |k: &str| q[k].as_bool().unwrap();
        fs::create_dir_all(&root).unwrap();
        let project = root.join(if mode.starts_with("picker") {
            "source.png"
        } else {
            "source.ase"
        });
        fs::write(&project, "fixture").unwrap();
        let mut docs = vec![Document {
            id: 1,
            dirty: b("dirty"),
            name: "one".into(),
        }];
        if b("two") {
            docs.push(Document {
                id: 2,
                dirty: false,
                name: "two".into(),
            })
        }
        let m = Rc::new(RefCell::new(Model {
            state: Interface {
                id: 1,
                generation: 5,
                project: project.clone(),
                session_project: mode == "pinned",
                documents: docs,
            },
            trace: vec![],
            binding: vec![],
            mode: mode.clone(),
            choice: q["choice"].as_i64().unwrap() as i32,
            root: root.clone(),
        }));
        let mut port = Port {
            m: m.clone(),
            root: root.clone(),
        };
        let value = if q["kind"] == "bind" {
            fs::write(
                project.with_extension("yeguo.json"),
                serde_json::to_vec(&q["meta"]).unwrap(),
            )
            .unwrap();
            let result = bind_template(&mut port, false, mode == "reference", |p| {
                ["clot", "pant", "hair"].contains(&p)
            });
            let m = m.borrow();
            json!({"trace":m.trace,"binding":m.binding,"success":matches!(result,Ok(BindOutcome::Bound(_))),"clean":!fs::read_dir(&root).unwrap().any(|x|x.unwrap().file_name().to_string_lossy().starts_with("binding-"))})
        } else {
            let mut host = Host(m.clone());
            let _ = close_documents(
                &mut port,
                &mut host,
                q["requested"].as_i64().map(|x| x as i32),
                b("all"),
                b("automatic"),
                false,
            );
            let m = m.borrow();
            json!({"trace":m.trace,"remaining":m.state.documents.iter().map(|x|x.id).collect::<Vec<_>>()})
        };
        println!("{}", json!({"id":q["id"],"ok":true,"value":value}));
    }
}
