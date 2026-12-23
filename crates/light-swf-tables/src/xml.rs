use super::Fields;
fn local(s: &str) -> String {
    s.rsplit(':').next().unwrap_or(s).to_ascii_lowercase()
}
fn decode(s: &str) -> Option<String> {
    let mut out = String::new();
    let mut s = s;
    while let Some(i) = s.find('&') {
        out.push_str(&s[..i]);
        let (ent, tail) = s[i + 1..].split_once(';')?;
        out.push(match ent {
            "amp" => '&',
            "quot" => '"',
            "apos" => '\'',
            "lt" => '<',
            "gt" => '>',
            e if e.starts_with("#x") => char::from_u32(u32::from_str_radix(&e[2..], 16).ok()?)?,
            e if e.starts_with('#') => char::from_u32(e[1..].parse().ok()?)?,
            _ => return None,
        });
        s = tail
    }
    out.push_str(s);
    Some(out)
}
fn name(s: &str) -> Option<(&str, &str)> {
    let i = s
        .find(|c: char| !(c.is_alphanumeric() || matches!(c, ':' | '_' | '-' | '.')))
        .unwrap_or(s.len());
    let n = &s[..i];
    if n.chars()
        .next()
        .is_some_and(|c| c.is_alphabetic() || c == '_')
    {
        Some((n, &s[i..]))
    } else {
        None
    }
}
fn attrs(mut s: &str) -> Option<Fields> {
    let mut m = Fields::new();
    while !s.trim().is_empty() {
        s = s.trim_start();
        let (n, tail) = name(s)?;
        s = tail.trim_start().strip_prefix('=')?.trim_start();
        let q = s.chars().next()?;
        if q != '"' && q != '\'' {
            return None;
        }
        let (v, tail) = s[1..].split_once(q)?;
        if v.contains('<') {
            return None;
        }
        let k = local(n);
        m.entry(k).or_insert(decode(v)?.trim().into());
        s = tail;
    }
    Some(m)
}
fn tag_end(s: &str) -> Option<usize> {
    let mut q = None;
    for (i, c) in s.char_indices() {
        match (q, c) {
            (None, '\'' | '"') => q = Some(c),
            (Some(x), y) if x == y => q = None,
            (None, '>') => return Some(i),
            _ => {}
        }
    }
    None
}
struct Node<'a> {
    name: &'a str,
    idx: usize,
    text: String,
}
fn parse(s: &str) -> Option<Vec<Fields>> {
    let mut s = s;
    let mut out: Vec<Fields> = vec![];
    let mut stack: Vec<Node<'_>> = vec![];
    let mut root = false;
    while !s.is_empty() {
        let n = s.find('<').unwrap_or(s.len());
        let text = &s[..n];
        if !text.trim().is_empty() && stack.is_empty() {
            return None;
        }
        if let Some(parent) = stack.last_mut() {
            parent.text.push_str(&decode(text)?);
        }
        s = &s[n..];
        if s.is_empty() {
            break;
        }
        if let Some(x) = s.strip_prefix("<!--") {
            s = x.split_once("-->")?.1;
            continue;
        }
        if let Some(x) = s.strip_prefix("<?") {
            s = x.split_once("?>")?.1;
            continue;
        }
        if let Some(x) = s.strip_prefix("<![CDATA[") {
            let (v, rest) = x.split_once("]]>")?;
            stack.last_mut()?.text.push_str(v);
            s = rest;
            continue;
        }
        if s.starts_with("<!") {
            return None;
        }
        let end = tag_end(&s[1..])? + 1;
        let tag = &s[1..end];
        s = &s[end + 1..];
        if let Some(cl) = tag.strip_prefix('/') {
            let n = stack.pop()?;
            if n.name != cl.trim() {
                return None;
            }
            if let Some(p) = stack.last_mut() {
                out.get_mut(p.idx)?
                    .entry(local(n.name))
                    .or_insert(n.text.trim().into());
                p.text.push_str(&n.text)
            }
            continue;
        }
        let (tag, closed) = tag.strip_suffix('/').map_or((tag, false), |x| (x, true));
        let (n, tail) = name(tag)?;
        let a = attrs(tail)?;
        if stack.is_empty() {
            if root {
                return None;
            }
            root = true
        }
        let idx = out.len();
        out.push(a);
        if closed {
            if let Some(p) = stack.last_mut() {
                out.get_mut(p.idx)?.entry(local(n)).or_default();
            }
        } else {
            if stack.len() > 128 {
                return None;
            }
            stack.push(Node {
                name: n,
                idx,
                text: String::new(),
            })
        }
    }
    if root && stack.is_empty() {
        Some(out)
    } else {
        None
    }
}
pub(crate) fn fields(s: &str) -> Vec<Fields> {
    if !s.contains('<') || !s.contains('>') || s.to_ascii_lowercase().contains("<!doctype") {
        return vec![];
    }
    if let Some(v) = parse(s.trim()) {
        return v;
    }
    let mut stripped = s.to_owned();
    while let Some(i) = stripped.to_ascii_lowercase().find("<?xml") {
        if let Some(n) = stripped[i..].find("?>") {
            stripped.replace_range(i..i + n + 2, "")
        } else {
            break;
        }
    }
    if let Some(mut v) = parse(&format!("<root>{stripped}</root>")) {
        if !v.is_empty() {
            v.remove(0);
        }
        return v;
    }
    let mut v = vec![];
    let mut s = s;
    while let Some(i) = s.find('<') {
        s = &s[i + 1..];
        let Some(end) = tag_end(s) else { break };
        let tag = &s[..end];
        s = &s[end + 1..];
        if let Some((_n, tail)) = name(tag.trim_end_matches('/'))
            && tail.trim().len() >= 3
            && let Some(a) = attrs(tail)
        {
            v.push(a)
        }
    }
    v
}
