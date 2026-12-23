fn old_decode(bytes: &[u8]) -> String {
    if let Some(b) = bytes.strip_prefix(&[0xff, 0xfe, 0, 0]) {
        return b
            .chunks(4)
            .map(|x| {
                <[u8; 4]>::try_from(x)
                    .ok()
                    .and_then(|a| char::from_u32(u32::from_le_bytes(a)))
                    .unwrap_or(char::REPLACEMENT_CHARACTER)
            })
            .collect();
    }
    if let Some(b) = bytes.strip_prefix(&[0, 0, 0xfe, 0xff]) {
        return b
            .chunks(4)
            .map(|x| {
                <[u8; 4]>::try_from(x)
                    .ok()
                    .and_then(|a| char::from_u32(u32::from_be_bytes(a)))
                    .unwrap_or(char::REPLACEMENT_CHARACTER)
            })
            .collect();
    }
    for (bom, little) in [([0xff, 0xfe], true), ([0xfe, 0xff], false)] {
        if let Some(b) = bytes.strip_prefix(&bom) {
            let units = b.chunks(2).map(|x| {
                <[u8; 2]>::try_from(x)
                    .ok()
                    .map(|a| {
                        if little {
                            u16::from_le_bytes(a)
                        } else {
                            u16::from_be_bytes(a)
                        }
                    })
                    .unwrap_or(0xfffd)
            });
            return char::decode_utf16(units)
                .map(|c| c.unwrap_or(char::REPLACEMENT_CHARACTER))
                .collect();
        }
    }
    String::from_utf8_lossy(bytes.strip_prefix(&[0xef, 0xbb, 0xbf]).unwrap_or(bytes)).into_owned()
}

#[test]
fn compare_frozen_decoder_all_two_bytes_and_random() {
    let boms: &[&[u8]] = &[
        &[],
        &[0xef, 0xbb, 0xbf],
        &[0xff, 0xfe],
        &[0xfe, 0xff],
        &[0xff, 0xfe, 0, 0],
        &[0, 0, 0xfe, 0xff],
    ];
    let mut count = 0;
    for prefix in boms {
        for u in 0..=u16::MAX {
            let mut b = prefix.to_vec();
            b.extend_from_slice(&u.to_le_bytes());
            assert_eq!(old_decode(&b), yeguo_text::decode_bom(&b));
            count += 1;
        }
        let mut seed = 0x1234_5678_1234_5678u64;
        for n in 0..10000 {
            let mut b = prefix.to_vec();
            for _ in 0..(n % 31) {
                seed ^= seed << 13;
                seed ^= seed >> 7;
                seed ^= seed << 17;
                b.push(seed as u8);
            }
            assert_eq!(old_decode(&b), yeguo_text::decode_bom(&b));
            count += 1;
        }
    }
    assert_eq!(count, 453216);
}
