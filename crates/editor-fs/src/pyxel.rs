use crate::core;
use serde_json::Value;
use std::{
    fs::{self, OpenOptions},
    io::{self, Read, Write},
    path::{Path, PathBuf},
    process::{Child, ChildStdin, ChildStdout, Command, Stdio},
    sync::{
        atomic::{AtomicBool, Ordering},
        mpsc,
    },
    thread,
    time::{Duration, Instant},
};
use uuid::Uuid;
fn invalid(s: &str) -> io::Error {
    io::Error::new(io::ErrorKind::InvalidData, s)
}
#[derive(Clone, Debug, PartialEq, Eq)]
pub struct RenderResult {
    pub width: i32,
    pub height: i32,
    pub frames: i32,
    pub duration: i32,
    pub pixels: Vec<u8>,
    pub log: String,
}
impl RenderResult {
    pub fn write(&self, path: &Path) -> io::Result<()> {
        if core::rgba_bytes(self.width, self.height, self.frames, self.duration)
            != Some(self.pixels.len())
        {
            return Err(invalid("Invalid pixel package"));
        }
        let tmp =
            yeguo_storage_fs::atomic::suffixed(path, &format!(".{}.tmp", Uuid::new_v4().simple()));
        let result = (|| {
            let mut f = OpenOptions::new().create_new(true).write(true).open(&tmp)?;
            f.write_all(b"YGPX0001")?;
            for x in [self.width, self.height, self.frames, self.duration] {
                f.write_all(&x.to_le_bytes())?;
            }
            f.write_all(&self.pixels)?;
            f.flush()?;
            drop(f);
            fs::rename(&tmp, path)
        })();
        let _ = fs::remove_file(tmp);
        result
    }
}
pub fn read_result(mut stream: impl Read) -> io::Result<RenderResult> {
    let mut size = [0; 4];
    stream.read_exact(&mut size)?;
    let size =
        core::pyxel_header_length(size).ok_or_else(|| invalid("Pyxel 返回了无效协议头。"))?;
    let mut header = vec![0; size];
    stream.read_exact(&mut header)?;
    let v: Value = serde_json::from_slice(&header).map_err(io::Error::other)?;
    match v["ok"].as_bool() {
        Some(true) => {}
        Some(false) => {
            return Err(io::Error::other(
                v["error"].as_str().unwrap_or("Pyxel worker error"),
            ));
        }
        None => return Err(invalid("Missing Pyxel result status")),
    }
    let number = |k: &str| {
        v[k].as_i64()
            .and_then(|n| i32::try_from(n).ok())
            .ok_or_else(|| invalid("Invalid Pyxel dimensions"))
    };
    let (width, height, frames, duration) = (
        number("width")?,
        number("height")?,
        number("frames")?,
        number("duration")?,
    );
    let len = core::rgba_bytes(width, height, frames, duration)
        .ok_or_else(|| invalid("Pyxel 像素包尺寸或格式不正确。"))?;
    if v["format"].as_str() != Some("RGBA8-straight") || v["bytes"].as_u64() != Some(len as u64) {
        return Err(invalid("Pyxel 像素包尺寸或格式不正确。"));
    }
    let mut pixels = vec![0; len];
    stream.read_exact(&mut pixels)?;
    let log = match v.get("log") {
        Some(Value::Null) => String::new(),
        Some(Value::String(s)) => s.clone(),
        _ => return Err(invalid("Invalid Pyxel log")),
    };
    Ok(RenderResult {
        width,
        height,
        frames,
        duration,
        pixels,
        log,
    })
}
pub fn lab_path(app: &Path, source: &Path) -> PathBuf {
    let packaged = app.join("PyxelLab");
    if packaged.join("worker.py").is_file() {
        packaged
    } else {
        source.join("Tools/PyxelLab")
    }
}
pub fn discover_python(app: &Path, source: &Path, explicit: Option<&Path>) -> Option<PathBuf> {
    if let Some(p) = explicit.filter(|p| !p.as_os_str().to_string_lossy().trim().is_empty()) {
        return p.is_file().then(|| p.to_owned());
    }
    for p in [
        app.join("ThirdParty/Pyxel/python.exe"),
        source.join("Tools/PyxelLab/.venv/Scripts/python.exe"),
    ] {
        if p.is_file() {
            return Some(p);
        }
    }
    app.ancestors().find_map(|dir| {
        let p = dir.join("Tools/PyxelLab/.venv/Scripts/python.exe");
        (dir.join("YeGuo.UI.Prototype.csproj").is_file() && p.is_file()).then_some(p)
    })
}
#[cfg(windows)]
mod job {
    use std::{ffi::c_void, io, os::windows::io::AsRawHandle, process::Child};
    type Handle = *mut c_void;
    #[repr(C)]
    struct Basic {
        process: i64,
        job: i64,
        flags: u32,
        min: usize,
        max: usize,
        active: u32,
        affinity: usize,
        priority: u32,
        scheduling: u32,
    }
    #[repr(C)]
    struct Counters {
        read_ops: u64,
        write_ops: u64,
        other_ops: u64,
        read_bytes: u64,
        write_bytes: u64,
        other_bytes: u64,
    }
    #[repr(C)]
    struct Extended {
        basic: Basic,
        io: Counters,
        process_mem: usize,
        job_mem: usize,
        peak_process: usize,
        peak_job: usize,
    }
    #[link(name = "kernel32")]
    unsafe extern "system" {
        fn CreateJobObjectW(attributes: *mut c_void, name: *const u16) -> Handle;
        fn SetInformationJobObject(job: Handle, class: i32, info: *const c_void, len: u32) -> i32;
        fn AssignProcessToJobObject(job: Handle, process: Handle) -> i32;
        fn CloseHandle(handle: Handle) -> i32;
    }
    pub struct Job(Handle);
    // Win32 handles are process-wide, uniquely owned here and closed once by Drop.
    // Moving the handle to the host worker thread does not change its validity.
    unsafe impl Send for Job {}
    impl Job {
        pub fn attach(child: &Child) -> io::Result<Self> {
            // New unnamed job is owned solely by this worker; closing it kills that job's process tree.
            let handle = unsafe { CreateJobObjectW(std::ptr::null_mut(), std::ptr::null()) };
            if handle.is_null() {
                return Err(io::Error::last_os_error());
            }
            let job = Self(handle);
            let mut info: Extended = unsafe { std::mem::zeroed() };
            info.basic.flags = 0x2000;
            if unsafe {
                SetInformationJobObject(
                    handle,
                    9,
                    (&info as *const Extended).cast(),
                    std::mem::size_of::<Extended>() as u32,
                )
            } == 0
            {
                return Err(io::Error::last_os_error());
            }
            if unsafe { AssignProcessToJobObject(handle, child.as_raw_handle()) } == 0 {
                return Err(io::Error::last_os_error());
            }
            Ok(job)
        }
    }
    impl Drop for Job {
        fn drop(&mut self) {
            unsafe { CloseHandle(self.0) };
        }
    }
}
struct Worker {
    child: Child,
    input: Option<ChildStdin>,
    output: Option<ChildStdout>,
    stderr: Option<thread::JoinHandle<()>>,
    #[cfg(windows)]
    job: Option<job::Job>,
}
impl Worker {
    fn start(python: &Path, lab: &Path) -> io::Result<Self> {
        let script = lab.join("worker.py");
        if !python.is_file() || !script.is_file() {
            return Err(io::Error::new(
                io::ErrorKind::NotFound,
                "找不到 Pyxel Python 环境或 worker.py",
            ));
        }
        let mut command = Command::new(python);
        command
            .args(["-B", "-u"])
            .arg(script)
            .current_dir(lab)
            .env("PYTHONUTF8", "1")
            .stdin(Stdio::piped())
            .stdout(Stdio::piped())
            .stderr(Stdio::piped());
        #[cfg(windows)]
        {
            use std::os::windows::process::CommandExt;
            command.creation_flags(0x08000000);
        }
        let mut child = command.spawn()?;
        #[cfg(windows)]
        let job = match job::Job::attach(&child) {
            Ok(j) => Some(j),
            Err(e) => {
                let _ = child.kill();
                let _ = child.wait();
                return Err(e);
            }
        };
        let input = child.stdin.take();
        let output = child.stdout.take();
        let stderr = child.stderr.take().map(|mut e| {
            thread::spawn(move || {
                let _ = io::copy(&mut e, &mut io::sink());
            })
        });
        Ok(Self {
            child,
            input,
            output,
            stderr,
            #[cfg(windows)]
            job,
        })
    }
    fn close(&mut self) {
        self.input.take();
        self.output.take();
        #[cfg(windows)]
        drop(self.job.take());
        let _ = self.child.kill();
        let _ = self.child.wait();
        if let Some(reader) = self.stderr.take() {
            let _ = reader.join();
        }
    }
}
impl Drop for Worker {
    fn drop(&mut self) {
        self.close();
    }
}
pub struct PyxelService {
    python: PathBuf,
    lab: PathBuf,
    worker: Option<Worker>,
}
impl PyxelService {
    pub fn new(python: PathBuf, lab: PathBuf) -> Self {
        Self {
            python,
            lab,
            worker: None,
        }
    }
    fn ensure(&mut self) -> io::Result<()> {
        if let Some(w) = self.worker.as_mut()
            && w.child.try_wait()?.is_none()
        {
            return Ok(());
        }
        drop(self.worker.take());
        self.worker = Some(Worker::start(&self.python, &self.lab)?);
        Ok(())
    }
    pub fn dispose(&mut self) {
        drop(self.worker.take())
    }
    /// Blocking API for the host worker queue. A dedicated I/O reader/writer means
    /// timeout or cancellation can close this service's own child without hanging UI.
    pub fn render(
        &mut self,
        filename: &str,
        source: &str,
        cancel: Option<&AtomicBool>,
    ) -> io::Result<RenderResult> {
        self.render_with_timeout(filename, source, cancel, Duration::from_secs(20))
    }
    pub fn render_with_timeout(
        &mut self,
        filename: &str,
        source: &str,
        cancel: Option<&AtomicBool>,
        timeout: Duration,
    ) -> io::Result<RenderResult> {
        if cancel.is_some_and(|c| c.load(Ordering::Relaxed)) {
            return Err(io::Error::new(io::ErrorKind::Interrupted, "Cancelled"));
        }
        self.ensure()?;
        let w = self.worker.as_mut().unwrap();
        let (mut input, mut output) = (
            w.input
                .take()
                .ok_or_else(|| invalid("Worker input unavailable"))?,
            w.output
                .take()
                .ok_or_else(|| invalid("Worker output unavailable"))?,
        );
        let request = serde_json::json!({"filename":filename,"source":source}).to_string() + "\n";
        let (tx, rx) = mpsc::sync_channel(1);
        let task = thread::spawn(move || {
            let result = (|| {
                input.write_all(request.as_bytes())?;
                input.flush()?;
                read_result(&mut output)
            })();
            let _ = tx.send((input, output, result));
        });
        let deadline = Instant::now() + timeout;
        loop {
            if cancel.is_some_and(|c| c.load(Ordering::Relaxed)) || Instant::now() >= deadline {
                let cancelled = cancel.is_some_and(|c| c.load(Ordering::Relaxed));
                self.dispose();
                drop(rx);
                let _ = task.join();
                return Err(if cancelled {
                    io::Error::new(io::ErrorKind::Interrupted, "Cancelled")
                } else {
                    io::Error::new(
                        io::ErrorKind::TimedOut,
                        "脚本运行超过20秒，已停止；原工程保持不变。",
                    )
                });
            }
            match rx.recv_timeout(Duration::from_millis(20)) {
                Ok((input, output, result)) => {
                    let _ = task.join();
                    if result.is_ok() {
                        let worker = self.worker.as_mut().unwrap();
                        worker.input = Some(input);
                        worker.output = Some(output);
                    } else {
                        drop(input);
                        drop(output);
                        self.dispose();
                    }
                    return result;
                }
                Err(mpsc::RecvTimeoutError::Timeout) => {}
                Err(mpsc::RecvTimeoutError::Disconnected) => {
                    self.dispose();
                    let _ = task.join();
                    return Err(invalid("Pyxel worker disconnected"));
                }
            }
        }
    }
}
