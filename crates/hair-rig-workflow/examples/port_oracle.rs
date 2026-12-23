use serde_json::{Value, json};
use std::{
    fs,
    io::{self, Read},
    path::{Path, PathBuf},
};
use yeguo_hair_rig_workflow::{Draft, EditorPort, EditorState, Generated, generate};
struct Port {
    p: PathBuf,
    mode: String,
    trace: Vec<String>,
    generation: i64,
}
impl EditorPort for Port {
    fn state(&mut self) -> io::Result<EditorState> {
        Ok(EditorState {
            bridge_id: 1,
            document_id: 20,
            generation: self.generation,
            frame: 12,
            session_project: true,
            project: self.p.join("source.ase"),
        })
    }
    fn command(&mut self, c: &str, a: &str) -> io::Result<()> {
        self.trace.push(format!(
            "{c}{}",
            if a.is_empty() {
                String::new()
            } else {
                format!(":{a}")
            }
        ));
        if c == "snapshot" && self.mode == "snapshot-change" {
            self.generation += 1
        }
        if c == "snapshot" && self.mode == "snapshot-fail" {
            return Err(io::Error::other("snapshot failure"));
        }
        Ok(())
    }
    fn immutable_snapshot(&mut self) -> io::Result<PathBuf> {
        if self.mode == "no-revision" {
            return Err(io::Error::other("revision missing"));
        }
        Ok(self.p.join("snapshot"))
    }
    fn export_neutral(&mut self, _: &Path, _: &Path) -> io::Result<PathBuf> {
        self.trace.push("export".into());
        Ok(self.p.join("neutral.png"))
    }
    fn create_draft(&mut self, _: &Path, _: &Path, _: &str) -> io::Result<Draft> {
        self.trace.push("create".into());
        if self.mode == "create-fail" {
            return Err(io::Error::other("create failed"));
        }
        if self.mode == "create-change" {
            self.generation += 1
        }
        Ok(Draft {
            project: self.p.join("draft.ase"),
            generated_frames: 24,
        })
    }
    fn cleanup_snapshot(&mut self, _: &Path) {}
    fn bind_and_sync(&mut self) -> io::Result<()> {
        self.trace.extend(["bind".into(), "sync".into()]);
        Ok(())
    }
    fn final_sync(&mut self) {
        self.trace.push("sync".into())
    }
}
fn main() {
    let mut input = String::new();
    io::stdin().read_to_string(&mut input).unwrap();
    for line in input.lines() {
        let q: Value = serde_json::from_str(line).unwrap();
        let p = PathBuf::from(q["path"].as_str().unwrap());
        fs::create_dir_all(&p).unwrap();
        fs::write(p.join("source.yeguo.json"), "{}").unwrap();
        let mut port = Port {
            p,
            mode: q["mode"].as_str().unwrap().into(),
            trace: vec![],
            generation: 9,
        };
        let outcome = match generate(&mut port) {
            Ok(Generated::Open(_)) => "open",
            Ok(Generated::Retained(_)) => "retained",
            Err(_) => "error",
        };
        println!(
            "{}",
            json!({"id":q["id"],"result":{"outcome":outcome,"trace":port.trace,"enabled":true}})
        );
    }
}
