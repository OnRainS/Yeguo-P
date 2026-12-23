use serde_json::json;
use std::{
    env,
    io::{self, BufRead, BufReader, Read, Write},
    net::{Ipv4Addr, SocketAddrV4, TcpStream},
    path::PathBuf,
    time::{Duration, Instant},
};
use yeguo_resource_pack::PackStore;
use yeguo_resource_transfer_host::{Adapter, Pools, Transport};
use yeguo_resource_update_core::{
    CostumeRecord, Headers, Outcome, RetryError, TaskError, TransportError,
};
#[derive(Default)]
struct LocalHttp {
    stream: Option<BufReader<TcpStream>>,
    deadline: Option<Instant>,
}
fn neterr(_: io::Error) -> TaskError {
    RetryError::Http(None, TransportError::General).into()
}
impl Transport for LocalHttp {
    fn open(
        &mut self,
        r: &CostumeRecord,
        deadline_ms: u64,
        _: &dyn Fn() -> bool,
    ) -> Outcome<Headers> {
        let rest = r
            .url
            .strip_prefix("http://127.0.0.1:")
            .expect("loopback only");
        let (port, path) = rest.split_once('/').unwrap();
        let addr = SocketAddrV4::new(Ipv4Addr::LOCALHOST, port.parse().unwrap());
        let mut s = TcpStream::connect(addr).map_err(neterr)?;
        s.set_read_timeout(Some(Duration::from_millis(50)))
            .map_err(neterr)?;
        write!(
            s,
            "GET /{path} HTTP/1.1\r\nHost: 127.0.0.1:{port}\r\nConnection: close\r\n\r\n"
        )
        .map_err(neterr)?;
        let mut reader = BufReader::new(s);
        let mut line = String::new();
        reader.read_line(&mut line).map_err(neterr)?;
        let status = line.split_whitespace().nth(1).unwrap().parse().unwrap();
        let mut len = None;
        let mut retry = None;
        loop {
            line.clear();
            reader.read_line(&mut line).map_err(neterr)?;
            if line.trim().is_empty() {
                break;
            }
            if let Some((k, v)) = line.split_once(':') {
                if k.eq_ignore_ascii_case("content-length") {
                    len = v.trim().parse().ok()
                }
                if k.eq_ignore_ascii_case("retry-after") {
                    retry = v.trim().parse::<u64>().ok().map(|n| n * 1000)
                }
            }
        }
        self.stream = Some(reader);
        self.deadline = Some(Instant::now() + Duration::from_millis(deadline_ms));
        Ok(Headers {
            status,
            content_length: len,
            retry_after_ms: retry,
        })
    }
    fn read(&mut self, b: &mut [u8], cancelled: &dyn Fn() -> bool) -> Outcome<usize> {
        loop {
            if cancelled() {
                return Err(TaskError::Cancelled);
            }
            if self.deadline.is_some_and(|d| Instant::now() >= d) {
                return Err(RetryError::Timeout.into());
            }
            match self.stream.as_mut().unwrap().read(b) {
                Ok(n) => return Ok(n),
                Err(e)
                    if matches!(
                        e.kind(),
                        io::ErrorKind::TimedOut | io::ErrorKind::WouldBlock
                    ) =>
                {
                    continue;
                }
                Err(e) => return Err(neterr(e)),
            }
        }
    }
    fn close(&mut self) {
        self.stream = None
    }
}
fn main() -> io::Result<()> {
    let a = env::args().skip(1).collect::<Vec<_>>();
    let root = PathBuf::from(&a[0]);
    let url = a[1].clone();
    let hash = a[2].clone();
    let mode = &a[3];
    let cache = root.join("UserData/Resources");
    let temp = root.join("UserData/Cache/Temporary/OfficialDownloads");
    let packs = PackStore::new(cache, &temp);
    let pools = Pools::default();
    let code = "m_hair001";
    if mode == "override" {
        let d = packs.costume_cache().join(code);
        std::fs::create_dir_all(&d)?;
        std::fs::write(d.join("player_override.flag"), "fixture")?;
    }
    let start = Instant::now();
    let cancel = || mode == "cancel" && start.elapsed() >= Duration::from_millis(150);
    let mut p = Adapter::new(LocalHttp::default(), &pools, &packs, &temp, &cancel)?;
    let record = CostumeRecord {
        code: code.into(),
        part: "hair".into(),
        url,
        hash,
        use_mask: false,
    };
    let out = p.download(&record, false);
    if let Ok(value) = &out {
        assert_eq!(value.spilled, mode == "large");
        assert!(value.received > 0);
    }
    let kind = match out {
        Ok(_) => "ok",
        Err(TaskError::Cancelled) => "cancelled",
        Err(TaskError::Failed(RetryError::Integrity)) => "integrity",
        Err(TaskError::Failed(RetryError::Http(..))) => "http",
        Err(TaskError::Failed(RetryError::InvalidData)) => "invalid",
        Err(TaskError::Failed(RetryError::LocalIo)) => "local",
        Err(e) => panic!("unexpected {e:?}"),
    };
    assert_eq!(pools.network_state().0, 0);
    assert_eq!(pools.local_state().0, 0);
    assert_eq!(pools.local_state().1, 0);
    let clean = !temp.is_dir()
        || std::fs::read_dir(&temp)?.all(|e| {
            !e.unwrap()
                .file_name()
                .to_string_lossy()
                .ends_with(".download")
        });
    println!(
        "{}",
        json!({"kind":kind,"packed":packs.is_packed(code),"clean":clean,"overridden":packs.override_exists(code)})
    );
    Ok(())
}
