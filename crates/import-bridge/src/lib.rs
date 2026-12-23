pub mod diy;
use std::{
    io,
    path::{Path, PathBuf},
    thread::JoinHandle,
};
use yeguo_import_fs::{
    core::RegistryRecord,
    import::{self, BundleResult, ImportResult, Manifest, Processor},
    overrides::{self, PackPort, RestoreOutcome},
    paths::ResourcePaths,
};
use yeguo_resource_pack::PackStore;
use yeguo_storage_fs::{
    managed::{self, OfficialArchivePort},
    paths as safe,
};

/// Host supplies the one already-started startup migration, or explicitly
/// reports no pending migration. Imports never launch a surprise disk migration.
pub trait MigrationFence {
    fn wait(&mut self) -> io::Result<()>;
}
#[derive(Default)]
pub struct Ready;
impl MigrationFence for Ready {
    fn wait(&mut self) -> io::Result<()> {
        Ok(())
    }
}
pub struct BackgroundMigration {
    task: Option<JoinHandle<io::Result<usize>>>,
    failure: Option<String>,
}
impl BackgroundMigration {
    pub fn new(task: JoinHandle<io::Result<usize>>) -> Self {
        Self {
            task: Some(task),
            failure: None,
        }
    }
}
impl MigrationFence for BackgroundMigration {
    fn wait(&mut self) -> io::Result<()> {
        if let Some(task) = self.task.take()
            && let Err(e) = task
                .join()
                .map_err(|_| io::Error::other("Pack migration panicked"))
                .and_then(|r| r)
        {
            self.failure = Some(e.to_string())
        }
        if let Some(failure) = &self.failure {
            Err(io::Error::other(failure.clone()))
        } else {
            Ok(())
        }
    }
}
pub struct PackAdapter<F> {
    pub store: PackStore,
    pub fence: F,
    legacy: Vec<PathBuf>,
}
impl<F> PackAdapter<F> {
    pub fn new(store: PackStore, fence: F, legacy: Vec<PathBuf>) -> Self {
        Self {
            store,
            fence,
            legacy,
        }
    }
    pub fn from_paths(paths: &ResourcePaths, temp: &Path, fence: F) -> Self {
        let legacy = vec![
            paths.app.join("cache/h5_costumes"),
            paths.source.join("cache/h5_costumes"),
            paths.source.join("Assets/CostumeSamples"),
        ];
        Self::new(PackStore::new(&paths.root, temp), fence, legacy)
    }
}
impl<F: MigrationFence> PackPort for PackAdapter<F> {
    fn await_migration(&mut self) -> io::Result<()> {
        self.fence.wait()
    }
    fn packed(&self, code: &str) -> bool {
        self.store.is_packed(code)
    }
    fn materialized_directory(&mut self, code: &str) -> io::Result<PathBuf> {
        safe::reject_link_ancestors(&self.store.root)?;
        safe::reject_link_ancestors(&self.store.materialized_root)?;
        self.store.materialize_directory(code)
    }
    fn contains(&self, code: &str, file: &str) -> bool {
        if self.store.contains_entry(code, file) {
            return true;
        }
        if self.store.override_exists(code) {
            return false;
        }
        if !yeguo_resource_pack::address::valid_code(code)
            || !yeguo_resource_pack::address::safe_entry(file)
        {
            return false;
        }
        self.legacy
            .iter()
            .map(|root| root.join(code).join(file))
            .any(|p| safe::reject_link_ancestors(&p).is_ok() && p.is_file())
    }
}
impl<F: MigrationFence> OfficialArchivePort for PackAdapter<F> {
    fn packed(&self, code: &str) -> bool {
        self.store.is_packed(code)
    }
    fn remove_packed_archive(&mut self, code: &str, authoritative_hash: &str) -> io::Result<bool> {
        self.fence.wait()?;
        if self.store.override_exists(code) {
            return Ok(false);
        }
        self.store
            .remove_entry(code, "asset.zip", Some(authoritative_hash))
    }
    fn md5(&self, path: &Path) -> io::Result<String> {
        managed::md5_file(path)
    }
}
/// DIY allocation and serialization are a separate library's responsibility.
pub trait DiyRoutes {
    fn single(
        &mut self,
        input: &Path,
        manifest: &Manifest,
        paths: &ResourcePaths,
        official: &[RegistryRecord],
    ) -> io::Result<String>;
    fn bundle(
        &mut self,
        input: &Path,
        paths: &ResourcePaths,
        official: &[RegistryRecord],
    ) -> io::Result<BundleResult>;
    fn drain_warnings(&mut self) -> Vec<String> {
        vec![]
    }
}
pub struct NoDiy;
impl DiyRoutes for NoDiy {
    fn single(
        &mut self,
        _: &Path,
        _: &Manifest,
        _: &ResourcePaths,
        _: &[RegistryRecord],
    ) -> io::Result<String> {
        Err(io::Error::new(
            io::ErrorKind::Unsupported,
            "DIY route not connected",
        ))
    }
    fn bundle(
        &mut self,
        _: &Path,
        _: &ResourcePaths,
        _: &[RegistryRecord],
    ) -> io::Result<BundleResult> {
        Err(io::Error::new(
            io::ErrorKind::Unsupported,
            "DIY route not connected",
        ))
    }
}
pub struct H5Processor<D> {
    pub diy: D,
}
impl<D: DiyRoutes> Processor for H5Processor<D> {
    fn image(
        &mut self,
        input: &Path,
        code: &str,
        part: &str,
        output: &Path,
        mask: bool,
    ) -> io::Result<()> {
        safe::reject_link_ancestors(output)?;
        yeguo_h5_package::process_loose_image(input, code, part, output, mask)
    }
    fn zip(
        &mut self,
        input: &Path,
        code: &str,
        part: &str,
        output: &Path,
        mask: bool,
    ) -> io::Result<()> {
        safe::reject_link_ancestors(output)?;
        yeguo_h5_package::process_official_zip_to_dir(input, code, part, output, mask, None)
    }
    fn diy_h5(
        &mut self,
        input: &Path,
        manifest: &Manifest,
        paths: &ResourcePaths,
        official: &[RegistryRecord],
    ) -> io::Result<String> {
        self.diy.single(input, manifest, paths, official)
    }
    fn diy_bundle(
        &mut self,
        input: &Path,
        paths: &ResourcePaths,
        official: &[RegistryRecord],
    ) -> io::Result<BundleResult> {
        self.diy.bundle(input, paths, official)
    }
}
/// Exclusive mutable service is the resource-import transaction owner.
pub struct ResourceImport<F, D> {
    pub paths: ResourcePaths,
    pub pack: PackAdapter<F>,
    pub processor: H5Processor<D>,
}
impl<F: MigrationFence, D: DiyRoutes> ResourceImport<F, D> {
    pub fn new(paths: ResourcePaths, temp: &Path, fence: F, diy: D) -> Self {
        let pack = PackAdapter::from_paths(&paths, temp, fence);
        Self {
            paths,
            pack,
            processor: H5Processor { diy },
        }
    }
    pub fn conflicts(&self, files: &[PathBuf]) -> Vec<(String, bool)> {
        import::preview_conflicts(&self.paths, &self.pack, files)
    }
    pub fn import(
        &mut self,
        files: &[PathBuf],
        external_roots: &[PathBuf],
    ) -> io::Result<ImportResult> {
        // Also fence DIY routes and no-code import copies, avoiding concurrent startup writes.
        self.pack.fence.wait()?;
        let mut result = import::import_files(
            &self.paths,
            &mut self.pack,
            &mut self.processor,
            files,
            external_roots,
        )?;
        result.messages.extend(self.processor.diy.drain_warnings());
        Ok(result)
    }
    pub fn overrides(&self) -> io::Result<Vec<String>> {
        overrides::list(&self.paths)
    }
    pub fn restore(&mut self, code: &str) -> io::Result<RestoreOutcome> {
        self.pack.fence.wait()?;
        overrides::restore(&self.paths, code)
    }
}
