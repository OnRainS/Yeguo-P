pub fn valid_code(code: &str) -> bool {
    let Some((prefix, tail)) = code.split_once('_') else {
        return false;
    };
    let Some(pos) = tail.bytes().position(|b| b.is_ascii_digit()) else {
        return false;
    };
    matches!(prefix.to_ascii_lowercase().as_str(), "m" | "f" | "u")
        && matches!(
            tail[..pos].to_ascii_lowercase().as_str(),
            "cset"
                | "hair"
                | "clot"
                | "pant"
                | "coat"
                | "hats"
                | "bear"
                | "glas"
                | "mask"
                | "wing"
                | "ying"
        )
        && tail[pos..].len() >= 3
        && tail[pos..].bytes().all(|b| b.is_ascii_digit())
}
pub fn safe_entry(name: &str) -> bool {
    !name.trim().is_empty()
        && name.split('/').all(|p| {
            if p.is_empty()
                || p == "."
                || p == ".."
                || p.ends_with([' ', '.'])
                || p.chars()
                    .any(|c| c.is_control() || "<>:\"\\|?*".contains(c))
            {
                return false;
            }
            let n = p.split('.').next().unwrap_or("").to_ascii_uppercase();
            !matches!(
                n.as_str(),
                "CON" | "PRN" | "AUX" | "NUL" | "CONIN$" | "CONOUT$"
            ) && !(n.len() == 4
                && (n.starts_with("COM") || n.starts_with("LPT"))
                && n.as_bytes()[3].is_ascii_digit())
        })
}
pub fn costume_uri(code: &str, name: &str) -> String {
    use std::fmt::Write;
    let mut s = format!("ygcostume://{code}/");
    for b in name.replace('\\', "/").bytes() {
        if b.is_ascii_alphanumeric() || matches!(b, b'-' | b'_' | b'.' | b'~') {
            s.push(b as char)
        } else {
            let _ = write!(s, "%{b:02X}");
        }
    }
    s
}
pub fn is_costume_uri(uri: &str) -> bool {
    uri.split_once(':')
        .is_some_and(|(s, _)| s.eq_ignore_ascii_case("ygcostume"))
}
pub fn parse_costume_uri(uri: &str) -> Option<(String, String)> {
    let (s, tail) = uri.split_once("://")?;
    if !s.eq_ignore_ascii_case("ygcostume") {
        return None;
    }
    let (code, path) = tail.split_once('/')?;
    if !valid_code(code) || path.contains(['?', '#']) {
        return None;
    }
    let mut bytes = Vec::new();
    let mut it = path.bytes();
    while let Some(b) = it.next() {
        if b == b'%' {
            let h = (it.next()? as char).to_digit(16)?;
            let l = (it.next()? as char).to_digit(16)?;
            bytes.push((h * 16 + l) as u8)
        } else {
            bytes.push(b)
        }
    }
    let name = String::from_utf8(bytes).ok()?;
    safe_entry(&name).then(|| (code.to_ascii_lowercase(), name))
}
