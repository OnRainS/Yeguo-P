#[test]
fn dotnet_read_all_text_edge_cases() {
    let data = include_str!("fixtures/dotnet_expected.tsv");
    let mut count = 0;
    for row in data.lines() {
        let (input, expected) = row.split_once('\t').unwrap();
        let bytes = input
            .as_bytes()
            .as_chunks::<2>()
            .0
            .iter()
            .map(|x| u8::from_str_radix(std::str::from_utf8(x).unwrap(), 16).unwrap())
            .collect::<Vec<_>>();
        let actual = yeguo_text::decode_bom(&bytes)
            .as_bytes()
            .iter()
            .map(|b| format!("{b:02X}"))
            .collect::<String>();
        assert_eq!(actual, expected, "input={input}");
        count += 1;
    }
    assert_eq!(count, 114);
}
