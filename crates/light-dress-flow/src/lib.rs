//! Headless Dress commands. Session reads/apply remain a host port.
use sha2::{Digest, Sha256};
use std::{
    fs,
    io::{self, Write},
    path::{Path, PathBuf},
};
use yeguo_appearance::{Outfit, Slots, dress};
use yeguo_light_files as store;
pub struct DressFiles<'a> {
    pub root: &'a Path,
    pub actor: i64,
}
impl DressFiles<'_> {
    pub fn save_new(&self, name: &str, share: &str) -> io::Result<()> {
        let path = store::file(self.root, self.actor, name)?;
        if path.exists() {
            return Err(io::ErrorKind::AlreadyExists.into());
        }
        let share = dress::validate_share(share).ok_or(io::ErrorKind::InvalidData)?;
        fs::create_dir_all(path.parent().unwrap())?;
        let temp = path.with_extension(format!("{}.tmp", uuid::Uuid::new_v4().simple()));
        let out = (|| {
            let mut f = fs::OpenOptions::new()
                .write(true)
                .create_new(true)
                .open(&temp)?;
            f.write_all(share.as_bytes())?;
            drop(f);
            fs::hard_link(&temp, &path)
        })();
        let _ = fs::remove_file(temp);
        out
    }
    pub fn rename(&self, old: &str, next: &str) -> io::Result<()> {
        if old == next.trim() {
            return Ok(());
        }
        let src = store::file(self.root, self.actor, old)?;
        let dst = store::file(self.root, self.actor, next)?;
        fs::hard_link(&src, &dst)?;
        if let Err(err) = fs::remove_file(&src) {
            let _ = fs::remove_file(dst);
            return Err(err);
        }
        Ok(())
    }
    pub fn remove(&self, name: &str) -> io::Result<()> {
        match fs::remove_file(store::file(self.root, self.actor, name)?) {
            Err(e) if e.kind() == io::ErrorKind::NotFound => Ok(()),
            r => r,
        }
    }
}
#[derive(Clone, Debug, Default, PartialEq, Eq)]
pub struct Selection {
    pub selected: Option<String>,
    armed: bool,
    generation: u64,
}
impl Selection {
    pub fn select(&mut self, name: &str) {
        self.selected = Some(name.to_owned());
        self.armed = false;
    }
    pub fn cancel_delete(&mut self) {
        self.armed = false;
    }
    pub fn refresh(&mut self) -> u64 {
        self.selected = None;
        self.armed = false;
        self.generation = self.generation.wrapping_add(1);
        self.generation
    }
    pub fn is_current(&self, generation: u64) -> bool {
        generation == self.generation
    }
    pub fn confirm_delete(&mut self) -> Option<&str> {
        let name = self.selected.as_deref()?;
        if self.armed {
            self.armed = false;
            Some(name)
        } else {
            self.armed = true;
            None
        }
    }
    pub fn restore(&mut self, slots: Option<&[i32]>) -> Option<(String, Slots)> {
        let slots: Slots = slots?.try_into().ok()?;
        let text = Outfit {
            slots,
            sex: 1,
            face: 1,
            variants: [0; 10],
        }
        .share(false)?;
        self.selected = None;
        self.armed = false;
        Some((text, slots))
    }
}
pub fn preview_path(cache: &Path, share: &str) -> PathBuf {
    cache
        .join("OutfitPreviews")
        .join("p-layers-v3")
        .join(format!("{:X}.png", Sha256::digest(share.as_bytes())))
}
pub fn cached_preview(path: &Path) -> Option<image::RgbaImage> {
    let im = image::ImageReader::open(path)
        .ok()?
        .with_guessed_format()
        .ok()?
        .decode()
        .ok()?
        .into_rgba8();
    (im.width() == 100 && im.height() == 150).then_some(im)
}
#[cfg(test)]
mod tests {
    use super::*;
    #[test]
    fn selection() {
        let mut s = Selection::default();
        let g = s.refresh();
        s.select("a");
        assert_eq!(s.confirm_delete(), None);
        s.select("b");
        assert_eq!(s.confirm_delete(), None);
        assert_eq!(s.confirm_delete(), Some("b"));
        assert!(s.restore(Some(&[1; 9])).is_none());
        assert_eq!(s.selected.as_deref(), Some("b"));
        assert!(s.restore(Some(&[1; 10])).is_some());
        assert!(s.selected.is_none());
        s.refresh();
        assert!(!s.is_current(g));
    }
}
