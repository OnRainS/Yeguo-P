//! Executable composition acceptance fixture. Intentionally no real browser/game/bridge.
use std::{fs, io, path::PathBuf, sync::Arc};
use yeguo_appearance::{Outfit, parse};
use yeguo_light_browser_port::Channel;
use yeguo_light_core::{Source, VirtualAppearance};
use yeguo_light_dress_flow::{DressFiles, Selection, cached_preview, preview_path};
use yeguo_light_paths::LightDirectories;
use yeguo_light_preview::NativeIndex;
use yeguo_light_preview_bridge::{PreviewPaths, prepare};
use yeguo_light_runtime_contract as runtime;
use yeguo_light_session_port::{
    self as session, DispatchError, EditorLease, GateError, LocalAppearancePort,
    LocalOutfitRequest, SessionProjection, Slots, Snapshot,
};
use yeguo_light_viewport as viewport;
/// This test sink proves dispatch reaches the public boundary, never pretends to implement/apply a game action.
struct UnavailableBridgeProbe {
    snapshot: Snapshot,
    attempted: Vec<LocalOutfitRequest>,
}
impl LocalAppearancePort for UnavailableBridgeProbe {
    type Error = &'static str;
    fn snapshot(&self) -> Snapshot {
        self.snapshot
    }
    fn read_original(&mut self, _: EditorLease) -> Result<Option<Slots>, Self::Error> {
        Err("PrivateBridgeUnavailable")
    }
    fn read_effective(&mut self, _: EditorLease) -> Result<Option<Slots>, Self::Error> {
        Err("PrivateBridgeUnavailable")
    }
    fn apply_local_outfit(&mut self, request: LocalOutfitRequest) -> Result<(), Self::Error> {
        // Only a recorded attempt; never interpreted as applied success.
        session::authorize(request.lease(), self.snapshot).map_err(|_| "StaleFixtureLease")?;
        self.attempted.push(request);
        Err("PrivateBridgeUnavailable")
    }
}
fn main() -> Result<(), Box<dyn std::error::Error>> {
    let fixture = PathBuf::from(
        std::env::args_os()
            .nth(1)
            .ok_or("explicit fixture directory required")?,
    );
    if fs::read_to_string(fixture.join(".light-synthetic-fixture"))?.trim()
        != "YEGUO_LIGHT_SYNTHETIC_ONLY"
    {
        return Err("not a synthetic fixture".into());
    }
    let base = fixture.join("base");
    let directories = LightDirectories::from_data(fixture.join("data"));
    let names = runtime::instance_names(&runtime::windows::full_path(
        base.to_str().ok_or("invalid fixture path")?,
    )?);
    let instance = runtime::windows::Instance::claim(&names)?;
    assert!(instance.is_primary());
    let activation = instance.create_activation(&names)?;
    assert!(runtime::windows::signal(&names)?);
    assert!(activation.wait(1000)?);
    assert!(!activation.wait(0)?);
    let cfg = runtime::flash_plan(
        &base,
        &directories.browser,
        &directories.logs,
        &base.join("fixture.exe"),
        |_| Ok("34,0,0,330".into()),
    )?;
    assert_eq!(cfg.command_line_args["ppapi-flash-version"], "34.0.0.330");
    assert_eq!(cfg.command_line_args["enable-system-flash"], "0");
    let mut projection = SessionProjection::default();
    projection.begin_connection();
    projection.bind_actor(101).unwrap();
    let mut port = UnavailableBridgeProbe {
        snapshot: Snapshot {
            connection_generation: 1,
            running: true,
            can_apply_local_outfit: true,
            actor: projection.scoped.actor(),
        },
        attempted: Vec::new(),
    };
    let lease = session::open_editor(port.snapshot()).unwrap();
    let store = DressFiles {
        root: &directories.personal,
        actor: lease.actor(),
    };
    let slots = [0, 1, 0, 0, 0, 0, 0, 0, 0, 0];
    let outfit = Outfit {
        slots,
        sex: 1,
        face: 1,
        variants: [0; 10],
    };
    let share = outfit.share(false).unwrap();
    store.save_new("synthetic-outfit", &share)?;
    assert_eq!(
        store
            .save_new("synthetic-outfit", &share)
            .unwrap_err()
            .kind(),
        io::ErrorKind::AlreadyExists
    );
    let loaded =
        yeguo_light_files::load_share(&directories.personal, lease.actor(), "synthetic-outfit")?;
    assert_eq!(loaded, share);
    let parsed = parse(&loaded).unwrap();
    assert_eq!(parsed.slots, slots);
    let mut selection = Selection::default();
    let generation = selection.refresh();
    selection.select("synthetic-outfit");
    let preview = prepare(
        &PreviewPaths {
            base: base.clone(),
            resource_root: directories.data.join("Resources"),
            preview_cache: directories.cache.join("PreviewAssets"),
            game_assets: directories.cache.join("GameAssets"),
        },
        Arc::new(NativeIndex::open(directories.browser.join("Cache"))),
        parsed.slots,
        parsed.variants,
    )?;
    let rgba = preview.png.ok_or("actual local preview missing")?;
    assert!(
        preview.pending_downloads.is_empty(),
        "offline fixture should not request download"
    );
    let reference = image::open(fixture.join("original-csharp.png"))?.into_rgba8();
    assert_eq!(
        rgba, reference,
        "must retain actual frozen WPF preview pixels"
    );
    let png_path = preview_path(&directories.cache, &loaded);
    fs::create_dir_all(png_path.parent().unwrap())?;
    rgba.save(&png_path)?;
    assert_eq!(cached_preview(&png_path), Some(reference));
    assert!(selection.is_current(generation));
    assert_eq!(
        session::apply(&mut port, lease, &parsed.slots),
        Err(DispatchError::Adapter("PrivateBridgeUnavailable"))
    );
    assert_eq!(port.attempted.len(), 1);
    let attempt = &port.attempted[0];
    assert_eq!(attempt.source(), session::SOURCE);
    assert_eq!(attempt.lease(), lease);
    assert_eq!(*attempt.slots(), slots);
    assert_eq!(
        session::read_original(&mut port, lease),
        Err(DispatchError::Adapter("PrivateBridgeUnavailable"))
    );
    assert_eq!(
        session::read_effective(&mut port, lease),
        Err(DispatchError::Adapter("PrivateBridgeUnavailable"))
    );
    // Explicit fixture observations, not claimed outputs of the unavailable bridge.
    projection
        .scoped
        .ledger
        .observe("fixture", "appearance", "fixture-original", Source::Server)
        .unwrap();
    projection
        .scoped
        .ledger
        .observe(
            "fixture",
            "appearance",
            "fixture-preview",
            Source::LocalPresentation,
        )
        .unwrap();
    assert_eq!(
        projection
            .scoped
            .ledger
            .get("fixture", "appearance", Source::Server)
            .unwrap()
            .unwrap()
            .value,
        "fixture-original"
    );
    projection
        .virtual_world
        .set(VirtualAppearance::new("fixture".into(), Default::default()).unwrap());
    // Same actor reconnect must invalidate a stale lease even when actor ID did not change.
    projection.begin_connection();
    projection.bind_actor(101).unwrap();
    port.snapshot.connection_generation = 2;
    selection.refresh();
    assert!(!selection.is_current(generation));
    assert_eq!(
        session::apply(&mut port, lease, &slots),
        Err(DispatchError::Gate(GateError::StaleEditor))
    );
    assert!(projection.virtual_world.get("fixture").is_none());
    assert_eq!(projection.scoped.ledger.snapshot(Source::Server).count(), 0);
    assert_eq!(
        projection
            .scoped
            .ledger
            .snapshot(Source::LocalPresentation)
            .count(),
        0
    );
    // New actor may have new storage, never reads previous actor's saved dress by default.
    projection.begin_connection();
    projection.bind_actor(202).unwrap();
    port.snapshot.connection_generation = 3;
    port.snapshot.actor = projection.scoped.actor();
    let next = session::open_editor(port.snapshot()).unwrap();
    assert_eq!(
        session::apply(&mut port, lease, &slots),
        Err(DispatchError::Gate(GateError::StaleEditor))
    );
    assert_eq!(
        yeguo_light_files::list(&directories.personal, next.actor())?,
        Vec::<String>::new()
    );
    assert_eq!(
        yeguo_light_files::load_share(&directories.personal, 101, "synthetic-outfit")?,
        share
    );
    port.snapshot.running = false;
    port.snapshot.can_apply_local_outfit = false;
    assert_eq!(
        session::apply(&mut port, next, &slots),
        Err(DispatchError::Gate(GateError::NoCapability))
    );
    assert_eq!(
        port.attempted.len(),
        1,
        "stale/disconnected requests must not reach boundary"
    );
    let routes = [
        (
            Channel::Official,
            "www.picatown.com",
            "/info/",
            Some(viewport::Filter::Official),
            false,
        ),
        (
            Channel::Qq,
            "game.qzone.qq.com",
            "/1105053800",
            Some(viewport::Filter::Qq),
            true,
        ),
        (
            Channel::C4399,
            "my.4399.com",
            "/yxpkt/",
            Some(viewport::Filter::C4399),
            false,
        ),
        (Channel::C7k7k, "news.7k7k.com", "/pkt/", None, true),
        (
            Channel::C2144,
            "web.2144.cn",
            "/pkt",
            Some(viewport::Filter::C2144 { post: false }),
            true,
        ),
    ];
    let non_game = b"<html><head></head><body>fixture</body></html>";
    assert!(!viewport::rewrite(non_game, viewport::Filter::Official).applied);
    let html = br#"<html><head></head><body><div id="home" class="game picatown-front-test-shell"><div id="runtimePlayViewport"><div id="panelFlash"></div><div id="panelH5"></div><div id="pkt-login-mask"></div><div id="pkt-agreement-mask"></div></div></div></body></html>"#;
    let mut rewritten = 0;
    for (channel, host, path, expected, is_partner) in routes {
        let endpoint = channel.endpoint();
        assert_eq!(endpoint, format!("https://{host}{path}"));
        let uri = viewport::UriParts {
            scheme: "https",
            host,
            absolute_path: path,
            default_port: true,
            has_user_info: false,
        };
        assert_eq!(viewport::partner(uri), is_partner);
        let meta = |full| viewport::ResponseMeta {
            uri,
            original_url: endpoint,
            method: "GET",
            status: 200,
            mime: "text/html",
            content_length: Some(html.len() as i64),
            show_full: full,
        };
        let filter = viewport::select_filter(meta(false));
        assert_eq!(filter, expected);
        assert_eq!(viewport::select_filter(meta(true)), None);
        if let Some(filter) = filter {
            let change = viewport::rewrite(html, filter);
            assert!(change.applied);
            rewritten += 1;
        }
    }
    println!(
        "{}",
        serde_json::json!({
        "composition":"PASS","fixture_only":true,"actual_win32_activation":true,"flash_config_plan":true,
        "saved_read_exact":true,"duplicate_rejected":true,"actual_csharp_rgba_pixel_equal":15000,
        "preview_cache_round_trip":true,"public_local_apply_attempts":port.attempted.len(),
        "private_bridge_outcome":"UNAVAILABLE_NOT_APPLIED","stale_or_disconnected_rejected":3,
        "ledger_and_virtual_reset":true,"actor_storage_isolated":true,"channel_routes":routes.len(),
        "response_rewrites":rewritten,"seven_k_seven_k":"frame-script pending real host","show_full_no_filter":routes.len()
        })
    );
    Ok(())
}
