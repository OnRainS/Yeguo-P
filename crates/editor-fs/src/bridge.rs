use crate::{
    core::{self, State},
    runtime,
};
use std::{
    fs, io,
    path::{Path, PathBuf},
    sync::{
        Mutex,
        atomic::{AtomicBool, Ordering},
    },
    time::Duration,
};
use uuid::Uuid;
use yeguo_storage_fs::{self as storage, paths as safe};
static LAST_UNTRANSLATED: Mutex<Option<String>> = Mutex::new(None);
pub fn read_shared(path: &Path) -> io::Result<String> {
    let protocol = path
        .file_name()
        .and_then(|n| n.to_str())
        .is_some_and(|n| matches!(n, "interface.json" | "state.txt" | "exit-state.json"));
    for attempt in 0..=10 {
        match runtime::read_text(path) {
            Ok(v) => return Ok(v),
            Err(e)
                if protocol
                    && attempt < 10
                    && (e.kind() == io::ErrorKind::NotFound
                        || matches!(e.raw_os_error(), Some(32 | 33)))
                    && path.parent().is_some_and(Path::is_dir) =>
            {
                std::thread::sleep(Duration::from_millis(10))
            }
            Err(e) => return Err(e),
        }
    }
    unreachable!()
}
pub struct Bridge {
    directory: PathBuf,
    commands: Mutex<()>,
}
impl Bridge {
    pub fn create(
        sessions: &Path,
        project: &Path,
        template_bindings: bool,
        owner_pid: u32,
    ) -> io::Result<Self> {
        safe::reject_link_ancestors(sessions)?;
        fs::create_dir_all(sessions)?;
        let layers = if template_bindings {
            runtime::exported_layers(project)?
        } else {
            vec![]
        };
        let directory = sessions.join(Uuid::new_v4().simple().to_string());
        fs::create_dir(&directory)?;
        let newline = if cfg!(windows) { "\r\n" } else { "\n" };
        let mut text = project.to_string_lossy().into_owned() + newline;
        for (_, name) in layers {
            text.push_str(&name);
            text.push_str(newline)
        }
        let result = (|| {
            storage::atomic::write(&directory.join("layers.txt"), &text, false)?;
            let pid = i32::try_from(owner_pid).map_err(io::Error::other)?;
            if !yeguo_import_fs::paths::write_session_process(
                &directory,
                sessions,
                "owner.pid",
                pid,
            )? {
                return Err(io::Error::other("Invalid bridge session"));
            }
            Ok::<_, io::Error>(())
        })();
        if let Err(e) = result {
            let _ = storage::managed::delete_tree(&directory);
            return Err(e);
        }
        Ok(Self {
            directory,
            commands: Mutex::new(()),
        })
    }
    pub fn directory(&self) -> &Path {
        &self.directory
    }
    pub fn register_editor_pid(&self, sessions: &Path, pid: i32) -> io::Result<bool> {
        yeguo_import_fs::paths::write_session_process(&self.directory, sessions, "editor.pid", pid)
    }
    pub fn read(&self) -> Option<State> {
        self.read_with_log(|_| {})
    }
    pub fn read_with_log(&self, mut log: impl FnMut(&str)) -> Option<State> {
        let text = read_shared(&self.directory.join("state.txt")).ok()?;
        let state = core::parse_state(&text)?;
        if state.untranslated_error {
            let raw = text.replace('\r', "").split('\n').nth(4)?.to_owned();
            let mut last = LAST_UNTRANSLATED.lock().unwrap_or_else(|e| e.into_inner());
            if last.as_deref() != Some(&raw) {
                log(&raw);
                *last = Some(raw);
            }
        }
        Some(state)
    }
    pub fn request_standalone(&self) -> io::Result<()> {
        let id = Uuid::new_v4().simple().to_string();
        storage::atomic::write(
            &self.directory.join("request.txt"),
            &core::request(&id, "standalone", ""),
            false,
        )
    }
    pub fn prune(&self, older_than: i64) -> io::Result<usize> {
        safe::reject_link_ancestors(&self.directory)?;
        let mut removed = 0;
        for e in fs::read_dir(&self.directory)? {
            let e = e?;
            let path = e.path();
            let m = fs::symlink_metadata(&path)?;
            if !m.is_dir() || safe::is_link(&m) {
                continue;
            }
            if e.file_name()
                .to_str()
                .and_then(core::revision_output)
                .is_some_and(|r| r < older_than)
                && matches!(storage::managed::delete_tree(&path), Ok(true))
            {
                removed += 1
            }
        }
        Ok(removed)
    }
    /// Blocking worker API. Host must call it off the UI thread; owns request
    /// serialization and never touches other sessions.
    pub fn send(
        &self,
        command: &str,
        argument: &str,
        cancel: Option<&AtomicBool>,
    ) -> io::Result<()> {
        if command.is_empty() || command.contains(['\r', '\n']) {
            return Err(io::Error::new(
                io::ErrorKind::InvalidInput,
                "Invalid bridge command",
            ));
        }
        let _guard = self.commands.lock().unwrap_or_else(|e| e.into_inner());
        let id = Uuid::new_v4().simple().to_string();
        let target = self.directory.join("request.txt");
        safe::reject_link_ancestors(&target)?;
        storage::atomic::write_protocol(&target, &core::request(&id, command, argument))?;
        let (ms, polls) = core::poll_policy(command);
        for _ in 0..polls {
            if cancel.is_some_and(|c| c.load(Ordering::Relaxed)) {
                return Err(io::Error::new(
                    io::ErrorKind::Interrupted,
                    "Cancelled bridge request",
                ));
            }
            std::thread::sleep(Duration::from_millis(ms));
            if let Some(state) = self.read()
                && state.reply == id
            {
                if !state.error.is_empty() {
                    return Err(io::Error::other(state.error));
                }
                return Ok(());
            }
        }
        Err(io::Error::new(
            io::ErrorKind::TimedOut,
            "绘图内核未响应，请保留工程后重新打开。",
        ))
    }
}
