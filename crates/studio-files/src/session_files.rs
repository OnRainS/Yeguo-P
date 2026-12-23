use crate::session::SessionState;
use std::path::{Path, PathBuf};

fn uppercase(c: char) -> char {
    let mut upper = c.to_uppercase();
    let first = upper.next().unwrap_or(c);
    if upper.next().is_none() { first } else { c }
}
pub fn path_equal(a: &str, b: &str) -> bool {
    a.chars().map(uppercase).eq(b.chars().map(uppercase))
}
pub fn resolve(
    state: &SessionState,
    mut mapper: impl FnMut(&str) -> Option<PathBuf>,
) -> SessionState {
    state.resolve(
        |input| {
            let path = mapper(input)?;
            if !path.is_absolute() {
                return None;
            }
            let ext = path.extension()?.to_str()?;
            if !ext.eq_ignore_ascii_case("ase") && !ext.eq_ignore_ascii_case("aseprite") {
                return None;
            }
            if !path.is_file() {
                return None;
            }
            Some(path.to_str()?.to_string())
        },
        path_equal,
    )
}
pub fn resolve_from_directory(state: &SessionState, root: &Path) -> SessionState {
    resolve(state, |p| std::path::absolute(root.join(p)).ok())
}
