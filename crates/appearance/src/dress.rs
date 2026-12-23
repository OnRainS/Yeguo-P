use crate::{Dialect, Outfit, Slots, numbers, parse_for};
const SHARE: &str = "\u{6930}\u{679c}\u{ff1a}";
const SHARE_ASCII: &str = "\u{6930}\u{679c}:";
const HISTORIC_TYPO: &str = "\u{599e}\u{7248}\u{7049}:";
pub fn parse(text: &str) -> Option<Slots> {
    let line = text.trim().trim_matches('\u{feff}');
    if line.starts_with(SHARE) || line.starts_with(HISTORIC_TYPO) {
        return parse_for(line, Dialect::Light).map(|v| v.slots);
    }
    let normalized = line.replace("\\b", ",");
    let mut it = normalized
        .split([',', ' ', '\t', '\r', '\n', '\u{8}'])
        .filter(|p| !p.is_empty());
    let mut slots = [0; 10];
    for slot in &mut slots {
        let p = it.next()?.trim_end_matches('\0');
        if p.is_empty() || !p.bytes().all(|b| b.is_ascii_digit()) {
            return None;
        }
        *slot = p.parse().ok()?;
    }
    it.next().is_none().then_some(slots)
}
pub fn serialize(slots: &[i32]) -> Option<String> {
    let slots: &Slots = slots.try_into().ok()?;
    slots.iter().all(|&x| x >= 0).then(|| numbers(slots))
}
pub fn validate_share(text: &str) -> Option<&str> {
    let t = text.trim();
    ((t.starts_with(SHARE) || t.starts_with(SHARE_ASCII)) && parse_for(t, Dialect::Light).is_some())
        .then_some(t)
}
pub fn load_share(content: &str) -> Option<String> {
    let content = content.trim();
    let slots = parse(content)?;
    if content.starts_with(SHARE) || content.starts_with(SHARE_ASCII) {
        return Some(content.into());
    }
    Outfit {
        slots,
        ..Default::default()
    }
    .share(false)
}
