use serde_json::Value;
use std::io::{self, BufRead};
use yeguo_light_swf_tables::*;
fn main() {
    for line in io::stdin().lock().lines() {
        let v: Value = serde_json::from_str(&line.unwrap()).unwrap();
        let objects = v["objects"].as_array().unwrap();
        let texts = v["texts"]
            .as_array()
            .unwrap()
            .iter()
            .map(|x| x.as_str().unwrap().to_owned())
            .collect::<Vec<_>>();
        let k = v["kind"].as_str().unwrap();
        let t = match k {
            "props" => props(objects, &texts),
            "items" => items(objects, &texts),
            "categories" => categories(objects, &texts),
            "fish" => fish(objects, &texts),
            "vehicles" => vehicles(objects, &texts),
            "domain" => domain(objects, "food", "foodConfig"),
            "furniture" => furniture(objects),
            _ => unreachable!(),
        };
        if matches!(k, "domain" | "furniture") {
            println!(
                "{}",
                serde_json::to_string(&if t.rows.is_empty() {
                    String::new()
                } else {
                    t.csv()
                })
                .unwrap()
            )
        } else {
            println!("{}", serde_json::to_string(&t.rows).unwrap())
        }
    }
}
