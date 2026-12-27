use std::{
    io::{self, BufRead},
    path::Path,
};
use yeguo_appearance::{Outfit, dress, numbers};
use yeguo_light_files as f;
fn main() {
    let args: Vec<_> = std::env::args().collect();
    let root = Path::new(&args[1]);
    for line in io::stdin().lock().lines() {
        let line = line.unwrap();
        let b = (0..line.len())
            .step_by(2)
            .map(|i| u8::from_str_radix(&line[i..i + 2], 16).unwrap())
            .collect::<Vec<_>>();
        let t = String::from_utf8(b).unwrap();
        println!("{}", dress::parse(&t).map_or("ERR".into(), |s| numbers(&s)));
    }
    let slots = [1, 2, 3, 4, 5, 6, 7, 8, 9, 10];
    let share = Outfit {
        slots,
        variants: [1; 10],
        ..Default::default()
    }
    .share(true)
    .unwrap();
    f::save(root, 1, " Plain ", &slots).unwrap();
    f::save_share(root, 1, "Variant", &share).unwrap();
    f::save(root, 2, "Plain", &[0; 10]).unwrap();
    println!("{}", numbers(&f::load(root, 1, "Plain").unwrap()));
    println!("{}", f::load_share(root, 1, "Variant").unwrap() == share);
    println!(
        "{}",
        f::load_share(root, 1, "Plain").unwrap()
            == Outfit {
                slots,
                ..Default::default()
            }
            .share(false)
            .unwrap()
    );
    println!("{}", numbers(&f::load(root, 2, "Plain").unwrap()));
    println!("{}", f::list(root, 1).unwrap().join(","));
    f::save(root, 1, "Plain", &[7; 10]).unwrap();
    println!("{}", numbers(&f::load(root, 1, "Plain").unwrap()));
    println!("{}", f::save(root, 1, "../x", &slots).is_err());
    println!("{}", f::save(root, 0, "x", &slots).is_err());
    println!("{}", f::save(root, 1, "x", &[-1; 10]).is_err());
    let ascii = share.replacen('\u{ff1a}', ":", 1);
    f::save_share(root, 1, "Ascii", &ascii).unwrap();
    assert_eq!(f::load_share(root, 1, "Ascii").unwrap(), ascii);
    println!("{}", f::load_share(root, 1, "Ascii").is_err());
}
