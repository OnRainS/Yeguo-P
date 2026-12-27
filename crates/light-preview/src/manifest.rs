use super::{HashMap, ident, version};
use std::io::Read;
const LIMIT: usize = 2 * 1024 * 1024;
fn decode(bytes: &[u8]) -> Option<String> {
    if let Some(b) = bytes.strip_prefix(&[0xff, 0xfe]) {
        let (chunks, tail) = b.as_chunks::<2>();
        if !tail.is_empty() {
            return None;
        }
        return String::from_utf16(
            &chunks
                .iter()
                .map(|&x| u16::from_le_bytes(x))
                .collect::<Vec<_>>(),
        )
        .ok();
    }
    if let Some(b) = bytes.strip_prefix(&[0xfe, 0xff]) {
        let (chunks, tail) = b.as_chunks::<2>();
        if !tail.is_empty() {
            return None;
        }
        return String::from_utf16(
            &chunks
                .iter()
                .map(|&x| u16::from_be_bytes(x))
                .collect::<Vec<_>>(),
        )
        .ok();
    }
    String::from_utf8(
        bytes
            .strip_prefix(&[0xef, 0xbb, 0xbf])
            .unwrap_or(bytes)
            .to_vec(),
    )
    .ok()
}
fn unescape(s: &str) -> Option<String> {
    let mut s = s;
    let mut out = String::new();
    while let Some(i) = s.find('&') {
        out.push_str(&s[..i]);
        let (entity, tail) = s[i + 1..].split_once(';')?;
        let c = match entity {
            "amp" => '&',
            "lt" => '<',
            "gt" => '>',
            "quot" => '"',
            "apos" => '\'',
            e if e.starts_with("#x") => char::from_u32(u32::from_str_radix(&e[2..], 16).ok()?)?,
            e if e.starts_with('#') => char::from_u32(e[1..].parse().ok()?)?,
            _ => return None,
        };
        if c == '\0' {
            return None;
        }
        out.push(c);
        s = tail;
    }
    out.push_str(s);
    Some(out)
}
fn xml_name(s: &str) -> Option<(&str, &str)> {
    let i = s
        .find(|c: char| !(c.is_alphanumeric() || matches!(c, '_' | ':' | '-' | '.')))
        .unwrap_or(s.len());
    let name = &s[..i];
    (!name.is_empty()
        && name
            .chars()
            .next()
            .is_some_and(|c| c.is_alphabetic() || c == '_' || c == ':'))
    .then(|| (name, &s[i..]))
}
fn attrs(mut s: &str) -> Option<HashMap<&str, String>> {
    let mut map = HashMap::new();
    while !s.trim().is_empty() {
        s = s.trim_start();
        let (name, tail) = xml_name(s)?;
        s = tail.trim_start().strip_prefix('=')?.trim_start();
        let q = s.chars().next()?;
        if q != '\'' && q != '"' {
            return None;
        }
        let (value, tail) = s[1..].split_once(q)?;
        if value.contains('<') || map.insert(name, unescape(value)?).is_some() {
            return None;
        }
        s = tail;
    }
    Some(map)
}
fn tag_end(s: &str) -> Option<usize> {
    let mut quote = None;
    for (i, c) in s.char_indices() {
        match (quote, c) {
            (None, '"' | '\'') => quote = Some(c),
            (Some(q), x) if q == x => quote = None,
            (None, '>') => return Some(i),
            _ => {}
        }
    }
    None
}
pub fn versions(bytes: &[u8]) -> Option<HashMap<String, String>> {
    if bytes.len() < 8 || bytes.len() > 1024 * 1024 {
        return None;
    }
    let data = if bytes.starts_with(&[0x1f, 0x8b]) {
        let mut b = Vec::new();
        flate2::read::GzDecoder::new(bytes)
            .take((LIMIT * 4 + 1) as u64)
            .read_to_end(&mut b)
            .ok()?;
        if b.len() > LIMIT * 4 {
            return None;
        }
        b
    } else {
        bytes.to_vec()
    };
    let xml = decode(&data)?;
    if xml.encode_utf16().count() > LIMIT {
        return None;
    }
    let mut s = xml.as_str();
    let mut stack: Vec<(&str, String)> = vec![];
    let mut found_root = false;
    let mut map = HashMap::new();
    while !s.is_empty() {
        let i = s.find('<').unwrap_or(s.len());
        let plain = &s[..i];
        if stack.is_empty() && !plain.trim().is_empty() {
            return None;
        }
        if !plain.is_empty() {
            unescape(plain)?;
        }
        s = &s[i..];
        if s.is_empty() {
            break;
        }
        if s.starts_with("<!--") {
            let (_, tail) = s[4..].split_once("-->")?;
            s = tail;
            continue;
        }
        if s.starts_with("<?") {
            let (_, tail) = s[2..].split_once("?>")?;
            s = tail;
            continue;
        }
        if s.starts_with("<![CDATA[") {
            if stack.is_empty() {
                return None;
            }
            let (_, tail) = s[9..].split_once("]]>")?;
            s = tail;
            continue;
        }
        if s.starts_with("<!") {
            return None;
        }
        let end = tag_end(&s[1..])? + 1;
        let tag = &s[1..end];
        s = &s[end + 1..];
        if let Some(closing) = tag.strip_prefix('/') {
            let (name, namespace) = stack.pop()?;
            if name != closing.trim() {
                return None;
            }
            let _ = namespace;
            continue;
        }
        let self_closed = tag.ends_with('/');
        let body = if self_closed {
            &tag[..tag.len() - 1]
        } else {
            tag
        };
        let (name, tail) = xml_name(body)?;
        let a = attrs(tail)?;
        let namespace = a
            .get("xmlns")
            .cloned()
            .or_else(|| stack.last().map(|x| x.1.clone()))
            .unwrap_or_default();
        if stack.is_empty() {
            if found_root {
                return None;
            }
            found_root = true
        }
        if stack.len() == 1
            && name == "res"
            && namespace.is_empty()
            && let (Some(code), Some(v), Some(typ)) = (a.get("code"), a.get("v"), a.get("type"))
            && ident(code)
            && version(v)
        {
            let key = if typ == "costume" {
                let folder = if code.starts_with("u_") {
                    Some("all")
                } else if code.starts_with("m_") {
                    Some("boy")
                } else if code.starts_with("f_") {
                    Some("girl")
                } else {
                    None
                };
                folder.map(|folder| format!("actorCostume/{folder}/{code}.swf"))
            } else if [
                "furni",
                "animal",
                "scene",
                "flower",
                "animation",
                "item",
                "bmd",
            ]
            .contains(&typ.as_str())
            {
                Some(format!("{typ}/{code}.swf"))
            } else {
                None
            };
            if let Some(key) = key {
                map.insert(key.to_ascii_lowercase(), v.to_owned());
            }
        }
        if !self_closed {
            stack.push((name, namespace));
        }
    }
    if found_root && stack.is_empty() {
        Some(map)
    } else {
        None
    }
}
