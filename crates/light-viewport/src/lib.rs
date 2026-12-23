use std::borrow::Cow;
pub const MAX_HTML: usize = 2 * 1024 * 1024;
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub enum Channel {
    Official,
    Qq,
    C4399,
    C7k7k,
    C2144,
}
pub const ENDPOINTS: [(Channel, &str, &str); 5] = [
    (
        Channel::Official,
        "official",
        "https://www.picatown.com/info/",
    ),
    (Channel::Qq, "qq", "https://game.qzone.qq.com/1105053800"),
    (Channel::C4399, "4399", "https://my.4399.com/yxpkt/"),
    (Channel::C7k7k, "7k7k", "https://news.7k7k.com/pkt/"),
    (Channel::C2144, "2144", "https://web.2144.cn/pkt"),
];
// A browser/URL adapter must supply an absolute parsed URI with canonical host/path.
// Keeping this port explicit avoids a second incomplete URL parser and browser dependencies.
#[derive(Clone, Copy, Debug)]
pub struct UriParts<'a> {
    pub scheme: &'a str,
    pub host: &'a str,
    pub absolute_path: &'a str,
    pub default_port: bool,
    pub has_user_info: bool,
}
fn eq(a: &str, b: &str) -> bool {
    a.eq_ignore_ascii_case(b)
}
fn pref(a: &str, b: &str) -> bool {
    a.get(..b.len()).is_some_and(|v| eq(v, b))
}
fn http(u: UriParts<'_>) -> bool {
    u.scheme == "http" || u.scheme == "https"
}
pub fn official(u: UriParts<'_>) -> bool {
    u.scheme == "https"
        && u.default_port
        && !u.has_user_info
        && (eq(u.host, "www.picatown.com") || eq(u.host, "picatown.com"))
        && (eq(u.absolute_path, "/info/") || eq(u.absolute_path, "/info"))
}
pub fn qq(u: UriParts<'_>) -> bool {
    u.scheme == "https"
        && u.default_port
        && eq(u.host, "game.qzone.qq.com")
        && eq(u.absolute_path.trim_end_matches('/'), "/1105053800")
}
pub fn c4399(u: UriParts<'_>) -> bool {
    u.host == "my.4399.com" && u.absolute_path.starts_with("/yxpkt/")
}
pub fn c4399_presentation(u: UriParts<'_>) -> bool {
    let p = u.absolute_path.trim_end_matches('/');
    eq(u.host, "my.4399.com") && (eq(p, "/yxpkt") || pref(p, "/yxpkt/tpl-"))
}
pub fn c2144(u: UriParts<'_>) -> bool {
    let p = u.absolute_path.trim_end_matches('/');
    http(u) && eq(u.host, "web.2144.cn") && (eq(p, "/pkt") || pref(p, "/gateway/enter/gid/12/sid/"))
}
pub fn partner_qq(u: UriParts<'_>) -> bool {
    http(u)
        && u.host == "game.qzone.qq.com"
        && u.absolute_path.trim_end_matches('/') == "/1105053800"
}
pub fn partner(u: UriParts<'_>) -> bool {
    let p = u.absolute_path.trim_end_matches('/');
    http(u)
        && (((u.host == "www.7k7k.com" || u.host == "7k7k.com") && p == "/special/pikatang")
            || (u.host == "news.7k7k.com" && (p == "/pkt" || p == "/pkt/index.html"))
            || (u.host == "web.2144.cn" && (p == "/pkt" || pref(p, "/gateway/enter/gid/12/sid/")))
            || partner_qq(u))
}
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub enum Filter {
    Official,
    Qq,
    C4399,
    C2144 { post: bool },
}
pub struct ResponseMeta<'a> {
    pub uri: UriParts<'a>,
    pub original_url: &'a str,
    pub method: &'a str,
    pub status: u16,
    pub mime: &'a str,
    pub content_length: Option<i64>,
    pub show_full: bool,
}
pub fn select_filter(m: ResponseMeta<'_>) -> Option<Filter> {
    if m.show_full
        || !eq(m.method, "GET")
        || m.status != 200
        || !eq(m.mime, "text/html")
        || m.content_length.is_some_and(|v| v > MAX_HTML as i64)
    {
        return None;
    }
    if qq(m.uri) {
        Some(Filter::Qq)
    } else if c4399_presentation(m.uri) {
        Some(Filter::C4399)
    } else if c2144(m.uri) {
        Some(Filter::C2144 {
            post: find_ci(m.original_url, "/gateway/enter/gid/12/sid/").is_some(),
        })
    } else if official(m.uri) {
        Some(Filter::Official)
    } else {
        None
    }
}
fn find_ci(h: &str, n: &str) -> Option<usize> {
    h.as_bytes()
        .windows(n.len())
        .position(|b| b.eq_ignore_ascii_case(n.as_bytes()))
}
fn root_boundary(h: &str, r: usize) -> bool {
    h.get(r + 5..)
        .and_then(|v| v.chars().next())
        .is_some_and(|c| c == '>' || c.is_whitespace())
}
const OFFICIAL_CSS: &str = include_str!("assets/official.css");
const QQ_CSS: &str = include_str!("assets/qq.css");
const C4399_CSS: &str = include_str!("assets/4399.css");
const C2144_CSS: &str = include_str!("assets/2144.css");
pub const C4399_SCRIPT: &str = include_str!("assets/4399.js");
const OFFICIAL_SCRIPT_TEMPLATE: &str = include_str!("assets/official.js");
const OFFICIAL_DOM_READY_TAIL: &str = include_str!("assets/dom_ready_tail.js");
pub fn official_script(show_full: bool) -> String {
    let mut quoted = String::from("\"");
    for c in OFFICIAL_CSS.chars() {
        match c {
            '\"' => quoted.push_str("\\\""),
            '\\' => quoted.push_str("\\\\"),
            '\n' => quoted.push_str("\\n"),
            '\r' => quoted.push_str("\\r"),
            '\t' => quoted.push_str("\\t"),
            c if c < '\u{20}' => quoted.push_str(&format!("\\u{:04x}", c as u32)),
            _ => quoted.push(c),
        }
    }
    quoted.push('"');
    OFFICIAL_SCRIPT_TEMPLATE
        .replace("__YG_CSS__", &quoted)
        .replace("__YG_FULL__", if show_full { "true" } else { "false" })
}
pub fn official_dom_ready_script(show_full: bool) -> String {
    format!(
        "(function(){{function apply(){{try{{var result={}{}",
        official_script(show_full),
        OFFICIAL_DOM_READY_TAIL
    )
}
#[derive(Debug, PartialEq, Eq)]
pub struct Rewrite<'a> {
    pub bytes: Cow<'a, [u8]>,
    pub applied: bool,
}
pub fn rewrite(source: &[u8], f: Filter) -> Rewrite<'_> {
    let unchanged = || Rewrite {
        bytes: Cow::Borrowed(source),
        applied: false,
    };
    if source.is_empty() || source.len() > MAX_HTML {
        return unchanged();
    }
    let Ok(h) = std::str::from_utf8(source) else {
        return unchanged();
    };
    let (id, css, marker) = match f {
        Filter::Official => (
            "yeguo-game-only-style",
            OFFICIAL_CSS,
            Some(" data-yeguo-game-only=\"1\""),
        ),
        Filter::Qq => (
            "yeguo-qq-game-style",
            QQ_CSS,
            Some(" data-yeguo-qq-game=\"1\""),
        ),
        Filter::C4399 => ("yeguo-4399-viewport", C4399_CSS, None),
        Filter::C2144 { post } => (
            "yeguo-2144-viewport",
            if post { "" } else { C2144_CSS },
            Some(" data-yeguo-2144=\"1\""),
        ),
    };
    if find_ci(h, id).is_some() {
        return unchanged();
    }
    if f == Filter::Official
        && [
            "id=\"home\"",
            "class=\"game picatown-front-test-shell\"",
            "id=\"runtimePlayViewport\"",
            "id=\"panelFlash\"",
            "id=\"panelH5\"",
            "id=\"pkt-login-mask\"",
            "id=\"pkt-agreement-mask\"",
        ]
        .iter()
        .any(|s| find_ci(h, s).is_none())
    {
        return unchanged();
    }
    let root = find_ci(h, "<html");
    let head = find_ci(h, "</head>");
    let mut result = h.to_owned();
    let mut boot = format!("<style id=\"{id}\">{css}</style>");
    if matches!(f, Filter::C2144 { .. }) {
        if root.is_some_and(|r| !root_boundary(h, r)) {
            return unchanged();
        }
        let mut pos = head.or_else(|| find_ci(h, "<body")).unwrap_or_else(|| {
            find_ci(h, "<head")
                .and_then(|p| h[p..].find('>').map(|i| p + i + 1))
                .unwrap_or(0)
        });
        if let Some(r) = root {
            result.insert_str(r + 5, marker.unwrap_or_default());
        }
        if let Some(s) = find_ci(&result, "<head")
            && let Some(i) = result[s..].find('>')
        {
            pos = s + i + 1;
        }
        // Original 2144 fallback reuses an index computed pre-insertion. Represent it as
        // UTF-16, matching C# even when an astral scalar precedes that fallback point.
        else {
            let units = h[..pos].encode_utf16().count();
            let mut count = 0;
            pos = result.len();
            for (i, c) in result.char_indices() {
                if count == units {
                    pos = i;
                    break;
                }
                count += c.len_utf16();
                if count > units {
                    return Rewrite {
                        bytes: Cow::Borrowed(source),
                        applied: true,
                    };
                }
            }
        }
        result.insert_str(pos, &boot);
    } else {
        let (Some(r), Some(p)) = (root, head) else {
            return unchanged();
        };
        if p <= r + 5 || !root_boundary(h, r) {
            return unchanged();
        }
        if f == Filter::C4399 {
            boot.push_str(
                "<script>document.documentElement.setAttribute('data-yeguo-4399','1');</script>",
            );
        }
        result.insert_str(p, &boot);
        if let Some(m) = marker {
            result.insert_str(r + 5, m);
        }
    }
    Rewrite {
        bytes: Cow::Owned(result.into_bytes()),
        applied: true,
    }
}
