pub mod catalog;
pub mod export;
pub mod face;
pub mod pixels;
use std::io;
pub(crate) fn invalid(msg: impl std::fmt::Display) -> io::Error {
    io::Error::new(io::ErrorKind::InvalidData, msg.to_string())
}
