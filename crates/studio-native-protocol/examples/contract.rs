use serde_json::{Value, json};
use std::{fs, io};
use yeguo_studio_native_protocol::*;
fn main() -> io::Result<()> {
    let p = std::env::args().nth(1).unwrap();
    let rows: Vec<Value> = serde_json::from_slice(&fs::read(p)?).unwrap();
    let locale = Locale::new();
    let result = rows
        .iter()
        .map(|v| {
            let t = v["type"].as_str().unwrap();
            let raw = v["raw"].as_str().unwrap();
            let parsed = match t {
                "alert" => json!(alert(raw, &locale)),
                "picker" => json!(picker(raw, &locale)),
                "options" => json!(options(raw)),
                "progress" => json!(progress(raw)),
                _ => Value::Null,
            };
            json!({"type":t,"raw":raw,"result":parsed})
        })
        .collect::<Vec<_>>();
    println!("{}", json!(result));
    Ok(())
}
