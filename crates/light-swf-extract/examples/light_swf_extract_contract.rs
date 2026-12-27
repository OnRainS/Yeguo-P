use std::path::Path;
fn main() {
    let a = std::env::args().collect::<Vec<_>>();
    let x =
        yeguo_light_swf_extract::extract(Path::new(&a[1]), Path::new(&a[2]), "fixture").unwrap();
    println!(
        "{}|{}|{}|{}|{}|{}|{}|{}|{}",
        x.prop_rows,
        x.item_rows,
        x.category_rows,
        x.fish_text_candidates,
        x.fish_rows,
        x.vehicle_rows,
        x.furniture_object_candidates,
        x.furniture_rows,
        u8::from(x.success())
    );
}
