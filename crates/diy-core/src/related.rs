use super::{PARTS, part_slot};
use std::{
    cmp::Ordering,
    collections::{HashMap, HashSet},
};
#[derive(Clone, Debug, PartialEq, Eq, Default)]
pub struct RelatedOutfit {
    pub name: String,
    pub set_type: i32,
    pub slots: Vec<i32>,
    pub serials: Vec<i32>,
    pub sexes: Vec<i32>,
    pub ids: Vec<i32>,
}
#[derive(Clone, Debug, PartialEq, Eq, Default)]
pub struct OutfitSlots {
    pub slots: [i32; 10],
    pub sexes: [i32; 10],
}
impl RelatedOutfit {
    pub fn valid(&self) -> bool {
        !self.name.trim().is_empty()
            && self.slots.len() > 1
            && self.slots.len() == self.serials.len()
            && self.slots.len() == self.sexes.len()
            && self.slots.iter().all(|s| (0..10).contains(s))
            && self.slots.iter().collect::<HashSet<_>>().len() == self.slots.len()
            && self.serials.iter().all(|s| *s >= 0)
            && self.sexes.iter().all(|s| (0..=2).contains(s))
    }
    pub fn apply_to(&self, current: &OutfitSlots) -> Option<(OutfitSlots, usize)> {
        if !self.valid() {
            return None;
        }
        let mut next = current.clone();
        for i in 0..self.slots.len() {
            let slot = self.slots[i] as usize;
            next.slots[slot] = self.serials[i];
            next.sexes[slot] = self.sexes[i];
        }
        let full = self.slots.contains(&0) && next.slots[0] > 0;
        let split = self.slots.iter().any(|s| matches!(s, 2..=4));
        let mut removed = 0;
        if full || (!split && next.slots[0] > 0) {
            for slot in [2, 3, 4] {
                removed += usize::from(next.slots[slot] > 0);
                next.slots[slot] = 0;
                next.sexes[slot] = 0;
            }
        } else if split {
            removed += usize::from(next.slots[0] > 0);
            next.slots[0] = 0;
            next.sexes[0] = 0;
        }
        Some((next, removed))
    }
    pub fn matches(&self, state: &OutfitSlots) -> usize {
        if !self.valid() {
            return 0;
        }
        self.slots
            .iter()
            .enumerate()
            .filter(|(i, slot)| {
                let slot = **slot as usize;
                state.slots[slot] == self.serials[*i]
                    && (state.sexes[slot] == self.sexes[*i] || state.sexes[slot] == 0)
            })
            .count()
    }
}
#[derive(Clone, Debug, PartialEq, Eq)]
pub struct Costume {
    pub id: i32,
    pub serial: i32,
    pub sex: i32,
    pub part: String,
    pub name: String,
    pub path: String,
}
const LABELS: [&str; 10] = [
    "套装",
    "发型",
    "上衣",
    "下装",
    "外套",
    "帽饰",
    "胡子",
    "眼部装饰",
    "面饰",
    "翅膀",
];
const SUFFIXES: &str = "男发型 女发型 男头发 女头发 男发饰 女发饰 男头饰 女头饰 男眼瞳 女眼瞳 男眼镜 女眼镜 男帽子 女帽子 男下装 女下装 男上衣 女上衣 男裤子 女裤子 男短裤 女短裤 男外套 女外套 男套装 女套装 男翅膀 女翅膀 男羽翼 女羽翼 男胡子 女胡子 男胡须 女胡须 男面具 女面具 男面罩 女面罩 男衣服 女衣服 男装 女装 男发 女发 男帽 女帽 男套 女套 男款 女款 男瞳 女瞳 男眸 女眸 发型 头发 发饰 头饰 眼瞳 睡眼 眼镜 眼睛 眼罩 异瞳 上衣 下装 裤子 短裤 长裤 裙子 外套 披风 斗篷 胡子 胡须 帽子 头花 帽 翅膀 羽翼 之翼 翅 翼 面罩 面具 口罩 鼻子 蝴蝶结 发圈 头巾 衣服 瞳 眸";
const GENDER_SUFFIXES: &str = "装 发型 头发 发饰 头饰 眼瞳 眼镜 帽子 帽 下装 上衣 裤子 短裤 外套 套装 套 款 发 翅膀 羽翼 胡子 胡须 面具 面罩 衣服 瞳 眸";
fn paren_tail(s: &str, c: char) -> Option<&str> {
    for open in ['(', '（'] {
        for close in [')', '）'] {
            let tail = format!("{open}{c}{close}");
            if let Some(rest) = s.strip_suffix(&tail) {
                return Some(rest);
            }
        }
    }
    None
}
fn gender(c: &Costume) -> i32 {
    if c.sex != 0 {
        return c.sex;
    }
    let name = c.name.trim();
    for (g, idx) in [('男', 1), ('女', 2)] {
        if paren_tail(name, g).is_some()
            || GENDER_SUFFIXES
                .split(' ')
                .any(|suffix| name.ends_with(&format!("{g}{suffix}")))
        {
            return idx;
        }
    }
    0
}
fn stem(name: &str) -> String {
    let n = name.trim();
    let mut s = paren_tail(n, '男')
        .or_else(|| paren_tail(n, '女'))
        .unwrap_or(n);
    for _ in 0..3 {
        let Some(suffix) = SUFFIXES
            .split(' ')
            .find(|x| s.len() > x.len() && s.ends_with(x))
        else {
            break;
        };
        s = s[..s.len() - suffix.len()].trim();
    }
    s.to_owned()
}
fn compatible(gender: i32, other: i32) -> bool {
    other == 0 || gender == other
}
struct Row<'a> {
    costume: &'a Costume,
    stem: String,
    gender: i32,
}
type Lookup<'a> = HashMap<(&'a str, &'a str), Vec<&'a Row<'a>>>;
fn closest<'a>(
    lookup: &Lookup<'a>,
    stem: &str,
    part: &str,
    gender: i32,
    id: i32,
    maxgap: i64,
) -> Option<&'a Costume> {
    let mut candidates = lookup
        .get(&(stem, part))?
        .iter()
        .filter(|r| compatible(gender, r.gender))
        .map(|r| (r.costume, (i64::from(r.costume.id) - i64::from(id)).abs()))
        .filter(|(_, gap)| *gap <= maxgap)
        .collect::<Vec<_>>();
    candidates.sort_by_key(|(_, gap)| *gap);
    match candidates.as_slice() {
        [] => None,
        [first, second, ..] if first.1 == second.1 => None,
        [first, ..] => Some(first.0),
    }
}
fn add(
    lookup: &Lookup<'_>,
    pair: (&Costume, &Costume),
    descriptor: (&str, i32, bool),
    available: &mut impl FnMut(&Costume) -> bool,
    seen: &mut HashSet<i32>,
    result: &mut Vec<RelatedOutfit>,
) {
    let (anchor, hair) = pair;
    let (stem, gender, full_set) = descriptor;
    if !available(anchor) || !available(hair) || !seen.insert(anchor.id) {
        return;
    }
    let mut members = vec![anchor, hair];
    for part in PARTS {
        if part == "cset"
            || part == anchor.part
            || part == "hair"
            || (full_set && matches!(part, "clot" | "pant" | "coat"))
        {
            continue;
        }
        if let Some(item) = closest(lookup, stem, part, gender, anchor.id, 10)
            && available(item)
        {
            members.push(item)
        }
    }
    members.sort_by_key(|c| part_slot(&c.part).unwrap());
    let slots = members
        .iter()
        .map(|c| part_slot(&c.part).unwrap() as i32)
        .collect::<Vec<_>>();
    let name = if full_set {
        anchor.name.clone()
    } else {
        format!(
            "{stem}{}",
            match gender {
                1 => "男装",
                2 => "女装",
                _ => "",
            }
        )
    };
    let name = format!(
        "{name}（{}）",
        slots
            .iter()
            .map(|s| LABELS[*s as usize])
            .collect::<Vec<_>>()
            .join(" + ")
    );
    result.push(RelatedOutfit {
        name,
        set_type: anchor.id,
        slots,
        serials: members.iter().map(|c| c.serial).collect(),
        sexes: members.iter().map(|c| c.sex).collect(),
        ids: members.iter().map(|c| c.id).collect(),
    });
}
pub fn build(
    source: &[Costume],
    mut available: impl FnMut(&Costume) -> bool,
) -> Vec<RelatedOutfit> {
    let mut first: HashMap<(&str, i32, i32), usize> = HashMap::new();
    let mut dedup: Vec<&Costume> = vec![];
    for c in source {
        if c.id <= 0
            || c.serial <= 0
            || !(0..=2).contains(&c.sex)
            || part_slot(&c.part).is_none()
            || c.name.trim().is_empty()
            || c.name.contains("道具")
            || c.name.contains("作废")
            || paren_tail(c.name.strip_suffix('\n').unwrap_or(&c.name), '租').is_some()
        {
            continue;
        }
        let key = (c.part.as_str(), c.serial, c.sex);
        if let Some(&i) = first.get(&key) {
            if c.id < dedup[i].id {
                dedup[i] = c;
            }
        } else {
            first.insert(key, dedup.len());
            dedup.push(c);
        }
    }
    let rows = dedup
        .into_iter()
        .filter_map(|costume| {
            let stem = stem(&costume.name);
            (stem.encode_utf16().count() >= 2).then(|| Row {
                costume,
                stem,
                gender: gender(costume),
            })
        })
        .collect::<Vec<_>>();
    let mut lookup = Lookup::new();
    for row in &rows {
        lookup
            .entry((row.stem.as_str(), row.costume.part.as_str()))
            .or_default()
            .push(row);
    }
    let mut result = vec![];
    let mut seen = HashSet::new();
    for e in rows.iter().filter(|x| x.costume.part == "cset") {
        if let Some(hair) = closest(&lookup, &e.stem, "hair", e.gender, e.costume.id, 10) {
            add(
                &lookup,
                (e.costume, hair),
                (&e.stem, e.gender, true),
                &mut available,
                &mut seen,
                &mut result,
            )
        }
    }
    let mut groups: Vec<Vec<&Row<'_>>> = vec![];
    let mut index: HashMap<(&str, i32), usize> = HashMap::new();
    for r in rows
        .iter()
        .filter(|x| matches!(x.costume.part.as_str(), "clot" | "pant" | "coat"))
    {
        let key = (r.stem.as_str(), r.gender);
        if let Some(&i) = index.get(&key) {
            groups[i].push(r)
        } else {
            index.insert(key, groups.len());
            groups.push(vec![r]);
        }
    }
    for group in groups {
        let stem = &group[0].stem;
        let g = group[0].gender;
        if lookup
            .get(&(stem.as_str(), "cset"))
            .is_some_and(|v| v.iter().any(|r| compatible(g, r.gender)))
        {
            continue;
        }
        let primary = group
            .iter()
            .min_by_key(|r| part_slot(&r.costume.part).unwrap())
            .unwrap()
            .costume
            .part
            .as_str();
        let mut pairs = group
            .iter()
            .filter(|r| r.costume.part == primary)
            .filter_map(|r| {
                closest(&lookup, stem, "hair", g, r.costume.id, 250).map(|h| {
                    (
                        r.costume,
                        h,
                        (i64::from(r.costume.id) - i64::from(h.id)).abs(),
                    )
                })
            })
            .collect::<Vec<_>>();
        pairs.sort_by_key(|p| p.2);
        match pairs.as_slice() {
            [] => {}
            [a, b, ..] if a.2 == b.2 => {}
            [(anchor, hair, _), ..] => add(
                &lookup,
                (anchor, hair),
                (stem, g, false),
                &mut available,
                &mut seen,
                &mut result,
            ),
        }
    }
    result.sort_by_key(|x| x.set_type);
    result
}
pub fn recommend<'a>(
    source: &'a [RelatedOutfit],
    state: &OutfitSlots,
    show_all: bool,
    mut compare: impl FnMut(&str, &str) -> Ordering,
) -> Vec<&'a RelatedOutfit> {
    let mut rows = source
        .iter()
        .map(|item| (item, item.matches(state)))
        .filter(|(_, matches)| show_all || *matches > 0)
        .collect::<Vec<_>>();
    rows.sort_by(|(a, am), (b, bm)| bm.cmp(am).then_with(|| compare(&a.name, &b.name)));
    rows.into_iter().map(|(item, _)| item).collect()
}
