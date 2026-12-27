use super::*;
pub const PRUNED_MARKER: &str = "official_archive_pruned.flag";
fn collect_files(root: &Path, dir: &Path, out: &mut Vec<(String, PathBuf, u64)>) -> io::Result<()> {
    for e in fs::read_dir(dir)? {
        let p = e?.path();
        let m = fs::symlink_metadata(&p)?;
        if reparse(&m) {
            continue;
        }
        if m.is_dir() {
            collect_files(root, &p, out)?
        } else if m.is_file() {
            let relative = p
                .strip_prefix(root)
                .map_err(io::Error::other)?
                .to_str()
                .ok_or_else(|| invalid("non-Unicode entry"))?
                .replace('\\', "/");
            if !safe_entry(&relative) {
                return Err(invalid("unsafe filename in source"));
            }
            out.push((relative, p, m.len()));
        }
    }
    Ok(())
}
fn validate(path: &Path, expected: &[(String, u64)]) -> io::Result<()> {
    validate_reader(File::open(path)?, expected)
}
fn validate_reader<R: Read + Seek>(reader: R, expected: &[(String, u64)]) -> io::Result<()> {
    let mut z = ZipArchive::new(reader)?;
    if z.len() != expected.len() {
        return Err(invalid("pack entry count mismatch"));
    }
    let mut actual = HashMap::new();
    for i in 0..z.len() {
        let e = z.by_index(i)?;
        if !safe_entry(e.name())
            || actual
                .insert(e.name().to_ascii_lowercase(), e.size())
                .is_some()
        {
            return Err(invalid("unsafe or duplicate archive entry"));
        }
    }
    if !actual.contains_key("catalog.png") {
        return Err(invalid("no root catalog"));
    }
    for (n, size) in expected {
        if actual.get(&n.to_ascii_lowercase()) != Some(size) {
            return Err(invalid("entry size mismatch"));
        }
    }
    Ok(())
}
#[derive(Clone, Copy, Debug, PartialEq)]
pub struct PackIoTimings {
    pub assemble_ms: f64,
    pub write_ms: f64,
    pub rename_ms: f64,
    pub cleanup_ms: f64,
    pub total_ms: f64,
}
fn assemble<W: Write + Seek, R: Read>(
    writer: W,
    source: &mut R,
    len: u64,
    hash: &str,
    previews: &[(String, Vec<u8>)],
) -> io::Result<W> {
    let mut z = ZipWriter::new(writer);
    for (n, b) in previews {
        z.start_file(n, opt(true))?;
        z.write_all(b)?;
    }
    z.start_file("source_hash.txt", opt(true))?;
    z.write_all(hash.as_bytes())?;
    z.start_file("asset.zip", opt(true))?;
    if io::copy(source, &mut z)? != len {
        return Err(invalid("source size mismatch"));
    }
    Ok(z.finish()?)
}
fn elapsed(start: std::time::Instant) -> f64 {
    start.elapsed().as_secs_f64() * 1000.0
}
impl PackStore {
    pub fn pack_directory(
        &self,
        code: &str,
        source: &Path,
        remove_source: bool,
    ) -> io::Result<bool> {
        if !valid_code(code) || !source.is_dir() || source.join("player_override.flag").is_file() {
            return Ok(false);
        }
        let _lock = gate(code);
        let target = self.pack_path(code)?;
        if reparse(&fs::symlink_metadata(source)?) {
            return Ok(false);
        }
        let mut files = vec![];
        collect_files(source, source, &mut files)?;
        if !files
            .iter()
            .any(|(n, _, _)| n.eq_ignore_ascii_case("catalog.png"))
        {
            return Ok(false);
        }
        fs::create_dir_all(self.pack_root())?;
        let tmp = Temp(temp(&target));
        let mut z = ZipWriter::new(File::create_new(&tmp.0)?);
        for (n, p, _) in &files {
            let low = n.to_ascii_lowercase();
            z.start_file(n, opt(low.ends_with(".png") || low.ends_with(".zip")))?;
            io::copy(&mut File::open(p)?, &mut z)?;
        }
        drop(z.finish()?);
        validate(
            &tmp.0,
            &files
                .iter()
                .map(|(n, _, s)| (n.clone(), *s))
                .collect::<Vec<_>>(),
        )?;
        if source.join("player_override.flag").is_file() || self.override_exists(code) {
            return Ok(false);
        }
        fs::rename(&tmp.0, &target)?;
        self.clear_cache(code);
        if remove_source {
            fs::remove_dir_all(source)?
        }
        Ok(true)
    }
    pub fn commit_generated_pack<R: Read + Seek>(
        &self,
        code: &str,
        source: &mut R,
        hash: &str,
        previews: &[(String, Vec<u8>)],
    ) -> io::Result<PackIoTimings> {
        let total = std::time::Instant::now();
        let _lock = gate(code);
        let target = self.pack_path(code)?;
        let mut seen = HashSet::new();
        if !previews
            .iter()
            .any(|(n, b)| n == "catalog.png" && !b.is_empty())
            || previews.iter().any(|(n, _)| {
                !safe_entry(n)
                    || n.eq_ignore_ascii_case("asset.zip")
                    || n.eq_ignore_ascii_case("source_hash.txt")
                    || !seen.insert(n.to_ascii_lowercase())
            })
        {
            return Err(invalid("invalid generated costume entries"));
        }
        if self.override_exists(code) {
            return Err(io::Error::other("player override must not be replaced"));
        }
        fs::create_dir_all(self.pack_root())?;
        let tmp = Temp(temp(&target));
        let len = source.seek(io::SeekFrom::End(0))?;
        source.rewind()?;
        let mut expected = previews
            .iter()
            .map(|(n, b)| (n.clone(), b.len() as u64))
            .collect::<Vec<_>>();
        expected.push(("source_hash.txt".into(), hash.len() as u64));
        expected.push(("asset.zip".into(), len));
        let estimate = expected.iter().fold(0u64, |sum, (n, size)| {
            sum.saturating_add(*size)
                .saturating_add(256)
                .saturating_add(n.len() as u64)
        });
        let phase = std::time::Instant::now();
        let memory = if estimate <= 4 * 1024 * 1024 {
            let cursor = assemble(
                io::Cursor::new(Vec::with_capacity(estimate as usize)),
                source,
                len,
                hash,
                previews,
            )?;
            let bytes = cursor.into_inner();
            validate_reader(io::Cursor::new(&bytes[..]), &expected)?;
            Some(bytes)
        } else {
            drop(assemble(
                File::create_new(&tmp.0)?,
                source,
                len,
                hash,
                previews,
            )?);
            validate(&tmp.0, &expected)?;
            None
        };
        let assemble_ms = elapsed(phase);
        let phase = std::time::Instant::now();
        if let Some(bytes) = memory {
            let mut file = File::create_new(&tmp.0)?;
            file.write_all(&bytes)?;
            file.flush()?;
        }
        let write_ms = elapsed(phase);
        if self.override_exists(code) {
            return Err(io::Error::other("player override must not be replaced"));
        }
        let phase = std::time::Instant::now();
        fs::rename(&tmp.0, &target)?;
        let rename_ms = elapsed(phase);
        let phase = std::time::Instant::now();
        self.clear_cache(code);
        let loose = self.loose(code)?;
        if loose.is_dir() && !self.override_exists(code) {
            fs::remove_dir_all(loose)?
        }
        Ok(PackIoTimings {
            assemble_ms,
            write_ms,
            rename_ms,
            cleanup_ms: elapsed(phase),
            total_ms: elapsed(total),
        })
    }
    pub fn commit_generated_pack_path(
        &self,
        code: &str,
        source: &Path,
        hash: &str,
        previews: &[(String, Vec<u8>)],
    ) -> io::Result<PackIoTimings> {
        self.commit_generated_pack(code, &mut File::open(source)?, hash, previews)
    }
    pub fn remove_entry(
        &self,
        code: &str,
        name: &str,
        pruned_hash: Option<&str>,
    ) -> io::Result<bool> {
        if !valid_code(code) || !safe_entry(name) {
            return Ok(false);
        }
        let _lock = gate(code);
        let p = self.pack_path(code)?;
        if !p.is_file() {
            return Ok(false);
        }
        let mut src = open_zip(&p)?;
        if let Some(hash) = pruned_hash {
            if src.by_name("catalog.png").map_or(true, |e| e.size() == 0) {
                return Ok(false);
            }
            let Ok(mut e) = src.by_name("asset.zip") else {
                return Ok(false);
            };
            let mut md = Md5::new();
            let mut buf = [0u8; 8192];
            loop {
                let n = e.read(&mut buf)?;
                if n == 0 {
                    break;
                }
                md.update(&buf[..n])
            }
            if !format!("{:x}", md.finalize()).eq_ignore_ascii_case(hash) {
                return Ok(false);
            }
        }
        let tmp = Temp(temp(&p));
        let mut dst = ZipWriter::new(File::create_new(&tmp.0)?);
        for i in 0..src.len() {
            let mut e = src.by_index(i)?;
            let n = e.name().to_owned();
            if n.eq_ignore_ascii_case(name) || (pruned_hash.is_some() && n == PRUNED_MARKER) {
                continue;
            }
            if e.is_dir() {
                continue;
            }
            if !safe_entry(&n) {
                return Err(invalid("unsafe archive entry"));
            }
            dst.start_file(n, opt(true))?;
            io::copy(&mut e, &mut dst)?;
        }
        if let Some(hash) = pruned_hash {
            dst.start_file(PRUNED_MARKER, opt(true))?;
            dst.write_all(hash.as_bytes())?
        }
        drop(dst.finish()?);
        drop(src);
        fs::rename(&tmp.0, &p)?;
        self.clear_cache(code);
        Ok(true)
    }
    // Caller controls scheduling/cancellation and the UTC marker text. Commit
    // all packs before deleting any eligible loose directory.
    pub fn migrate_legacy_cache(
        &self,
        marker_text: &str,
        mut progress: impl FnMut(usize, usize, &str),
    ) -> io::Result<usize> {
        let _migration = MIGRATION_GATE.lock().unwrap_or_else(|e| e.into_inner());
        let root = self.costume_cache();
        let marker = self.data().join("costume_pack_migration_v1.ok");
        if !root.exists() || marker.is_file() {
            return Ok(0);
        }
        let mut dirs = Vec::new();
        for e in fs::read_dir(&root)? {
            let e = e?;
            if e.file_type()?.is_dir() && !reparse(&e.metadata()?) {
                dirs.push(e.path())
            }
        }
        let mut packed = Vec::new();
        for (i, d) in dirs.iter().enumerate() {
            let Some(code) = d.file_name().and_then(|v| v.to_str()) else {
                continue;
            };
            if valid_code(code)
                && !d.join("player_override.flag").is_file()
                && self.pack_directory(code, d, false).unwrap_or(false)
            {
                packed.push((code.to_owned(), d.clone()))
            }
            if i == 0 || (i + 1) % 64 == 0 || i + 1 == dirs.len() {
                progress(i + 1, dirs.len(), code)
            }
        }
        for (code, d) in &packed {
            let _lock = gate(code);
            if !d.join("player_override.flag").is_file() {
                let _ = fs::remove_dir_all(d);
            }
        }
        let mut remaining = false;
        for e in fs::read_dir(&root)? {
            let e = e?;
            let d = e.path();
            if d.is_dir()
                && d.file_name()
                    .and_then(|v| v.to_str())
                    .is_some_and(valid_code)
                && !d.join("player_override.flag").is_file()
            {
                remaining = true
            }
        }
        if !remaining {
            fs::create_dir_all(self.data())?;
            let t = Temp(temp(&marker));
            fs::write(&t.0, marker_text)?;
            fs::rename(&t.0, marker)?;
        }
        Ok(packed.len())
    }
}
static MIGRATION_GATE: Mutex<()> = Mutex::new(());
