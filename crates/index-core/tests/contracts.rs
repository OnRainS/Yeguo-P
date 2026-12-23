use yeguo_resource_index_core::*;
struct P {
    cache: NameCache,
    calls: Vec<NameSource>,
    saved: Option<NameCache>,
}
impl NamePort for P {
    fn cancelled(&self) -> bool {
        false
    }
    fn load_cache(&mut self) -> NameCache {
        self.cache.clone()
    }
    fn fetch_names(&mut self, source: NameSource, _: &str) -> Outcome<Names> {
        self.calls.push(source);
        if source == NameSource::Prop {
            Err(RetryError::Http(None, TransportError::General).into())
        } else {
            Ok([
                ("1".into(), "new item".into()),
                ("2".into(), "fallback".into()),
            ]
            .into())
        }
    }
    fn save_cache(&mut self, c: &NameCache) -> Outcome<()> {
        self.saved = Some(c.clone());
        Ok(())
    }
}
#[test]
fn matching_large_prop_cache_skips_item_and_write() {
    let names = (1..=1001).map(|i| (i.to_string(), "n".into())).collect();
    let mut p = P {
        cache: NameCache {
            prop: SourceCache {
                hash: Some("PROP".into()),
                names: Some(names),
            },
            item: SourceCache::default(),
        },
        calls: vec![],
        saved: None,
    };
    let n = load_names(
        &mut p,
        &Manifest::parse("config/propConfig.json,prop\nconfig/itemConfig.json,item"),
    )
    .unwrap();
    assert_eq!(n.len(), 1001);
    assert!(p.calls.is_empty());
    assert!(p.saved.is_none());
}
#[test]
fn failed_prop_refresh_keeps_old_priority_over_new_item() {
    let mut p = P {
        cache: NameCache {
            prop: SourceCache {
                hash: Some("old".into()),
                names: Some([("1".into(), "old prop".into())].into()),
            },
            item: SourceCache::default(),
        },
        calls: vec![],
        saved: None,
    };
    let n = load_names(
        &mut p,
        &Manifest::parse("config/propConfig.json,prop\nconfig/itemConfig.json,item"),
    )
    .unwrap();
    assert_eq!(n["1"], "old prop");
    assert_eq!(n["2"], "fallback");
    assert_eq!(p.calls, [NameSource::Prop, NameSource::Item]);
    let c = p.saved.unwrap();
    assert_eq!(c.prop.hash.as_deref(), Some("old"));
    assert_eq!(c.item.hash.as_deref(), Some("item"));
}
struct Config {
    saved: bool,
}
impl ConfigPort for Config {
    fn cancelled(&self) -> bool {
        true
    }
    fn load_valid(&mut self, _: &str) -> Option<String> {
        None
    }
    fn fetch_valid(&mut self, _: &str) -> Outcome<String> {
        Ok("[]".into())
    }
    fn save_pair(&mut self, _: &str, _: &str) -> Outcome<()> {
        self.saved = true;
        Ok(())
    }
}
#[test]
fn cancellation_between_fetch_and_commit_keeps_cache() {
    let mut p = Config { saved: false };
    assert_eq!(load_config(&mut p, "hash"), Err(TaskError::Cancelled));
    assert!(!p.saved);
}
