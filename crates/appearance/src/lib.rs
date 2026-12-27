// Experimental, pure core: no UI, filesystem, or network dependencies.
const A: &str = "猫狗兔熊猪羊牛马驴鸡鸭鹅猴鼠虎龙蛇狼狐鹿蛙鱼虾蟹龟蚁蜂蝶鸦鸽象狮";
const B: &str = "吃喝啃咬吞舔叼嚼追踢摸拍抱扛推骑偷抢捡丢藏挖敲砸煮烤炒炸弹吹扔晃";
const C: &str = "月星云风雨雪雷光糖饼糕桃梨瓜橘枣葱蒜姜椒豆米面粥锅碗盘勺杯壶盆桶鞋袜帽裙伞灯床椅桌门墙砖书笔纸琴鼓铃锣球毯枕船车桥树花草叶石沙泥";
pub type Slots = [i32; 10];
fn alphabets() -> &'static [Vec<char>; 3] {
    static TABLES: std::sync::OnceLock<[Vec<char>; 3]> = std::sync::OnceLock::new();
    TABLES.get_or_init(|| {
        [
            A.chars().collect(),
            B.chars().collect(),
            C.chars().collect(),
        ]
    })
}
#[derive(Debug, PartialEq, Eq)]
pub struct Parsed {
    pub slots: Slots,
    pub variants: Option<Slots>,
}
#[derive(Debug, Clone, PartialEq, Eq)]
pub struct Outfit {
    pub slots: Slots,
    pub sex: i32,
    pub face: i32,
    pub variants: Slots,
}
impl Outfit {
    pub fn valid(&self) -> bool {
        self.slots.iter().all(|&x| x >= 0)
            && matches!(self.sex, 1 | 2)
            && self.face >= 1
            && (self.face <= 22 || self.face >= 100000)
            && self.variants.iter().all(|x| (0..=2).contains(x))
    }
    pub fn plain(&self) -> Option<String> {
        self.valid().then(|| numbers(&self.slots))
    }
    pub fn share(&self, variants: bool) -> Option<String> {
        if !self.valid() {
            return None;
        }
        let mut data = Vec::with_capacity(58);
        data.extend_from_slice(&[0, if variants { 4 } else { 0 }]);
        let mut table = 0u32;
        for (i, &n) in self.slots.iter().enumerate() {
            if n == 0 {
                continue;
            }
            data[i / 8] |= 1 << (i % 8);
            let mut n = n as u32;
            while n >= 128 {
                data.push((n as u8 & 127) | 128);
                n >>= 7;
            }
            data.push(n as u8);
            table |= (self.variants[i] as u32) << (i * 2);
        }
        if variants {
            data.extend_from_slice(&table.to_le_bytes()[..3]);
        }
        data.extend_from_slice(&crc(&data).to_be_bytes());
        let alph = alphabets();
        let mut result = String::with_capacity(9 + data.len().div_ceil(2) * 9);
        result.push_str("椰果：");
        for (i, pair) in data.chunks(2).enumerate() {
            let hi = pair[0] ^ mask(i * 2);
            let lo = pair.get(1).map_or(0, |v| v ^ mask(i * 2 + 1));
            let w = u16::from_be_bytes([hi, lo]) as usize;
            result.push(alph[0][w >> 11]);
            result.push(alph[1][(w >> 6) & 31]);
            result.push(alph[2][w & 63]);
        }
        Some(result)
    }
    pub fn named(&self, name: &str) -> Option<String> {
        Some(format!(
            "穿搭：{}\n{}",
            name.trim().replace(['\r', '\n'], " "),
            self.share(true)?
        ))
    }
}
fn mask(i: usize) -> u8 {
    0xA7 ^ ((i * 73 + 29) & 255) as u8
}
fn crc(data: &[u8]) -> u16 {
    let mut x = 0xffffu16;
    for &b in data {
        x ^= (b as u16) << 8;
        for _ in 0..8 {
            x = if x & 0x8000 != 0 {
                (x << 1) ^ 0x1021
            } else {
                x << 1
            };
        }
    }
    x
}
fn decode_share(body: &str) -> Option<Parsed> {
    let chars: Vec<_> = body.chars().take(88).collect();
    if !(6..=87).contains(&chars.len()) || !chars.len().is_multiple_of(3) {
        return None;
    }
    let alph = alphabets();
    let mut bytes = Vec::with_capacity(chars.len() / 3 * 2);
    for p in chars.as_chunks::<3>().0 {
        let word = (alph[0].iter().position(|c| *c == p[0])? << 11)
            | (alph[1].iter().position(|c| *c == p[1])? << 6)
            | alph[2].iter().position(|c| *c == p[2])?;
        bytes.extend_from_slice(&(word as u16).to_be_bytes());
    }
    for (i, byte) in bytes.iter_mut().enumerate() {
        *byte ^= mask(i);
    }
    let flags = u16::from_le_bytes([bytes[0], bytes[1]]);
    if flags & !2047 != 0 {
        return None;
    }
    let mut slots = [0; 10];
    let mut index = 2;
    for (slot, value) in slots.iter_mut().enumerate() {
        if flags & (1 << slot) == 0 {
            continue;
        }
        for shift in (0..=28).step_by(7) {
            if index >= bytes.len() - 2 {
                return None;
            }
            let b = bytes[index];
            index += 1;
            if shift == 28 && b > 7 {
                return None;
            }
            *value |= ((b & 127) as i32) << shift;
            if b < 128 {
                if *value == 0 || (shift != 0 && b == 0) {
                    return None;
                }
                break;
            }
        }
    }
    let variants = if flags & 1024 != 0 {
        if index + 3 > bytes.len() - 2 {
            return None;
        }
        let table = u32::from_le_bytes([bytes[index], bytes[index + 1], bytes[index + 2], 0]);
        index += 3;
        if table >> 20 != 0 {
            return None;
        }
        let vs = std::array::from_fn(|i| ((table >> (2 * i)) & 3) as i32);
        if slots
            .iter()
            .zip(vs)
            .any(|(&slot, v)| v == 3 || (slot == 0 && v != 0))
        {
            return None;
        }
        Some(vs)
    } else {
        None
    };
    let length = index + 2;
    if length > bytes.len()
        || length.div_ceil(2) * 3 != chars.len()
        || (length < bytes.len() && bytes[length] != mask(length))
        || crc(&bytes[..index]) != u16::from_be_bytes([bytes[index], bytes[index + 1]])
    {
        return None;
    }
    Some(Parsed { slots, variants })
}

