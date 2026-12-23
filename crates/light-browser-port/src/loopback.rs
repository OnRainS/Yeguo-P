use super::FixtureUrl;
use std::{
    collections::BTreeMap,
    fs,
    io::{self, Read, Write},
    net::{Ipv4Addr, TcpListener, TcpStream},
    path::Path,
    sync::{
        Arc,
        atomic::{AtomicBool, Ordering},
    },
    thread::{self, JoinHandle},
    time::Duration,
};
const FILES: [(&str, &str); 7] = [
    ("smoke.html", "text/html;charset=utf-8"),
    ("fixture.js", "application/javascript"),
    ("ruffle.js", "application/javascript"),
    ("avm1.swf", "application/x-shockwave-flash"),
    ("avm2.swf", "application/x-shockwave-flash"),
    ("ruffle_web-wasm_mvp_bg.UMWKJ7EM.wasm", "application/wasm"),
    ("ruffle_web_bg.QDRSAAAZ.wasm", "application/wasm"),
];
type Assets = BTreeMap<String, (&'static str, Vec<u8>)>;
pub struct FixtureServer {
    url: FixtureUrl,
    stop: Arc<AtomicBool>,
    worker: Option<JoinHandle<()>>,
}
impl FixtureServer {
    pub fn start(root: &Path) -> io::Result<Self> {
        let root = root.canonicalize()?;
        let mut files = Assets::new();
        for (name, mime) in FILES {
            let p = root.join(name).canonicalize()?;
            if p.parent() != Some(root.as_path()) || p.metadata()?.len() > 32 * 1024 * 1024 {
                return Err(io::Error::new(
                    io::ErrorKind::InvalidData,
                    "fixture asset invariant",
                ));
            }
            files.insert(format!("/{name}"), (mime, fs::read(p)?));
        }
        let listener = TcpListener::bind((Ipv4Addr::LOCALHOST, 0))?;
        let addr = listener.local_addr()?;
        let url = FixtureUrl::from_bound_loopback(addr)?;
        listener.set_nonblocking(true)?;
        let stop = Arc::new(AtomicBool::new(false));
        let token = stop.clone();
        let host = format!("127.0.0.1:{}", addr.port());
        let worker = thread::Builder::new()
            .name("fixture-loopback".into())
            .spawn(move || {
                while !token.load(Ordering::Acquire) {
                    match listener.accept() {
                        Ok((mut s, a)) if a.ip().is_loopback() => {
                            if let Err(e) = reply(&mut s, &files, &host) {
                                eprintln!("loopback fixture IO: {e}");
                            }
                        }
                        Ok(_) => {}
                        Err(e) if e.kind() == io::ErrorKind::WouldBlock => {
                            thread::sleep(Duration::from_millis(5))
                        }
                        Err(_) => break,
                    }
                }
            })?;
        Ok(Self {
            url,
            stop,
            worker: Some(worker),
        })
    }
    pub fn url(&self) -> FixtureUrl {
        self.url.clone()
    }
}
impl Drop for FixtureServer {
    fn drop(&mut self) {
        self.stop.store(true, Ordering::Release);
        if let Some(h) = self.worker.take() {
            let _ = h.join();
        }
    }
}
fn reply(s: &mut TcpStream, files: &Assets, host: &str) -> io::Result<()> {
    s.set_nonblocking(false)?;
    s.set_read_timeout(Some(Duration::from_secs(2)))?;
    s.set_write_timeout(Some(Duration::from_secs(2)))?;
    let mut req = Vec::new();
    let mut block = [0; 1024];
    loop {
        let n = s.read(&mut block)?;
        if n == 0 {
            return Ok(());
        }
        req.extend_from_slice(&block[..n]);
        if req.len() > 8192 {
            return Ok(());
        }
        if req.windows(4).any(|w| w == b"\r\n\r\n") {
            break;
        }
    }
    let Ok(raw) = std::str::from_utf8(&req) else {
        return Ok(());
    };
    let mut lines = raw.split("\r\n");
    let mut first = lines.next().unwrap_or("").split_whitespace();
    let method = first.next();
    let path = first.next();
    let version = first.next();
    let hosts = lines
        .take_while(|l| !l.is_empty())
        .filter_map(|l| l.split_once(':'))
        .filter(|(k, _)| k.eq_ignore_ascii_case("host"))
        .map(|(_, v)| v.trim())
        .collect::<Vec<_>>();
    let valid = method == Some("GET")
        && version == Some("HTTP/1.1")
        && first.next().is_none()
        && hosts == [host];
    let asset = if valid {
        path.and_then(|p| files.get(p))
    } else {
        None
    };
    let (status, mime, body) = match asset {
        Some((m, b)) => ("200 OK", *m, b.as_slice()),
        None => ("404 Not Found", "text/plain", b"Not found".as_slice()),
    };
    write!(
        s,
        "HTTP/1.1 {status}\r\nContent-Type: {mime}\r\nContent-Length: {}\r\nConnection: close\r\nCache-Control: no-store\r\nX-Content-Type-Options: nosniff\r\nContent-Security-Policy: default-src 'self'; script-src 'self' 'unsafe-eval' 'wasm-unsafe-eval'; style-src 'self' 'unsafe-inline'; img-src 'self' blob: data:; connect-src 'self'; worker-src 'self' blob:; font-src 'self' data:; object-src 'none'; frame-ancestors 'none'; base-uri 'none'\r\n\r\n",
        body.len()
    )?;
    s.write_all(body)
}
