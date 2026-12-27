use serde::{Deserialize, Serialize};
use std::{
    fs,
    io::{self, Read, Write},
    path::{Path, PathBuf},
};
use uuid::Uuid;
pub const VERSION: u16 = 1;
pub const MAX_FRAME: u32 = 65536;
pub use yeguo_light_viewport as viewport;

#[derive(Debug, Clone, Copy, Serialize, Deserialize, PartialEq, Eq)]
#[serde(rename_all = "snake_case")]
pub enum Host {
    LegacyCef84,
    ModernH5,
    Ruffle,
}
#[derive(Debug, Clone, Copy, Serialize, Deserialize, PartialEq, Eq)]
#[serde(rename_all = "snake_case")]
pub enum Channel {
    Official,
    Qq,
    C4399,
    C7k7k,
    C2144,
}
impl Channel {
    pub fn endpoint(self) -> &'static str {
        let c = match self {
            Self::Official => viewport::Channel::Official,
            Self::Qq => viewport::Channel::Qq,
            Self::C4399 => viewport::Channel::C4399,
            Self::C7k7k => viewport::Channel::C7k7k,
            Self::C2144 => viewport::Channel::C2144,
        };
        viewport::ENDPOINTS
            .iter()
            .find(|x| x.0 == c)
            .expect("registered channel")
            .2
    }
}
#[derive(Debug, Clone, Copy, Serialize, Deserialize, PartialEq, Eq)]
#[serde(rename_all = "snake_case")]
pub enum Provider {
    None,
    Bridge,
    Presentation,
}
#[derive(Debug, Clone, Copy, Serialize, Deserialize, PartialEq, Eq)]
#[serde(deny_unknown_fields)]
pub struct Handlers {
    pub bridge_present: bool,
    pub bridge_cookie: bool,
    pub presentation_cookie: bool,
    pub bridge_resource: bool,
    pub presentation_resource: bool,
    pub bridge_response: bool,
    pub presentation_response: bool,
}
#[derive(Debug, Clone, Copy, Serialize, Deserialize, PartialEq, Eq)]
pub struct Selection {
    pub cookie: Provider,
    pub resource: Provider,
    pub response: Provider,
}
pub fn select(h: Handlers) -> Selection {
    let p = |a, b, f, s| {
        if a {
            f
        } else if b {
            s
        } else {
            Provider::None
        }
    };
    Selection {
        cookie: p(
            h.bridge_present && h.bridge_cookie,
            h.presentation_cookie,
            Provider::Bridge,
            Provider::Presentation,
        ),
        resource: p(
            h.bridge_present && h.bridge_resource,
            h.presentation_resource,
            Provider::Bridge,
            Provider::Presentation,
        ),
        response: p(
            h.presentation_response,
            h.bridge_present && h.bridge_response,
            Provider::Presentation,
            Provider::Bridge,
        ),
    }
}
#[derive(Debug, Clone, Copy, Serialize, Deserialize, PartialEq, Eq)]
#[serde(rename_all = "snake_case")]
pub enum Target {
    Fixture,
    Channel(Channel),
}
#[derive(Debug, Clone, Serialize, Deserialize, PartialEq, Eq)]
#[serde(tag = "type", rename_all = "snake_case", deny_unknown_fields)]
pub enum Command {
    Start { host: Host },
    Navigate { session: String, target: Target },
    SelectHandlers { session: String, handlers: Handlers },
    Close { session: String },
}
#[derive(Debug, Clone, Serialize, Deserialize, PartialEq, Eq)]
#[serde(deny_unknown_fields)]
pub struct Request {
    pub version: u16,
    pub id: u64,
    pub command: Command,
}
#[derive(Debug, Clone, Copy, Serialize, Deserialize, PartialEq, Eq)]
#[serde(rename_all = "snake_case")]
pub enum ErrorCode {
    Version,
    InvalidId,
    AlreadyStarted,
    NoSession,
    StaleSession,
    LiveNotAuthorized,
    HostUnavailable,
    Io,
}
#[derive(Debug, Clone, Serialize, Deserialize, PartialEq, Eq)]
#[serde(tag = "type", rename_all = "snake_case", deny_unknown_fields)]
pub enum Event {
    SessionOpened {
        session: String,
        host: Host,
        fixture_only: bool,
        profile: PathBuf,
    },
    NavigationPrepared {
        session: String,
        url: String,
    }, // not a page-load event
    HandlersSelected {
        session: String,
        selection: Selection,
    },
    Closed {
        session: String,
    },
    Rejected {
        code: ErrorCode,
    },
}
#[derive(Debug, Clone, Serialize, Deserialize, PartialEq, Eq)]
#[serde(deny_unknown_fields)]
pub struct Response {
    pub version: u16,
    pub id: u64,
    pub event: Event,
}
pub fn send_frame<W: Write, T: Serialize>(w: &mut W, value: &T) -> io::Result<()> {
    let v = serde_json::to_vec(value).map_err(io::Error::other)?;
    if v.is_empty() || v.len() > MAX_FRAME as usize {
        return Err(io::Error::new(io::ErrorKind::InvalidData, "frame size"));
    }
    w.write_all(&(v.len() as u32).to_le_bytes())?;
    w.write_all(&v)?;
    w.flush()
}
pub fn read_frame<R: Read, T: serde::de::DeserializeOwned>(r: &mut R) -> io::Result<Option<T>> {
    let mut len = [0; 4];
    if r.read(&mut len[..1])? == 0 {
        return Ok(None);
    }
    r.read_exact(&mut len[1..])?;
    let len = u32::from_le_bytes(len);
    if len == 0 || len > MAX_FRAME {
        return Err(io::Error::new(io::ErrorKind::InvalidData, "frame size"));
    }
    let mut v = vec![0; len as usize];
    r.read_exact(&mut v)?;
    serde_json::from_slice(&v)
        .map(Some)
        .map_err(io::Error::other)
}
#[derive(Debug)]
pub struct LaunchPlan {
    pub program: PathBuf,
    pub args: Vec<String>,
    pub working_dir: PathBuf,
}
pub fn fixture_chromium_plan(
    program: &Path,
    profile: &Path,
    url: &FixtureUrl,
) -> io::Result<LaunchPlan> {
    let program = program.canonicalize()?;
    let profile = profile.canonicalize()?;
    if !profile.is_dir() || !program.is_file() || profile.read_dir()?.next().is_some() {
        return Err(io::Error::new(
            io::ErrorKind::InvalidInput,
            "explicit binary / empty isolated profile required",
        ));
    }
    let args = vec![
        "--headless=new".into(),
        "--remote-debugging-port=0".into(),
        "--remote-debugging-address=127.0.0.1".into(),
        "--disable-background-networking".into(),
        "--disable-component-update".into(),
        "--disable-sync".into(),
        "--no-first-run".into(),
        "--no-default-browser-check".into(),
        "--disable-extensions".into(),
        "--disable-renderer-backgrounding".into(),
        "--host-resolver-rules=MAP * ~NOTFOUND, EXCLUDE 127.0.0.1".into(),
        "--proxy-server=direct://".into(),
        "--proxy-bypass-list=*".into(),
        format!("--user-data-dir={}", profile.display()),
        url.as_string(),
    ];
    Ok(LaunchPlan {
        working_dir: profile,
        program,
        args,
    })
}
#[derive(Debug, Clone)]
pub struct FixtureUrl {
    port: u16,
}
impl FixtureUrl {
    pub fn from_bound_loopback(addr: std::net::SocketAddr) -> io::Result<Self> {
        if addr.ip() != std::net::IpAddr::V4(std::net::Ipv4Addr::LOCALHOST) || addr.port() == 0 {
            return Err(io::Error::new(io::ErrorKind::InvalidInput, "loopback only"));
        }
        Ok(Self { port: addr.port() })
    }
    pub fn as_string(&self) -> String {
        format!("http://127.0.0.1:{}/smoke.html", self.port)
    }
}
struct Session {
    id: String,
    profile: PathBuf,
}
pub struct FixturePort {
    root: PathBuf,
    url: FixtureUrl,
    last_id: u64,
    session: Option<Session>,
}
impl FixturePort {
    pub fn new(root: &Path, url: FixtureUrl) -> io::Result<Self> {
        let root = root.canonicalize()?;
        if !root.is_dir() {
            return Err(io::Error::new(io::ErrorKind::InvalidInput, "profile root"));
        }
        Ok(Self {
            root,
            url,
            last_id: 0,
            session: None,
        })
    }
    fn opened(&self, id: &str) -> Result<&Session, ErrorCode> {
        let s = self.session.as_ref().ok_or(ErrorCode::NoSession)?;
        if s.id != id {
            Err(ErrorCode::StaleSession)
        } else {
            Ok(s)
        }
    }
    fn apply(&mut self, command: Command) -> Result<Event, ErrorCode> {
        match command {
            Command::Start { host } => {
                if self.session.is_some() {
                    return Err(ErrorCode::AlreadyStarted);
                }
                // No actual legacy/WRY driver hooked up; fail closed instead of faking readiness.
                if host != Host::Ruffle {
                    return Err(ErrorCode::HostUnavailable);
                }
                let id = Uuid::new_v4().to_string();
                let profile = self.root.join(&id);
                fs::create_dir(&profile).map_err(|_| ErrorCode::Io)?;
                self.session = Some(Session {
                    id: id.clone(),
                    profile: profile.clone(),
                });
                Ok(Event::SessionOpened {
                    session: id,
                    host,
                    fixture_only: true,
                    profile,
                })
            }
            Command::Navigate { session, target } => {
                self.opened(&session)?;
                match target {
                    Target::Fixture => Ok(Event::NavigationPrepared {
                        session,
                        url: self.url.as_string(),
                    }),
                    Target::Channel(_) => Err(ErrorCode::LiveNotAuthorized),
                }
            }
            Command::SelectHandlers { session, handlers } => {
                self.opened(&session)?;
                Ok(Event::HandlersSelected {
                    session,
                    selection: select(handlers),
                })
            }
            Command::Close { session } => {
                self.opened(&session)?;
                self.session.take();
                Ok(Event::Closed { session })
            }
        }
    }
    pub fn execute(&mut self, r: Request) -> Response {
        let result = if r.version != VERSION {
            Err(ErrorCode::Version)
        } else if r.id == 0 || r.id <= self.last_id {
            Err(ErrorCode::InvalidId)
        } else {
            self.last_id = r.id;
            self.apply(r.command)
        };
        Response {
            version: VERSION,
            id: r.id,
            event: result.unwrap_or_else(|code| Event::Rejected { code }),
        }
    }
    pub fn profile(&self) -> Option<&Path> {
        self.session.as_ref().map(|s| s.profile.as_path())
    }
    pub fn serve<R: Read, W: Write>(&mut self, input: &mut R, out: &mut W) -> io::Result<()> {
        while let Some(request) = read_frame(input)? {
            let response = self.execute(request);
            send_frame(out, &response)?;
        }
        Ok(())
    }
}
mod loopback;
pub use loopback::FixtureServer;

