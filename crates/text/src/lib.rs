use std::cmp::Ordering;

/// Host culture/Unicode semantics are explicit, shared by catalog and wardrobe.
pub trait TextComparison {
    fn ordinal_eq(&self, a: &str, b: &str) -> bool;
    fn ordinal_contains(&self, a: &str, b: &str) -> bool;
    fn name_order(&self, a: &str, b: &str) -> Ordering;
    fn name_equal(&self, a: &str, b: &str) -> bool {
        self.name_order(a, b).is_eq()
    }
}

/// Decode the UTF encodings recognized by .NET StreamReader: UTF-8, UTF-16,
/// and UTF-32, with one leading BOM removed. Malformed code units become U+FFFD.
/// Pure byte operation, shared by file-format adapters.
pub fn decode_bom(bytes: &[u8]) -> String {
    if let Some(b) = bytes.strip_prefix(&[0xff, 0xfe, 0, 0]) {
        return utf32(b, true);
    }
    if let Some(b) = bytes.strip_prefix(&[0, 0, 0xfe, 0xff]) {
        return utf32(b, false);
    }
    if let Some(b) = bytes.strip_prefix(&[0xff, 0xfe]) {
        return utf16(b, true);
    }
    if let Some(b) = bytes.strip_prefix(&[0xfe, 0xff]) {
        return utf16(b, false);
    }
    String::from_utf8_lossy(bytes.strip_prefix(&[0xef, 0xbb, 0xbf]).unwrap_or(bytes)).into_owned()
}
fn utf16(bytes: &[u8], little: bool) -> String {
    let (valid, rest) = bytes.as_chunks::<2>();
    let units = valid
        .iter()
        .map(|&x| {
            if little {
                u16::from_le_bytes(x)
            } else {
                u16::from_be_bytes(x)
            }
        })
        .collect::<Vec<_>>();
    let mut s = String::from_utf16_lossy(&units);
    if !rest.is_empty() {
        s.push(char::REPLACEMENT_CHARACTER)
    }
    s
}
fn utf32(bytes: &[u8], little: bool) -> String {
    let (valid, rest) = bytes.as_chunks::<4>();
    let mut s: String = valid
        .iter()
        .map(|&x| {
            char::from_u32(if little {
                u32::from_le_bytes(x)
            } else {
                u32::from_be_bytes(x)
            })
            .unwrap_or(char::REPLACEMENT_CHARACTER)
        })
        .collect();
    if !rest.is_empty() {
        s.push(char::REPLACEMENT_CHARACTER)
    }
    s
}
#[cfg(test)]
mod tests {
    use super::*;
    #[test]
    fn boms_and_bad_sequences() {
        assert_eq!(decode_bom(&[0xef, 0xbb, 0xbf, b'a']), "a");
        assert_eq!(decode_bom(&[0xff, 0xfe, 0x2d, 0x4e]), "\u{4e2d}");
        assert_eq!(decode_bom(&[0xfe, 0xff, 0x4e, 0x2d]), "\u{4e2d}");
        assert_eq!(
            decode_bom(&[0, 0, 0xfe, 0xff, 0, 0, 0x4e, 0x2d]),
            "\u{4e2d}"
        );
        assert_eq!(
            decode_bom(&[0xff, 0xfe, 0, 0, 0x2d, 0x4e, 0, 0]),
            "\u{4e2d}"
        );
        assert_eq!(decode_bom(&[0xff, 0xfe, 0x61]), "\u{fffd}");
    }
}
