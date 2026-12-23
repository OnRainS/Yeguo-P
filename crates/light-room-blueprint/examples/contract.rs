use std::{
    io::{self, BufRead},
    path::PathBuf,
};
use yeguo_light_room_blueprint::{RoomBlueprint, save};
fn main() {
    let root = PathBuf::from(std::env::args_os().nth(1).unwrap());
    for line in io::stdin().lock().lines() {
        let line = line.unwrap();
        let (name, code) = line.split_once('|').unwrap();
        let name = name.replace("%bar%", "|").replace("%tab%", "\t");
        let b = RoomBlueprint {
            room_type: 1,
            furniture_count: 3,
            code: Some(code.replace("%nl%", "\n")),
            status: String::new(),
        };
        println!(
            "{}",
            match save(&root, &name, &b) {
                Ok(_) => "ok",
                Err(_) => "error",
            }
        );
    }
}
