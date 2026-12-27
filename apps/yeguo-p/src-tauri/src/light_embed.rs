//! Clean embedded Flash host controller (`YeGuo.Cef84.exe` as a borderless Win32 WS_CHILD window)
//! plus authenticated loopback HTTP endpoint for viewport cropping and optional private bridge routing.

use std::{
    collections::hash_map::RandomState,
    hash::{BuildHasher, Hasher},
    io::{BufRead, BufReader, Read, Write},
    net::{TcpListener, TcpStream},
    process::{Child, ChildStdin, Command, Stdio},
    sync::{
        Mutex,
        atomic::{AtomicBool, Ordering},
    },
    time::{Duration, SystemTime, UNIX_EPOCH},
};

use tauri::{AppHandle, Manager};

#[cfg(windows)]
use std::os::windows::process::CommandExt;

use crate::private_bridge::PrivateBridgeRuntime;

#[cfg(windows)]
const CREATE_NO_WINDOW: u32 = 0x0800_0000;

const OFFICIAL_FIT_SNIPPET: &str = r#"<style id="yeguo-autofit-style">
html,body{width:100vw!important;height:100vh!important;margin:0!important;padding:0!important;overflow:hidden!important;background:#1e202c!important;}
html[data-yeguo-game-only] body#home{display:flex!important;align-items:center!important;justify-content:center!important;}
html[data-yeguo-game-only] body#home > .head_box,
html[data-yeguo-game-only] body#home > .head_box > .container{display:flex!important;align-items:center!important;justify-content:center!important;width:100vw!important;height:100vh!important;}
</style>"#;

const QQ_FIT_SNIPPET: &str = r#"<style id="yeguo-qq-autofit">
html,body{width:100vw!important;height:100vh!important;margin:0!important;padding:0!important;overflow:hidden!important;background:#1e202c!important;}
iframe[src*='qidian.qq.com'],[id*='qidian'],[class*='qidian'],[class*='consult'],[class*='sidebar'],[class*='top-fix'],[class*='topbar'],.top-fix-bar,#top_nav,#qz_notification{display:none!important;visibility:hidden!important;opacity:0!important;pointer-events:none!important;}
html[data-yg-qq-ready] body *{visibility:hidden!important;}
html[data-yg-qq-ready] iframe[data-yg-qq-game],html[data-yg-qq-ready] iframe[data-yg-qq-game] *{visibility:visible!important;}
iframe[data-yg-qq-game]{position:fixed!important;left:50%!important;top:50%!important;width:950px!important;height:562px!important;margin:0!important;padding:0!important;border:0!important;transform:translate(-50%,-50%)!important;z-index:2147483000!important;background:#1e202c!important;}
</style>
<script>(function(){
function scan(){
  var iframes=document.querySelectorAll('iframe');
  var game=null;
  for(var i=0;i<iframes.length;i++){
    var f=iframes[i],src=(f.getAttribute('src')||'').toLowerCase(),id=(f.id||'').toLowerCase();
    if(src.indexOf('qidian.qq.com')>=0){f.style.setProperty('display','none','important');continue;}
    if(src.indexOf('tencent.picatown.com')>=0||src.indexOf('picatown.com')>=0||id==='app_canvas_frame'){game=f;}
  }
  if(game){
    game.setAttribute('data-yg-qq-game','1');
    document.documentElement.setAttribute('data-yg-qq-ready','1');
  }
}
new MutationObserver(scan).observe(document.documentElement,{childList:true,subtree:true,attributes:true,attributeFilter:['src','id']});
document.addEventListener('DOMContentLoaded',scan);
setInterval(scan,800);
scan();
})();</script>"#;

const C7K7K_FIT_SNIPPET: &str = r#"<style id="yeguo-7k7k-autofit">
html,body{width:100vw!important;height:100vh!important;margin:0!important;padding:0!important;overflow:hidden!important;background:#1e202c!important;}
body *{visibility:hidden!important;}
iframe.ifm{visibility:visible!important;position:fixed!important;left:50%!important;top:0!important;width:1140px!important;height:650px!important;margin:0!important;padding:0!important;border:0!important;transform:translateX(-50%)!important;z-index:2147483000!important;background:#1e202c!important;}
</style>"#;

const C2144_POST_SNIPPET: &str = r#"<style id="yeguo-2144-post-autofit">
html,body{width:100vw!important;height:100vh!important;margin:0!important;padding:0!important;overflow:hidden!important;background:#1e202c!important;}
.wph-header{display:none!important;height:0!important;overflow:hidden!important;}
.iframeWrap{position:fixed!important;left:0!important;top:0!important;width:100vw!important;height:100vh!important;margin:0!important;padding:0!important;}
.iframeWrap iframe{width:100%!important;height:100%!important;border:0!important;display:block!important;}
</style>"#;

fn is_2144_play_page(url: &url::Url) -> bool {
    let host = url.host_str().unwrap_or("").to_ascii_lowercase();
    let path = url.path().to_ascii_lowercase();
    (host == "web.2144.cn" || host.ends_with(".2144.cn"))
        && (path.starts_with("/gateway/enter/") || path.contains("/play") || path.contains("/game"))
}

fn is_7k7k_page(url: &url::Url) -> bool {
    let host = url.host_str().unwrap_or("").to_ascii_lowercase();
    let path = url.path().trim_end_matches('/').to_ascii_lowercase();
    ((host == "www.7k7k.com" || host == "7k7k.com") && path == "/special/pikatang")
        || (host == "news.7k7k.com" && (path == "/pkt" || path == "/pkt/index.html"))
}

fn inject_into_head(html_bytes: &[u8], snippet: &str) -> Vec<u8> {
    if let Ok(text) = std::str::from_utf8(html_bytes) {
        let lower = text.to_ascii_lowercase();
        if let Some(pos) = lower.find("</head>").or_else(|| lower.find("<body")) {
            let mut out = String::with_capacity(text.len() + snippet.len());
            out.push_str(&text[..pos]);
            out.push_str(snippet);
            out.push_str(&text[pos..]);
            return out.into_bytes();
        }
    }
    html_bytes.to_vec()
}

struct EmbeddedCefProcess {
    child: Child,
    stdin: ChildStdin,
}

pub struct LightEmbedState {
    pub loopback_base_url: Option<String>,
    pub cef_ipc_token: String,
    process: Mutex<Option<EmbeddedCefProcess>>,
    last_logical_rect: Mutex<Option<(f64, f64, f64, f64)>>,
    base_viewport: Mutex<(f64, f64)>,
    visible: AtomicBool,
}

impl Drop for LightEmbedState {
    fn drop(&mut self) {
        if let Ok(mut guard) = self.process.lock()
            && let Some(mut proc) = guard.take()
        {
            let _ = writeln!(proc.stdin, "CLOSE");
            let _ = proc.child.kill();
        }
    }
}

impl LightEmbedState {
    pub fn initialize(app: AppHandle) -> Self {
        let cef_ipc_token = {
            let mut h1 = RandomState::new().build_hasher();
            h1.write_u64(
                SystemTime::now()
                    .duration_since(UNIX_EPOCH)
                    .map(|d| d.as_nanos() as u64)
                    .unwrap_or(0),
            );
            let a = h1.finish();
            let mut h2 = RandomState::new().build_hasher();
            h2.write_u64(a ^ 0x517c_c1b7_2722_0a95);
            format!("{a:016x}{:016x}", h2.finish())
        };
        let loopback_base_url = spawn_loopback_http_server(app);

        Self {
            loopback_base_url,
            cef_ipc_token,
            process: Mutex::new(None),
            last_logical_rect: Mutex::new(None),
            base_viewport: Mutex::new((950.0, 562.0)),
            visible: AtomicBool::new(false),
        }
    }

    fn send_cmd(&self, line: &str) {
        if let Ok(mut guard) = self.process.lock()
            && let Some(proc) = guard.as_mut()
        {
            let _ = writeln!(proc.stdin, "{line}");
            let _ = proc.stdin.flush();
        }
    }

    fn close_current(&self) {
        if let Ok(mut guard) = self.process.lock()
            && let Some(mut proc) = guard.take()
        {
            let _ = writeln!(proc.stdin, "CLOSE");
            let _ = proc.stdin.flush();
            let _ = proc.child.kill();
            let _ = proc.child.wait();
        }
    }
}

fn spawn_loopback_http_server(app: AppHandle) -> Option<String> {
    let listener = TcpListener::bind("127.0.0.1:0").ok()?;
    let port = listener.local_addr().ok()?.port();
    std::thread::Builder::new()
        .name("yeguo-cef84-ipc".into())
        .spawn(move || {
            for stream in listener.incoming().flatten() {
                let app_clone = app.clone();
                std::thread::spawn(move || {
                    handle_loopback_connection(stream, &app_clone);
                });
            }
        })
        .ok()?;
    Some(format!("http://127.0.0.1:{port}"))
}

fn write_simple_response(stream: &mut TcpStream, status: &str, body: &[u8]) {
    let resp = format!(
        "HTTP/1.1 {status}\r\nContent-Length: {}\r\nCache-Control: no-store\r\nConnection: close\r\n\r\n",
        body.len()
    );
    let _ = stream.write_all(resp.as_bytes());
    if !body.is_empty() {
        let _ = stream.write_all(body);
    }
    let _ = stream.flush();
}

fn handle_loopback_connection(mut stream: TcpStream, app: &AppHandle) {
    if app
        .state::<crate::plugins::Host>()
        .check("light_embed_open")
        .is_err()
    {
        write_simple_response(&mut stream, "403 Forbidden", b"disabled");
        return;
    }
    let _ = stream.set_read_timeout(Some(Duration::from_secs(5)));
    let _ = stream.set_write_timeout(Some(Duration::from_secs(10)));

    let Ok(cloned) = stream.try_clone() else {
        return;
    };
    let mut reader = BufReader::new(cloned);
    let mut request_line = String::new();
    if reader.read_line(&mut request_line).is_err() || request_line.is_empty() {
        return;
    }

    let mut cef_token = String::new();
    let mut target_url = String::new();
    let mut target_method = String::new();
    let mut content_length: usize = 0;
    let mut header_line = String::new();
    for _ in 0..64 {
        header_line.clear();
        match reader.read_line(&mut header_line) {
            Ok(0) | Err(_) => break,
            Ok(_) if header_line == "\r\n" || header_line == "\n" => break,
            Ok(_) => {
                if let Some((k, v)) = header_line.split_once(':') {
                    let key = k.trim();
                    let val = v.trim();
                    if key.eq_ignore_ascii_case("x-yeguo-cef-token") {
                        cef_token = val.to_owned();
                    } else if key.eq_ignore_ascii_case("x-target-url") {
                        target_url = val.to_owned();
                    } else if key.eq_ignore_ascii_case("x-target-method") {
                        target_method = val.to_owned();
                    } else if key.eq_ignore_ascii_case("content-length") {
                        content_length = val.parse::<usize>().unwrap_or(0).min(2 * 1024 * 1024);
                    }
                }
            }
        }
    }

    let mut parts = request_line.split_whitespace();
    let method = parts.next().unwrap_or("");
    let path_only = parts
        .next()
        .unwrap_or("/")
        .split('?')
        .next()
        .unwrap_or("/")
        .trim_start_matches('/');

    if !method.eq_ignore_ascii_case("POST")
        || (path_only != "_private_bridge/check" && path_only != "_private_bridge/rewrite")
    {
        write_simple_response(&mut stream, "404 Not Found", b"not found");
        return;
    }

    let expected_token = app
        .try_state::<LightEmbedState>()
        .map(|s| s.cef_ipc_token.clone())
        .unwrap_or_default();
    if expected_token.is_empty() || cef_token != expected_token {
        write_simple_response(&mut stream, "403 Forbidden", b"forbidden");
        return;
    }

    let pb = app.try_state::<PrivateBridgeRuntime>();

    if path_only == "_private_bridge/check" {
        let mut flags = String::new();
        let viewport_match = url::Url::parse(&target_url).ok().and_then(|u| {
            yeguo_light_viewport::select_filter(yeguo_light_viewport::ResponseMeta {
                method: if target_method.is_empty() {
                    "GET"
                } else {
                    &target_method
                },
                status: 200,
                mime: "text/html",
                content_length: None,
                original_url: &target_url,
                show_full: false,
                uri: yeguo_light_viewport::UriParts {
                    scheme: u.scheme(),
                    host: u.host_str().unwrap_or(""),
                    default_port: u.port().is_none(),
                    has_user_info: !u.username().is_empty(),
                    absolute_path: u.path(),
                },
            })
        });
        let is_7k = url::Url::parse(&target_url)
            .ok()
            .is_some_and(|u| is_7k7k_page(&u));
        let is_2144_play = url::Url::parse(&target_url)
            .ok()
            .is_some_and(|u| is_2144_play_page(&u));
        if viewport_match.is_some()
            || is_7k
            || is_2144_play
            || pb
                .as_ref()
                .is_some_and(|b| b.is_potential_server_list_url(&target_url))
        {
            flags.push('S');
        }
        if pb
            .as_ref()
            .is_some_and(|b| b.should_disable_cache(&target_method, &target_url))
        {
            flags.push('C');
        }
        write_simple_response(&mut stream, "200 OK", flags.as_bytes());
    } else {
        let mut body = vec![0u8; content_length];
        if content_length == 0 || reader.read_exact(&mut body).is_err() {
            write_simple_response(&mut stream, "204 No Content", b"");
            return;
        }
        if let Ok(u) = url::Url::parse(&target_url) {
            if is_7k7k_page(&u) {
                let fitted = inject_into_head(&body, C7K7K_FIT_SNIPPET);
                write_simple_response(&mut stream, "200 OK", &fitted);
                return;
            }
            if is_2144_play_page(&u) {
                let fitted = inject_into_head(&body, C2144_POST_SNIPPET);
                write_simple_response(&mut stream, "200 OK", &fitted);
                return;
            }
            if let Some(filter) =
                yeguo_light_viewport::select_filter(yeguo_light_viewport::ResponseMeta {
                    method: "GET",
                    status: 200,
                    mime: "text/html",
                    content_length: Some(body.len() as i64),
                    original_url: &target_url,
                    show_full: false,
                    uri: yeguo_light_viewport::UriParts {
                        scheme: u.scheme(),
                        host: u.host_str().unwrap_or(""),
                        default_port: u.port().is_none(),
                        has_user_info: !u.username().is_empty(),
                        absolute_path: u.path(),
                    },
                })
            {
                let res = yeguo_light_viewport::rewrite(&body, filter);
                if res.applied {
                    let fitted = match filter {
                        yeguo_light_viewport::Filter::Official => {
                            inject_into_head(&res.bytes, OFFICIAL_FIT_SNIPPET)
                        }
                        yeguo_light_viewport::Filter::Qq => {
                            inject_into_head(&res.bytes, QQ_FIT_SNIPPET)
                        }
                        yeguo_light_viewport::Filter::C4399 => {
                            let script_tag =
                                format!("<script>{}</script>", yeguo_light_viewport::C4399_SCRIPT);
                            inject_into_head(&res.bytes, &script_tag)
                        }
                        yeguo_light_viewport::Filter::C2144 { post: true } => {
                            inject_into_head(&res.bytes, C2144_POST_SNIPPET)
                        }
                        yeguo_light_viewport::Filter::C2144 { post: false } => {
                            res.bytes.into_owned()
                        }
                    };
                    write_simple_response(&mut stream, "200 OK", &fitted);
                    return;
                }
            }
        }
        if let Some(rewritten) = pb
            .as_ref()
            .and_then(|b| b.rewrite_server_list(&target_url, &body))
        {
            write_simple_response(&mut stream, "200 OK", &rewritten);
        } else {
            write_simple_response(&mut stream, "204 No Content", b"");
        }
    }
}

fn physical_relative_bounds(app: &AppHandle, x: f64, y: f64, w: f64, h: f64) -> (i32, i32, i32, i32) {
    let Some(win) = app.get_window("main") else {
        return (
            x.round() as i32,
            y.round() as i32,
            w.round().max(100.0) as i32,
            h.round().max(100.0) as i32,
        );
    };
    let scale = win.scale_factor().unwrap_or(1.0);
    let outer = win.outer_position().unwrap_or_default();
    let inner = win.inner_position().unwrap_or_default();
    (
        (inner.x - outer.x) + (x * scale).round() as i32,
        (inner.y - outer.y) + (y * scale).round() as i32,
        (w * scale).round().max(100.0) as i32,
        (h * scale).round().max(100.0) as i32,
    )
}

fn physical_screen_bounds(app: &AppHandle, x: f64, y: f64, w: f64, h: f64) -> (i32, i32, i32, i32) {
    let Some(win) = app.get_window("main") else {
        return (
            x.round() as i32,
            y.round() as i32,
            w.round().max(100.0) as i32,
            h.round().max(100.0) as i32,
        );
    };
    let scale = win.scale_factor().unwrap_or(1.0);
    let origin = win.inner_position().unwrap_or_default();
    (
        origin.x + (x * scale).round() as i32,
        origin.y + (y * scale).round() as i32,
        (w * scale).round().max(100.0) as i32,
        (h * scale).round().max(100.0) as i32,
    )
}

fn compute_cef_zoom(logical_w: f64, logical_h: f64, base_w: f64, base_h: f64) -> f64 {
    // Scale channel base viewport (950x562 for most channels, 1140x650 for 7k7k) into stage.
    // Snap near-1x scales to exact 0.0 so 1:1 mode stays pixel-crisp without resampling.
    let scale = (logical_w / base_w).min(logical_h / base_h).clamp(0.5, 2.5);
    if (scale - 1.0).abs() < 0.01 {
        return 0.0;
    }
    scale.ln() / 1.2_f64.ln()
}

pub fn sync_window_move(app: &AppHandle, moved_origin: Option<(i32, i32)>) {
    let Some(state) = app.try_state::<LightEmbedState>() else {
        return;
    };
    if !state.visible.load(Ordering::SeqCst) {
        return;
    }
    if let Some((ox, oy)) = moved_origin {
        // Windows moves minimized windows to (-32000, -32000)
        if ox <= -10000 || oy <= -10000 {
            state.send_cmd("SHOW 0");
            return;
        }
        // Normal window dragging is tracked at 60fps inside YeGuo.Cef84 via GetWindowRect(owner)
        // using invariant RELBOUNDS, so we never overwrite relative offsets during drags.
        state.send_cmd("SHOW 1");
        return;
    }
    let rect = state.last_logical_rect.lock().ok().and_then(|g| *g);
    let (bw, bh) = state
        .base_viewport
        .lock()
        .map(|g| *g)
        .unwrap_or((950.0, 562.0));
    if let Some((x, y, w, h)) = rect {
        let (rx, ry, pw, ph) = physical_relative_bounds(app, x, y, w, h);
        let zoom = compute_cef_zoom(w, h, bw, bh);
        state.send_cmd(&format!("RELBOUNDS {rx} {ry} {pw} {ph} {zoom:.4}"));
    }
}

#[tauri::command]
pub fn light_embed_open(
    app: AppHandle,
    url: String,
    x: f64,
    y: f64,
    w: f64,
    h: f64,
) -> Result<(), String> {
    let state = app.state::<LightEmbedState>();
    state.close_current();
    let (bw, bh) = (950.0, 562.0);
    if let Ok(mut g) = state.base_viewport.lock() {
        *g = (bw, bh);
    }
    if let Ok(mut g) = state.last_logical_rect.lock() {
        *g = Some((x, y, w, h));
    }

    let exe = std::env::current_exe().map_err(|e| e.to_string())?;
    let dir = exe.parent().ok_or_else(|| "无法定位程序目录".to_owned())?;
    let cef_exe = dir.join("YeGuo.Cef84.exe");
    if !cef_exe.is_file() {
        return Err("未找到 YeGuo.Cef84.exe Flash 宿主程序".to_owned());
    }

    let main_win = app
        .get_window("main")
        .ok_or_else(|| "主窗口未就绪".to_owned())?;
    #[cfg(windows)]
    let parent_hwnd = main_win
        .hwnd()
        .map_err(|e| format!("获取主窗口句柄失败：{e}"))?
        .0 as usize;
    #[cfg(not(windows))]
    let parent_hwnd: usize = 0;

    let (px, py, pw, ph) = physical_screen_bounds(&app, x, y, w, h);
    let zoom = compute_cef_zoom(w, h, bw, bh);

    let mut cmd = Command::new(&cef_exe);
    #[cfg(windows)]
    cmd.creation_flags(CREATE_NO_WINDOW);
    cmd.current_dir(dir)
        .env("ComSpec", &cef_exe)
        .arg("--url")
        .arg(&url)
        .arg("--parent-hwnd")
        .arg(parent_hwnd.to_string())
        .arg("--bounds")
        .arg(format!("{px},{py},{pw},{ph}"))
        .arg("--zoom")
        .arg(format!("{zoom:.4}"))
        .stdin(Stdio::piped())
        .stdout(Stdio::null())
        .stderr(Stdio::null());

    if let Some(ipc_url) = state.loopback_base_url.as_deref() {
        cmd.arg("--bridge-ipc-url")
            .arg(ipc_url)
            .arg("--bridge-ipc-token")
            .arg(&state.cef_ipc_token);
    }

    let mut child = cmd
        .spawn()
        .map_err(|e| format!("启动内嵌 Flash 宿主失败：{e}"))?;
    let stdin = child
        .stdin
        .take()
        .ok_or_else(|| "无法建立内嵌窗口控制通道".to_owned())?;

    let (rx, ry, rpw, rph) = physical_relative_bounds(&app, x, y, w, h);
    if let Ok(mut guard) = state.process.lock() {
        *guard = Some(EmbeddedCefProcess { child, stdin });
    }
    state.visible.store(true, Ordering::SeqCst);
    state.send_cmd(&format!("RELBOUNDS {rx} {ry} {rpw} {rph} {zoom:.4}"));
    Ok(())
}

#[tauri::command]
pub fn light_embed_bounds(app: AppHandle, x: f64, y: f64, w: f64, h: f64) -> Result<(), String> {
    let state = app.state::<LightEmbedState>();
    if let Ok(mut g) = state.last_logical_rect.lock() {
        *g = Some((x, y, w, h));
    }
    if !state.visible.load(Ordering::SeqCst) {
        return Ok(());
    }
    let (bw, bh) = state
        .base_viewport
        .lock()
        .map(|g| *g)
        .unwrap_or((950.0, 562.0));
    let (rx, ry, pw, ph) = physical_relative_bounds(&app, x, y, w, h);
    let zoom = compute_cef_zoom(w, h, bw, bh);
    state.send_cmd(&format!("RELBOUNDS {rx} {ry} {pw} {ph} {zoom:.4}"));
    Ok(())
}

#[tauri::command]
pub fn light_embed_set_visible(app: AppHandle, visible: bool) -> Result<(), String> {
    let state = app.state::<LightEmbedState>();
    state.visible.store(visible, Ordering::SeqCst);
    state.send_cmd(if visible { "SHOW 1" } else { "SHOW 0" });
    Ok(())
}

#[tauri::command]
pub fn light_embed_reload(app: AppHandle) -> Result<(), String> {
    app.state::<LightEmbedState>().send_cmd("RELOAD");
    Ok(())
}

#[tauri::command]
pub fn light_embed_close(app: AppHandle) -> Result<(), String> {
    let state = app.state::<LightEmbedState>();
    state.visible.store(false, Ordering::SeqCst);
    state.close_current();
    Ok(())
}
