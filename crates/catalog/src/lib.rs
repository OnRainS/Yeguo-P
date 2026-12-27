use std::collections::HashSet;
#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub enum SexFilter {
    All,
    Female,
    Male,
    Universal,
}
#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub enum SortOrder {
    IdAscending,
    IdDescending,
    NameAscending,
    NameDescending,
}
pub struct Filter<'a> {
    pub favorite_ids: &'a HashSet<i32>,
    pub favorites_only: bool,
    pub part: Option<&'a str>,
    pub search: Option<&'a str>,
    pub sex: SexFilter,
    pub order: SortOrder,
}
pub trait Entry {
    fn id(&self) -> i32;
    fn sex(&self) -> i32;
    fn name(&self) -> &str;
    fn part(&self) -> &str;
}
// The culture-sensitive text policy is an explicit host port.
pub use yeguo_text::TextComparison;
pub fn apply<'a, T: Entry>(
    source: &'a [T],
    options: &Filter<'_>,
    text: &impl TextComparison,
) -> Vec<&'a T> {
    let part = options.part.filter(|v| !v.trim().is_empty());
    let search = options.search.unwrap_or("").trim();
    let sex = match options.sex {
        SexFilter::All => None,
        SexFilter::Female => Some(2),
        SexFilter::Male => Some(1),
        SexFilter::Universal => Some(0),
    };
    let mut items: Vec<_> = source
        .iter()
        .filter(|item| {
            (!options.favorites_only || options.favorite_ids.contains(&item.id()))
                && part.is_none_or(|v| text.ordinal_eq(item.part(), v))
                && sex.is_none_or(|v| item.sex() == v)
                && (search.is_empty()
                    || text.ordinal_contains(item.name(), search)
                    || item.id().to_string().contains(search))
        })
        .collect();
    items.sort_by(|a, b| match options.order {
        SortOrder::IdAscending => a.id().cmp(&b.id()),
        SortOrder::IdDescending => b.id().cmp(&a.id()),
        SortOrder::NameAscending => text
            .name_order(a.name(), b.name())
            .then(a.id().cmp(&b.id())),
        SortOrder::NameDescending => text
            .name_order(b.name(), a.name())
            .then(a.id().cmp(&b.id())),
    });
    items
}
