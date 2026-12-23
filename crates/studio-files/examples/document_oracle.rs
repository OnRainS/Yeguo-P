use serde_json::{Value, json};
use std::{
    io::{self, Read},
    path::Path,
};
use yeguo_studio_files::document_files as files;
use yeguo_studio_format::document::Document;
fn hex(v: &[u8]) -> String {
    use std::fmt::Write;
    let mut s = String::with_capacity(v.len() * 2);
    for b in v {
        write!(s, "{b:02x}").unwrap()
    }
    s
}
fn unhex(s: &str) -> Vec<u8> {
    s.as_bytes()
        .as_chunks::<2>()
        .0
        .iter()
        .map(|b| u8::from_str_radix(std::str::from_utf8(b).unwrap(), 16).unwrap())
        .collect()
}
fn snap(d: &Document) -> Value {
    let layers=d.layers().iter().map(|l|json!({"name":l.name,"visible":l.visible,"editable":l.editable,"frames":l.frames().iter().map(|f|hex(f)).collect::<Vec<_>>()})).collect::<Vec<_>>();
    let cmp = d.composite();
    for y in 0..d.height() {
        for x in 0..d.width() {
            let i = (y * d.width() + x) * 4;
            assert_eq!(d.sample(x as i32, y as i32).unwrap(), cmp[i..i + 4]);
        }
    }
    json!({"width":d.width(),"height":d.height(),"activeLayer":d.active_layer(),"activeFrame":d.active_frame(),"durations":d.frame_durations(),"dirty":d.dirty(),"undo":d.can_undo(),"redo":d.can_redo(),"paint":d.has_any_editable_pixels(),"reference":d.reference_pixels().map(hex),"composite":hex(&cmp),"layers":layers})
}
fn main() {
    let dir = std::env::args_os().nth(1).unwrap();
    let dir = Path::new(&dir);
    let mut input = String::new();
    io::stdin().read_to_string(&mut input).unwrap();
    for line in input.lines() {
        let v: Value = serde_json::from_str(line).unwrap();
        let id = v["id"].as_str().unwrap();
        let mut d = Document::new(5, 4).unwrap();
        for (step, c) in v["commands"].as_array().unwrap().iter().enumerate() {
            let n = |i: usize| c[i].as_i64().unwrap() as i32;
            let s = |i: usize| c[i].as_str().unwrap();
            let result = match s(0) {
                "layer" => json!(d.add_layer(s(1))),
                "duplicate" => json!(d.duplicate_active_layer()),
                "remove_layer" => json!(d.remove_active_layer()),
                "active_layer" => json!(d.set_active_layer(n(1))),
                "visible" => json!(d.toggle_layer_visible(n(1))),
                "editable" => json!(d.toggle_layer_editable(n(1))),
                "rename" => json!(d.rename_active_layer(s(1))),
                "frame" => json!(d.add_frame(c[1].as_bool().unwrap())),
                "remove_frame" => json!(d.remove_active_frame()),
                "active_frame" => json!(d.set_active_frame(n(1))),
                "duration" => {
                    d.set_frame_duration(n(1));
                    Value::Null
                }
                "begin" => {
                    d.begin_edit();
                    Value::Null
                }
                "end" => {
                    d.end_edit();
                    Value::Null
                }
                "undo" => json!(d.undo()),
                "redo" => json!(d.redo()),
                "clean" => {
                    d.mark_clean();
                    Value::Null
                }
                "pixel" => {
                    d.set_pixel(n(1), n(2), [n(3) as u8, n(4) as u8, n(5) as u8, n(6) as u8]);
                    Value::Null
                }
                "erase" => {
                    d.erase_pixel(n(1), n(2));
                    Value::Null
                }
                "fill" => json!(d.flood_fill(
                    n(1),
                    n(2),
                    [n(3) as u8, n(4) as u8, n(5) as u8, n(6) as u8]
                )),
                "blur" => {
                    d.blur_pixel(n(1), n(2));
                    Value::Null
                }
                "swap" => {
                    d.swap_pixels(n(1), n(2), n(3), n(4));
                    Value::Null
                }
                "translate" => json!(d.translate_active_layer(n(1), n(2))),
                "reference" => json!(d.try_set_reference_underlay(unhex(s(1)))),
                "sample" => json!(d.sample(n(1), n(2)).map(|p| hex(&p))),
                "save" => {
                    files::save_sidecar(&dir.join(format!("{id}.ase")), &mut d).unwrap();
                    Value::Null
                }
                "load" | "load_preset" => {
                    let name = if s(0) == "load" { id } else { s(1) };
                    let loaded = files::try_load_sidecar(&dir.join(format!("{name}.ase"))).unwrap();
                    let ok = loaded.is_some();
                    if let Some(x) = loaded {
                        d = x
                    }
                    json!(ok)
                }
                "snapshot" => {
                    d = files::load_snapshot(
                        &dir.join("snapshot"),
                        &["one".into(), "missing".into(), "three".into()],
                        5,
                        4,
                    )
                    .unwrap();
                    Value::Null
                }
                _ => unreachable!(),
            };
            println!(
                "{}",
                json!({"id":id,"step":step,"result":result,"state":snap(&d)})
            );
        }
    }
}
