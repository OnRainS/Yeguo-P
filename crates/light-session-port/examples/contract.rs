use std::io::{self, BufRead};
use yeguo_light_core::{Source, VirtualAppearance};
use yeguo_light_session_port::{GateError, SessionProjection, Snapshot, open_editor};
fn main() {
    let mut p = SessionProjection::default();
    for line in io::stdin().lock().lines() {
        let line = line.unwrap();
        let f: Vec<&str> = line.split('|').collect();
        let out = match f[0] {
            "open" => match open_editor(Snapshot {
                connection_generation: 1,
                running: f[1] == "1",
                can_apply_local_outfit: f[2] == "1",
                actor: f[3].parse().ok(),
            }) {
                Ok(l) => format!("ok:{}", l.actor()),
                Err(GateError::NoCapability) => "capability".into(),
                Err(GateError::UnknownActor) => "actor".into(),
                _ => unreachable!(),
            },
            "bind" => match p.bind_actor(f[1].parse().unwrap()) {
                Ok(()) => "ok".into(),
                Err(_) => "error".into(),
            },
            "set" => {
                let source = if f[1] == "local" {
                    Source::LocalPresentation
                } else {
                    Source::Server
                };
                p.scoped.ledger.observe("a", "b", f[2], source).unwrap();
                p.virtual_world
                    .set(VirtualAppearance::new("b".into(), Default::default()).unwrap());
                "ok".into()
            }
            "state" => format!(
                "{}|{}|{}|{}",
                p.scoped
                    .actor()
                    .map(|x| x.to_string())
                    .unwrap_or("-".into()),
                p.scoped.ledger.snapshot(Source::Server).count(),
                p.scoped.ledger.snapshot(Source::LocalPresentation).count(),
                i32::from(p.virtual_world.get("b").is_some())
            ),
            "begin" => {
                p.begin_connection();
                "ok".into()
            }
            _ => unreachable!(),
        };
        println!("{out}");
    }
}
