use serde_json::{Value, json};
use std::io::{self, Read};
use yeguo_studio_color::*;
fn main() {
    let mut s = String::new();
    io::stdin().read_to_string(&mut s).unwrap();
    for l in s.lines() {
        let q: Value = serde_json::from_str(l).unwrap();
        let k = q["kind"].as_str().unwrap();
        let p = (q["p"].as_u64().unwrap_or(0) as u32).to_le_bytes();
        let d = |x: &str| q[x].as_f64().unwrap();
        let i = |x: &str| q[x].as_i64().unwrap() as i32;
        let b = |x: &str| q[x].as_bool().unwrap();
        let pack = |p: Rgba| json!(u32::from_le_bytes(p));
        let v = match k {
            "abs" => Some(pack(absolute(p, i("channel"), i("value"), b("hsv")))),
            "rel" => Some(pack(relative(
                p,
                std::array::from_fn(|i| q["d"][i].as_i64().map(|x| x as i32)),
                b("hsv"),
            ))),
            "channels" => Some(json!(channels(p, b("hsv")))),
            "payload" => {
                let colors = q["working"]
                    .as_array()
                    .unwrap()
                    .iter()
                    .map(|x| (x.as_u64().unwrap() as u32).to_le_bytes())
                    .collect::<Vec<_>>();
                let ids = q["selection"]
                    .as_array()
                    .unwrap()
                    .iter()
                    .map(|x| x.as_u64().unwrap() as usize)
                    .collect::<Vec<_>>();
                payload(q["document"].as_i64().unwrap(), i("frame"), &ids, &colors)
                    .map(|v| json!(v))
            }
            "curve" => {
                let p = q["points"]
                    .as_array()
                    .unwrap()
                    .iter()
                    .map(|x| [x[0].as_f64().unwrap(), x[1].as_f64().unwrap()])
                    .collect::<Vec<_>>();
                let mut p = normalize_curve(&p);
                let ok = if let Some(m) = q["move"].as_array() {
                    move_curve(
                        &mut p,
                        m[0].as_u64().unwrap() as usize,
                        [m[1].as_f64().unwrap(), m[2].as_f64().unwrap()],
                    )
                } else {
                    true
                };
                ok.then(|| json!(curve_string(&p)))
            }
            "harmony" => harmony(
                d("h"),
                d("s"),
                d("v"),
                b("ryb"),
                i("mode") as usize,
                i("index"),
            )
            .map(pack),
            "tone" => Some(pack(tone(d("h"), d("amount"), i("mode") as usize))),
            "map" => Some(json!(map_hue(d("h"), b("toRgb"), b("ryb")))),
            "apply" => {
                let h = spectrum_apply(d("h"), p);
                Some(json!([h.h, h.s, h.v]))
            }
            "spectrum" => Some(pack(spectrum_color(d("h"), d("s"), d("v")))),
            _ => None,
        };
        println!(
            "{}",
            match v {
                Some(v) => json!({"id":q["id"],"ok":true,"value":v}),
                None => json!({"id":q["id"],"ok":false}),
            }
        );
    }
}