#[cfg(test)]
mod tests;

// Host callbacks are emitted only by the actual GUI/container implementation after
// completion; the coordinator's NavigationPrepared is intentionally distinct.
// UI selection can change without altering typed session commands.
#[derive(Debug, Clone, Serialize, Deserialize, PartialEq, Eq)]
#[serde(tag = "type", rename_all = "snake_case", deny_unknown_fields)]
pub enum DriverEvent {
    Ready {
        session: String,
        host: Host,
    },
    PageLoaded {
        session: String,
        channel: Option<Channel>,
    },
    NavigationFailed {
        session: String,
        code: ErrorCode,
    },
    PopupBlocked {
        session: String,
    },
    Closed {
        session: String,
    },
}
pub trait BrowserDriver {
    // Paths and URLs are resolved by the trusted host and never accepted as IPC
    // request fields. A live driver additionally needs explicit authorization.
    fn start(
        &mut self,
        host: Host,
        session: &str,
        isolated_profile: &Path,
    ) -> Result<(), ErrorCode>;
    fn navigate_fixture(&mut self, session: &str, url: &FixtureUrl) -> Result<(), ErrorCode>;
    fn close(&mut self, session: &str) -> Result<(), ErrorCode>;
    fn poll_event(&mut self) -> Result<Option<DriverEvent>, ErrorCode>;
}
