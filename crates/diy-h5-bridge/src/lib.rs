use std::{fs, io, path::Path};
use yeguo_diy_core::{self as diy, Garment};
use yeguo_diy_files::{
    self as files,
    import::{self, Processor, Request},
};
use yeguo_h5_package as h5;

/// Adapter wiring only: immutable DIY ID and metadata decisions stay in diy-core,
/// transaction/persistence in diy-files, actual package and raster behavior in H5.
pub struct H5Processor;
pub fn bundle_item(g: &Garment) -> h5::BundleItem {
    h5::BundleItem {
        id: g.id,
        serial: g.serial,
        sex: g.sex,
        part: g.part.clone(),
        name: g.name.clone(),
        yg_code: g.yg_code.clone(),
        cover_head: g.render.cover_head,
        display_template: g.render.display_template,
        use_mask: g.render.use_mask,
        motion_name: g.render.motion_name.clone(),
        animation_durations: g.animation_durations.clone(),
        auto_generated_action_poses: g.auto_generated_action_poses,
        code: diy::code(g),
        workshop_yg_code: diy::public_code(g),
    }
}
impl Processor for H5Processor {
    fn supported_image(&mut self, png: &Path, part: &str) -> io::Result<bool> {
        Ok(h5::is_supported_image(&fs::read(png)?, part))
    }
    fn process_loose(
        &mut self,
        png: &Path,
        code: &str,
        part: &str,
        destination: &Path,
        use_mask: bool,
    ) -> io::Result<()> {
        h5::process_loose_image(png, code, part, destination, use_mask)
    }
    fn process_package(
        &mut self,
        zip: &Path,
        code: &str,
        part: &str,
        destination: &Path,
        use_mask: bool,
        source_code: Option<&str>,
    ) -> io::Result<()> {
        h5::process_official_zip_to_dir(zip, code, part, destination, use_mask, source_code)
    }
    fn create_single_package(
        &mut self,
        entry: &Garment,
        costumes: &Path,
        destination: &Path,
    ) -> io::Result<()> {
        h5::create_single_package(&bundle_item(entry), costumes, destination)
    }
}
pub fn import_h5(req: Request<'_>) -> io::Result<Garment> {
    import::import(&mut H5Processor, req)
}
pub fn fill_missing_official_names_h5(
    data: &Path,
    costumes: &Path,
    index: &Path,
) -> io::Result<usize> {
    files::fill_missing_official_names(data, costumes, index, |path| {
        h5::read_package_path(path).map(|info| info.code)
    })
}
pub fn export_bundle(items: &[Garment], costumes: &Path, out: &Path) -> io::Result<()> {
    h5::export_bundle(
        &items.iter().map(bundle_item).collect::<Vec<_>>(),
        costumes,
        out,
    )
}
