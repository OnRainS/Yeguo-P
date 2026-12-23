use super::*;
fn zip(entries: &[(&str, &str)]) -> Vec<u8> {
    let mut z = ZipWriter::new(Cursor::new(Vec::new()));
    for (n, b) in entries {
        z.start_file(*n, SimpleFileOptions::default()).unwrap();
        z.write_all(b.as_bytes()).unwrap()
    }
    z.finish().unwrap().into_inner()
}
#[test]
fn unsafe_or_duplicate_zip_is_rejected() {
    let b = zip(&[("../outside.txt", "x"), ("data.json", "{}")]);
    assert!(read_package(Cursor::new(b)).is_err());
    let mut z = ZipWriter::new(Cursor::new(Vec::new()));
    z.start_file("data.json", SimpleFileOptions::default())
        .unwrap();
    z.write_all(b"{}").unwrap();
    assert!(
        z.start_file("data.json", SimpleFileOptions::default())
            .is_err()
    );
}
#[test]
fn graph_rejects_missing_library_and_missing_symbol() {
    let b = zip(&[
        (
            "data.json",
            r#"{"root":0,"symbols":[{"type":5},{"className":"m_hair001","type":0,"path":"symbols/x.png"}]}"#,
        ),
        ("symbols/x.png", "x"),
    ]);
    assert!(read_package(Cursor::new(&b)).is_err());
    assert!(validate_official_layout(Cursor::new(&b)).is_err());
    let b = zip(&[
        (
            "data.json",
            r#"{"root":0,"uuid":"q","symbols":[{"type":5},{"className":"m_hair001","type":0,"path":"symbols/x.png"}]}"#,
        ),
        (
            "library.json",
            r#"{"libraryArgs":["data.json","q"],"libraryType":"swf.exporters.animate.AnimateLibrary","assets":[{"path":"symbols/x.png"}]}"#,
        ),
    ]);
    assert!(read_package(Cursor::new(&b)).is_err());
    assert!(validate_official_layout(Cursor::new(&b)).is_err());
}
#[test]
fn image_bounds_before_decode_and_crop() {
    assert!(decode_image(b"broken").is_err());
    let a = RgbaImage::new(160, 60);
    assert!(!is_supported_image(&encode_png(&a).unwrap(), "wing"));
    assert!(is_supported_image(&encode_png(&a).unwrap(), "HAIR"));
    assert!(extract_animation_frame(&encode_png(&a).unwrap(), "hair").is_err());
}
