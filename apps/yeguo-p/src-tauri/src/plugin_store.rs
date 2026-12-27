use serde::{Deserialize, Serialize};
use std::{collections::BTreeMap, fs, io::ErrorKind, path::PathBuf};
use yeguo_storage_fs::atomic;

const SCHEMA: u64 = 1;

#[derive(Deserialize, Serialize)]
#[serde(deny_unknown_fields)]
struct PluginSettings {
    schema: u64,
    states: BTreeMap<String, bool>,
}

pub struct PluginStore {
    settings_dir: PathBuf,
}

impl PluginStore {
    pub fn new(settings_dir: PathBuf) -> Self {
        Self { settings_dir }
    }

    fn path(&self) -> PathBuf {
        self.settings_dir.join("backend-plugins.json")
    }

    pub fn load(&self) -> Result<Option<BTreeMap<String, bool>>, String> {
        let bytes = match fs::read(self.path()) {
            Ok(bytes) => bytes,
            Err(err) if err.kind() == ErrorKind::NotFound => return Ok(None),
            Err(err) => return Err(format!("读取插件配置失败：{err}")),
        };
        // Serde also accepts positional arrays for structs. Only JSON objects are valid here.
        if bytes.iter().find(|b| !b.is_ascii_whitespace()) != Some(&b'{') {
            return Err("插件配置必须是 JSON 对象".into());
        }
        let settings: PluginSettings =
            serde_json::from_slice(&bytes).map_err(|err| format!("插件配置格式错误：{err}"))?;
        if settings.schema != SCHEMA {
            return Err(format!("不支持的插件配置版本：{}", settings.schema));
        }
        Ok(Some(settings.states))
    }

    pub fn save(&self, states: &BTreeMap<String, bool>) -> Result<(), String> {
        let json = serde_json::to_string_pretty(&PluginSettings {
            schema: SCHEMA,
            states: states.clone(),
        })
        .map_err(|err| format!("序列化插件配置失败：{err}"))?;
        fs::create_dir_all(&self.settings_dir)
            .map_err(|err| format!("创建插件配置目录失败：{err}"))?;
        // Revalidate on every save, even when startup used fallback defaults.
        self.load()?;
        atomic::write(&self.path(), &json, false).map_err(|err| format!("保存插件配置失败：{err}"))
    }
}

#[cfg(all(test, windows))]
mod tests {
    use super::*;

    struct Fixture(PluginStore);

    impl Fixture {
        fn new(name: &str) -> Self {
            let dir = PathBuf::from(r"F:\Rust\YeGuoRustBuild\target-ui")
                .join(format!("plugin-store-{name}-{}", std::process::id()));
            fs::create_dir(&dir).unwrap();
            Self(PluginStore::new(dir))
        }
    }

    impl Drop for Fixture {
        fn drop(&mut self) {
            let _ = fs::remove_file(self.0.path());
            let _ = fs::remove_dir(&self.0.settings_dir);
        }
    }

    #[test]
    fn missing_roundtrip_and_replace() {
        let fixture = Fixture::new("roundtrip");
        let store = &fixture.0;
        assert_eq!(store.load().unwrap(), None);
        let states = BTreeMap::from([("a".into(), true), ("b".into(), false)]);
        store.save(&states).unwrap();
        assert_eq!(store.load().unwrap(), Some(states));
        store.save(&BTreeMap::new()).unwrap();
        assert_eq!(store.load().unwrap(), Some(BTreeMap::new()));
    }

    #[test]
    fn invalid_or_future_settings_are_preserved() {
        let fixture = Fixture::new("preserve");
        let store = &fixture.0;
        for original in [
            "{",
            "[1,{}]",
            r#"{"schema":1}"#,
            r#"{"schema":1,"states":{"a":1}}"#,
            r#"{"schema":2,"states":{}}"#,
        ] {
            fs::write(store.path(), original).unwrap();
            assert!(store.load().is_err());
            assert!(store.save(&BTreeMap::new()).is_err());
            assert_eq!(fs::read_to_string(store.path()).unwrap(), original);
        }
    }
}
