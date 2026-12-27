use serde_json::{Value, json};
use std::{
    fs, io,
    path::{Path, PathBuf},
    sync::{
        Arc,
        atomic::{AtomicBool, Ordering},
    },
    thread,
    time::Duration,
};
use yeguo_editor_fs::{bridge::Bridge, pyxel::PyxelService, runtime};
fn emit(n: &str, v: Value) {
    println!("{n}|{v}")
}
fn norm(t: String) -> String {
    t.replace("\r\n", "\n")
}
fn fake_ack(request: PathBuf, state: PathBuf, error: &str) -> thread::JoinHandle<()> {
    let error = error.to_owned();
    thread::spawn(move || {
        for _ in 0..500 {
            if let Ok(text) = fs::read_to_string(&request)
                && let Some(id) = text.lines().next()
            {
                fs::write(
                    &state,
                    format!("YEGUO-BRIDGE-1\n11\n0\n{id}\n{error}\nFront"),
                )
                .unwrap();
                return;
            }
            thread::sleep(Duration::from_millis(5));
        }
        panic!("fake ack timed out")
    })
}
fn hex(bytes: &[u8]) -> String {
    bytes.iter().map(|b| format!("{b:02X}")).collect()
}
fn main() -> io::Result<()> {
    let root = PathBuf::from(std::env::args().nth(1).unwrap());
    fs::create_dir_all(&root)?;
    let run = root.join("Runtime");
    let workshop = root.join("Workshop");
    fs::create_dir_all(run.join("InProcessDeps"))?;
    fs::create_dir_all(&workshop)?;
    let exe = run.join("libresprite.exe");
    fs::write(&exe, "fixture")?;
    fs::write(run.join("InProcessDeps/yeguo-editor-host.dll"), "fixture")?;
    let editor = root.join("native");
    let sessions = root.join("sessions");
    let project = workshop.join("p art.ase");
    fs::write(&project, "fixture")?;
    fs::write(
        runtime::manifest_path(&project),
        r#"{"layers":[{"name":"Reference","export":false},{"name":"Front","export":true},{"name":"Back","export":true}]}"#,
    )?;
    emit(
        "runtime",
        json!(runtime::prepare(&exe, &workshop, &project, &editor, false)? == exe),
    );
    let config = editor.join("libresprite.ini");
    emit("default_ini", json!(norm(fs::read_to_string(&config)?)));
    let pref = fs::read_dir(editor.join("files"))?.next().unwrap()?.path();
    emit("pref", json!(norm(fs::read_to_string(&pref)?)));
    fs::write(&pref, "keep")?;
    fs::write(
        &config,
        "[other]\nfoo = bar\n[General]\n  Language =   en\n[MiniEditor]\nEnabled = true\n",
    )?;
    runtime::prepare(&exe, &workshop, &project, &editor, false)?;
    emit("existing_ini", json!(norm(fs::read_to_string(&config)?)));
    emit("existing_pref", json!(fs::read_to_string(&pref)?));
    fs::write(&config, "[other]\nfoo=1\n")?;
    runtime::prepare(&exe, &workshop, &project, &editor, false)?;
    emit("missing_general", json!(norm(fs::read_to_string(&config)?)));
    fs::write(&config, "[general]\nother=1\n[other]\na=2\n")?;
    runtime::prepare(&exe, &workshop, &project, &editor, false)?;
    emit(
        "missing_language",
        json!(norm(fs::read_to_string(&config)?)),
    );
    let reference = workshop.join("reference.png");
    fs::write(&reference, "fixture")?;
    runtime::prepare(&exe, &workshop, &reference, &editor, true)?;
    emit(
        "ref_pref_count",
        json!(fs::read_dir(editor.join("files"))?.count()),
    );
    let missing = runtime::prepare(
        &root.join("Missing/libresprite.exe"),
        &workshop,
        &project,
        &editor,
        false,
    )
    .is_err_and(|e| e.kind() == io::ErrorKind::NotFound);
    let unicode = runtime::prepare(
        &root.join("中文/libresprite.exe"),
        &workshop,
        &project,
        &editor,
        false,
    )
    .is_err_and(|e| e.kind() == io::ErrorKind::InvalidData);
    emit(
        "runtime_errors",
        json!({"missing":missing,"unicode":unicode}),
    );
    let bridge = Bridge::create(&sessions, &project, true, std::process::id())?;
    let session = bridge.directory();
    emit(
        "layers",
        json!(
            fs::read_to_string(session.join("layers.txt"))?
                .lines()
                .map(|s| if Path::new(s) == project {
                    "project".into()
                } else {
                    s.to_owned()
                })
                .collect::<Vec<_>>()
        ),
    );
    emit(
        "owner",
        json!(
            fs::read_to_string(session.join("owner.pid"))?
                .parse::<u32>()
                .unwrap()
                > 0
        ),
    );
    let other = Bridge::create(&sessions, &reference, false, std::process::id())?;
    emit(
        "ref_layers",
        json!(
            fs::read_to_string(other.directory().join("layers.txt"))?
                .lines()
                .count()
        ),
    );
    let state = session.join("state.txt");
    for (name, body) in [
        ("valid", "YEGUO-BRIDGE-1\n7\n1\nreply\n\nFront"),
        (
            "error",
            "YEGUO-BRIDGE-1\r\n8\r\n0\r\nreply\r\nNo active document\r\nBack",
        ),
        (
            "unknown",
            "YEGUO-BRIDGE-1\n9\n0\nreply\nUnknown developer phrase\nBack",
        ),
        ("bad", "INVALID\n9\n0\nreply\n\nBack"),
        ("bad_revision", "YEGUO-BRIDGE-1\nnot-int\n0\nreply\n\nBack"),
    ] {
        fs::write(&state, body)?;
        let v=bridge.read().map(|s|json!({"Revision":s.revision,"Dirty":s.dirty,"Reply":s.reply,"Error":s.error,"Layer":s.layer}));
        emit(&format!("state_{name}"), json!(v))
    }
    fs::remove_file(&state)?;
    let cp = state.clone();
    let appear = thread::spawn(move || {
        thread::sleep(Duration::from_millis(30));
        fs::write(cp, "YEGUO-BRIDGE-1\n10\n0\nreply\n\nFront").unwrap();
    });
    emit("transient", json!(bridge.read().map(|s| s.revision)));
    appear.join().unwrap();
    bridge.request_standalone()?;
    let request = session.join("request.txt");
    let text = fs::read_to_string(&request)?;
    let lines = text.lines().collect::<Vec<_>>();
    emit(
        "detach",
        json!({"id":uuid::Uuid::parse_str(lines[0]).is_ok(),"command":lines[1]}),
    );
    fs::remove_file(&request)?;
    for n in [
        "snapshot-1",
        "preview-2",
        "snapshot-3",
        "preview-abc",
        "unknown",
    ] {
        fs::create_dir(session.join(n))?;
    }
    bridge.prune(3)?;
    let mut dirs: Vec<_> = fs::read_dir(session)?
        .filter_map(Result::ok)
        .filter(|e| e.path().is_dir())
        .map(|e| e.file_name().to_string_lossy().into_owned())
        .collect();
    dirs.sort();
    emit("prune", json!(dirs));
    let ack = fake_ack(request.clone(), state.clone(), "");
    bridge.send("tool", "x", None)?;
    ack.join().unwrap();
    emit("send", json!(true));
    fs::remove_file(&request)?;
    let ack = fake_ack(request, state, "No active document");
    let err = bridge.send("save", "", None).unwrap_err().to_string();
    ack.join().unwrap();
    emit("send_error", json!(err));
    let lab = root.join("PyxelLab");
    fs::create_dir_all(&lab)?;
    fs::copy(root.join("worker.py"), lab.join("worker.py"))?;
    let mut service = PyxelService::new(PathBuf::from(r"F:\Anaconda\python.exe"), lab);
    for mode in [
        "valid",
        "wrong_bytes",
        "invalid_header",
        "error",
        "valid",
        "short_pixels",
        "valid",
    ] {
        let r = service.render("fixture.py", mode, None);
        let (status, data) = match r {
            Ok(v) => {
                let data = json!({"Width":v.width,"Height":v.height,"Frames":v.frames,"Duration":v.duration,"pixels":hex(&v.pixels),"Log":v.log});
                let p = root.join("result.ygpx");
                v.write(&p)?;
                ("ok", Some((data, hex(&fs::read(p)?))))
            }
            Err(e) => {
                let status = match e.kind() {
                    io::ErrorKind::InvalidData => "invalid",
                    io::ErrorKind::Other => "error",
                    _ => "io",
                };
                eprintln!("worker mode {mode}: {e}");
                (status, None)
            }
        };
        emit(
            &format!(
                "pyxel_{}_{suffix}",
                mode,
                suffix = if mode == "valid" {
                    "00000000-0000-0000-0000-000000000000"
                } else {
                    ""
                }
            ),
            json!({"status":status,"data":data.as_ref().map(|(d,_)|d)}),
        );
        if let Some((_, b)) = data {
            emit("binary", json!(b));
        }
    }
    let cancel = Arc::new(AtomicBool::new(false));
    let c = cancel.clone();
    let task = thread::spawn(move || {
        thread::sleep(Duration::from_millis(150));
        c.store(true, Ordering::Relaxed)
    });
    let r = service.render("fixture.py", "hang", Some(&cancel));
    task.join().unwrap();
    emit(
        "cancel",
        json!(r.is_err_and(|e| e.kind() == io::ErrorKind::Interrupted)),
    );
    emit(
        "restart_after_cancel",
        json!(service.render("fixture.py", "valid", None)?.frames),
    );
    Ok(())
}
