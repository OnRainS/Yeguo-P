#![forbid(unsafe_code)]
mod bulk;
mod transfer;
mod version;
pub use bulk::*;
pub use transfer::*;
pub use version::*;
pub use yeguo_resource_core::retry::{Error as RetryError, Failure, TransportError, classify};
pub use yeguo_resource_manifest_core::{AuditState, CacheStatus, CostumeRecord, Snapshot};
#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub enum TaskError {
    Cancelled,
    Failed(RetryError),
}
impl From<RetryError> for TaskError {
    fn from(v: RetryError) -> Self {
        Self::Failed(v)
    }
}
pub type Outcome<T> = Result<T, TaskError>;
