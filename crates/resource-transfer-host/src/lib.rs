//! Connects the single authoritative transfer state machine to verified H5 preview and pack IO.
//! Actual HTTP/TLS remains an explicit transport boundary.
use std::{
    io,
    path::Path,
    sync::{
        Condvar, Mutex,
        atomic::{AtomicU64, Ordering},
    },
    time::{Duration, Instant},
};
use yeguo_h5_package::{PreviewEntries, generate_packed_previews};
use yeguo_resource_core::retry::{Admission, Limiter};
use yeguo_resource_pack::PackStore;
use yeguo_resource_update_core::{
    self as core, CostumeRecord, Headers, Outcome, Preview, RetryError, TaskError, TransferPort,
};
use yeguo_resource_update_io::Spool;
use yeguo_storage_fs::paths::reject_link_ancestors;
pub trait Transport {
    fn open(
        &mut self,
        r: &CostumeRecord,
        deadline_ms: u64,
        cancelled: &dyn Fn() -> bool,
    ) -> Outcome<Headers>;
    fn read(&mut self, b: &mut [u8], cancelled: &dyn Fn() -> bool) -> Outcome<usize>;
    fn close(&mut self);
}
struct Slots {
    limiter: Limiter,
    priority_waiters: u32,
    local_active: u32,
    local_waiting: u32,
    local_target: u32,
}
pub struct Pools {
    state: Mutex<Slots>,
    notify: Condvar,
    clock: Instant,
    jitter: AtomicU64,
}
/// A shared local decode slot for repair paths as well as downloads.
pub struct LocalPermit<'a>(&'a Pools);
impl Drop for LocalPermit<'_> {
    fn drop(&mut self) {
        self.0.local_exit()
    }
}
impl Default for Pools {
    fn default() -> Self {
        let n = std::thread::available_parallelism()
            .map(|n| n.get())
            .unwrap_or(8);
        Self::new(8, 24, (n * 4 / 5).clamp(8, 16) as u32)
    }
}
impl Pools {
    pub fn new(initial: i32, maximum: i32, local: u32) -> Self {
        Self {
            state: Mutex::new(Slots {
                limiter: Limiter::new(initial, maximum, 0, 0),
                priority_waiters: 0,
                local_active: 0,
                local_waiting: 0,
                local_target: local.max(1),
            }),
            notify: Condvar::new(),
            clock: Instant::now(),
            jitter: AtomicU64::new(0),
        }
    }
    fn now(&self) -> u64 {
        self.clock.elapsed().as_millis() as u64
    }
    fn net(&self, priority: bool, cancelled: &dyn Fn() -> bool) -> Outcome<()> {
        let mut s = self.state.lock().unwrap();
        if priority {
            s.priority_waiters += 1
        }
        loop {
            if cancelled() {
                if priority {
                    s.priority_waiters -= 1
                };
                self.notify.notify_all();
                return Err(TaskError::Cancelled);
            }
            let p = s.priority_waiters;
            match s.limiter.admit(self.now(), priority, p) {
                Admission::Granted => {
                    if priority {
                        s.priority_waiters -= 1
                    };
                    return Ok(());
                }
                Admission::WaitMs(ms) => {
                    s = self
                        .notify
                        .wait_timeout(s, Duration::from_millis(ms.clamp(1, 20)))
                        .unwrap()
                        .0;
                }
            }
        }
    }
    fn net_exit(&self) {
        self.state.lock().unwrap().limiter.exit();
        self.notify.notify_all()
    }
    fn local(&self, cancelled: &dyn Fn() -> bool) -> Outcome<()> {
        let mut s = self.state.lock().unwrap();
        s.local_waiting += 1;
        loop {
            if cancelled() {
                s.local_waiting -= 1;
                return Err(TaskError::Cancelled);
            }
            if s.local_active < s.local_target {
                s.local_waiting -= 1;
                s.local_active += 1;
                return Ok(());
            }
            s = self
                .notify
                .wait_timeout(s, Duration::from_millis(20))
                .unwrap()
                .0;
        }
    }
    pub fn enter_local(&self, cancelled: &dyn Fn() -> bool) -> Outcome<LocalPermit<'_>> {
        self.local(cancelled)?;
        Ok(LocalPermit(self))
    }
    fn local_exit(&self) {
        self.state.lock().unwrap().local_active -= 1;
        self.notify.notify_all()
    }
    pub fn network_state(&self) -> (u32, u32, u64) {
        self.state.lock().unwrap().limiter.state(self.now())
    }
    pub fn local_state(&self) -> (u32, u32, u32) {
        let s = self.state.lock().unwrap();
        (s.local_active, s.local_waiting, s.local_target)
    }
    fn success(&self) {
        self.state
            .lock()
            .unwrap()
            .limiter
            .report_success(self.now());
        self.notify.notify_all()
    }
    fn failure(&self, e: RetryError) {
        self.state.lock().unwrap().limiter.report_failure(e);
        self.notify.notify_all()
    }
    fn throttle(&self, ms: u64) {
        let jitter = self.jitter.fetch_add(137, Ordering::Relaxed) % 501;
        self.state
            .lock()
            .unwrap()
            .limiter
            .report_throttle(self.now(), ms, jitter);
        self.notify.notify_all()
    }
}
fn local_error(_: io::Error) -> TaskError {
    RetryError::LocalIo.into()
}
pub struct Adapter<'a, T: Transport> {
    transport: T,
    pools: &'a Pools,
    packs: &'a PackStore,
    cancelled: &'a dyn Fn() -> bool,
    spool: Spool,
    previews: PreviewEntries,
    network: bool,
    local: bool,
}
impl<'a, T: Transport> Adapter<'a, T> {
    pub fn new(
        transport: T,
        pools: &'a Pools,
        packs: &'a PackStore,
        spool_root: &Path,
        cancelled: &'a dyn Fn() -> bool,
    ) -> io::Result<Self> {
        reject_link_ancestors(spool_root)?;
        reject_link_ancestors(&packs.root)?;
        Ok(Self {
            transport,
            pools,
            packs,
            cancelled,
            spool: Spool::new(spool_root),
            previews: PreviewEntries::new(),
            network: false,
            local: false,
        })
    }
    pub fn download(
        &mut self,
        record: &CostumeRecord,
        priority: bool,
    ) -> Outcome<core::TransferResult> {
        core::transfer(self, record, priority)
    }
}
impl<T: Transport> TransferPort for Adapter<'_, T> {
    fn cancelled(&self) -> bool {
        (self.cancelled)()
    }
    fn admit_network(&mut self, priority: bool) -> Outcome<()> {
        self.pools.net(priority, self.cancelled)?;
        self.network = true;
        Ok(())
    }
    fn begin_response(&mut self, r: &CostumeRecord, deadline_ms: u64) -> Outcome<Headers> {
        self.transport.open(r, deadline_ms, self.cancelled)
    }
    fn read_response(&mut self, b: &mut [u8]) -> Outcome<usize> {
        self.transport.read(b, self.cancelled)
    }
    fn spill(&mut self) -> Outcome<()> {
        self.spool.spill().map_err(local_error)
    }
    fn append(&mut self, d: &[u8]) -> Outcome<()> {
        self.spool.append(d).map_err(local_error)
    }
    fn flush(&mut self) -> Outcome<()> {
        self.spool.flush().map_err(local_error)
    }
    fn release_network(&mut self) {
        if self.network {
            self.network = false;
            self.transport.close();
            self.pools.net_exit()
        }
    }
    fn report_throttle(&mut self, ms: u64) {
        self.pools.throttle(ms)
    }
    fn report_network_failure(&mut self, e: RetryError) {
        self.pools.failure(e)
    }
    fn report_network_success(&mut self) {
        self.pools.success()
    }
    fn md5(&mut self) -> Outcome<String> {
        self.spool.md5().map_err(local_error)
    }
    fn admit_local(&mut self) -> Outcome<()> {
        self.pools.local(self.cancelled)?;
        self.local = true;
        Ok(())
    }
    fn preview(&mut self, r: &CostumeRecord) -> Outcome<Preview> {
        let previews = &mut self.previews;
        self.spool
            .with_reader(|reader| {
                generate_packed_previews(reader, &r.code, &r.part, r.use_mask, None, previews)
            })
            .map_err(|_| TaskError::Failed(RetryError::InvalidData))?;
        Ok(Preview {
            success: true,
            catalog: previews.get("catalog.png").is_some_and(|b| !b.is_empty()),
        })
    }
    fn commit(&mut self, r: &CostumeRecord) -> Outcome<()> {
        let previews = std::mem::take(&mut self.previews)
            .into_iter()
            .collect::<Vec<_>>();
        let packs = self.packs;
        self.spool
            .with_reader(|mut reader| {
                packs.commit_generated_pack(&r.code, &mut reader, &r.hash, &previews)
            })
            .map(|_| ())
            .map_err(local_error)
    }
    fn release_local(&mut self) {
        if self.local {
            self.local = false;
            self.pools.local_exit()
        }
    }
    fn cleanup(&mut self) {
        self.release_network();
        self.release_local();
        self.spool.cleanup();
        self.previews.clear()
    }
}
impl<T: Transport> Drop for Adapter<'_, T> {
    fn drop(&mut self) {
        self.cleanup()
    }
}

