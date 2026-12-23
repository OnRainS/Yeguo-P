use std::path::Path;
use yeguo_appearance::numbers;
use yeguo_light_files::{list, load, load_share};
fn main() {
    let a = std::env::args().collect::<Vec<_>>();
    let root = Path::new(&a[1]);
    for name in list(root, 1).unwrap() {
        let result = load(root, 1, &name).map_or("ERR".into(), |s| numbers(&s));
        let share = load_share(root, 1, &name).unwrap_or("ERR".into());
        println!("{name}|{result}|{share}");
    }
}
