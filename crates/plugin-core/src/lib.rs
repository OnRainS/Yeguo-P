use std::collections::{BTreeMap, BTreeSet};
use std::panic::{UnwindSafe, catch_unwind};

#[derive(Clone, Copy, Debug)]
pub struct Manifest {
    pub id: &'static str,
    pub version: u32,
    pub api: u32,
    pub requires: &'static [&'static str],
    pub capabilities: &'static [&'static str],
    pub permissions: &'static [&'static str],
}

#[derive(Clone, Debug)]
pub struct Registry {
    plugins: BTreeMap<&'static str, &'static Manifest>,
    owners: BTreeMap<&'static str, &'static str>,
    order: Vec<&'static str>,
    enabled: BTreeSet<&'static str>,
}

impl Registry {
    pub fn new(
        manifests: &'static [Manifest],
        grants: impl Fn(&str) -> &'static [&'static str],
    ) -> Result<Self, String> {
        let mut plugins = BTreeMap::new();
        let mut owners = BTreeMap::new();
        for m in manifests {
            let id = m.id;
            if id.is_empty() || id.trim() != id || plugins.insert(id, m).is_some() {
                return Err(format!("invalid or duplicate plugin id: {id:?}"));
            }
            if m.version == 0 || m.api != 1 {
                return Err(format!(
                    "{id}: invalid version {} or unsupported API {}",
                    m.version, m.api
                ));
            }
            for &permission in m.permissions {
                if permission.trim().is_empty() || !grants(id).contains(&permission) {
                    return Err(format!("{id}: permission denied: {permission}"));
                }
            }
            for &cap in m.capabilities {
                if cap.is_empty() || cap.trim() != cap {
                    return Err(format!("{id}: invalid capability {cap:?}"));
                }
                if let Some(other) = owners.insert(cap, id) {
                    return Err(format!("capability {cap} claimed by {other} and {id}"));
                }
            }
        }

        let mut dependents = BTreeMap::<_, Vec<_>>::new();
        let mut pending = BTreeMap::new();
        let mut ready = Vec::new();
        for m in manifests {
            if m.requires.is_empty() {
                ready.push(m.id);
            }
            pending.insert(m.id, m.requires.len());
            for &dep in m.requires {
                if !plugins.contains_key(dep) {
                    return Err(format!("{}: missing dependency {dep}", m.id));
                }
                dependents.entry(dep).or_default().push(m.id);
            }
        }
        let mut enabled = BTreeSet::new();
        let mut order = Vec::new();
        while let Some(id) = ready.pop() {
            order.push(id);
            enabled.insert(id);
            for child in dependents.remove(id).unwrap_or_default() {
                let count = pending.get_mut(child).unwrap();
                *count -= 1;
                if *count == 0 {
                    ready.push(child);
                }
            }
        }
        if enabled.len() != plugins.len() {
            return Err("plugin dependency cycle".into());
        }
        Ok(Self {
            plugins,
            owners,
            order,
            enabled,
        })
    }

    /// Restore in dependency order. A missing prerequisite blocks its consumers.
    pub fn restore(&mut self, requested: impl Fn(&str) -> bool) {
        self.enabled.clear();
        for &id in &self.order {
            if requested(id)
                && self.plugins[id]
                    .requires
                    .iter()
                    .all(|dep| self.enabled(dep))
            {
                self.enabled.insert(id);
            }
        }
    }

    pub fn enabled(&self, id: &str) -> bool {
        self.enabled.contains(id)
    }

    /// Ownership remains reserved while the plugin is disabled.
    pub fn owner(&self, capability: &str) -> Option<&'static str> {
        self.owners.get(capability).copied()
    }

    pub fn authorize(&self, capability: &str) -> Result<(), String> {
        let id = self
            .owner(capability)
            .ok_or_else(|| format!("unknown capability: {capability}"))?;
        if !self.enabled(id) {
            return Err(format!("plugin disabled: {id}"));
        }
        Ok(())
    }

    pub fn set_enabled(&mut self, id: &str, enabled: bool) -> Result<(), String> {
        self.set_enabled_with(id, enabled, |_, _| Ok(()))
    }

    /// Runs only for a valid transition. Errors and unwinding panics leave
    /// registry state intact. The callback owns cleanup of external effects.
    pub fn set_enabled_with(
        &mut self,
        id: &str,
        enabled: bool,
        transition: impl FnOnce(&Manifest, bool) -> Result<(), String> + UnwindSafe,
    ) -> Result<(), String> {
        let &m = self
            .plugins
            .get(id)
            .ok_or_else(|| format!("unknown plugin: {id}"))?;
        if self.enabled(id) == enabled {
            return Ok(());
        }
        if enabled {
            if let Some(dep) = m.requires.iter().find(|dep| !self.enabled(dep)) {
                return Err(format!("{id}: disabled dependency {dep}"));
            }
        } else if let Some(child) = self
            .plugins
            .values()
            .find(|p| self.enabled(p.id) && p.requires.contains(&id))
        {
            return Err(format!("{id} required by {}", child.id));
        }
        catch_unwind(|| transition(m, enabled))
            .map_err(|_| format!("{id}: lifecycle callback panicked"))??;
        if enabled {
            self.enabled.insert(m.id);
        } else {
            self.enabled.remove(id);
        }
        Ok(())
    }
}