#[cfg(test)]
mod tests {
    use super::*;
    use std::sync::{
        Arc,
        atomic::{AtomicBool, Ordering},
    };
    use std::thread;
    #[test]
    fn cancellation_in_local_queue_does_not_leak_slot() {
        let pools = Arc::new(Pools::new(1, 1, 1));
        pools.local(&|| false).unwrap();
        let cancel = Arc::new(AtomicBool::new(false));
        let p = pools.clone();
        let c = cancel.clone();
        let t = thread::spawn(move || p.local(&|| c.load(Ordering::Acquire)));
        for _ in 0..100 {
            if pools.local_state().1 == 1 {
                break;
            }
            thread::sleep(Duration::from_millis(2));
        }
        assert_eq!(pools.local_state(), (1, 1, 1));
        cancel.store(true, Ordering::Release);
        assert_eq!(t.join().unwrap(), Err(TaskError::Cancelled));
        assert_eq!(pools.local_state(), (1, 0, 1));
        pools.local_exit();
        assert_eq!(pools.local_state(), (0, 0, 1));
    }
    #[test]
    fn cancellation_in_network_queue_does_not_leak_admission() {
        let pools = Arc::new(Pools::new(1, 1, 1));
        pools.net(false, &|| false).unwrap();
        let cancel = Arc::new(AtomicBool::new(false));
        let p = pools.clone();
        let c = cancel.clone();
        let t = thread::spawn(move || p.net(true, &|| c.load(Ordering::Acquire)));
        for _ in 0..100 {
            if pools.state.lock().unwrap().priority_waiters == 1 {
                break;
            }
            thread::sleep(Duration::from_millis(2));
        }
        assert_eq!(pools.state.lock().unwrap().priority_waiters, 1);
        cancel.store(true, Ordering::Release);
        assert_eq!(t.join().unwrap(), Err(TaskError::Cancelled));
        assert_eq!(pools.state.lock().unwrap().priority_waiters, 0);
        assert_eq!(pools.network_state().0, 1);
        pools.net_exit();
        assert_eq!(pools.network_state().0, 0);
    }
}
