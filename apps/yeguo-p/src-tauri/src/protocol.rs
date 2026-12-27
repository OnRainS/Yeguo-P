use tauri::{
    Manager, UriSchemeContext,
    http::{Request, Response, StatusCode},
};

use crate::worker::AppWorker;

pub struct FaceRoots(pub [std::path::PathBuf; 2]);

fn query_param<'a>(query: &'a str, key: &str) -> Option<&'a str> {
    query.split('&').find_map(|pair| {
        let (k, v) = pair.split_once('=')?;
        (k == key).then_some(v)
    })
}

fn png_response(bytes: Vec<u8>, cache_control: &str) -> Response<Vec<u8>> {
    Response::builder()
        .status(StatusCode::OK)
        .header("Content-Type", "image/png")
        .header("Cache-Control", cache_control)
        .header("Access-Control-Allow-Origin", "*")
        .body(bytes)
        .unwrap_or_else(|_| Response::new(Vec::new()))
}

fn error_response(status: StatusCode, msg: &str) -> Response<Vec<u8>> {
    Response::builder()
        .status(status)
        .header("Content-Type", "text/plain; charset=utf-8")
        .header("Access-Control-Allow-Origin", "*")
        .body(msg.as_bytes().to_vec())
        .unwrap_or_else(|_| Response::new(Vec::new()))
}

pub fn handle_yeguo_protocol<R: tauri::Runtime>(
    ctx: UriSchemeContext<'_, R>,
    request: Request<Vec<u8>>,
) -> Response<Vec<u8>> {
    let Some(worker) = ctx.app_handle().try_state::<AppWorker>() else {
        return error_response(StatusCode::SERVICE_UNAVAILABLE, "AppWorker not ready");
    };

    let uri = request.uri();
    let path = uri.path().trim_start_matches('/');
    let query = uri.query().unwrap_or("");

    if let Some(id_str) = path.strip_prefix("thumb/") {
        let Ok(id) = id_str.parse::<i32>() else {
            return error_response(StatusCode::BAD_REQUEST, "invalid garment id");
        };
        let native = query_param(query, "native")
            .is_some_and(|v| v == "1" || v.eq_ignore_ascii_case("true"));
        if native {
            return match worker.render_thumbnail(id, 0, 0) {
                Ok(bytes) => png_response(bytes, "public, max-age=3600"),
                Err(e) => error_response(StatusCode::NOT_FOUND, &e),
            };
        }
        let w = query_param(query, "w")
            .and_then(|v| v.parse::<u32>().ok())
            .unwrap_or(96);
        let h = query_param(query, "h")
            .and_then(|v| v.parse::<u32>().ok())
            .unwrap_or(96);
        return match worker.render_thumbnail(id, w, h) {
            Ok(bytes) => png_response(bytes, "public, max-age=3600"),
            Err(e) => error_response(StatusCode::NOT_FOUND, &e),
        };
    }

    if let Some(face) = path
        .strip_prefix("expression/")
        .and_then(|s| s.parse::<u8>().ok())
        .filter(|n| (1..=22).contains(n))
    {
        let sex = if query_param(query, "sex") == Some("1") {
            "m"
        } else {
            "f"
        };
        for root in &ctx.app_handle().state::<FaceRoots>().0 {
            if let Ok(bytes) = std::fs::read(
                root.join("Assets/FaceIconPreviews")
                    .join(format!("{face:03}_{sex}.png")),
            ) {
                return png_response(bytes, "public, max-age=3600");
            }
        }
        return error_response(StatusCode::NOT_FOUND, "expression missing");
    }

    if path == "preview" {
        let small =
            query_param(query, "small").is_some_and(|v| v == "1" || v.eq_ignore_ascii_case("true"));
        let direction = query_param(query, "dir")
            .and_then(|v| v.parse::<i32>().ok())
            .unwrap_or(5);
        let elapsed = query_param(query, "t")
            .and_then(|v| v.parse::<i64>().ok())
            .unwrap_or(0);
        return match worker.render_preview(small, direction, elapsed) {
            Ok(bytes) => png_response(bytes, "no-store"),
            Err(e) => error_response(StatusCode::INTERNAL_SERVER_ERROR, &e),
        };
    }

    if let Some(id) = path.strip_prefix("wardrobe/") {
        if ctx
            .app_handle()
            .state::<crate::plugins::Host>()
            .check("preview.wardrobe")
            .is_err()
        {
            return error_response(StatusCode::FORBIDDEN, "plugin disabled");
        }
        if id.is_empty() {
            return error_response(StatusCode::BAD_REQUEST, "missing wardrobe id");
        }
        return match worker.render_wardrobe(id.to_owned()) {
            Ok(bytes) => png_response(bytes, "no-store"),
            Err(e) => error_response(StatusCode::NOT_FOUND, &e),
        };
    }

    if let Some(set_str) = path.strip_prefix("set/") {
        if ctx
            .app_handle()
            .state::<crate::plugins::Host>()
            .check("preview.set")
            .is_err()
        {
            return error_response(StatusCode::FORBIDDEN, "plugin disabled");
        }
        let Ok(set_type) = set_str.parse::<i32>() else {
            return error_response(StatusCode::BAD_REQUEST, "invalid set type");
        };
        return match worker.render_related_set(set_type) {
            Ok(bytes) => png_response(bytes, "no-store"),
            Err(e) => error_response(StatusCode::NOT_FOUND, &e),
        };
    }

    #[cfg(feature = "studio")]
    if let Some(filename) = path.strip_prefix("template-preview/") {
        if ctx
            .app_handle()
            .state::<crate::plugins::Host>()
            .check("preview.template")
            .is_err()
        {
            return error_response(StatusCode::FORBIDDEN, "plugin disabled");
        }
        let decoded = url::form_urlencoded::parse(format!("f={filename}").as_bytes())
            .next()
            .map(|(_, v)| v.into_owned())
            .unwrap_or_else(|| filename.to_owned());
        return match worker.render_template_preview(decoded) {
            Ok(bytes) => png_response(bytes, "no-store"),
            Err(e) => error_response(StatusCode::NOT_FOUND, &e),
        };
    }

    #[cfg(feature = "studio")]
    if path == "project-preview" {
        if ctx
            .app_handle()
            .state::<crate::plugins::Host>()
            .check("preview.project")
            .is_err()
        {
            return error_response(StatusCode::FORBIDDEN, "plugin disabled");
        }
        let dir = url::form_urlencoded::parse(query.as_bytes())
            .find(|(k, _)| k == "dir")
            .map(|(_, v)| v.into_owned())
            .unwrap_or_default();
        if dir.is_empty() {
            return error_response(StatusCode::BAD_REQUEST, "missing dir");
        }
        return match worker.render_project_preview(dir) {
            Ok(bytes) => png_response(bytes, "no-store"),
            Err(e) => error_response(StatusCode::NOT_FOUND, &e),
        };
    }

    error_response(StatusCode::NOT_FOUND, "unknown yeguo:// route")
}
