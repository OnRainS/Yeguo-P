use std::{fs, io::Write};
use yeguo_diy_manage_batch::{BatchCandidate, scan};
#[test]
fn package_marker_delegates_to_the_authoritative_adapter_instead_of_extracting_pngs() {
    let root = std::env::temp_dir().join(format!("ye-diy-scan-{}", uuid::Uuid::new_v4().simple()));
    fs::create_dir_all(&root).unwrap();
    let package = root.join("package.zip");
    let mut archive = zip::ZipWriter::new(fs::File::create(&package).unwrap());
    for name in ["data.json", "unsafe/other.png"] {
        archive
            .start_file(name, zip::write::SimpleFileOptions::default())
            .unwrap();
        archive
            .write_all(b"not a real H5 package; port test only")
            .unwrap();
    }
    archive.finish().unwrap();
    let temp = root.join("preview");
    let mut dispatched = 0;
    let result = scan([package.clone(), package.clone()], &temp, |path, target| {
        dispatched += 1;
        assert_eq!(path, package);
        assert_eq!(target, temp);
        Ok(vec![BatchCandidate {
            path: target.join("adapter-extraction.png"),
            name: "adapter candidate".into(),
            part: Some("hair".into()),
            sex: Some(2),
            source: path.to_string_lossy().into_owned(),
            package_path: Some(path.to_path_buf()),
            package_code: Some("f_hair123".into()),
            yg_code: None,
            render_settings: None,
            auto_generated_action_poses: false,
        }])
    })
    .unwrap();
    assert_eq!(dispatched, 1);
    assert_eq!(result.len(), 1);
    assert!(result[0].package_path.is_some());
    assert_eq!(fs::read_dir(&temp).unwrap().count(), 0);
    fs::remove_dir_all(root).unwrap();
}
