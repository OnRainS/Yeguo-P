use std::io::{self, BufRead};
use yeguo_light_core::{Change, Observation, Session, Source, VirtualAppearance, VirtualWorld};
fn source(s: &str) -> Source {
    match s {
        "0" => Source::Server,
        "1" => Source::ClientIntent,
        _ => Source::LocalPresentation,
    }
}
fn obs(o: &Observation) -> String {
    format!(
        "{}:{}:{}:{:?}:{}",
        o.domain, o.key, o.value, o.source, o.revision
    )
}
fn event(c: &Change) -> String {
    format!(
        "{:?}:{}:{}:{}",
        c.kind,
        c.domain.as_deref().unwrap_or("-"),
        c.revision,
        c.observation.as_ref().map_or("-".into(), obs)
    )
}
fn main() {
    let mut s = Session::default();
    let mut w = VirtualWorld::default();
    for line in io::stdin().lock().lines() {
        let line = line.unwrap();
        let a: Vec<_> = line.split('|').collect();
        let mut ev = None;
        let out = match a[0] {
            "O" => match s.ledger.observe(a[2], a[3], a[4], source(a[1])) {
                Ok((o, e)) => {
                    ev = e;
                    obs(&o)
                }
                Err(_) => "ERR".into(),
            },
            "G" => match s.ledger.get(a[2], a[3], source(a[1])) {
                Ok(o) => o.map_or("-".into(), obs),
                Err(_) => "ERR".into(),
            },
            "S" => {
                let mut v = s.ledger.snapshot(source(a[1])).map(obs).collect::<Vec<_>>();
                v.sort();
                v.join(",")
            }
            "R" => match s.ledger.remove(a[2], a[3], source(a[1])) {
                Ok(e) => {
                    ev = e;
                    "OK".into()
                }
                Err(_) => "ERR".into(),
            },
            "D" => match s.ledger.clear_domain(a[1]) {
                Ok(e) => {
                    ev = Some(e);
                    "OK".into()
                }
                Err(_) => "ERR".into(),
            },
            "L" => {
                ev = Some(s.ledger.clear_local());
                "OK".into()
            }
            "B" => {
                ev = Some(s.begin());
                "OK".into()
            }
            "A" => {
                if s.bind(a[1].parse().unwrap()).is_ok() {
                    "OK".into()
                } else {
                    "ERR".into()
                }
            }
            "Q" => s.require_actor().map_or("ERR".into(), |a| a.to_string()),
            "V" => match VirtualAppearance::new(a[1].into(), [(a[2].into(), a[3].into())].into()) {
                Ok(v) => {
                    w.set(v);
                    "OK".into()
                }
                Err(_) => "ERR".into(),
            },
            "W" => w.get(a[1]).map_or("-".into(), |v| {
                v.slots()
                    .iter()
                    .map(|(k, v)| format!("{k}:{v}"))
                    .collect::<Vec<_>>()
                    .join(",")
            }),
            "C" => {
                w.clear();
                "OK".into()
            }
            _ => unreachable!(),
        };
        println!(
            "{}|{}|{}",
            out,
            s.ledger.revision(),
            ev.as_ref().map_or("-".into(), event)
        );
    }
}