// .NET integer styles: leading/trailing ASCII numeric whitespace, optional sign, terminal NUL.
fn numeric(s: &str) -> &str {
    s.trim_end_matches('\0')
        .trim_matches(|c: char| matches!(c, ' ' | '\t' | '\n' | '\r' | '\u{b}' | '\u{c}'))
}
pub fn extract_named(text: &str) -> Option<(&str, &str)> {
    let s = text.trim();
    let s = s
        .strip_prefix("穿搭：")
        .or_else(|| s.strip_prefix("穿搭:"))?;
    let (name, code) = s.split_once('\n')?;
    let name = name.trim();
    if name.is_empty() || name.encode_utf16().count() > 60 || name.contains(['\r', '\n']) {
        return None;
    }
    Some((name, code.trim()))
}
pub fn parse(text: &str) -> Option<Parsed> {
    parse_for(text, Dialect::Desktop)
}
pub fn parse_for(text: &str, dialect: Dialect) -> Option<Parsed> {
    let mut s = text.trim();
    if let Some((_, code)) = extract_named(s) {
        s = code;
    }
    if let Some(body) = s.strip_prefix("椰果：").or_else(|| s.strip_prefix("椰果:")) {
        return decode_share(body);
    }
    if dialect == Dialect::Desktop && s.get(..6).is_some_and(|x| x.eq_ignore_ascii_case("Dress ")) {
        let (actor, rest) = s[6..].split_once(' ')?;
        if numeric(actor).parse::<i64>().ok()? <= 0 {
            return None;
        }
        s = rest;
    }
    let s = s.replace("\\b", ",").replace('\u{8}', ",");
    let mut slots = [0; 10];
    let mut iter = s
        .split([',', ' ', '\r', '\n', '\t'])
        .filter(|x| !x.is_empty());
    for v in &mut slots {
        *v = numeric(iter.next()?).parse().ok()?;
        if *v < 0 {
            return None;
        }
    }
    if iter.next().is_some() {
        return None;
    }
    Some(Parsed {
        slots,
        variants: None,
    })
}
pub fn numbers(x: &Slots) -> String {
    x.iter().map(i32::to_string).collect::<Vec<_>>().join(",")
}
#[derive(Clone, Copy, PartialEq, Eq)]
pub enum Dialect {
    Desktop,
    Light,
}
impl Default for Outfit {
    fn default() -> Self {
        Self {
            slots: [0; 10],
            sex: 2,
            face: 1,
            variants: [0; 10],
        }
    }
}
pub mod history;

pub mod dress;
