//! Scoped bounded workers; item logic and result reduction remain in resource-update-core.
use super::*;
use std::sync::atomic::{AtomicBool, AtomicUsize, Ordering};

fn jobs<R: Send>(
    queue: &[usize],
    limit: usize,
    cancel: &Cancel,
    run: impl Fn(usize) -> Outcome<R> + Sync,
) -> Outcome<Vec<(usize, Outcome<R>)>> {
    if queue.is_empty() {
        return Ok(vec![]);
    }
    let next = AtomicUsize::new(0);
    let stop = AtomicBool::new(false);
    let results = Mutex::new(Vec::with_capacity(queue.len()));
    let panicked = thread::scope(|scope| {
        let mut handles = Vec::new();
        for _ in 0..limit.max(1).min(queue.len()) {
            let next = &next;
            let stop = &stop;
            let results = &results;
            let run = &run;
            handles.push(scope.spawn(move || {
                loop {
                    if cancel.is_cancelled() || stop.load(Ordering::Acquire) {
                        break;
                    }
                    let position = next.fetch_add(1, Ordering::Relaxed);
                    let Some(&i) = queue.get(position) else {
                        break;
                    };
                    let result = run(i);
                    if matches!(result, Err(TaskError::Cancelled)) {
                        stop.store(true, Ordering::Release);
                    }
                    results.lock().unwrap().push((position, i, result));
                }
            }));
        }
        let mut failure = false;
        for h in handles {
            if h.join().is_err() {
                stop.store(true, Ordering::Release);
                failure = true;
            }
        }
        failure
    });
    if panicked {
        return Err(RetryError::LocalIo.into());
    }
    if cancel.is_cancelled() || stop.load(Ordering::Acquire) {
        return Err(TaskError::Cancelled);
    }
    let mut results = results.into_inner().unwrap();
    if results.len() != queue.len() {
        return Err(RetryError::LocalIo.into());
    }
    // Preserve deterministic reducer order, independent of network completion order.
    results.sort_unstable_by_key(|v| v.0);
    Ok(results
        .into_iter()
        .map(|(_, i, result)| (i, result))
        .collect())
}
pub(super) struct Parallel<'a, S: Source> {
    pub shared: &'a Shared<S>,
    pub cancel: &'a Cancel,
    pub initial: usize,
    pub retry: usize,
    pub audit: usize,
}
impl<'a, S: Source> Parallel<'a, S> {
    pub(super) fn new(shared: &'a Shared<S>, cancel: &'a Cancel) -> Self {
        let cpu = thread::available_parallelism()
            .map(|n| n.get())
            .unwrap_or(8);
        let (_, _, initial, retry, audit) = original_worker_limits(cpu);
        Self {
            shared,
            cancel,
            initial,
            retry,
            audit,
        }
    }
    pub(super) fn audit(&self, records: &[CostumeRecord]) -> Outcome<AuditCounts> {
        let queue = (0..records.len()).collect::<Vec<_>>();
        let results = jobs(&queue, self.audit, self.cancel, |i| {
            let mut p = Port::new(self.shared, self.cancel, None);
            core::inspect_item(&mut p, &records[i])
        })?;
        core::reduce_audit(results.into_iter().map(|(_, v)| v))
    }
}
impl<S: Source> core::RoundExecutor for Parallel<'_, S> {
    fn cancelled(&self) -> bool {
        self.cancel.is_cancelled()
    }
    fn wait_retry(&mut self, round: u8, min_ms: u64, max_ms: u64) -> Outcome<()> {
        self.shared
            .source
            .retry_wait(round, min_ms, max_ms, &|| self.cancel.is_cancelled())
    }
    fn execute_round(
        &mut self,
        round: u8,
        records: &[CostumeRecord],
        queue: &[usize],
        accept: &mut dyn FnMut(usize, Outcome<core::ItemDone>) -> Outcome<()>,
    ) -> Outcome<()> {
        let limit = if round == 0 { self.initial } else { self.retry };
        let results = jobs(queue, limit, self.cancel, |i| {
            let mut p = Port::new(self.shared, self.cancel, None);
            core::process_item(&mut p, &records[i])
        })?;
        for (i, result) in results {
            accept(i, result)?
        }
        Ok(())
    }
}
#[cfg(test)]
mod tests {
    use super::*;
    use std::time::Instant;
    #[test]
    fn actual_bounded_delayed_workers_and_stable_reduction_order() {
        let queue = (0..60).collect::<Vec<_>>();
        for limit in [3, 2, 32] {
            let active = AtomicUsize::new(0);
            let peak = AtomicUsize::new(0);
            let cancel = Cancel::default();
            let start = Instant::now();
            let barrier = std::sync::Barrier::new(limit);
            let result = jobs(&queue, limit, &cancel, |i| {
                let n = active.fetch_add(1, Ordering::AcqRel) + 1;
                peak.fetch_max(n, Ordering::AcqRel);
                if i < limit {
                    barrier.wait();
                }
                thread::sleep(Duration::from_millis(12 + (i % 3) as u64));
                active.fetch_sub(1, Ordering::AcqRel);
                if i % 7 == 0 {
                    Err(TaskError::Failed(RetryError::Timeout))
                } else {
                    Ok(i)
                }
            })
            .unwrap();
            assert_eq!(peak.load(Ordering::Acquire), limit);
            assert_eq!(active.load(Ordering::Acquire), 0);
            assert!(result.iter().enumerate().all(|(pos, (i, _))| pos == *i));
            assert_eq!(result.iter().filter(|(_, r)| r.is_err()).count(), 9);
            println!(
                "limit={limit}, peak={}, elapsed_ms={}",
                peak.load(Ordering::Acquire),
                start.elapsed().as_millis()
            );
        }
    }
    #[test]
    fn cancel_stops_new_admission_and_drains_active_workers() {
        let queue = (0..100).collect::<Vec<_>>();
        let cancel = Cancel::default();
        let active = AtomicUsize::new(0);
        let started = AtomicUsize::new(0);
        let barrier = std::sync::Barrier::new(3);
        let result = jobs(&queue, 3, &cancel, |_i| {
            let _ = active.fetch_add(1, Ordering::AcqRel);
            let n = started.fetch_add(1, Ordering::AcqRel) + 1;
            if n == 3 {
                cancel.cancel()
            }
            barrier.wait();
            thread::sleep(Duration::from_millis(5));
            active.fetch_sub(1, Ordering::AcqRel);
            if cancel.is_cancelled() {
                Err(TaskError::Cancelled)
            } else {
                Ok(())
            }
        });
        assert_eq!(result, Err(TaskError::Cancelled));
        assert_eq!(active.load(Ordering::Acquire), 0);
        assert!(started.load(Ordering::Acquire) <= 3);
    }
}
