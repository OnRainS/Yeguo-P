use std::io::{self, BufRead};
use yeguo_light_viewport::*;
fn hex(bytes: &[u8]) -> String {
    bytes.iter().map(|b| format!("{b:02x}")).collect()
}
fn unhex(s: &str) -> Vec<u8> {
    s.as_bytes()
        .as_chunks::<2>()
        .0
        .iter()
        .map(|b| u8::from_str_radix(std::str::from_utf8(b).unwrap(), 16).unwrap())
        .collect()
}
fn decode(s: &str) -> String {
    String::from_utf8(unhex(s)).unwrap()
}
fn bit(v: bool) -> &'static str {
    if v { "1" } else { "0" }
}
fn main() {
    for line in io::stdin().lock().lines() {
        let line = line.unwrap();
        let a = line.split('|').collect::<Vec<_>>();
        if a[0] == "U" {
            let scheme = decode(a[1]);
            let host = decode(a[2]);
            let path = decode(a[3]);
            let u = UriParts {
                scheme: &scheme,
                host: &host,
                absolute_path: &path,
                default_port: a[4] == "1",
                has_user_info: a[5] == "1",
            };
            println!(
                "{}",
                [
                    official(u),
                    qq(u),
                    c4399(u),
                    c4399_presentation(u),
                    c2144(u),
                    partner(u),
                    partner_qq(u)
                ]
                .map(bit)
                .join("|")
            );
        } else if a[0] == "F" {
            let scheme = decode(a[1]);
            let host = decode(a[2]);
            let path = decode(a[3]);
            let raw = decode(a[6]);
            let method = decode(a[7]);
            let mime = decode(a[9]);
            let uri = UriParts {
                scheme: &scheme,
                host: &host,
                absolute_path: &path,
                default_port: a[4] == "1",
                has_user_info: a[5] == "1",
            };
            let f = select_filter(ResponseMeta {
                uri,
                original_url: &raw,
                method: &method,
                status: a[8].parse().unwrap(),
                mime: &mime,
                content_length: decode(a[10]).trim().parse().ok(),
                show_full: a[11] == "1",
            });
            println!(
                "{}",
                match f {
                    Some(Filter::Official) => "official",
                    Some(Filter::Qq) => "qq",
                    Some(Filter::C4399) => "4399",
                    Some(Filter::C2144 { post: true }) => "2144-post",
                    Some(Filter::C2144 { post: false }) => "2144",
                    None => "-",
                }
            );
        } else if a[0] == "J" {
            let s = match a[1] {
                "4399" => C4399_SCRIPT.to_owned(),
                "full" => official_script(true),
                "crop" => official_script(false),
                _ => official_dom_ready_script(a[1] == "dom-full"),
            };
            println!("{}", hex(s.as_bytes()));
        } else {
            let src = unhex(a[2]);
            let f = match a[1] {
                "official" => Filter::Official,
                "qq" => Filter::Qq,
                "4399" => Filter::C4399,
                "2144-post" => Filter::C2144 { post: true },
                _ => Filter::C2144 { post: false },
            };
            let r = rewrite(&src, f);
            println!("{}|{}", bit(r.applied), hex(&r.bytes));
        }
    }
}
