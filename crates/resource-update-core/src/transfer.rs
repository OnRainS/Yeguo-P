use super::*;
pub const MEMORY_LIMIT: u64 = 2 * 1024 * 1024;
pub const MAX_ZIP_BYTES: u64 = 128 * 1024 * 1024;
pub const BUFFER_SIZE: usize = 128 * 1024;
pub const NETWORK_DEADLINE_MS: u64 = 90_000;
#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub struct Headers {
    pub status: u16,
    pub content_length: Option<u64>,
    pub retry_after_ms: Option<u64>,
}
#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub struct Preview {
    pub success: bool,
    pub catalog: bool,
}
/// Host owns actual network and local leases, clock/deadline, temporary spool, digest, preview
/// renderer and atomic pack commit. Core never connects to a URL or touches disk directly.
pub trait TransferPort {
    fn cancelled(&self) -> bool;
    fn admit_network(&mut self, priority: bool) -> Outcome<()>;
    fn begin_response(&mut self, r: &CostumeRecord, deadline_ms: u64) -> Outcome<Headers>;
    fn read_response(&mut self, buffer: &mut [u8]) -> Outcome<usize>;
    fn spill(&mut self) -> Outcome<()>;
    fn append(&mut self, data: &[u8]) -> Outcome<()>;
    fn flush(&mut self) -> Outcome<()>;
    fn release_network(&mut self);
    fn report_throttle(&mut self, wait_ms: u64);
    fn report_network_failure(&mut self, error: RetryError);
    fn report_network_success(&mut self);
    fn md5(&mut self) -> Outcome<String>;
    fn admit_local(&mut self) -> Outcome<()>;
    fn preview(&mut self, r: &CostumeRecord) -> Outcome<Preview>;
    fn commit(&mut self, r: &CostumeRecord) -> Outcome<()>;
    fn release_local(&mut self);
    fn cleanup(&mut self);
}
#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub struct TransferResult {
    pub received: u64,
    pub spilled: bool,
}
fn cancelled<P: TransferPort>(p: &P) -> Outcome<()> {
    if p.cancelled() {
        Err(TaskError::Cancelled)
    } else {
        Ok(())
    }
}
pub fn transfer<P: TransferPort>(
    p: &mut P,
    r: &CostumeRecord,
    priority: bool,
) -> Outcome<TransferResult> {
    let result = transfer_inner(p, r, priority);
    p.cleanup();
    result
}
fn network<P: TransferPort>(p: &mut P, r: &CostumeRecord) -> Outcome<TransferResult> {
    let h = p.begin_response(r, NETWORK_DEADLINE_MS)?;
    if matches!(h.status, 429 | 503) {
        p.report_throttle(h.retry_after_ms.unwrap_or(30000))
    }
    if !(200..300).contains(&h.status) {
        return Err(RetryError::Http(Some(h.status), TransportError::General).into());
    }
    let mut total = 0u64;
    let mut spilled = false;
    let mut b = vec![0; BUFFER_SIZE];
    loop {
        cancelled(p)?;
        let n = match p.read_response(&mut b) {
            Err(TaskError::Failed(RetryError::LocalIo)) => {
                return Err(RetryError::Http(None, TransportError::General).into());
            }
            v => v?,
        };
        if n == 0 {
            break;
        }
        if n > b.len() {
            return Err(RetryError::InvalidData.into());
        }
        total = total.checked_add(n as u64).ok_or(RetryError::InvalidData)?;
        if total > MAX_ZIP_BYTES {
            return Err(RetryError::InvalidData.into());
        }
        if !spilled && total > MEMORY_LIMIT {
            p.spill()?;
            spilled = true
        }
        p.append(&b[..n])?;
    }
    if h.content_length.is_some_and(|v| v != total) {
        return Err(RetryError::Http(None, TransportError::General).into());
    }
    p.flush()?;
    Ok(TransferResult {
        received: total,
        spilled,
    })
}
fn transfer_inner<P: TransferPort>(
    p: &mut P,
    r: &CostumeRecord,
    priority: bool,
) -> Outcome<TransferResult> {
    p.admit_network(priority)?;
    let mut received = network(p, r);
    // A transport deadline is a retryable timeout; external cancellation is not.
    if matches!(received, Err(TaskError::Cancelled)) && !p.cancelled() {
        received = Err(RetryError::Timeout.into())
    }
    if let Err(TaskError::Failed(e)) = received
        && matches!(
            e,
            RetryError::Http(..) | RetryError::Timeout | RetryError::InvalidData
        )
    {
        p.report_network_failure(e)
    }
    p.release_network();
    let received = received?;
    cancelled(p)?;
    if !r.hash.is_empty() && r.hash.len() == 32 && !p.md5()?.eq_ignore_ascii_case(&r.hash) {
        p.report_network_failure(RetryError::Integrity);
        return Err(RetryError::Integrity.into());
    }
    p.report_network_success();
    p.admit_local()?;
    let result = (|| {
        let v = p.preview(r)?;
        if !v.success || !v.catalog {
            return Err(RetryError::InvalidData.into());
        }
        cancelled(p)?;
        p.commit(r)
    })();
    p.release_local();
    result?;
    Ok(received)
}
