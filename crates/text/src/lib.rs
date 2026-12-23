use std::cmp::Ordering;

/// Host culture/Unicode semantics are explicit, shared by catalog and wardrobe.
pub trait TextComparison {
    fn ordinal_eq(&self, a: &str, b: &str) -> bool;
    fn ordinal_contains(&self, a: &str, b: &str) -> bool;
    fn name_order(&self, a: &str, b: &str) -> Ordering;
    fn name_equal(&self, a: &str, b: &str) -> bool {
        self.name_order(a, b).is_eq()
    }
}
