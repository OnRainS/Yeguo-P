use super::*;
#[derive(Debug, Clone, Copy, PartialEq, Eq, Default)]
pub struct MigrationResult {
    pub repaired: u32,
    pub complete: bool,
}
pub trait MigrationPort {
    fn cancelled(&self) -> bool;
    fn migration_marker_exists(&mut self) -> Outcome<bool>;
    fn enter_migration(&mut self) -> Outcome<()>;
    fn exit_migration(&mut self);
    fn write_migration_marker(&mut self) -> Outcome<()>;
    fn ensure_paths(&mut self) -> Outcome<()>;
    fn folder_exists(&mut self, r: &CostumeRecord) -> Outcome<bool>;
    fn enter_costume(&mut self, r: &CostumeRecord) -> Outcome<()>;
    fn exit_costume(&mut self, r: &CostumeRecord);
    fn player_override(&mut self, r: &CostumeRecord) -> Outcome<bool>;
    fn zip_exists(&mut self, r: &CostumeRecord) -> Outcome<bool>;
    fn needs_animation_repair(&mut self, r: &CostumeRecord) -> Outcome<bool>;
    fn repair(&mut self, r: &CostumeRecord) -> Outcome<bool>;
    fn catalog_nonempty(&mut self, r: &CostumeRecord) -> Outcome<bool>;
}
pub fn migrate_previews<P: MigrationPort>(
    p: &mut P,
    records: Option<&[CostumeRecord]>,
) -> Outcome<MigrationResult> {
    let Some(records) = records else {
        return Ok(MigrationResult::default());
    };
    if p.migration_marker_exists()? {
        return Ok(MigrationResult::default());
    }
    p.enter_migration()?;
    let result = (|| {
        if p.migration_marker_exists()? {
            return Ok(MigrationResult::default());
        }
        let r = repair_incremental(p, records)?;
        if r.complete {
            p.write_migration_marker()?
        }
        Ok(r)
    })();
    p.exit_migration();
    result
}
pub fn repair_incremental<P: MigrationPort>(
    p: &mut P,
    records: &[CostumeRecord],
) -> Outcome<MigrationResult> {
    p.ensure_paths()?;
    let mut result = MigrationResult {
        repaired: 0,
        complete: true,
    };
    for r in records {
        if p.cancelled() {
            return Err(TaskError::Cancelled);
        }
        if !p.folder_exists(r)? {
            continue;
        }
        p.enter_costume(r)?;
        let run = (|| {
            if p.player_override(r)? || !p.zip_exists(r)? {
                return Ok(());
            }
            let needed = match p.needs_animation_repair(r) {
                Ok(v) => v,
                Err(TaskError::Failed(RetryError::LocalIo | RetryError::InvalidData)) => {
                    result.complete = false;
                    return Ok(());
                }
                Err(e) => return Err(e),
            };
            if needed {
                if p.repair(r)? && p.catalog_nonempty(r)? {
                    result.repaired += 1
                } else {
                    result.complete = false
                }
            }
            Ok(())
        })();
        p.exit_costume(r);
        run?;
    }
    Ok(result)
}
