use super::{Error, Result, abc, abc_data, decompress, tags};
use std::collections::HashSet;
fn sep(c: char) -> bool {
    matches!(c,'\u{0}'..='\u{8}'|'\u{b}'|'\u{c}'|'\u{e}'..='\u{1f}')
}
fn useful(s: &str) -> bool {
    if s.trim().is_empty() {
        return false;
    }
    let l = s.to_ascii_lowercase();
    [
        "name",
        "type",
        "coin",
        "bagclass",
        "subtype",
        "description",
        "functiontype",
        "code",
        "<",
        ",",
    ]
    .iter()
    .any(|x| l.contains(x))
        || s.chars().any(|c| matches!(c, '\u{4e00}'..='\u{9fff}'))
}
fn scan(s: &str, min: usize, out: &mut Vec<String>) {
    for v in s.split(sep) {
        let n = v.encode_utf16().count();
        if n < min {
            continue;
        }
        let v = v.trim();
        if useful(v) {
            out.push(v.into())
        }
    }
}
fn candidates(data: &[u8], out: &mut Vec<String>) {
    if data.is_empty() {
        return;
    }
    scan(&String::from_utf8_lossy(data), 12, out);
    if data.len() >= 24 {
        let (ch, tail) = data.as_chunks::<2>();
        let mut u = ch
            .iter()
            .map(|&x| u16::from_le_bytes(x))
            .collect::<Vec<_>>();
        if !tail.is_empty() {
            u.push(0xfffd)
        }
        scan(&String::from_utf16_lossy(&u), 8, out);
    }
}
pub fn extract(raw: &[u8]) -> Result<Vec<String>> {
    let swf = decompress(raw)?;
    let mut text = vec![];
    for t in tags(&swf) {
        if t.code == 87 && t.data.len() > 6 {
            candidates(&t.data[6..], &mut text)
        } else if let Some(a) = abc_data(t)
            && !a.is_empty()
        {
            if let Ok(v) = abc::strings(a) {
                text.extend(v)
            }
            candidates(a, &mut text)
        }
    }
    candidates(&swf, &mut text);
    let mut seen = HashSet::new();
    let mut out = vec![];
    for s in text {
        let n = s.replace('\0', "");
        let n = n.trim();
        if !n.is_empty() && seen.insert(n.to_owned()) {
            out.push(n.to_owned());
            if out.len() > 1_000_000 {
                return Err(Error::Limit);
            }
        }
    }
    Ok(out)
}
