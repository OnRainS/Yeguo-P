use std::io::{self, BufRead};
use yeguo_update_core::*;
fn main() {
    for l in io::stdin().lock().lines() {
        let l = l.unwrap();
        let a = l.split('|').collect::<Vec<_>>();
        match a[0] {
            "V" => println!(
                "{}",
                Version::parse(a[1]).map_or("ERR".into(), |v| v.normalized())
            ),
            "N" => println!("{}", is_newer(a[1], a[2])),
            "U" => println!(
                "{}",
                asset_url(a[1], a[2], a[3], a[4]).unwrap_or("ERR".into())
            ),
            _ => unreachable!(),
        }
    }
}
