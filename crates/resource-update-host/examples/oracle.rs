use serde_json::json;
use std::{
    sync::{
        Arc,
        atomic::{AtomicBool, Ordering},
        mpsc,
    },
    thread,
    time::Duration,
};
use yeguo_resource_update_host::*;
#[derive(Default)]
struct Gate {
    publish: AtomicBool,
    finish: AtomicBool,
}
impl Gate {
    fn publish(&self) {
        self.publish.store(true, Ordering::Release)
    }
    fn finish(&self) {
        self.finish.store(true, Ordering::Release)
    }
}
type Coord = Coordinator<i32, i32, i32>;
fn req(download: bool, full_audit: bool, observe_only: bool) -> Request {
    Request {
        mode: RunMode {
            download,
            full_audit,
        },
        automatic: false,
        observe_only,
    }
}
fn setup(cached: Option<i32>) -> (Arc<Coord>, mpsc::Receiver<(Request, Arc<Gate>)>) {
    let (tx, rx) = mpsc::channel();
    let c = Coordinator::new(
        move |r, h| {
            let g = Arc::new(Gate::default());
            h.message("ready".into());
            h.counts(7);
            tx.send((r, g.clone())).unwrap();
            let mut published = false;
            loop {
                if h.cancellation().is_cancelled() {
                    return Err(Failure::Cancelled);
                }
                if !published && g.publish.load(Ordering::Acquire) {
                    h.publish_snapshot(41);
                    published = true
                }
                if g.finish.load(Ordering::Acquire) {
                    return Ok(9);
                }
                thread::sleep(Duration::from_millis(2));
            }
        },
        cached,
    );
    (Arc::new(c), rx)
}
type Pending = (
    thread::JoinHandle<Result<Option<i32>, Failure>>,
    mpsc::Receiver<Event<i32>>,
);
fn task(c: Arc<Coord>, r: Request, token: Cancel) -> Pending {
    let (tx, rx) = mpsc::channel();
    let t = thread::spawn(move || {
        c.request(r, &token, |e| {
            let _ = tx.send(e);
        })
    });
    (t, rx)
}
fn next(rx: &mpsc::Receiver<(Request, Arc<Gate>)>) -> (Request, Arc<Gate>) {
    rx.recv_timeout(Duration::from_secs(5)).unwrap()
}
fn until(rx: &mpsc::Receiver<Event<i32>>, target: Event<i32>) {
    loop {
        if rx.recv_timeout(Duration::from_secs(5)).unwrap() == target {
            return;
        }
    }
}
fn wait_active(c: &Coord) {
    for _ in 0..100 {
        if c.active_mode().is_none() {
            return;
        }
        thread::sleep(Duration::from_millis(2))
    }
    panic!("active job did not finish")
}
fn main() {
    let (c, rx) = setup(None);
    let idle = c
        .request(req(false, false, true), &Cancel::default(), |_| {})
        .unwrap()
        .is_none()
        && rx.try_recv().is_err();
    let (t1, _) = task(c.clone(), req(false, false, false), Cancel::default());
    let (_, g) = next(&rx);
    let (t2, ev) = task(c.clone(), req(true, true, false), Cancel::default());
    until(&ev, Event::WaitingForRepair);
    let upgrade_wait = rx.try_recv().is_err();
    g.finish();
    assert_eq!(t1.join().unwrap(), Ok(Some(9)));
    let (r, g2) = next(&rx);
    let upgrade_mode = r.mode.download && r.mode.full_audit;
    g2.finish();
    let upgrade = upgrade_wait && upgrade_mode && t2.join().unwrap() == Ok(Some(9));
    let (t, _) = task(c.clone(), req(true, true, false), Cancel::default());
    let (_, g) = next(&rx);
    let c2 = c.clone();
    let (tx, ev) = mpsc::channel();
    let snap = thread::spawn(move || {
        c2.verified_snapshot(
            &Cancel::default(),
            |_| true,
            |e| {
                let _ = tx.send(e);
            },
        )
    });
    until(&ev, Event::Joined);
    g.publish();
    let early = snap.join().unwrap() == Ok(41) && c.active_mode().is_some();
    g.finish();
    assert_eq!(t.join().unwrap(), Ok(Some(9)));
    wait_active(&c);
    let cached = c.verified_snapshot(&Cancel::default(), |_| true, |_| {}) == Ok(41)
        && rx.try_recv().is_err();
    let (t, _) = task(c.clone(), req(false, false, false), Cancel::default());
    let (_, g) = next(&rx);
    let token = Cancel::default();
    let cc = c.clone();
    let tk = token.clone();
    let (tx, ev) = mpsc::channel();
    let ts = thread::spawn(move || {
        cc.verified_snapshot(
            &tk,
            |_| true,
            |e| {
                let _ = tx.send(e);
            },
        )
    });
    until(&ev, Event::Joined);
    token.cancel();
    let snapshot_cancel =
        ts.join().unwrap() == Err(Failure::Cancelled) && c.active_mode().is_some();
    g.finish();
    assert_eq!(t.join().unwrap(), Ok(Some(9)));
    let (t, _) = task(c.clone(), req(false, false, false), Cancel::default());
    let (_, g) = next(&rx);
    let token = Cancel::default();
    let (t2, ev) = task(c.clone(), req(true, true, false), token.clone());
    until(&ev, Event::WaitingForRepair);
    token.cancel();
    let upgrade_cancel = t2.join().unwrap() == Err(Failure::Cancelled) && c.active_mode().is_some();
    g.finish();
    assert_eq!(t.join().unwrap(), Ok(Some(9)));
    let (t, _) = task(c.clone(), req(false, false, false), Cancel::default());
    let (_, g) = next(&rx);
    let token = Cancel::default();
    let (t2, ev) = task(c.clone(), req(false, false, true), token.clone());
    until(&ev, Event::Joined);
    until(&ev, Event::Counts(7));
    token.cancel();
    let observe_cancel = t2.join().unwrap() == Err(Failure::Cancelled)
        && t.join().unwrap() == Err(Failure::Cancelled);
    drop(g);
    wait_active(&c);
    let (c, rx) = setup(None);
    let cc = c.clone();
    let t = thread::spawn(move || cc.verified_snapshot(&Cancel::default(), |_| false, |_| {}));
    let (r, g) = next(&rx);
    let snapshot_mode = !r.mode.download && !r.mode.full_audit && r.automatic;
    g.finish();
    let no_snapshot = snapshot_mode && t.join().unwrap() == Err(Failure::NoSnapshot);
    println!(
        "{}",
        json!({"idle":idle,"upgrade":upgrade,"early":early,"cached":cached,"snapshot_cancel":snapshot_cancel,"upgrade_cancel":upgrade_cancel,"observe_cancel":observe_cancel,"no_snapshot":no_snapshot})
    );
}
