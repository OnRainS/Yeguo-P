//! Local appearance application boundary. No browser, packets, account or private protocol implementation.
use yeguo_light_core::{Change, Error as CoreError, Session, VirtualWorld};

pub type Slots = [i32; 10];
pub const SOURCE: &str = "Light.Dress.LocalAppearance";

/// The actual host must increment connection_generation on reset/disconnect, even for the same actor.
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub struct Snapshot {
    pub connection_generation: u64,
    pub running: bool,
    pub can_apply_local_outfit: bool,
    pub actor: Option<i64>,
}
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub enum GateError {
    NoCapability,
    UnknownActor,
    StaleEditor,
    InvalidSlots,
}
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub struct EditorLease {
    generation: u64,
    actor: i64,
}
impl EditorLease {
    pub fn actor(&self) -> i64 {
        self.actor
    }
    pub fn generation(&self) -> u64 {
        self.generation
    }
}
pub fn open_editor(snapshot: Snapshot) -> Result<EditorLease, GateError> {
    if !snapshot.running || !snapshot.can_apply_local_outfit {
        return Err(GateError::NoCapability);
    }
    let actor = snapshot
        .actor
        .filter(|x| *x > 0)
        .ok_or(GateError::UnknownActor)?;
    Ok(EditorLease {
        generation: snapshot.connection_generation,
        actor,
    })
}
pub fn authorize(lease: EditorLease, snapshot: Snapshot) -> Result<(), GateError> {
    let current = open_editor(snapshot)?;
    if current != lease {
        return Err(GateError::StaleEditor);
    }
    Ok(())
}
#[derive(Clone, Debug, PartialEq, Eq)]
pub struct LocalOutfitRequest {
    lease: EditorLease,
    slots: Slots,
}
impl LocalOutfitRequest {
    pub fn lease(&self) -> EditorLease {
        self.lease
    }
    pub fn slots(&self) -> &Slots {
        &self.slots
    }
    pub fn source(&self) -> &'static str {
        SOURCE
    }
}
pub fn plan_apply(
    lease: EditorLease,
    current: Snapshot,
    slots: &[i32],
) -> Result<LocalOutfitRequest, GateError> {
    authorize(lease, current)?;
    let slots: Slots = slots.try_into().map_err(|_| GateError::InvalidSlots)?;
    if slots.iter().any(|x| *x < 0) {
        return Err(GateError::InvalidSlots);
    }
    Ok(LocalOutfitRequest { lease, slots })
}

/// Adapter contract for the real private IGameBridge's *local* presentation methods only.
/// Implementors MUST recheck the lease atomically at the point of use. No upstream action is authorized.
pub trait LocalAppearancePort {
    type Error;
    fn snapshot(&self) -> Snapshot;
    fn read_original(&mut self, lease: EditorLease) -> Result<Option<Slots>, Self::Error>;
    fn read_effective(&mut self, lease: EditorLease) -> Result<Option<Slots>, Self::Error>;
    fn apply_local_outfit(&mut self, request: LocalOutfitRequest) -> Result<(), Self::Error>;
}
#[derive(Debug, PartialEq, Eq)]
pub enum DispatchError<E> {
    Gate(GateError),
    Adapter(E),
}
pub fn apply<P: LocalAppearancePort>(
    port: &mut P,
    lease: EditorLease,
    slots: &[i32],
) -> Result<(), DispatchError<P::Error>> {
    let request = plan_apply(lease, port.snapshot(), slots).map_err(DispatchError::Gate)?;
    port.apply_local_outfit(request)
        .map_err(DispatchError::Adapter)
}
pub fn read_original<P: LocalAppearancePort>(
    port: &mut P,
    lease: EditorLease,
) -> Result<Option<Slots>, DispatchError<P::Error>> {
    authorize(lease, port.snapshot()).map_err(DispatchError::Gate)?;
    port.read_original(lease).map_err(DispatchError::Adapter)
}
pub fn read_effective<P: LocalAppearancePort>(
    port: &mut P,
    lease: EditorLease,
) -> Result<Option<Slots>, DispatchError<P::Error>> {
    authorize(lease, port.snapshot()).map_err(DispatchError::Gate)?;
    port.read_effective(lease).map_err(DispatchError::Adapter)
}

/// Optional in-process session projection (not a bridge or server source of truth).
/// Existing authoritative Session and VirtualWorld implementations are reused unchanged.
#[derive(Default)]
pub struct SessionProjection {
    pub scoped: Session,
    pub virtual_world: VirtualWorld,
}
impl SessionProjection {
    pub fn begin_connection(&mut self) -> Change {
        self.virtual_world.clear();
        self.scoped.begin()
    }
    pub fn bind_actor(&mut self, actor: i64) -> Result<(), CoreError> {
        self.scoped.bind(actor)
    }
}

#[cfg(test)]
mod tests {
    use super::*;
    use yeguo_light_core::{Source, VirtualAppearance};
    fn snap(generation: u64, actor: i64) -> Snapshot {
        Snapshot {
            connection_generation: generation,
            running: true,
            can_apply_local_outfit: true,
            actor: Some(actor),
        }
    }
    #[test]
    fn stale_window_cannot_cross_account_or_same_actor_reconnect() {
        let l = open_editor(snap(7, 22)).unwrap();
        assert_eq!(
            plan_apply(l, snap(7, 23), &[1; 10]),
            Err(GateError::StaleEditor)
        );
        assert_eq!(
            plan_apply(l, snap(8, 22), &[1; 10]),
            Err(GateError::StaleEditor)
        );
        assert_eq!(
            plan_apply(l, snap(7, 22), &[1; 9]),
            Err(GateError::InvalidSlots)
        );
        assert_eq!(
            plan_apply(l, snap(7, 22), &[-1; 10]),
            Err(GateError::InvalidSlots)
        );
        let req = plan_apply(l, snap(7, 22), &[1; 10]).unwrap();
        assert_eq!(req.source(), SOURCE);
        assert_eq!(req.lease(), l);
    }
    #[test]
    fn reset_removes_both_real_and_local_scene_state() {
        let mut p = SessionProjection::default();
        p.bind_actor(22).unwrap();
        p.scoped
            .ledger
            .observe("appearance", "22", "original", Source::Server)
            .unwrap();
        p.scoped
            .ledger
            .observe("appearance", "22", "preview", Source::LocalPresentation)
            .unwrap();
        p.virtual_world
            .set(VirtualAppearance::new("22".into(), Default::default()).unwrap());
        assert_eq!(
            p.scoped
                .ledger
                .get("appearance", "22", Source::Server)
                .unwrap()
                .unwrap()
                .value,
            "original"
        );
        p.begin_connection();
        assert!(p.scoped.actor().is_none());
        assert!(p.virtual_world.get("22").is_none());
        assert_eq!(
            p.scoped.ledger.snapshot(Source::LocalPresentation).count(),
            0
        );
        assert_eq!(p.scoped.ledger.snapshot(Source::Server).count(), 0);
    }
}
