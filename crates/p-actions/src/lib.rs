use yeguo_appearance::Outfit;
use yeguo_text::TextComparison;
use yeguo_wardrobe::{self as wardrobe, Entry, Error, Repository, Service};
pub const PRUNED_ARCHIVE_MARKER: &str = "official_archive_pruned.flag";
#[derive(Clone, Debug, PartialEq, Eq)]
pub enum NameDecision {
    Invalid,
    RequiresOverwrite,
    Ready,
}
pub fn wardrobe_name<'a>(
    name: &'a str,
    existing: impl IntoIterator<Item = &'a str>,
    overwrite: bool,
    text: &impl TextComparison,
) -> NameDecision {
    let Some(name) = wardrobe::valid_name(name) else {
        return NameDecision::Invalid;
    };
    if !overwrite && existing.into_iter().any(|x| text.name_equal(x, name)) {
        NameDecision::RequiresOverwrite
    } else {
        NameDecision::Ready
    }
}
pub fn save_wardrobe<R: Repository, T: TextComparison>(
    svc: &Service<'_, R, T>,
    text: &T,
    name: &str,
    outfit: &Outfit,
    png: Option<&[u8]>,
    overwrite: bool,
) -> Result<Entry, Error<R::Error>> {
    let entries = svc.list()?;
    match wardrobe_name(
        name,
        entries.iter().map(|e| e.name.as_str()),
        overwrite,
        text,
    ) {
        NameDecision::Invalid => Err(Error::Invalid("invalid name")),
        NameDecision::RequiresOverwrite => Err(Error::Invalid("explicit overwrite required")),
        NameDecision::Ready => svc.save(name, outfit, png),
    }
}
#[derive(Clone, Debug, PartialEq, Eq)]
pub struct CatalogItem<'a> {
    pub id: i32,
    pub sex: i32,
    pub serial: i32,
    pub part: &'a str,
    pub path: &'a str,
}
pub trait CatalogImportPort {
    fn asset_exists(&mut self, path: &str) -> bool;
    fn ensure(&mut self, item: &CatalogItem<'_>, require_archive: bool) -> bool;
    fn is_diy(&mut self, id: i32) -> bool;
    fn player_override(&mut self, code: &str) -> bool;
    fn contains(&mut self, code: &str, filename: &str) -> bool;
    fn can_download(&mut self, code: &str) -> bool;
    fn find_file(&mut self, code: &str, filename: &str) -> Option<String>;
    fn find_dynamic(&mut self, code: &str, filename: &str) -> Option<String>;
}
#[derive(Clone, Debug, PartialEq, Eq)]
pub enum ImportSelection {
    NotReady,
    PreviewOnly,
    Source(String),
}
pub fn studio_source(item: &CatalogItem<'_>, port: &mut impl CatalogImportPort) -> ImportSelection {
    if !port.asset_exists(item.path) && !port.ensure(item, false) {
        return ImportSelection::NotReady;
    }
    let code = yeguo_diy_core::runtime_code(item.sex, item.part, item.serial);
    if !port.is_diy(item.id)
        && !port.player_override(&code)
        && !port.contains(&code, "asset.zip")
        && (port.contains(&code, PRUNED_ARCHIVE_MARKER) || port.can_download(&code))
        && !port.ensure(item, true)
    {
        return ImportSelection::NotReady;
    }
    for name in ["asset.zip", "source.png", "00.png"] {
        if let Some(p) = port.find_file(&code, name) {
            return ImportSelection::Source(p);
        }
    }
    port.find_dynamic(&code, "00.png")
        .map_or(ImportSelection::PreviewOnly, ImportSelection::Source)
}
