use std::{
    cell::RefCell,
    collections::BTreeMap,
    io::{self, BufRead},
    rc::Rc,
};
use yeguo_light_core::module_host::*;
type Log = Rc<RefCell<Vec<String>>>;
struct C {
    log: Log,
    settings: BTreeMap<String, String>,
}
impl Context for C {
    fn settings(&self) -> &BTreeMap<String, String> {
        &self.settings
    }
    fn log(&mut self, s: &str) {
        self.log.borrow_mut().push(s.into());
    }
}
struct M {
    id: String,
    deps: Vec<String>,
    meta: Option<Metadata>,
    fail: bool,
    stop_fail: bool,
    log: Log,
}
impl Module for M {
    fn id(&self) -> &str {
        &self.id
    }
    fn dependencies(&self) -> &[String] {
        &self.deps
    }
    fn metadata(&self) -> Option<&Metadata> {
        self.meta.as_ref()
    }
    fn start(&mut self, c: &mut dyn Context) -> Result<(), String> {
        self.log
            .borrow_mut()
            .push(format!("start:{}:{}", self.id, c.settings()["x"]));
        if self.fail {
            Err("boom".into())
        } else {
            Ok(())
        }
    }
    fn stop(&mut self) -> Result<(), String> {
        self.log.borrow_mut().push(format!("stop:{}", self.id));
        if self.stop_fail {
            Err("boom".into())
        } else {
            Ok(())
        }
    }
}
fn list(s: &str) -> Vec<String> {
    if s == "-" {
        vec![]
    } else {
        s.split(',').map(str::to_owned).collect()
    }
}
fn main() {
    for line in io::stdin().lock().lines() {
        let line = line.unwrap();
        let log = Log::default();
        let mut host = Host::new(
            C {
                log: log.clone(),
                settings: [("x".into(), "1".into())].into(),
            },
            ["read".into()],
        );
        let mut result = vec![];
        for cmd in line.split(';') {
            let a = cmd.split('|').collect::<Vec<_>>();
            let ok = match a[0] {
                "R" => host
                    .register(Box::new(M {
                        id: a[1].into(),
                        deps: list(a[2]),
                        meta: if a[3] == "-" {
                            None
                        } else {
                            Some(Metadata {
                                version: a[3].into(),
                                minimum_host_version: a[4].into(),
                                requested_capabilities: list(a[5]),
                            })
                        },
                        fail: a[6] == "1",
                        stop_fail: a[7] == "1",
                        log: log.clone(),
                    }))
                    .is_ok(),
                "S" => host.start().is_ok(),
                "T" => {
                    host.stop();
                    true
                }
                "D" => {
                    host.dispose();
                    true
                }
                "I" => {
                    result.push(host.registered_ids().join(","));
                    continue;
                }
                _ => unreachable!(),
            };
            result.push(if ok { "OK".into() } else { "ERR".into() });
        }
        host.dispose();
        println!("{}|{}", result.join(","), log.borrow().join(","));
    }
}
