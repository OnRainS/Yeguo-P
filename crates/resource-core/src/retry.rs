pub const MAX_RETRY_ROUNDS: u8 = 3;
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub enum TransportError {
    General,
    SecureConnection,
    UserAuthentication,
    ConfigurationLimit,
}
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub enum Error {
    Timeout,
    Integrity,
    Http(Option<u16>, TransportError),
    InvalidData,
    LocalIo,
    Other,
}
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub struct Failure {
    pub kind: &'static str,
    pub status: Option<u16>,
    pub retryable: bool,
}
pub fn classify(error: Error) -> Failure {
    let (kind, status, retryable) = match error {
        Error::Timeout => ("timeout", None, true),
        Error::Integrity => ("integrity", None, true),
        Error::Http(Some(n), _) => (
            "http",
            Some(n),
            matches!(n, 408 | 429 | 500 | 502 | 503 | 504),
        ),
        Error::Http(None, e) => ("transport", None, e == TransportError::General),
        Error::InvalidData => ("invalid_data", None, false),
        Error::LocalIo => ("local_io", None, false),
        Error::Other => ("other", None, false),
    };
    Failure {
        kind,
        status,
        retryable,
    }
}
pub fn delay_range_ms(round: i32) -> (u64, u64) {
    match round {
        ..=1 => (10000, 20000),
        2 => (20000, 40000),
        _ => (40000, 60000),
    }
}
pub fn pacing_ms(concurrency: u32) -> u32 {
    192u32.div_ceil(concurrency.max(1)).max(8)
}
#[derive(Clone, Debug)]
pub struct Limiter {
    maximum: u32,
    target: u32,
    active: u32,
    success: u8,
    failures: u8,
    recovering: bool,
    blocked_until_ms: u64,
    next_request_ms: u64,
}
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub enum Admission {
    Granted,
    WaitMs(u64),
}
impl Limiter {
    pub fn new(initial: i32, maximum: i32, now_ms: u64, initial_jitter_ms: u64) -> Self {
        let maximum = maximum.max(1) as u32;
        Self {
            maximum,
            target: (initial.max(1) as u32).min(maximum),
            active: 0,
            success: 0,
            failures: 0,
            recovering: false,
            blocked_until_ms: 0,
            next_request_ms: now_ms.saturating_add(initial_jitter_ms.min(5000)),
        }
    }
    pub fn target(&self) -> u32 {
        self.target
    }
    pub fn state(&self, now_ms: u64) -> (u32, u32, u64) {
        (
            self.active,
            self.target,
            self.blocked_until_ms.saturating_sub(now_ms),
        )
    }
    // Pure decisions; the adapter serializes access, supplies a monotonic clock, handles
    // cancellation, priority-waiter counts and lease lifetime, and performs waits.
    pub fn admit(&mut self, now: u64, priority: bool, priority_waiters: u32) -> Admission {
        let wait = self
            .blocked_until_ms
            .max(self.next_request_ms)
            .saturating_sub(now);
        if self.active < self.target && wait == 0 && (priority || priority_waiters == 0) {
            self.active += 1;
            self.next_request_ms = now.saturating_add(pacing_ms(self.target) as u64);
            Admission::Granted
        } else {
            Admission::WaitMs(if wait > 0 { wait.min(60000) } else { 40 })
        }
    }
    pub fn exit(&mut self) {
        self.active = self.active.saturating_sub(1)
    }
    pub fn report_success(&mut self, now: u64) {
        self.failures = 0;
        if self.blocked_until_ms > now {
            self.success = 0;
            return;
        }
        self.success += 1;
        if self.success >= if self.recovering { 32 } else { 24 } {
            self.target = self
                .maximum
                .min(self.target.saturating_add(if self.recovering {
                    2
                } else {
                    (self.target / 2).max(1)
                }));
            self.success = 0;
            if self.target == self.maximum {
                self.recovering = false;
            }
        }
    }
    pub fn report_throttle(&mut self, now: u64, retry_after_ms: u64, jitter_ms: u64) {
        self.recovering = true;
        self.target = (self.target / 2).max(1);
        self.success = 0;
        self.failures = 0;
        let wait = if retry_after_ms == 0 {
            30000
        } else {
            retry_after_ms
        };
        self.blocked_until_ms = self.blocked_until_ms.max(
            now.saturating_add(wait)
                .saturating_add(jitter_ms.clamp(1000, 5000)),
        );
    }
    pub fn report_failure(&mut self, error: Error) {
        let f = classify(error);
        if !f.retryable || matches!(f.status, Some(429 | 503)) {
            return;
        }
        self.recovering = true;
        self.failures += 1;
        self.target = if self.failures >= 3 {
            self.failures = 0;
            (self.target / 2).max(1)
        } else {
            self.target.saturating_sub(1).max(1)
        };
        self.success = 0;
    }
}
#[cfg(test)]
mod tests {
    use super::*;
    #[test]
    fn admission_priority_pacing_cooldown() {
        let mut l = Limiter::new(8, 24, 100, 50);
        assert_eq!(l.admit(100, false, 0), Admission::WaitMs(50));
        assert_eq!(l.admit(150, false, 1), Admission::WaitMs(40));
        assert_eq!(l.admit(150, true, 1), Admission::Granted);
        assert_eq!(l.admit(151, true, 1), Admission::WaitMs(23));
        assert_eq!(l.admit(174, true, 0), Admission::Granted);
        l.exit();
        l.exit();
        assert_eq!(l.state(174), (0, 8, 0));
        l.report_throttle(200, 30000, 1000);
        assert_eq!(l.state(200), (0, 4, 31000));
        assert_eq!(l.admit(201, true, 0), Admission::WaitMs(30999));
        assert_eq!(l.admit(31200, true, 0), Admission::Granted);
    }
}
