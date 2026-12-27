use std::{
    cmp::Ordering,
    collections::HashSet,
    io::{self, BufRead},
};
use yeguo_appearance::{self as ap, Dialect, Outfit, Parsed, Slots, history::History};
use yeguo_catalog as cat;
use yeguo_studio_core::{motion as mo, timeline as tl};
fn unhex(s: &str) -> String {
    String::from_utf8(
        (0..s.len())
            .step_by(2)
            .map(|i| u8::from_str_radix(&s[i..i + 2], 16).unwrap())
            .collect(),
    )
    .unwrap()
}
fn hex(s: &str) -> String {
    s.bytes().map(|b| format!("{b:02x}")).collect()
}
fn ints(s: &str) -> Vec<i32> {
    if s.is_empty() || s == "-" {
        Vec::new()
    } else {
        s.split(',').map(|x| x.parse().unwrap()).collect()
    }
}
fn arr(s: &str) -> Slots {
    ints(s).try_into().unwrap()
}
fn n(s: &str) -> i32 {
    s.parse().unwrap()
}
fn b(s: &str) -> bool {
    s == "1"
}
fn bits(x: bool) -> u8 {
    u8::from(x)
}
fn pair(s: &str) -> Option<(i32, i32)> {
    let x = ints(s);
    (x.len() == 2).then(|| (x[0], x[1]))
}
fn canonical(p: Option<Parsed>) -> String {
    match p {
        None => "ERR".into(),
        Some(v) => format!(
            "{}|{}",
            ap::numbers(&v.slots),
            v.variants.map_or("-".into(), |v| ap::numbers(&v))
        ),
    }
}
fn steps(s: &str) -> Vec<mo::Step> {
    if s == "-" || s.is_empty() {
        vec![]
    } else {
        s.split(';')
            .map(|x| {
                let a = ints(x);
                mo::Step {
                    frame: a[0],
                    duration: a[1],
                }
            })
            .collect()
    }
}
fn history(s: &str) -> String {
    let mut h = History::default();
    let mut out = vec![];
    for cmd in s.split(';') {
        let p: Vec<_> = cmd.split(',').collect();
        let action = match p[0] {
            "A" => {
                let mut v = h.current().clone();
                v.slots[0] = n(p[1]);
                v.sex = n(p[2]);
                v.face = n(p[3]);
                h.apply(v)
                    .map(|b| bits(b).to_string())
                    .unwrap_or("ERR".into())
            }
            "U" => bits(h.undo()).to_string(),
            "R" => bits(h.redo()).to_string(),
            _ => unreachable!(),
        };
        let v = h.current();
        out.push(format!(
            "{},{},{},{},{},{}",
            action,
            v.slots[0],
            v.sex,
            v.face,
            bits(h.can_undo()),
            bits(h.can_redo())
        ));
    }
    out.join(";")
}
struct Item(i32, i32, &'static str, &'static str);
impl cat::Entry for Item {
    fn id(&self) -> i32 {
        self.0
    }
    fn sex(&self) -> i32 {
        self.1
    }
    fn name(&self) -> &str {
        self.2
    }
    fn part(&self) -> &str {
        self.3
    }
}
struct TestCollation;
impl cat::TextComparison for TestCollation {
    fn ordinal_eq(&self, a: &str, b: &str) -> bool {
        a.eq_ignore_ascii_case(b)
    }
    fn ordinal_contains(&self, a: &str, b: &str) -> bool {
        a.to_ascii_lowercase().contains(&b.to_ascii_lowercase())
    }
    fn name_order(&self, a: &str, b: &str) -> Ordering {
        a.to_ascii_lowercase().cmp(&b.to_ascii_lowercase())
    }
}
fn catalog(p: &[&str]) -> String {
    // ASCII test collation only. Production culture adapter remains an open obligation.
    let entries = [
        Item(10, 1, "beta", "hair"),
        Item(1, 2, "Alpha", "clot"),
        Item(2, 2, "alpha", "hair"),
        Item(5, 0, "Gamma", "hair"),
        Item(22, 0, "delta", "coat"),
        Item(11, 2, "Blue", "clot"),
    ];
    let fav: HashSet<_> = ints(p[1]).into_iter().collect();
    let sex = [
        cat::SexFilter::All,
        cat::SexFilter::Female,
        cat::SexFilter::Male,
        cat::SexFilter::Universal,
    ][n(p[5]) as usize];
    let order = [
        cat::SortOrder::IdAscending,
        cat::SortOrder::IdDescending,
        cat::SortOrder::NameAscending,
        cat::SortOrder::NameDescending,
    ][n(p[6]) as usize];
    let part = unhex(p[3]);
    let search = unhex(p[4]);
    let filt = cat::Filter {
        favorite_ids: &fav,
        favorites_only: b(p[2]),
        part: Some(&part),
        search: Some(&search),
        sex,
        order,
    };
    cat::apply(&entries, &filt, &TestCollation)
        .iter()
        .map(|i| i.0.to_string())
        .collect::<Vec<_>>()
        .join(",")
}
fn handle(line: &str) -> String {
    let p: Vec<_> = line.split('|').collect();
    match p[0] {
        "P" => canonical(ap::parse(&unhex(p[1]))),
        "L" => canonical(ap::parse_for(&unhex(p[1]), Dialect::Light)),
        "S" => {
            let o = Outfit {
                slots: arr(p[3]),
                variants: arr(p[4]),
                sex: n(p[1]),
                face: n(p[2]),
            };
            if !o.valid() {
                return "ERR".into();
            }
            let v2 = o.share(false).unwrap();
            let v3 = o.share(true).unwrap();
            let named = o.named(&unhex(p[5])).unwrap();
            format!(
                "{}|{}|{}|{}|{}|{}",
                o.plain().unwrap(),
                hex(&v2),
                hex(&v3),
                hex(&named),
                canonical(ap::parse(&v2)),
                canonical(ap::parse(&v3))
            )
        }
        "H" => history(p[1]),
        "T" => {
            let d = tl::resolve_frame_release(tl::FrameInput {
                source: n(p[1]),
                target: n(p[2]),
                anchor: n(p[3]),
                shift: b(p[4]),
                dragging: b(p[5]),
                copy: b(p[6]),
                range_type: n(p[7]),
                selected: pair(p[8]),
                before: b(p[9]),
            });
            format!(
                "{},{},{},{},{},{},{}",
                d.action as u8,
                d.first,
                d.last,
                d.anchor,
                d.target,
                bits(d.copy),
                bits(d.before)
            )
        }
        "V" => tl::visible_tag_range(n(p[1]), n(p[2]), n(p[3]), n(p[4]))
            .map_or("-".into(), |(x, y)| format!("{x},{y}")),
        "M" => {
            let (x, y) = tl::move_tag_range(n(p[1]), n(p[2]), n(p[3]), n(p[4]), n(p[5]));
            format!("{x},{y}")
        }
        "D" => tl::tag_frame_delta(p[1].parse().unwrap(), p[2].parse().unwrap()).to_string(),
        "C" => {
            let q = ints(p[4]);
            bits(tl::is_cel_in_range(
                n(p[1]),
                n(p[2]),
                n(p[3]),
                (q.len() == 4).then(|| (q[0], q[1], q[2], q[3])),
            ))
            .to_string()
        }
        "F" => mo::select_frame(&steps(p[2]), p[1].parse().unwrap()).to_string(),
        "Q" => mo::preview_steps(Some(p[1]), &ints(p[2]), &steps(p[3]), b(p[4]))
            .iter()
            .map(|s| format!("{},{}", s.frame, s.duration))
            .collect::<Vec<_>>()
            .join(";"),
        "N" => mo::frame_file_name(n(p[1])),
        "K" => catalog(&p),
        _ => panic!("unknown contract row"),
    }
}
fn main() {
    for line in io::stdin().lock().lines() {
        println!("{}", handle(&line.unwrap()));
    }
}
