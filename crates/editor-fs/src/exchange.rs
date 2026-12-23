//! Non-UI workflows extracted from LibreSpriteExchange / StudioSessionRestore.
//! The caller owns dialogs, editor lifecycle, rendering, and actual native binding.
use crate::{
    bridge::{Bridge, read_shared},
    core, runtime,
};
use chrono::Local;
use serde_json::{Value, json};
use std::{
    collections::{BTreeMap, HashSet},
    fs::{self, OpenOptions},
    io::{self, Read, Seek, SeekFrom, Write},
    path::{Path, PathBuf},
};
use uuid::Uuid;
use yeguo_storage_fs::{atomic, core as storage_core, paths as safe};
use yeguo_studio_format::session::{SessionState, document_order};
fn invalid(s: &str) -> io::Error {
    io::Error::new(io::ErrorKind::InvalidData, s)
}
fn copy_new(source: &Path, target: &Path) -> io::Result<()> {
    let mut input = fs::File::open(source)?;
    let mut output = OpenOptions::new()
        .write(true)
        .create_new(true)
        .open(target)?;
    io::copy(&mut input, &mut output)?;
    Ok(())
}
fn ext(path: &Path) -> &str {
    path.extension().and_then(|s| s.to_str()).unwrap_or("")
}
pub fn template_stem(part: &str, chosen_sex: i32, render_sex: i32) -> Option<String> {
    if !yeguo_import_fs::core::PARTS.contains(&part) {
        return None;
    }
    let sex = match chosen_sex {
        1 => "m",
        2 => "f",
        _ => {
            if render_sex == 1 {
                "m"
            } else {
                "f"
            }
        }
    };
    Some(format!("yeguo_{part}_{sex}_compact"))
}
pub fn copy_template(
    app: &Path,
    source: &Path,
    workshop: &Path,
    part: &str,
    chosen_sex: i32,
    render_sex: i32,
) -> io::Result<PathBuf> {
    let stem = template_stem(part, chosen_sex, render_sex)
        .ok_or_else(|| invalid("Invalid template part"))?;
    let name = format!("{stem}.ase");
    let src = [
        app.join("PicaTemplate").join(&name),
        source.join("Tools/PicaTemplate/output").join(&name),
    ]
    .into_iter()
    .find(|p| p.is_file())
    .ok_or_else(|| io::Error::new(io::ErrorKind::NotFound, "Missing bundled template"))?;
    safe::reject_link_ancestors(workshop)?;
    fs::create_dir_all(workshop)?;
    let target = workshop.join(format!(
        "{stem}_{}_{}.ase",
        Local::now().format("%Y%m%d_%H%M%S"),
        &Uuid::new_v4().simple().to_string()[..6]
    ));
    copy_new(&src, &target)?;
    // Historical template frame duration normalization applied only to new copy.
    let mut f = OpenOptions::new().read(true).write(true).open(&target)?;
    if f.metadata()?.len() >= 144 {
        let mut word = [0; 2];
        f.seek(SeekFrom::Start(4))?;
        f.read_exact(&mut word)?;
        if u16::from_le_bytes(word) == 0xa5e0 {
            f.read_exact(&mut word)?;
            if u16::from_le_bytes(word) == 1 {
                f.seek(SeekFrom::Start(132))?;
                f.read_exact(&mut word)?;
                if u16::from_le_bytes(word) == 0xf1fa {
                    f.seek(SeekFrom::Start(136))?;
                    f.read_exact(&mut word)?;
                    if u16::from_le_bytes(word) == 0 {
                        f.seek(SeekFrom::Start(136))?;
                        f.write_all(&100u16.to_le_bytes())?;
                    }
                }
            }
        }
    }
    drop(f);
    let meta = runtime::manifest_path(&src);
    let target_meta = runtime::manifest_path(&target);
    if meta.is_file() && !target_meta.exists() {
        copy_new(&meta, &target_meta)?;
    }
    Ok(target)
}
pub fn snapshot_directory(bridge: &Bridge) -> io::Result<PathBuf> {
    bridge.send("snapshot", "", None)?;
    let state = bridge
        .read()
        .filter(|s| s.revision > 0)
        .ok_or_else(|| invalid("Embedded snapshot unavailable"))?;
    let path = bridge
        .directory()
        .join(format!("snapshot-{}", state.revision));
    safe::reject_link_ancestors(&path)?;
    if !path.is_dir() {
        return Err(io::Error::new(
            io::ErrorKind::NotFound,
            "Missing snapshot output",
        ));
    }
    Ok(path)
}
pub trait LayerExporter {
    fn export(&mut self, mapping: &Path, destination: &Path, snapshot: &Path) -> io::Result<()>;
}
pub fn export_clean(
    bridge: &Bridge,
    project: &Path,
    workshop: &Path,
    exporter: &mut impl LayerExporter,
) -> io::Result<PathBuf> {
    if !project.is_file() || !ext(project).eq_ignore_ascii_case("ase") {
        return Err(invalid("No ASE template"));
    }
    let mapping = runtime::manifest_path(project);
    if !mapping.is_file() {
        return Err(io::Error::new(io::ErrorKind::NotFound, "Missing mapping"));
    }
    bridge.send("stop", "", None)?;
    bridge.send("save", "", None)?;
    let snapshot = snapshot_directory(bridge)?;
    let name = project
        .file_stem()
        .ok_or_else(|| invalid("Invalid project filename"))?
        .to_string_lossy();
    let output = workshop.join(format!("{name}_clean.png"));
    safe::reject_link_ancestors(&output)?;
    exporter.export(&mapping, &output, &snapshot)?;
    Ok(output)
}
pub trait ExitProtocol {
    fn send(&mut self, command: &str, arg: &str) -> io::Result<()>;
    fn read_exit_state(&mut self) -> io::Result<Value>;
    fn sync_mapping(&mut self, id: i32, project: &Path) -> io::Result<()>;
}
pub struct BridgeExit<'a, M> {
    pub bridge: &'a Bridge,
    pub mapping: M,
}
impl<M: FnMut(i32, &Path) -> io::Result<()>> ExitProtocol for BridgeExit<'_, M> {
    fn send(&mut self, command: &str, arg: &str) -> io::Result<()> {
        self.bridge.send(command, arg, None)
    }
    fn read_exit_state(&mut self) -> io::Result<Value> {
        serde_json::from_str(&read_shared(
            &self.bridge.directory().join("exit-state.json"),
        )?)
        .map_err(io::Error::other)
    }
    fn sync_mapping(&mut self, id: i32, project: &Path) -> io::Result<()> {
        (self.mapping)(id, project)
    }
}
fn i32_field(v: &Value, key: &str) -> io::Result<i32> {
    v[key]
        .as_i64()
        .and_then(|n| i32::try_from(n).ok())
        .ok_or_else(|| invalid("Invalid document id"))
}
fn i64_field(v: &Value, key: &str) -> io::Result<i64> {
    v[key]
        .as_i64()
        .ok_or_else(|| invalid("Invalid edit generation"))
}
fn docs(state: &Value) -> io::Result<&Vec<Value>> {
    state["documents"]
        .as_array()
        .ok_or_else(|| invalid("Missing documents"))
}
fn find_doc(state: &Value, id: i32) -> io::Result<&Value> {
    docs(state)?
        .iter()
        .find(|d| d["id"].as_i64() == Some(id as i64))
        .ok_or_else(|| invalid("Missing selected document"))
}
fn dirty(doc: &Value) -> io::Result<bool> {
    doc["dirty"]
        .as_bool()
        .ok_or_else(|| invalid("Invalid dirty flag"))
}
fn same_path(a: &Path, b: &Path) -> bool {
    storage_core::same(a, b)
}
fn stored(path: &Path, workshop: &Path) -> String {
    storage_core::store_project(path, workshop)
        .to_string_lossy()
        .into()
}
#[derive(Clone, Debug)]
pub struct SavedWorkspace {
    pub session: SessionState,
    pub close_argument: String,
}
/// Save every document and persist pointers before issuing any close command.
/// On failure call exit-cancel; the native engine retains all open tabs.
pub fn save_workspace(
    protocol: &mut impl ExitProtocol,
    workshop: &Path,
) -> io::Result<SavedWorkspace> {
    protocol.send("exit-prepare", "")?;
    let initial = protocol.read_exit_state()?;
    let active = i32_field(&initial, "documentId")?;
    let ids = document_order(&initial).ok_or_else(|| invalid("Invalid document order"))?;
    if ids.iter().collect::<HashSet<_>>().len() != ids.len() {
        return Err(invalid("Duplicate document id"));
    }
    let mut paths = Vec::<PathBuf>::new();
    let mut active_path = None;
    let mut generations = BTreeMap::new();
    for id in &ids {
        if *id != active || !generations.is_empty() {
            protocol.send("exit-select", &id.to_string())?;
        }
        let current = protocol.read_exit_state()?;
        if i32_field(&current, "documentId")? != *id {
            return Err(invalid("Unable to select document"));
        }
        let is_dirty = dirty(find_doc(&current, *id)?)?;
        let project = PathBuf::from(current["project"].as_str().unwrap_or(""));
        let existing = project.is_absolute()
            && core::project_file(ext(&project))
            && project.is_file()
            && !paths.iter().any(|p| same_path(p, &project));
        let path = if existing {
            safe::absolute(&project)?
        } else {
            safe::reject_link_ancestors(workshop)?;
            fs::create_dir_all(workshop)?;
            workshop.join(format!(
                "Untitled_{}_{}.ase",
                Local::now().format("%Y%m%d_%H%M%S"),
                Uuid::new_v4().simple()
            ))
        };
        if is_dirty || !existing {
            protocol.send("save-document-as", &core::hex_utf8(&path.to_string_lossy()))?;
            let saved = protocol.read_exit_state()?;
            if i32_field(&saved, "documentId")? != *id
                || !same_path(Path::new(saved["project"].as_str().unwrap_or("")), &path)
                || dirty(find_doc(&saved, *id)?)?
                || !path.is_file()
            {
                return Err(invalid("Document save failed"));
            }
            if !same_path(&project, &path) && project.is_absolute() {
                let mapping = runtime::manifest_path(&project);
                let dest = runtime::manifest_path(&path);
                if mapping.is_file() && !dest.exists() {
                    copy_new(&mapping, &dest)?;
                }
            }
            protocol.sync_mapping(*id, &path)?;
        }
        let verified = protocol.read_exit_state()?;
        generations.insert(*id, i64_field(&verified, "editGeneration")?);
        if *id == active {
            active_path = Some(path.clone())
        }
        paths.push(path);
    }
    let final_state = protocol.read_exit_state()?;
    if docs(&final_state)?.len() != ids.len() {
        return Err(invalid("Document list changed during save"));
    }
    for doc in docs(&final_state)? {
        if dirty(doc)?
            || generations.get(&i32_field(doc, "id")?) != Some(&i64_field(doc, "generation")?)
        {
            return Err(invalid("Unsaved document generation"));
        }
    }
    fs::create_dir_all(workshop)?;
    let active_path = active_path.or_else(|| paths.last().cloned());
    let session = SessionState {
        projects: paths.iter().map(|p| stored(p, workshop)).collect(),
        active_project: active_path.as_ref().map(|p| stored(p, workshop)),
    };
    atomic::write(
        &workshop.join("last-session.json"),
        &json!({"Projects":session.projects,"ActiveProject":session.active_project}).to_string(),
        false,
    )?;
    if let Some(active) = &session.active_project {
        atomic::write(&workshop.join("last-project.txt"), active, false)?;
    }
    let close_argument = ids
        .iter()
        .map(|id| format!("{id} {}", generations[id]))
        .collect::<Vec<_>>()
        .join(" ");
    Ok(SavedWorkspace {
        session,
        close_argument,
    })
}
pub fn close_saved(protocol: &mut impl ExitProtocol, saved: &SavedWorkspace) -> io::Result<()> {
    protocol.send("exit-close-saved", &saved.close_argument)?;
    if !docs(&protocol.read_exit_state()?)?.is_empty() {
        return Err(invalid("Documents remain open"));
    }
    protocol.send("shutdown-empty", "")
}
pub fn cancel_exit(protocol: &mut impl ExitProtocol) -> io::Result<()> {
    protocol.send("exit-cancel", "")
}
pub fn read_resume(workshop: &Path) -> SessionState {
    let same = |a: &str, b: &str| same_path(Path::new(a), Path::new(b));
    let existing = |value: &str| {
        storage_core::resolve_project(Path::new(value), workshop)
            .filter(|p| p.is_absolute() && core::project_file(ext(p)) && p.is_file())
            .map(|p| p.to_string_lossy().into_owned())
    };
    if let Ok(text) = runtime::read_text(&workshop.join("last-session.json"))
        && let Ok(v) = serde_json::from_str::<Value>(&text)
        && let Some(items) = v["Projects"].as_array()
    {
        let session = SessionState {
            projects: items
                .iter()
                .filter_map(|v| v.as_str().map(str::to_owned))
                .collect(),
            active_project: v["ActiveProject"].as_str().map(str::to_owned),
        }
        .resolve(existing, same);
        if !session.projects.is_empty() {
            return session;
        }
    }
    let last = runtime::read_text(&workshop.join("last-project.txt"))
        .ok()
        .and_then(|s| existing(s.trim()));
    SessionState {
        projects: last.iter().cloned().collect(),
        active_project: last,
    }
}
