use yeguo_raster::*;
#[test]
fn distinct_getpixel_and_png_inverse() {
    let mut img = RgbaImage::from_pixel(1, 1, image::Rgba([127, 127, 127, 22]));
    let raw = encode_png(&img).unwrap();
    let png = encode_skia_png(&img).unwrap();
    assert_eq!(
        decode_raw(&raw, DecodeLimits::RESOURCE)
            .unwrap()
            .get_pixel(0, 0)
            .0,
        [127, 127, 127, 22]
    );
    assert_eq!(
        decode_raw(&png, DecodeLimits::RESOURCE)
            .unwrap()
            .get_pixel(0, 0)
            .0,
        [128, 128, 128, 22]
    );
    normalize_skia_png(&mut img);
    assert_eq!(img.get_pixel(0, 0).0, [128, 128, 128, 22]);
}
#[test]
fn every_premultiplied_channel_recoverable_from_fixed24_getpixel() {
    let mut tested = 0;
    for a in 1..=255u64 {
        for pre in 0..=a {
            let scale = ((255u64 << 24) + a / 2) / a;
            let channel = (pre * scale + (1 << 23)) >> 24;
            assert_eq!((channel * a + 127) / 255, pre);
            tested += 1;
        }
    }
    assert_eq!(tested, 32895);
}
