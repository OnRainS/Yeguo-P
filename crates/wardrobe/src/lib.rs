use yeguo_appearance::Outfit;
use yeguo_text::TextComparison;
pub const MAX_NAME: usize = 60;
pub const MAX_OUTFITS: usize = 10_000;
pub const MAX_BATCH_BYTES: usize = 16 * 1024 * 1024;
pub const MAX_THUMBNAIL_BYTES: usize = 5 * 1024 * 1024;
pub const FORMAT: &str = "YeGuo.Wardrobe";
pub const VERSION: i32 = 1;
#[derive(Debug, Clone, PartialEq, Eq)]
pub struct Entry {
    pub id: String,
    pub name: String,
    pub outfit: Outfit,
    pub saved_at_utc: String,
    pub order_ticks: i64,
    // Legacy storage may encode defaults as null; preserve it when renaming/exporting.
    pub slots_null: bool,
    pub variants_null: bool,
}
#[derive(Debug, Default, PartialEq, Eq)]
pub struct ImportResult {
    pub imported: usize,
    pub duplicates: usize,
    pub invalid: usize,
}
#[derive(Debug)]
pub enum Error<E> {
    Invalid(&'static str),
    Backend(E),
}
pub struct ImportCandidate {
    pub name: String,
    pub outfit: Option<Outfit>,
}
pub struct Metadata {
    pub id: String,
    pub saved_at_utc: String,
    pub order_ticks: i64,
}

/// Outbound port: one repository owns on-disk identity, clock, and atomic storage.
pub trait Repository {
    type Error;
    fn list(&self) -> Result<Vec<Entry>, Self::Error>;
    fn get(&self, id: &str) -> Result<Entry, Self::Error>;
    fn metadata(&self, existing: Option<&str>) -> Result<Metadata, Self::Error>;
    fn put(&self, entry: &Entry) -> Result<(), Self::Error>;
    fn put_thumbnail(&self, id: &str, png: &[u8]) -> Result<(), Self::Error>;
    fn remove(&self, id: &str) -> Result<(), Self::Error>;
}
pub fn valid_name(name: &str) -> Option<&str> {
    let name = name.trim();
    (!name.is_empty() && name.encode_utf16().count() <= MAX_NAME).then_some(name)
}
pub fn valid_thumbnail(png: &[u8]) -> bool {
    png.len() <= MAX_THUMBNAIL_BYTES && png.starts_with(b"\x89PNG\r\n\x1a\n")
}
pub struct Service<'a, R: Repository, T: TextComparison> {
    repo: &'a R,
    text: &'a T,
}
impl<'a, R: Repository, T: TextComparison> Service<'a, R, T> {
    pub fn new(repo: &'a R, text: &'a T) -> Self {
        Self { repo, text }
    }
    pub fn list(&self) -> Result<Vec<Entry>, Error<R::Error>> {
        let mut entries = self.repo.list().map_err(Error::Backend)?;
        entries.sort_by(|a, b| {
            self.text
                .name_order(&a.name, &b.name)
                .then(b.order_ticks.cmp(&a.order_ticks))
        });
        Ok(entries)
    }
    pub fn save(
        &self,
        name: &str,
        outfit: &Outfit,
        png: Option<&[u8]>,
    ) -> Result<Entry, Error<R::Error>> {
        if !outfit.valid() {
            return Err(Error::Invalid("invalid outfit"));
        }
        let name = valid_name(name).ok_or(Error::Invalid("invalid name"))?;
        let entries = self.list()?;
        let id = entries
            .iter()
            .find(|e| self.text.name_equal(&e.name, name))
            .map(|e| e.id.as_str());
        let m = self.repo.metadata(id).map_err(Error::Backend)?;
        let entry = Entry {
            id: m.id,
            name: name.to_owned(),
            outfit: outfit.clone(),
            saved_at_utc: m.saved_at_utc,
            order_ticks: m.order_ticks,
            slots_null: false,
            variants_null: false,
        };
        self.repo.put(&entry).map_err(Error::Backend)?;
        if let Some(png) = png.filter(|b| !b.is_empty()) {
            self.save_thumbnail(&entry, png)?;
        }
        Ok(entry)
    }
    pub fn rename(&self, entry: &Entry, name: &str) -> Result<(), Error<R::Error>> {
        let name = valid_name(name).ok_or(Error::Invalid("invalid name"))?;
        if self
            .list()?
            .iter()
            .any(|e| e.id != entry.id && self.text.name_equal(&e.name, name))
        {
            return Err(Error::Invalid("duplicate name"));
        }
        let mut original = self.repo.get(&entry.id).map_err(Error::Backend)?;
        original.name = name.to_owned();
        self.repo.put(&original).map_err(Error::Backend)
    }
    pub fn save_thumbnail(&self, entry: &Entry, png: &[u8]) -> Result<(), Error<R::Error>> {
        if !valid_thumbnail(png) {
            return Err(Error::Invalid("invalid thumbnail"));
        }
        self.repo
            .put_thumbnail(&entry.id, png)
            .map_err(Error::Backend)
    }
    pub fn delete(&self, entry: &Entry) -> Result<(), Error<R::Error>> {
        self.repo.remove(&entry.id).map_err(Error::Backend)
    }
    pub fn import_candidates(
        &self,
        entries: Vec<Option<ImportCandidate>>,
    ) -> Result<ImportResult, Error<R::Error>> {
        if entries.len() > MAX_OUTFITS {
            return Err(Error::Invalid("too many outfits"));
        }
        let mut names: Vec<_> = self.list()?.into_iter().map(|v| v.name).collect();
        let mut result = ImportResult::default();
        for entry in entries {
            let Some(entry) = entry else {
                result.invalid += 1;
                continue;
            };
            let Some(name) = valid_name(&entry.name) else {
                result.invalid += 1;
                continue;
            };
            let Some(outfit) = entry.outfit.filter(|v| v.valid()) else {
                result.invalid += 1;
                continue;
            };
            if names.iter().any(|n| self.text.name_equal(n, name)) {
                result.duplicates += 1;
                continue;
            }
            self.save(name, &outfit, None)?;
            names.push(name.to_owned());
            result.imported += 1;
        }
        Ok(result)
    }
}
