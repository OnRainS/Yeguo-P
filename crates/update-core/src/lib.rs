use std::cmp::Ordering;

#[derive(Debug, Clone, PartialEq, Eq)]
pub struct Version {
    numbers: [i32; 4],
    pre: Option<String>,
}
impl Version {
    pub fn parse(text: &str) -> Option<Self> {
        let text = text.trim();
        let core = text.split('+').next()?;
        let (core, pre) = if let Some((v, p)) = core.split_once('-') {
            if p.trim().is_empty() {
                return None;
            }
            (v, Some(p.to_owned()))
        } else {
            (core, None)
        };
        let parts = core.split('.').collect::<Vec<_>>();
        if !(2..=4).contains(&parts.len()) {
            return None;
        }
        let mut numbers = [0; 4];
        for (i, p) in parts.iter().enumerate() {
            let p = p.trim();
            if p.is_empty() || !p.bytes().all(|b| b.is_ascii_digit()) {
                return None;
            }
            numbers[i] = p.parse().ok()?;
        }
        Some(Self { numbers, pre })
    }
    pub fn precedence(&self, other: &Self) -> Ordering {
        let n = self.numbers.cmp(&other.numbers);
        if n != Ordering::Equal {
            return n;
        }
        match (&self.pre, &other.pre) {
            (None, None) => Ordering::Equal,
            (None, Some(_)) => Ordering::Greater,
            (Some(_), None) => Ordering::Less,
            (Some(a), Some(b)) => {
                let mut a = a.split('.');
                let mut b = b.split('.');
                loop {
                    match (a.next(), b.next()) {
                        (None, None) => return Ordering::Equal,
                        (None, Some(_)) => return Ordering::Less,
                        (Some(_), None) => return Ordering::Greater,
                        (Some(x), Some(y)) => {
                            let compare = match (x.trim().parse::<i32>(), y.trim().parse::<i32>()) {
                                (Ok(x), Ok(y)) => x.cmp(&y),
                                (Ok(_), Err(_)) => Ordering::Less,
                                (Err(_), Ok(_)) => Ordering::Greater,
                                (Err(_), Err(_)) => x
                                    .to_uppercase()
                                    .encode_utf16()
                                    .cmp(y.to_uppercase().encode_utf16()),
                            };
                            if compare != Ordering::Equal {
                                return compare;
                            }
                        }
                    }
                }
            }
        }
    }
    pub fn normalized(&self) -> String {
        let [a, b, c, d] = self.numbers;
        let mut s = if d == 0 {
            format!("{a}.{b}.{c}")
        } else {
            format!("{a}.{b}.{c}.{d}")
        };
        if let Some(pre) = &self.pre {
            s.push('-');
            s.push_str(pre)
        }
        s
    }
}
pub fn is_newer(latest: &str, installed: &str) -> bool {
    matches!((Version::parse(latest),Version::parse(installed)),(Some(a),Some(b))if a.precedence(&b)==Ordering::Greater)
}
fn safe_name(s: &str) -> bool {
    !s.is_empty()
        && s.bytes()
            .all(|b| b.is_ascii_alphanumeric() || matches!(b, b'_' | b'.' | b'-'))
}
fn escape(s: &str) -> String {
    let mut out = String::new();
    for b in s.bytes() {
        if b.is_ascii_alphanumeric() || matches!(b, b'-' | b'.' | b'_' | b'~') {
            out.push(b as char)
        } else {
            out.push_str(&format!("%{b:02X}"))
        }
    }
    out
}
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub enum Error {
    InvalidRepository,
    InvalidPackage,
    InvalidVersion,
    InvalidDigest,
    InvalidSize,
    MissingPrepared,
}
pub fn asset_url(repo: &str, id: &str, version: &str, file: &str) -> Result<String, Error> {
    let (owner, name) = repo.split_once('/').ok_or(Error::InvalidRepository)?;
    // Reject dot path segments even though the legacy regex admitted them.
    if !safe_name(owner)
        || !safe_name(name)
        || matches!(owner, "." | "..")
        || matches!(name, "." | "..")
    {
        return Err(Error::InvalidRepository);
    }
    if id != "YeGuoP" || !file.strip_suffix(".nupkg").is_some_and(safe_name) {
        return Err(Error::InvalidPackage);
    }
    let v = Version::parse(version).ok_or(Error::InvalidVersion)?;
    Ok(format!(
        "https://github.com/{repo}/releases/download/v{}/{}",
        escape(&v.normalized()),
        escape(file)
    ))
}
pub fn validate_release(
    repo: &str,
    id: &str,
    version: &str,
    file: &str,
    sha256: &str,
    size: i64,
) -> Result<String, Error> {
    let url = asset_url(repo, id, version, file)?;
    if size <= 0 {
        return Err(Error::InvalidSize);
    }
    if sha256.len() != 64 || !sha256.bytes().all(|b| b.is_ascii_hexdigit()) {
        return Err(Error::InvalidDigest);
    }
    Ok(url)
}
#[derive(Clone, Copy, Debug, PartialEq, Eq, Default)]
pub enum Phase {
    #[default]
    Idle,
    Checking,
    Downloading,
    Ready,
    Current,
    Failed,
    Unmanaged,
}
#[derive(Clone, Debug, Default, PartialEq, Eq)]
pub struct State {
    pub attempt: i64,
    pub success: i64,
    pub latest: Option<String>,
    pub error: Option<String>,
    pub stage: Phase,
    pub progress: i32,
}
impl State {
    pub fn restored(mut self) -> Self {
        if !matches!(self.stage, Phase::Failed | Phase::Current) {
            self.stage = Phase::Idle
        }
        self.progress = 0;
        self
    }
    pub fn view(&self, installed: bool, in_flight: bool, pending: Option<&str>) -> Self {
        let mut s = self.clone();
        if !installed {
            s.stage = Phase::Unmanaged;
            s.latest = None;
            s.error = None;
        } else if !in_flight {
            if let Some(v) = pending {
                s.stage = Phase::Ready;
                s.latest = Some(v.into());
                s.progress = 100;
                s.error = None;
            } else if s.stage == Phase::Ready {
                s.stage = Phase::Idle;
                s.latest = None;
                s.progress = 0;
            }
        }
        s
    }
    pub fn available(&self, installed: &str) -> bool {
        self.latest
            .as_deref()
            .is_some_and(|v| is_newer(v, installed))
    }
    pub fn prepared(&self, installed: &str) -> bool {
        self.stage == Phase::Ready && self.available(installed)
    }
    pub fn checking(mut self, now: i64) -> Self {
        self.attempt = now;
        self.stage = Phase::Checking;
        self.error = None;
        self
    }
    pub fn current(mut self, now: i64) -> Self {
        self.success = now;
        self.latest = None;
        self.stage = Phase::Current;
        self
    }
    pub fn downloading(mut self, latest: String) -> Self {
        self.latest = Some(latest);
        self.stage = Phase::Downloading;
        self.progress = 0;
        self
    }
    pub fn progress(mut self, p: i32) -> Self {
        self.progress = p.clamp(0, 100);
        self
    }
    pub fn ready(mut self, pending: Option<String>, now: i64) -> Result<Self, Error> {
        self.latest = Some(pending.ok_or(Error::MissingPrepared)?);
        self.stage = Phase::Ready;
        self.progress = 100;
        self.success = now;
        Ok(self)
    }
    pub fn failed(mut self, message: String) -> Self {
        self.stage = Phase::Failed;
        self.error = Some(message);
        self
    }
}
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub enum Decision {
    InFlight,
    Skip,
    Start,
}
#[derive(Default)]
pub struct Gate {
    startup_started: bool,
    in_flight: bool,
    restart_requested: bool,
}
impl Gate {
    pub fn begin(&mut self, manual: bool, installed: bool, prepared: bool) -> Decision {
        if self.in_flight {
            return Decision::InFlight;
        }
        if !installed || prepared || (!manual && self.startup_started) {
            return Decision::Skip;
        }
        if !manual {
            self.startup_started = true
        }
        self.in_flight = true;
        Decision::Start
    }
    pub fn finish(&mut self) {
        self.in_flight = false
    }
    pub fn request_restart(&mut self) {
        self.restart_requested = true
    }
    pub fn cancel_restart(&mut self) {
        self.restart_requested = false
    }
    pub fn restart_requested(&self) -> bool {
        self.restart_requested
    }
}
#[cfg(test)]
mod tests {
    use super::*;
    #[test]
    fn upgrade_state_and_gate() {
        let mut gate = Gate::default();
        assert_eq!(gate.begin(false, false, false), Decision::Skip);
        assert_eq!(gate.begin(false, true, false), Decision::Start);
        assert_eq!(gate.begin(true, true, false), Decision::InFlight);
        let state = State::default()
            .checking(1)
            .downloading("0.3.0".into())
            .progress(109)
            .ready(Some("0.3.0".into()), 2)
            .unwrap();
        assert!(state.prepared("0.3.0-rc.10"));
        assert_eq!(state.progress, 100);
        gate.finish();
        assert_eq!(gate.begin(true, true, true), Decision::Skip);
        assert_eq!(gate.begin(false, true, false), Decision::Skip);
        assert_eq!(state.clone().restored().stage, Phase::Idle);
        assert_eq!(state.view(true, false, None).stage, Phase::Idle);
        assert_eq!(state.view(false, false, None).stage, Phase::Unmanaged);
    }
    #[test]
    fn feed_integrity_rules() {
        assert!(
            validate_release(
                "OnRainS/Yeguo-P",
                "YeGuoP",
                "0.3.0",
                "YeGuoP.nupkg",
                &"a".repeat(64),
                1
            )
            .is_ok()
        );
        assert!(
            validate_release("OnRainS/Yeguo-P", "YeGuoP", "0.3.0", "YeGuoP.nupkg", "x", 1).is_err()
        );
        assert!(asset_url("../Yeguo-P", "YeGuoP", "0.3.0", "YeGuoP.nupkg").is_err());
        assert!(asset_url("OnRainS/Yeguo-P", "YeGuoP", "0.3.0", "../YeGuoP.nupkg").is_err());
    }
}
