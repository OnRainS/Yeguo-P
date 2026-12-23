use std::collections::BTreeMap;
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub enum Source {
    Server,
    ClientIntent,
    LocalPresentation,
}
#[derive(Clone, Debug, PartialEq, Eq)]
pub struct Observation {
    pub domain: String,
    pub key: String,
    pub value: String,
    pub source: Source,
    pub revision: u64,
}
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub enum Kind {
    Updated,
    Removed,
    DomainCleared,
    LocalCleared,
    SessionReset,
}
#[derive(Clone, Debug, PartialEq, Eq)]
pub struct Change {
    pub kind: Kind,
    pub observation: Option<Observation>,
    pub domain: Option<String>,
    pub revision: u64,
}
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub enum Error {
    EmptyIdentifier,
    InvalidActor,
    ActorAlreadyBound,
    ActorNotBound,
}
type Key = (String, String);
type Layer = BTreeMap<Key, Observation>;
#[derive(Default)]
pub struct Ledger {
    real: Layer,
    local: Layer,
    revision: u64,
}
fn key(domain: &str, key: &str) -> Result<Key, Error> {
    if domain.trim().is_empty() || key.trim().is_empty() {
        return Err(Error::EmptyIdentifier);
    }
    Ok((domain.into(), key.into()))
}
impl Ledger {
    pub fn revision(&self) -> u64 {
        self.revision
    }
    fn layer(&self, source: Source) -> &Layer {
        if source == Source::LocalPresentation {
            &self.local
        } else {
            &self.real
        }
    }
    fn layer_mut(&mut self, source: Source) -> &mut Layer {
        if source == Source::LocalPresentation {
            &mut self.local
        } else {
            &mut self.real
        }
    }
    pub fn observe(
        &mut self,
        domain: &str,
        id: &str,
        value: &str,
        source: Source,
    ) -> Result<(Observation, Option<Change>), Error> {
        let k = key(domain, id)?;
        if let Some(old) = self.layer(source).get(&k)
            && old.value == value
            && old.source == source
        {
            return Ok((old.clone(), None));
        }
        self.revision += 1;
        let obs = Observation {
            domain: domain.into(),
            key: id.into(),
            value: value.into(),
            source,
            revision: self.revision,
        };
        self.layer_mut(source).insert(k, obs.clone());
        let event = Change {
            kind: Kind::Updated,
            observation: Some(obs.clone()),
            domain: Some(domain.into()),
            revision: self.revision,
        };
        Ok((obs, Some(event)))
    }
    pub fn get(
        &self,
        domain: &str,
        id: &str,
        source: Source,
    ) -> Result<Option<&Observation>, Error> {
        Ok(self.layer(source).get(&key(domain, id)?))
    }
    pub fn snapshot(&self, source: Source) -> impl Iterator<Item = &Observation> {
        self.layer(source).values()
    }
    pub fn remove(
        &mut self,
        domain: &str,
        id: &str,
        source: Source,
    ) -> Result<Option<Change>, Error> {
        let Some(obs) = self.layer_mut(source).remove(&key(domain, id)?) else {
            return Ok(None);
        };
        self.revision += 1;
        Ok(Some(Change {
            kind: Kind::Removed,
            observation: Some(obs),
            domain: Some(domain.into()),
            revision: self.revision,
        }))
    }
    pub fn clear_domain(&mut self, domain: &str) -> Result<Change, Error> {
        if domain.trim().is_empty() {
            return Err(Error::EmptyIdentifier);
        }
        for layer in [&mut self.real, &mut self.local] {
            layer.retain(|_, obs| obs.domain != domain);
        }
        Ok(self.cleared(Kind::DomainCleared, Some(domain.into())))
    }
    pub fn clear_local(&mut self) -> Change {
        self.local.clear();
        self.cleared(Kind::LocalCleared, None)
    }
    pub fn reset(&mut self) -> Change {
        self.real.clear();
        self.local.clear();
        self.cleared(Kind::SessionReset, None)
    }
    fn cleared(&mut self, kind: Kind, domain: Option<String>) -> Change {
        self.revision += 1;
        Change {
            kind,
            observation: None,
            domain,
            revision: self.revision,
        }
    }
}
#[derive(Default)]
pub struct Session {
    pub ledger: Ledger,
    actor: Option<i64>,
}
impl Session {
    pub fn actor(&self) -> Option<i64> {
        self.actor
    }
    pub fn require_actor(&self) -> Result<i64, Error> {
        self.actor.ok_or(Error::ActorNotBound)
    }
    pub fn begin(&mut self) -> Change {
        self.actor = None;
        self.ledger.reset()
    }
    pub fn bind(&mut self, actor: i64) -> Result<(), Error> {
        if actor <= 0 {
            return Err(Error::InvalidActor);
        }
        if self.actor.is_some_and(|v| v != actor) {
            return Err(Error::ActorAlreadyBound);
        }
        self.actor = Some(actor);
        Ok(())
    }
}
#[derive(Clone, Debug, PartialEq, Eq)]
pub struct VirtualAppearance {
    player: String,
    slots: BTreeMap<String, String>,
}
impl VirtualAppearance {
    pub fn new(player: String, slots: BTreeMap<String, String>) -> Result<Self, Error> {
        if player.trim().is_empty()
            || slots
                .iter()
                .any(|(k, v)| k.trim().is_empty() || v.trim().is_empty())
        {
            return Err(Error::EmptyIdentifier);
        }
        Ok(Self { player, slots })
    }
    pub fn player(&self) -> &str {
        &self.player
    }
    pub fn slots(&self) -> &BTreeMap<String, String> {
        &self.slots
    }
}
#[derive(Default)]
pub struct VirtualWorld(BTreeMap<String, VirtualAppearance>);
impl VirtualWorld {
    pub fn set(&mut self, appearance: VirtualAppearance) {
        self.0.insert(appearance.player.clone(), appearance);
    }
    pub fn get(&self, player: &str) -> Option<&VirtualAppearance> {
        self.0.get(player)
    }
    pub fn clear(&mut self) {
        self.0.clear()
    }
}
#[cfg(test)]
mod tests {
    use super::*;
    #[test]
    fn tuple_keys_prevent_original_delimiter_collision() {
        let mut l = Ledger::default();
        l.observe("a\u{1f}b", "c", "1", Source::Server).unwrap();
        l.observe("a", "b\u{1f}c", "2", Source::Server).unwrap();
        assert_eq!(
            l.get("a\u{1f}b", "c", Source::Server)
                .unwrap()
                .unwrap()
                .value,
            "1"
        );
        assert_eq!(
            l.get("a", "b\u{1f}c", Source::Server)
                .unwrap()
                .unwrap()
                .value,
            "2"
        );
    }
}

pub mod module_host;
