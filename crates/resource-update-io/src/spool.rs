use md5::{Digest, Md5};
use std::{
    fs::{self, File, OpenOptions},
    io::{self, Cursor, Read, Seek, SeekFrom, Write},
    path::{Path, PathBuf},
    sync::atomic::{AtomicUsize, Ordering},
};
static NONCE: AtomicUsize = AtomicUsize::new(0);
enum Buffer {
    Memory(Vec<u8>),
    Disk { file: File, path: PathBuf },
}
pub trait ReadSeek: Read + Seek {}
impl<T: Read + Seek> ReadSeek for T {}
pub struct Spool {
    buffer: Buffer,
    root: PathBuf,
}
impl Spool {
    pub fn new(root: impl Into<PathBuf>) -> Self {
        Self {
            buffer: Buffer::Memory(vec![]),
            root: root.into(),
        }
    }
    pub fn is_spilled(&self) -> bool {
        matches!(self.buffer, Buffer::Disk { .. })
    }
    pub fn spill(&mut self) -> io::Result<()> {
        let Buffer::Memory(bytes) = &self.buffer else {
            return Ok(());
        };
        fs::create_dir_all(&self.root)?;
        let path = self.root.join(format!(
            "official-{}-{}.download",
            std::process::id(),
            NONCE.fetch_add(1, Ordering::Relaxed)
        ));
        let mut file = OpenOptions::new()
            .read(true)
            .write(true)
            .create_new(true)
            .open(&path)?;
        if let Err(e) = file.write_all(bytes) {
            drop(file);
            let _ = fs::remove_file(path);
            return Err(e);
        }
        self.buffer = Buffer::Disk { file, path };
        Ok(())
    }
    pub fn append(&mut self, data: &[u8]) -> io::Result<()> {
        match &mut self.buffer {
            Buffer::Memory(v) => {
                v.extend_from_slice(data);
                Ok(())
            }
            Buffer::Disk { file, .. } => file.write_all(data),
        }
    }
    pub fn flush(&mut self) -> io::Result<()> {
        match &mut self.buffer {
            Buffer::Memory(_) => Ok(()),
            Buffer::Disk { file, .. } => file.flush(),
        }
    }
    pub fn with_reader<T>(
        &mut self,
        f: impl FnOnce(&mut dyn ReadSeek) -> io::Result<T>,
    ) -> io::Result<T> {
        match &mut self.buffer {
            Buffer::Memory(v) => f(&mut Cursor::new(v.as_slice())),
            Buffer::Disk { file, .. } => {
                file.seek(SeekFrom::Start(0))?;
                let result = f(file);
                let _ = file.seek(SeekFrom::End(0));
                result
            }
        }
    }
    pub fn md5(&mut self) -> io::Result<String> {
        self.with_reader(|r| {
            let mut digest = Md5::new();
            let mut b = [0; 65536];
            loop {
                let n = r.read(&mut b)?;
                if n == 0 {
                    break;
                }
                digest.update(&b[..n]);
            }
            Ok(format!("{:x}", digest.finalize()))
        })
    }
    pub fn cleanup(&mut self) {
        let prev = std::mem::replace(&mut self.buffer, Buffer::Memory(vec![]));
        if let Buffer::Disk { file, path } = prev {
            drop(file);
            let _ = fs::remove_file(path);
        }
    }
    pub fn spilled_path(&self) -> Option<&Path> {
        match &self.buffer {
            Buffer::Disk { path, .. } => Some(path),
            _ => None,
        }
    }
}
impl Drop for Spool {
    fn drop(&mut self) {
        self.cleanup()
    }
}
