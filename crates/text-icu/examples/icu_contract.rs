use std::{
    collections::HashMap,
    io::{self, BufRead},
};
use yeguo_text::TextComparison;
use yeguo_text_icu::IcuText;
fn main() {
    let mut locales = HashMap::new();
    for line in io::stdin().lock().lines() {
        let a: Vec<String> = serde_json::from_str(&line.unwrap()).unwrap();
        let t = locales
            .entry(a[0].clone())
            .or_insert_with(|| IcuText::new(&a[0]).unwrap());
        let n = match t.name_order(&a[1], &a[2]) {
            std::cmp::Ordering::Less => -1,
            std::cmp::Ordering::Equal => 0,
            std::cmp::Ordering::Greater => 1,
        };
        println!(
            "{}",
            serde_json::json!([
                n,
                t.ordinal_eq(&a[1], &a[2]),
                t.ordinal_contains(&a[1], &a[2])
            ])
        );
    }
}