#[cfg(test)]
mod tests {
    use super::*;
    const BASE: Manifest = Manifest {
        id: "base",
        version: 1,
        api: 1,
        requires: &[],
        capabilities: &["read"],
        permissions: &["files"],
    };
    const CHILD: Manifest = Manifest {
        id: "child",
        requires: &["base"],
        capabilities: &["preview"],
        ..BASE
    };
    const OTHER: Manifest = Manifest {
        id: "other",
        capabilities: &["edit"],
        ..BASE
    };
    const ALLOWED: fn(&str) -> &'static [&'static str] = |_| &["files"];

    #[test]
    fn rejects_invalid_manifests() {
        assert!(Registry::new(&[BASE], |_| &[]).is_err());
        assert!(Registry::new(&[Manifest { version: 0, ..BASE }], ALLOWED).is_err());
        assert!(Registry::new(&[Manifest { api: 2, ..BASE }], ALLOWED).is_err());
        assert!(
            Registry::new(
                &[
                    BASE,
                    Manifest {
                        id: "base",
                        ..OTHER
                    }
                ],
                ALLOWED
            )
            .is_err()
        );
        assert!(
            Registry::new(
                &[
                    BASE,
                    Manifest {
                        id: "other",
                        ..BASE
                    }
                ],
                ALLOWED
            )
            .is_err()
        );
        assert!(Registry::new(&[CHILD], ALLOWED).is_err());
        assert!(
            Registry::new(
                &[
                    CHILD,
                    Manifest {
                        requires: &["child"],
                        ..BASE
                    }
                ],
                ALLOWED
            )
            .is_err()
        );
    }

    #[test]
    fn dependencies_guard_both_directions() {
        let mut r = Registry::new(&[CHILD, BASE], ALLOWED).unwrap();
        r.restore(|id| id != "base");
        assert!(!r.enabled("child"));
        r.restore(|_| true);
        let original = r.clone();
        r.authorize("preview").unwrap();
        assert!(r.authorize("missing").is_err());
        assert!(r.set_enabled("missing", false).is_err());
        assert!(r.set_enabled("base", false).is_err());
        r.set_enabled("child", false).unwrap();
        assert_eq!(r.owner("preview"), Some("child"));
        assert!(r.authorize("preview").is_err());
        original.authorize("preview").unwrap();
        r.set_enabled("base", false).unwrap();
        assert!(r.set_enabled("child", true).is_err());
        r.set_enabled("base", true).unwrap();
        r.set_enabled("child", true).unwrap();
        r.authorize("preview").unwrap();
    }

    #[test]
    fn failed_transitions_are_isolated() {
        let mut r = Registry::new(&[BASE, OTHER], ALLOWED).unwrap();
        r.set_enabled_with("base", true, |_, _| panic!("redundant"))
            .unwrap();
        assert!(
            r.set_enabled_with("base", false, |_, _| Err("stop failed".into()))
                .is_err()
        );
        r.authorize("read").unwrap();
        r.set_enabled_with("base", false, |m, on| {
            assert_eq!((m.id, on), ("base", false));
            Ok(())
        })
        .unwrap();
        assert!(
            r.set_enabled_with("base", true, |_, _| panic!("start failed"))
                .is_err()
        );
        assert!(!r.enabled("base"));
        r.authorize("edit").unwrap();
        r.set_enabled("base", true).unwrap();
    }
}
