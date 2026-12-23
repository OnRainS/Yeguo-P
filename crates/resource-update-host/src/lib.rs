//! Real shared-job lifecycle, independent of transport and rendering.
//! Reuses core admission decisions; host worker supplies the actual bulk/transfer ports.
use std::{
    sync::{
        Arc, Mutex,
        atomic::{AtomicBool, Ordering},
        mpsc,
    },
    thread,
    time::Duration,
};
pub use yeguo_resource_update_core::{JoinDecision, RunMode, join_decision};
#[derive(Debug, Clone, PartialEq, Eq)]
pub enum Failure {
    Cancelled,
    Failed(String),
    NoSnapshot,
    WorkerPanicked,
}
#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub struct Request {
    pub mode: RunMode,
    pub automatic: bool,
    pub observe_only: bool,
}
#[derive(Debug, Clone, PartialEq, Eq)]
pub enum Event<C> {
    Joined,
    WaitingForRepair,
    Message(String),
    Counts(C),
}
#[derive(Clone, Default)]
pub struct Cancel(Arc<AtomicBool>);
impl Cancel {
    pub fn cancel(&self) {
        self.0.store(true, Ordering::Release)
    }
    pub fn is_cancelled(&self) -> bool {
        self.0.load(Ordering::Acquire)
    }
}
type Outcome<T> = Result<T, Failure>;
struct State<S, R, C> {
    snapshot: Option<S>,
    result: Option<Outcome<R>>,
    message: String,
    counts: Option<C>,
    observers: Vec<(u64, mpsc::Sender<Event<C>>)>,
    next: u64,
}
struct Job<S, R, C> {
    request: Request,
    cancel: Cancel,
    state: Mutex<State<S, R, C>>,
}
type Cache<S> = Arc<Mutex<Option<S>>>;
type Worker<S, R, C> = dyn Fn(Request, JobHandle<S, R, C>) -> Outcome<R> + Send + Sync;
pub struct JobHandle<S, R, C> {
    job: Arc<Job<S, R, C>>,
    cache: Cache<S>,
}
impl<S: Clone, R, C: Clone> JobHandle<S, R, C> {
    pub fn cancellation(&self) -> Cancel {
        self.job.cancel.clone()
    }
    pub fn publish_snapshot(&self, s: S) {
        let mut state = self.job.state.lock().unwrap();
        if state.snapshot.is_none() {
            *self.cache.lock().unwrap() = Some(s.clone());
            state.snapshot = Some(s);
        }
    }
    pub fn message(&self, s: String) {
        let mut state = self.job.state.lock().unwrap();
        state.message = s.clone();
        state
            .observers
            .retain(|(_, o)| o.send(Event::Message(s.clone())).is_ok());
    }
    pub fn counts(&self, c: C) {
        let mut state = self.job.state.lock().unwrap();
        state.counts = Some(c.clone());
        state
            .observers
            .retain(|(_, o)| o.send(Event::Counts(c.clone())).is_ok());
    }
}
impl<S, R, C: Clone> Job<S, R, C> {
    fn done(&self) -> bool {
        self.state.lock().unwrap().result.is_some()
    }
    fn subscribe(&self, joined: bool) -> (u64, mpsc::Receiver<Event<C>>) {
        let (tx, rx) = mpsc::channel();
        let mut state = self.state.lock().unwrap();
        let id = state.next;
        state.next += 1;
        if joined {
            let _ = tx.send(Event::Joined);
        }
        let _ = tx.send(Event::Message(state.message.clone()));
        if let Some(c) = &state.counts {
            let _ = tx.send(Event::Counts(c.clone()));
        }
        state.observers.push((id, tx));
        (id, rx)
    }
}
struct Subscription<S, R, C> {
    job: Arc<Job<S, R, C>>,
    id: u64,
    rx: mpsc::Receiver<Event<C>>,
}
impl<S, R, C> Drop for Subscription<S, R, C> {
    fn drop(&mut self) {
        self.job
            .state
            .lock()
            .unwrap()
            .observers
            .retain(|(id, _)| *id != self.id)
    }
}
impl<S, R, C: Clone> Subscription<S, R, C> {
    fn new(job: Arc<Job<S, R, C>>, joined: bool) -> Self {
        let (id, rx) = job.subscribe(joined);
        Self { job, id, rx }
    }
    fn drain(&self, observer: &mut impl FnMut(Event<C>)) {
        while let Ok(e) = self.rx.try_recv() {
            observer(e)
        }
    }
    fn poll(&self, observer: &mut impl FnMut(Event<C>)) {
        if let Ok(e) = self.rx.recv_timeout(Duration::from_millis(5)) {
            observer(e)
        }
    }
}
pub struct Coordinator<S, R, C> {
    active: Mutex<Option<Arc<Job<S, R, C>>>>,
    cache: Cache<S>,
    worker: Arc<Worker<S, R, C>>,
}
impl<S: Clone + Send + 'static, R: Clone + Send + 'static, C: Clone + Send + 'static>
    Coordinator<S, R, C>
{
    pub fn new(
        worker: impl Fn(Request, JobHandle<S, R, C>) -> Outcome<R> + Send + Sync + 'static,
        cached: Option<S>,
    ) -> Self {
        Self {
            active: Mutex::new(None),
            cache: Arc::new(Mutex::new(cached)),
            worker: Arc::new(worker),
        }
    }
    fn start(&self, req: Request) -> Arc<Job<S, R, C>> {
        let job = Arc::new(Job {
            request: req,
            cancel: Cancel::default(),
            state: Mutex::new(State {
                snapshot: None,
                result: None,
                message: String::new(),
                counts: None,
                observers: vec![],
                next: 0,
            }),
        });
        let j = job.clone();
        let w = self.worker.clone();
        let cache = self.cache.clone();
        thread::spawn(move || {
            let r = std::panic::catch_unwind(std::panic::AssertUnwindSafe(|| {
                w(
                    req,
                    JobHandle {
                        job: j.clone(),
                        cache,
                    },
                )
            }))
            .unwrap_or(Err(Failure::WorkerPanicked));
            j.state.lock().unwrap().result = Some(r);
        });
        job
    }
    pub fn active_mode(&self) -> Option<RunMode> {
        self.active
            .lock()
            .unwrap()
            .as_ref()
            .filter(|j| !j.done())
            .map(|j| j.request.mode)
    }
    pub fn request(
        &self,
        req: Request,
        caller: &Cancel,
        mut observer: impl FnMut(Event<C>),
    ) -> Outcome<Option<R>> {
        loop {
            if caller.is_cancelled() {
                return Err(Failure::Cancelled);
            }
            let (job, decision) = {
                let mut active = self.active.lock().unwrap();
                let current = active.as_ref().filter(|j| !j.done());
                let d = join_decision(current.map(|j| j.request.mode), req.mode, req.observe_only);
                match d {
                    JoinDecision::None => return Ok(None),
                    JoinDecision::Start => {
                        let j = self.start(req);
                        *active = Some(j.clone());
                        (j, d)
                    }
                    _ => (current.unwrap().clone(), d),
                }
            };
            let sub = Subscription::new(job.clone(), decision != JoinDecision::Start);
            sub.drain(&mut observer);
            let upgrading = decision == JoinDecision::WaitThenRepair;
            if upgrading {
                observer(Event::WaitingForRepair);
            }
            let value = loop {
                if caller.is_cancelled() {
                    if upgrading {
                        return Err(Failure::Cancelled);
                    } else {
                        job.cancel.cancel()
                    }
                }
                let r = job.state.lock().unwrap().result.clone();
                if let Some(r) = r {
                    sub.drain(&mut observer);
                    break r;
                }
                sub.poll(&mut observer);
            };
            if upgrading {
                value?;
                continue;
            }
            return value.map(Some);
        }
    }
    /// Wait only until snapshot publication. Cancelling this caller never cancels shared work.
    pub fn verified_snapshot(
        &self,
        caller: &Cancel,
        is_fresh: impl Fn(&S) -> bool,
        mut observer: impl FnMut(Event<C>),
    ) -> Outcome<S> {
        if caller.is_cancelled() {
            return Err(Failure::Cancelled);
        }
        let (job, joined) = {
            let mut active = self.active.lock().unwrap();
            if let Some(j) = active.as_ref().filter(|j| !j.done()) {
                (j.clone(), true)
            } else {
                if let Some(s) = self.cache.lock().unwrap().as_ref().filter(|s| is_fresh(s)) {
                    return Ok(s.clone());
                }
                let j = self.start(Request {
                    mode: RunMode {
                        download: false,
                        full_audit: false,
                    },
                    automatic: true,
                    observe_only: false,
                });
                *active = Some(j.clone());
                (j, false)
            }
        };
        let sub = Subscription::new(job.clone(), joined);
        loop {
            if caller.is_cancelled() {
                return Err(Failure::Cancelled);
            }
            let (s, r) = {
                let st = job.state.lock().unwrap();
                (st.snapshot.clone(), st.result.clone())
            };
            if let Some(s) = s {
                sub.drain(&mut observer);
                return Ok(s);
            }
            if let Some(r) = r {
                sub.drain(&mut observer);
                r?;
                return Err(Failure::NoSnapshot);
            }
            sub.poll(&mut observer);
        }
    }
}
