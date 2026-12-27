use std::collections::{BTreeMap, HashSet};

pub const HOST_API_VERSION: &str = "1.0.0";
pub trait Context {
    fn settings(&self) -> &BTreeMap<String, String>;
    fn log(&mut self, message: &str);
}
pub struct Metadata {
    pub version: String,
    pub minimum_host_version: String,
    pub requested_capabilities: Vec<String>,
}
pub trait Module {
    fn id(&self) -> &str;
    fn dependencies(&self) -> &[String] {
        &[]
    }
    fn metadata(&self) -> Option<&Metadata> {
        None
    }
    fn start(&mut self, context: &mut dyn Context) -> Result<(), String>;
    fn stop(&mut self) -> Result<(), String>;
}
#[derive(Debug, PartialEq, Eq)]
pub enum HostError {
    Disposed,
    RegistrationClosed,
    InvalidId,
    DuplicateId,
    InvalidVersion,
    NewerHost,
    InvalidCapability,
    DeniedCapability,
    MissingDependency,
    DuplicateDependency,
    Cycle,
    StartFailed(String),
}
fn version(s: &str) -> Option<[i32; 4]> {
    let mut a = [-1; 4];
    let mut count = 0;
    for (i, p) in s.split('.').enumerate() {
        if i >= 4 {
            return None;
        }
        let n = p.trim().parse::<i32>().ok()?;
        if n < 0 {
            return None;
        }
        a[i] = n;
        count += 1;
    }
    (count >= 3).then_some(a)
}
pub struct Host<C: Context> {
    context: C,
    allowed: HashSet<String>,
    modules: Vec<Box<dyn Module>>,
    running: Vec<usize>,
    started: bool,
    disposed: bool,
}
impl<C: Context> Host<C> {
    pub fn new(context: C, allowed: impl IntoIterator<Item = String>) -> Self {
        Self {
            context,
            allowed: allowed.into_iter().collect(),
            modules: vec![],
            running: vec![],
            started: false,
            disposed: false,
        }
    }
    pub fn register(&mut self, module: Box<dyn Module>) -> Result<(), HostError> {
        if self.disposed {
            return Err(HostError::Disposed);
        }
        if self.started {
            return Err(HostError::RegistrationClosed);
        }
        let id = module.id();
        if id.trim().is_empty() {
            return Err(HostError::InvalidId);
        }
        if self.modules.iter().any(|m| m.id() == id) {
            return Err(HostError::DuplicateId);
        }
        if let Some(meta) = module.metadata() {
            version(&meta.version).ok_or(HostError::InvalidVersion)?;
            if version(&meta.minimum_host_version).ok_or(HostError::InvalidVersion)? > [1, 0, 0, -1]
            {
                return Err(HostError::NewerHost);
            }
            let mut seen = HashSet::new();
            for cap in &meta.requested_capabilities {
                if cap.trim().is_empty() || !seen.insert(cap) {
                    return Err(HostError::InvalidCapability);
                }
                if !self.allowed.contains(cap) {
                    return Err(HostError::DeniedCapability);
                }
            }
        }
        self.modules.push(module);
        Ok(())
    }
    pub fn registered_ids(&self) -> Vec<&str> {
        let mut ids = self.modules.iter().map(|m| m.id()).collect::<Vec<_>>();
        ids.sort_by(|a, b| a.encode_utf16().cmp(b.encode_utf16()));
        ids
    }
    fn order(&self) -> Result<Vec<usize>, HostError> {
        fn visit(
            ms: &[Box<dyn Module>],
            i: usize,
            marks: &mut [u8],
            out: &mut Vec<usize>,
        ) -> Result<(), HostError> {
            match marks[i] {
                1 => return Err(HostError::Cycle),
                2 => return Ok(()),
                _ => {}
            }
            marks[i] = 1;
            let mut seen = HashSet::new();
            for dep in ms[i].dependencies() {
                if dep.trim().is_empty() {
                    return Err(HostError::MissingDependency);
                }
                let j = ms
                    .iter()
                    .position(|m| m.id() == dep)
                    .ok_or(HostError::MissingDependency)?;
                if !seen.insert(j) {
                    return Err(HostError::DuplicateDependency);
                }
                visit(ms, j, marks, out)?;
            }
            marks[i] = 2;
            out.push(i);
            Ok(())
        }
        let mut marks = vec![0; self.modules.len()];
        let mut out = vec![];
        for i in 0..self.modules.len() {
            visit(&self.modules, i, &mut marks, &mut out)?;
        }
        Ok(out)
    }
    pub fn start(&mut self) -> Result<(), HostError> {
        if self.disposed {
            return Err(HostError::Disposed);
        }
        if self.started {
            return Ok(());
        }
        let order = self.order()?;
        self.started = true;
        for i in order {
            self.running.push(i);
            if let Err(error) = self.modules[i].start(&mut self.context) {
                self.stop();
                return Err(HostError::StartFailed(error));
            }
        }
        Ok(())
    }
    pub fn stop(&mut self) {
        for i in self.running.drain(..).rev() {
            if let Err(e) = self.modules[i].stop() {
                self.context.log(&format!(
                    "Module stop failed: {}: {}",
                    self.modules[i].id(),
                    e
                ));
            }
        }
        self.started = false;
    }
    pub fn dispose(&mut self) {
        if !self.disposed {
            self.stop();
            self.disposed = true;
        }
    }
}
impl<C: Context> Drop for Host<C> {
    fn drop(&mut self) {
        self.dispose();
    }
}
