//! Thin concrete host adapter: reuses canonical native IPC instead of reimplementing protocol.
use std::{io, path::Path};
use yeguo_editor_fs::bridge::Bridge;
pub struct AnimationBridge<'a> {
    pub bridge: &'a Bridge,
}
impl yeguo_studio_custom_publish::animation::Bridge for AnimationBridge<'_> {
    fn directory(&self) -> &Path {
        self.bridge.directory()
    }
    fn select_frame(&mut self, one_based: i32) -> io::Result<()> {
        if one_based <= 0 {
            return Err(io::Error::new(
                io::ErrorKind::InvalidInput,
                "frame must be one-based",
            ));
        }
        self.bridge.send("frame", &one_based.to_string(), None)
    }
    fn snapshot(&mut self) -> io::Result<()> {
        self.bridge.send("snapshot", "", None)
    }
    fn revision(&mut self) -> io::Result<i64> {
        self.bridge
            .read()
            .map(|s| s.revision)
            .ok_or_else(|| io::Error::other("missing native state"))
    }
}
#[cfg(test)]
mod tests {
    use super::*;
    use std::{fs, thread, time::Duration};
    use uuid::Uuid;
    use yeguo_studio_custom_publish::animation::Bridge as AnimationPort;
    #[test]
    fn actual_file_bridge_adapter() {
        let root = std::env::temp_dir().join(Uuid::new_v4().simple().to_string());
        fs::create_dir(&root).unwrap();
        let project = root.join("project.ase");
        fs::write(&project, "synthetic").unwrap();
        let bridge =
            Bridge::create(&root.join("sessions"), &project, false, std::process::id()).unwrap();
        let dir = bridge.directory().to_owned();
        let peer = thread::spawn(move || {
            let mut prev = String::new();
            let mut rows = vec![];
            for rev in 1..=2 {
                let (id, command, arg) = loop {
                    if let Ok(s) = fs::read_to_string(dir.join("request.txt")) {
                        let p = s.lines().collect::<Vec<_>>();
                        if p.len() >= 2 && p[0] != prev {
                            break (
                                p[0].to_owned(),
                                p[1].to_owned(),
                                p.get(2).unwrap_or(&"").to_string(),
                            );
                        }
                    }
                    thread::sleep(Duration::from_millis(5));
                };
                prev = id.clone();
                rows.push((command, arg));
                if rev == 2 {
                    fs::create_dir(dir.join("snapshot-2")).unwrap();
                }
                yeguo_storage_fs::atomic::write_protocol(
                    &dir.join("state.txt"),
                    &format!("YEGUO-BRIDGE-1\n{rev}\n0\n{id}\n\nLayer 1\n"),
                )
                .unwrap();
            }
            rows
        });
        let mut adapter = AnimationBridge { bridge: &bridge };
        assert!(adapter.select_frame(0).is_err());
        adapter.select_frame(3).unwrap();
        adapter.snapshot().unwrap();
        assert_eq!(adapter.revision().unwrap(), 2);
        assert!(adapter.directory().join("snapshot-2").is_dir());
        assert_eq!(
            peer.join().unwrap(),
            [("frame".into(), "3".into()), ("snapshot".into(), "".into())]
        );
        fs::remove_dir_all(root).unwrap();
    }
}
