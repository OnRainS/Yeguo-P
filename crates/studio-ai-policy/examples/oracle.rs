use serde_json::{Value, json};
use std::{
    fs,
    io::{self, Read},
    path::Path,
};
use yeguo_studio_ai_policy::{
    local,
    policy::{self, Request},
};
const PARTS: &[&str] = &[
    "cset", "hair", "clot", "pant", "coat", "hats", "bear", "glas", "mask", "wing",
];
fn run(q: &Value) -> io::Result<Value> {
    let p = Path::new(q["path"].as_str().unwrap());
    Ok(match q["kind"].as_str().unwrap() {
        "palette" => json!(local::read_palette(p, q["builtin"].as_bool().unwrap())?),
        "load" => json!(local::load_palettes(
            p,
            false,
            q["builtin"].as_bool().unwrap()
        )?),
        "user" => json!(local::load_palettes(p, true, false)?),
        "context" => json!(local::context(&q["state"], PARTS)),
        "sheet" => {
            let w = q["w"].as_u64().unwrap() as u32;
            let h = q["h"].as_u64().unwrap() as u32;
            let n = q["n"].as_u64().unwrap() as u32;
            let pixels = fs::read(format!("{}.rgba", p.display()))?;
            fs::write(
                format!("{}.rs.png", p.display()),
                local::contact_sheet(w, h, n, &pixels)?,
            )?;
            json!(true)
        }
        "poll" => {
            let folder = local::start_session(p, std::process::id())?;
            let cp = p.join("Cache/PyxelAI/connection.json");
            let connection: Value = serde_json::from_slice(&fs::read(&cp)?).unwrap();
            let f = folder.join(format!("{}.request.json", q["guid"].as_str().unwrap()));
            fs::write(&f, q["request"].as_str().unwrap())?;
            let mut response = None;
            if let Some(c) = local::claim_request(&folder)? {
                let r = match local::read_request(&c) {
                    Ok(Request::State) => policy::state_response(None, None, None, None),
                    Ok(Request::Render { .. }) => {
                        json!({"version":1,"ok":false,"error":"Open the Pyxel workbench first"})
                    }
                    Ok(Request::Apply { .. }) => {
                        json!({"version":1,"ok":false,"error":"Render expired; render again before applying"})
                    }
                    Err(e) => json!({"version":1,"ok":false,"error":e.to_string()}),
                };
                local::write_json(&c.response, &r)?;
                response = Some(r);
            }
            let claimed = Path::new(&format!("{}.processing", f.display())).exists();
            let invalid = Path::new(&format!("{}.invalid", f.display())).exists();
            local::stop_session(p, &folder)?;
            json!({"connection":connection,"claimed":claimed,"invalid":invalid,"response":response,"removed":!cp.exists()})
        }
        _ => unreachable!(),
    })
}
fn main() {
    let mut input = String::new();
    io::stdin().read_to_string(&mut input).unwrap();
    for line in input.lines() {
        let q: Value = serde_json::from_str(line).unwrap();
        let id = &q["id"];
        let out = match run(&q) {
            Ok(value) => json!({"id":id,"ok":true,"value":value}),
            Err(e) => json!({"id":id,"ok":false,"error":e.to_string()}),
        };
        println!("{out}");
    }
}
