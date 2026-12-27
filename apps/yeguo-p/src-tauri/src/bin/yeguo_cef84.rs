#![cfg_attr(not(debug_assertions), windows_subsystem = "windows")]
//! Pure-Rust CEF 84.4.1 (Chromium 84.0.4147.105) C-API Flash browser host.
//! Zero .NET / CefSharp dependencies. Dynamically loads existing `libcef.dll` + `pepflashplayer.dll`
//! and forwards server-list response filtering to YeGuo P's authenticated loopback bridge endpoint.

#![cfg(windows)]
#![allow(non_camel_case_types, non_snake_case, dead_code)]

use std::{
    ffi::{CStr, OsStr, c_char, c_int, c_void},
    io::{BufRead, BufReader, Read, Write},
    net::{TcpListener, TcpStream},
    os::windows::ffi::OsStrExt,
    path::{Path, PathBuf},
    ptr, slice,
    sync::{
        OnceLock,
        atomic::{AtomicI32, AtomicUsize, Ordering},
    },
    time::Duration,
};

#[link(name = "kernel32")]
unsafe extern "system" {
    fn GetModuleHandleW(lp_module_name: *const u16) -> *mut c_void;
    fn SetDllDirectoryW(lp_path_name: *const u16) -> c_int;
    fn LoadLibraryW(lp_lib_file_name: *const u16) -> *mut c_void;
    fn GetProcAddress(h_module: *mut c_void, lp_proc_name: *const c_char) -> *mut c_void;
}

#[repr(C)]
#[derive(Copy, Clone, Default, PartialEq, Eq)]
struct WinRect {
    left: c_int,
    top: c_int,
    right: c_int,
    bottom: c_int,
}

#[link(name = "user32")]
unsafe extern "system" {
    fn SetWindowPos(
        h_wnd: *mut c_void,
        h_wnd_insert_after: *mut c_void,
        x: c_int,
        y: c_int,
        cx: c_int,
        cy: c_int,
        u_flags: u32,
    ) -> c_int;
    fn ShowWindowAsync(h_wnd: *mut c_void, n_cmd_show: c_int) -> c_int;
    fn PostMessageW(h_wnd: *mut c_void, msg: u32, w_param: usize, l_param: isize) -> c_int;
    fn SetWindowLongPtrW(h_wnd: *mut c_void, n_index: c_int, dw_new_long: isize) -> isize;
    fn SetProcessDPIAware() -> c_int;
    fn GetWindowRect(h_wnd: *mut c_void, lp_rect: *mut WinRect) -> c_int;
    fn IsWindow(h_wnd: *mut c_void) -> c_int;
    fn IsIconic(h_wnd: *mut c_void) -> c_int;
    fn IsWindowVisible(h_wnd: *mut c_void) -> c_int;
}

const SWP_NOZORDER: u32 = 0x0004;
const SWP_NOACTIVATE: u32 = 0x0010;
const SWP_ASYNCWINDOWPOS: u32 = 0x4000;

fn enable_high_dpi_awareness() {
    unsafe {
        let user32_name = to_wide_z(OsStr::new("user32.dll"));
        let user32 = GetModuleHandleW(user32_name.as_ptr());
        if !user32.is_null() {
            type FnSetDpiCtx = unsafe extern "system" fn(*mut c_void) -> c_int;
            if let Some(set_ctx) =
                load_sym::<FnSetDpiCtx>(user32, c"SetProcessDpiAwarenessContext")
            {
                // DPI_AWARENESS_CONTEXT_PER_MONITOR_AWARE_V2 = (DPI_AWARENESS_CONTEXT)-4
                if set_ctx((-4isize) as *mut c_void) != 0 {
                    return;
                }
            }
        }
        SetProcessDPIAware();
    }
}

const GWLP_HWNDPARENT: c_int = -8;

const WS_OVERLAPPEDWINDOW: u32 = 0x00CF_0000;
const WS_POPUP: u32 = 0x8000_0000;
const WS_CLIPCHILDREN: u32 = 0x0200_0000;
const WS_CLIPSIBLINGS: u32 = 0x0400_0000;
const WS_VISIBLE: u32 = 0x1000_0000;
const WS_EX_TOOLWINDOW: u32 = 0x0000_0080;
const CW_USEDEFAULT: c_int = -2147483648;
const SW_HIDE: c_int = 0;
const SW_SHOWNA: c_int = 8;
const WM_CLOSE: u32 = 0x0010;

const STATE_ENABLED: c_int = 1;
const RV_CANCEL: c_int = 0;
const RV_CONTINUE: c_int = 1;
const RESPONSE_FILTER_NEED_MORE_DATA: c_int = 0;
const RESPONSE_FILTER_DONE: c_int = 1;
const UR_FLAG_SKIP_CACHE: c_int = 1 << 0;

#[repr(C)]
#[derive(Copy, Clone)]
struct cef_string_t {
    str: *mut u16,
    length: usize,
    dtor: Option<unsafe extern "C" fn(*mut u16)>,
}

impl Default for cef_string_t {
    fn default() -> Self {
        Self {
            str: ptr::null_mut(),
            length: 0,
            dtor: None,
        }
    }
}

unsafe extern "C" fn drop_boxed_utf16(ptr: *mut u16) {
    // Strings owned by our static/Vec buffers live for the process or are freed with their owner.
    let _ = ptr;
}

fn make_cef_string(buf: &[u16]) -> cef_string_t {
    if buf.is_empty() {
        return cef_string_t::default();
    }
    cef_string_t {
        str: buf.as_ptr() as *mut u16,
        length: buf.len(),
        dtor: Some(drop_boxed_utf16),
    }
}

fn to_utf16_vec(s: &str) -> Vec<u16> {
    s.encode_utf16().collect()
}

fn to_wide_z(p: &OsStr) -> Vec<u16> {
    p.encode_wide().chain(std::iter::once(0)).collect()
}

#[repr(C)]
struct cef_base_ref_counted_t {
    size: usize,
    add_ref: Option<unsafe extern "system" fn(*mut cef_base_ref_counted_t)>,
    release: Option<unsafe extern "system" fn(*mut cef_base_ref_counted_t) -> c_int>,
    has_one_ref: Option<unsafe extern "system" fn(*mut cef_base_ref_counted_t) -> c_int>,
    has_at_least_one_ref: Option<unsafe extern "system" fn(*mut cef_base_ref_counted_t) -> c_int>,
}

#[repr(C)]
struct cef_main_args_t {
    instance: *mut c_void,
}

#[repr(C)]
struct cef_window_info_t {
    ex_style: u32,
    window_name: cef_string_t,
    style: u32,
    x: c_int,
    y: c_int,
    width: c_int,
    height: c_int,
    parent_window: *mut c_void,
    menu: *mut c_void,
    windowless_rendering_enabled: c_int,
    shared_texture_enabled: c_int,
    external_begin_frame_enabled: c_int,
    window: *mut c_void,
}

#[repr(C)]
struct cef_settings_t {
    size: usize,
    no_sandbox: c_int,
    browser_subprocess_path: cef_string_t,
    framework_dir_path: cef_string_t,
    main_bundle_path: cef_string_t,
    multi_threaded_message_loop: c_int,
    external_message_pump: c_int,
    windowless_rendering_enabled: c_int,
    command_line_args_disabled: c_int,
    cache_path: cef_string_t,
    root_cache_path: cef_string_t,
    user_data_path: cef_string_t,
    persist_session_cookies: c_int,
    persist_user_preferences: c_int,
    user_agent: cef_string_t,
    product_version: cef_string_t,
    locale: cef_string_t,
    log_file: cef_string_t,
    log_severity: c_int,
    javascript_flags: cef_string_t,
    resources_dir_path: cef_string_t,
    locales_dir_path: cef_string_t,
    pack_loading_disabled: c_int,
    remote_debugging_port: c_int,
    uncaught_exception_stack_size: c_int,
    ignore_certificate_errors: c_int,
    background_color: u32,
    accept_language_list: cef_string_t,
    application_client_id_for_file_scanning: cef_string_t,
}

#[repr(C)]
struct cef_browser_settings_t {
    size: usize,
    windowless_frame_rate: c_int,
    standard_font_family: cef_string_t,
    fixed_font_family: cef_string_t,
    serif_font_family: cef_string_t,
    sans_serif_font_family: cef_string_t,
    cursive_font_family: cef_string_t,
    fantasy_font_family: cef_string_t,
    default_font_size: c_int,
    default_fixed_font_size: c_int,
    minimum_font_size: c_int,
    minimum_logical_font_size: c_int,
    default_encoding: cef_string_t,
    remote_fonts: c_int,
    javascript: c_int,
    javascript_close_windows: c_int,
    javascript_access_clipboard: c_int,
    javascript_dom_paste: c_int,
    plugins: c_int,
    universal_access_from_file_urls: c_int,
    file_access_from_file_urls: c_int,
    web_security: c_int,
    image_loading: c_int,
    image_shrink_standalone_to_fit: c_int,
    text_area_resize: c_int,
    tab_to_links: c_int,
    local_storage: c_int,
    databases: c_int,
    application_cache: c_int,
    webgl: c_int,
    background_color: u32,
    accept_language_list: cef_string_t,
}

#[repr(C)]
struct cef_command_line_t {
    base: cef_base_ref_counted_t,
    is_valid: *const c_void,
    is_read_only: *const c_void,
    copy: *const c_void,
    init_from_argv: *const c_void,
    init_from_string: *const c_void,
    reset: *const c_void,
    get_argv: *const c_void,
    get_command_line_string: *const c_void,
    get_program: *const c_void,
    set_program: *const c_void,
    has_switches: *const c_void,
    has_switch: *const c_void,
    get_switch_value: *const c_void,
    get_switches: *const c_void,
    append_switch: Option<unsafe extern "system" fn(*mut cef_command_line_t, *const cef_string_t)>,
    append_switch_with_value: Option<
        unsafe extern "system" fn(*mut cef_command_line_t, *const cef_string_t, *const cef_string_t),
    >,
    has_arguments: *const c_void,
    get_arguments: *const c_void,
    append_argument: *const c_void,
    prepend_wrapper: *const c_void,
}

#[repr(C)]
struct cef_app_t {
    base: cef_base_ref_counted_t,
    on_before_command_line_processing: Option<
        unsafe extern "system" fn(*mut cef_app_t, *const cef_string_t, *mut cef_command_line_t),
    >,
    on_register_custom_schemes: *const c_void,
    get_resource_bundle_handler: *const c_void,
    get_browser_process_handler: *const c_void,
    get_render_process_handler: *const c_void,
}

#[repr(C)]
struct cef_request_t {
    base: cef_base_ref_counted_t,
    is_read_only: Option<unsafe extern "system" fn(*mut cef_request_t) -> c_int>,
    get_url: Option<unsafe extern "system" fn(*mut cef_request_t) -> *mut cef_string_t>,
    set_url: *const c_void,
    get_method: Option<unsafe extern "system" fn(*mut cef_request_t) -> *mut cef_string_t>,
    set_method: *const c_void,
    set_referrer: *const c_void,
    get_referrer_url: *const c_void,
    get_referrer_policy: *const c_void,
    get_post_data: *const c_void,
    set_post_data: *const c_void,
    get_header_map: *const c_void,
    set_header_map: *const c_void,
    get_header_by_name: *const c_void,
    set_header_by_name: Option<
        unsafe extern "system" fn(*mut cef_request_t, *const cef_string_t, *const cef_string_t, c_int),
    >,
    set: *const c_void,
    get_flags: Option<unsafe extern "system" fn(*mut cef_request_t) -> c_int>,
    set_flags: Option<unsafe extern "system" fn(*mut cef_request_t, c_int)>,
    get_first_party_for_cookies: *const c_void,
    set_first_party_for_cookies: *const c_void,
    get_resource_type: *const c_void,
    get_transition_type: *const c_void,
    get_identifier: *const c_void,
}

#[repr(C)]
struct cef_response_t {
    base: cef_base_ref_counted_t,
    is_read_only: *const c_void,
    get_error: *const c_void,
    set_error: *const c_void,
    get_status: Option<unsafe extern "system" fn(*mut cef_response_t) -> c_int>,
    set_status: *const c_void,
    get_status_text: *const c_void,
    set_status_text: *const c_void,
    get_mime_type: Option<unsafe extern "system" fn(*mut cef_response_t) -> *mut cef_string_t>,
    set_mime_type: *const c_void,
    get_charset: *const c_void,
    set_charset: *const c_void,
    get_header_by_name: *const c_void,
    set_header_by_name: *const c_void,
    get_header_map: *const c_void,
    set_header_map: *const c_void,
    get_url: *const c_void,
    set_url: *const c_void,
}

#[repr(C)]
struct cef_response_filter_t {
    base: cef_base_ref_counted_t,
    init_filter: Option<unsafe extern "system" fn(*mut cef_response_filter_t) -> c_int>,
    filter: Option<
        unsafe extern "system" fn(
            *mut cef_response_filter_t,
            *mut c_void,
            usize,
            *mut usize,
            *mut c_void,
            usize,
            *mut usize,
        ) -> c_int,
    >,
}

#[repr(C)]
struct cef_resource_request_handler_t {
    base: cef_base_ref_counted_t,
    get_cookie_access_filter: *const c_void,
    on_before_resource_load: Option<
        unsafe extern "system" fn(
            *mut cef_resource_request_handler_t,
            *mut c_void,
            *mut c_void,
            *mut cef_request_t,
            *mut c_void,
        ) -> c_int,
    >,
    get_resource_handler: *const c_void,
    on_resource_redirect: *const c_void,
    on_resource_response: *const c_void,
    get_resource_response_filter: Option<
        unsafe extern "system" fn(
            *mut cef_resource_request_handler_t,
            *mut c_void,
            *mut c_void,
            *mut cef_request_t,
            *mut cef_response_t,
        ) -> *mut cef_response_filter_t,
    >,
    on_resource_load_complete: *const c_void,
    on_protocol_execution: *const c_void,
}

#[repr(C)]
struct cef_request_handler_t {
    base: cef_base_ref_counted_t,
    on_before_browse: *const c_void,
    on_open_urlfrom_tab: *const c_void,
    get_resource_request_handler: Option<
        unsafe extern "system" fn(
            *mut cef_request_handler_t,
            *mut c_void,
            *mut c_void,
            *mut cef_request_t,
            c_int,
            c_int,
            *const cef_string_t,
            *mut c_int,
        ) -> *mut cef_resource_request_handler_t,
    >,
    get_auth_credentials: *const c_void,
    on_quota_request: *const c_void,
    on_certificate_error: *const c_void,
    on_select_client_certificate: *const c_void,
    on_plugin_crashed: *const c_void,
    on_render_view_ready: *const c_void,
    on_render_process_terminated: *const c_void,
    on_document_available_in_main_frame: *const c_void,
}

#[repr(C)]
struct cef_browser_host_t {
    base: cef_base_ref_counted_t,
    get_browser: *const c_void,
    close_browser: Option<unsafe extern "system" fn(*mut cef_browser_host_t, c_int)>,
    try_close_browser: *const c_void,
    set_focus: Option<unsafe extern "system" fn(*mut cef_browser_host_t, c_int)>,
    get_window_handle: Option<unsafe extern "system" fn(*mut cef_browser_host_t) -> *mut c_void>,
    get_opener_window_handle: *const c_void,
    has_view: *const c_void,
    get_client: *const c_void,
    get_request_context: *const c_void,
    get_zoom_level: *const c_void,
    set_zoom_level: Option<unsafe extern "system" fn(*mut cef_browser_host_t, f64)>,
}

#[repr(C)]
struct cef_frame_t {
    base: cef_base_ref_counted_t,
    is_valid: *const c_void,
    undo: *const c_void,
    redo: *const c_void,
    cut: *const c_void,
    copy: *const c_void,
    paste: *const c_void,
    del: *const c_void,
    select_all: *const c_void,
    view_source: *const c_void,
    get_source: *const c_void,
    get_text: *const c_void,
    load_request: *const c_void,
    load_url: Option<unsafe extern "system" fn(*mut cef_frame_t, *const cef_string_t)>,
}

#[repr(C)]
struct cef_browser_t {
    base: cef_base_ref_counted_t,
    get_host: Option<unsafe extern "system" fn(*mut cef_browser_t) -> *mut cef_browser_host_t>,
    can_go_back: *const c_void,
    go_back: *const c_void,
    can_go_forward: *const c_void,
    go_forward: *const c_void,
    is_loading: *const c_void,
    reload: Option<unsafe extern "system" fn(*mut cef_browser_t)>,
    reload_ignore_cache: *const c_void,
    stop_load: *const c_void,
    get_identifier: *const c_void,
    is_same: *const c_void,
    is_popup: *const c_void,
    has_document: *const c_void,
    get_main_frame: Option<unsafe extern "system" fn(*mut cef_browser_t) -> *mut cef_frame_t>,
}

type FnOnBeforePopup = unsafe extern "system" fn(
    *mut cef_life_span_handler_t,
    *mut cef_browser_t,
    *mut cef_frame_t,
    *const cef_string_t,
    *const cef_string_t,
    c_int,
    c_int,
    *const c_void,
    *mut cef_window_info_t,
    *mut *mut cef_client_t,
    *mut cef_browser_settings_t,
    *mut *mut c_void,
    *mut c_int,
) -> c_int;

#[repr(C)]
struct cef_life_span_handler_t {
    base: cef_base_ref_counted_t,
    on_before_popup: Option<FnOnBeforePopup>,
    on_after_created: Option<unsafe extern "system" fn(*mut cef_life_span_handler_t, *mut c_void)>,
    do_close: *const c_void,
    on_before_close: Option<unsafe extern "system" fn(*mut cef_life_span_handler_t, *mut c_void)>,
}

#[repr(C)]
struct cef_client_t {
    base: cef_base_ref_counted_t,
    get_audio_handler: *const c_void,
    get_context_menu_handler: *const c_void,
    get_dialog_handler: *const c_void,
    get_display_handler: *const c_void,
    get_download_handler: *const c_void,
    get_drag_handler: *const c_void,
    get_find_handler: *const c_void,
    get_focus_handler: *const c_void,
    get_jsdialog_handler: *const c_void,
    get_keyboard_handler: *const c_void,
    get_life_span_handler: Option<
        unsafe extern "system" fn(*mut cef_client_t) -> *mut cef_life_span_handler_t,
    >,
    get_load_handler: *const c_void,
    get_render_handler: *const c_void,
    get_request_handler: Option<
        unsafe extern "system" fn(*mut cef_client_t) -> *mut cef_request_handler_t,
    >,
    on_process_message_received: *const c_void,
}

type FnCefExecuteProcess =
    unsafe extern "C" fn(*const cef_main_args_t, *mut cef_app_t, *mut c_void) -> c_int;
type FnCefInitialize = unsafe extern "C" fn(
    *const cef_main_args_t,
    *const cef_settings_t,
    *mut cef_app_t,
    *mut c_void,
) -> c_int;
type FnCefRunMessageLoop = unsafe extern "C" fn();
type FnCefQuitMessageLoop = unsafe extern "C" fn();
type FnCefShutdown = unsafe extern "C" fn();
type FnCefCreateBrowser = unsafe extern "C" fn(
    *const cef_window_info_t,
    *mut cef_client_t,
    *const cef_string_t,
    *const cef_browser_settings_t,
    *mut c_void,
    *mut c_void,
) -> c_int;
#[repr(C)]
struct cef_value_t {
    base: cef_base_ref_counted_t,
    is_valid: *const c_void,
    is_owned: *const c_void,
    is_read_only: *const c_void,
    is_same: *const c_void,
    is_equal: *const c_void,
    copy: *const c_void,
    get_type: *const c_void,
    get_bool: *const c_void,
    get_int: *const c_void,
    get_double: *const c_void,
    get_string: *const c_void,
    get_binary: *const c_void,
    get_dictionary: *const c_void,
    get_list: *const c_void,
    set_null: *const c_void,
    set_bool: *const c_void,
    set_int: Option<unsafe extern "system" fn(*mut cef_value_t, c_int) -> c_int>,
    set_double: *const c_void,
    set_string: *const c_void,
    set_binary: *const c_void,
    set_dictionary: *const c_void,
    set_list: *const c_void,
}

#[repr(C)]
struct cef_request_context_t {
    base: cef_base_ref_counted_t,
    is_same: *const c_void,
    is_sharing_with: *const c_void,
    is_global: *const c_void,
    get_handler: *const c_void,
    get_cache_path: *const c_void,
    get_cookie_manager: *const c_void,
    register_scheme_handler_factory: *const c_void,
    clear_scheme_handler_factories: *const c_void,
    purge_plugin_list_cache: *const c_void,
    has_preference: *const c_void,
    get_preference: *const c_void,
    get_all_preferences: *const c_void,
    can_set_preference: *const c_void,
    set_preference: Option<
        unsafe extern "system" fn(
            *mut cef_request_context_t,
            *const cef_string_t,
            *mut cef_value_t,
            *mut cef_string_t,
        ) -> c_int,
    >,
    clear_certificate_exceptions: *const c_void,
    clear_http_auth_credentials: *const c_void,
    close_all_connections: *const c_void,
    resolve_host: *const c_void,
    load_extension: *const c_void,
    did_load_extension: *const c_void,
    has_extension: *const c_void,
    get_extensions: *const c_void,
    get_extension: *const c_void,
    get_media_router: *const c_void,
}

type FnCefRequestContextGetGlobal = unsafe extern "C" fn() -> *mut cef_request_context_t;
type FnCefValueCreate = unsafe extern "C" fn() -> *mut cef_value_t;
type FnCefStringUserfreeFree = unsafe extern "C" fn(*mut cef_string_t);

struct CefApi {
    execute_process: FnCefExecuteProcess,
    initialize: FnCefInitialize,
    run_message_loop: FnCefRunMessageLoop,
    quit_message_loop: FnCefQuitMessageLoop,
    shutdown: FnCefShutdown,
    create_browser: FnCefCreateBrowser,
    get_global_context: FnCefRequestContextGetGlobal,
    value_create: FnCefValueCreate,
    string_userfree_free: FnCefStringUserfreeFree,
}

static CEF_API: OnceLock<CefApi> = OnceLock::new();
static FLASH_PATH: OnceLock<String> = OnceLock::new();
static BRIDGE_IPC: OnceLock<(String, String)> = OnceLock::new();
static BROWSER_COUNT: AtomicI32 = AtomicI32::new(0);
static CHILD_HWND: AtomicUsize = AtomicUsize::new(0);
static BROWSER_PTR: AtomicUsize = AtomicUsize::new(0);
static OWNER_HWND: AtomicUsize = AtomicUsize::new(0);
static TARGET_ZOOM_BITS: std::sync::atomic::AtomicU64 = std::sync::atomic::AtomicU64::new(0);
static WANT_VISIBLE: std::sync::atomic::AtomicBool = std::sync::atomic::AtomicBool::new(true);
static REL_BOUNDS: OnceLock<std::sync::Mutex<(c_int, c_int, c_int, c_int)>> = OnceLock::new();

fn set_rel_bounds(rx: c_int, ry: c_int, w: c_int, h: c_int) {
    let cell = REL_BOUNDS.get_or_init(|| std::sync::Mutex::new((0, 0, 950, 562)));
    if let Ok(mut g) = cell.lock() {
        *g = (rx, ry, w.max(100), h.max(100));
    }
}

fn update_rel_bounds_from_screen(x: c_int, y: c_int, w: c_int, h: c_int) {
    let owner = OWNER_HWND.load(Ordering::SeqCst) as *mut c_void;
    if owner.is_null() {
        return;
    }
    let mut r = WinRect::default();
    if unsafe { GetWindowRect(owner, &mut r) } != 0 {
        set_rel_bounds(x - r.left, y - r.top, w, h);
    }
}

fn spawn_owner_tracker() {
    std::thread::spawn(|| {
        let mut last_rect: Option<(c_int, c_int, c_int, c_int)> = None;
        let mut hidden_by_owner = false;
        loop {
            std::thread::sleep(Duration::from_millis(16));
            let owner = OWNER_HWND.load(Ordering::SeqCst) as *mut c_void;
            if owner.is_null() {
                break;
            }
            if unsafe { IsWindow(owner) } == 0 {
                // Parent YeGuo.P window closed -> exit cleanly
                let hwnd = CHILD_HWND.load(Ordering::SeqCst) as *mut c_void;
                if !hwnd.is_null() {
                    unsafe {
                        PostMessageW(hwnd, WM_CLOSE, 0, 0);
                    }
                }
                break;
            }
            let hwnd = CHILD_HWND.load(Ordering::SeqCst) as *mut c_void;
            if hwnd.is_null() {
                continue;
            }
            let owner_hidden = unsafe { IsIconic(owner) != 0 || IsWindowVisible(owner) == 0 };
            if owner_hidden {
                if !hidden_by_owner {
                    unsafe {
                        ShowWindowAsync(hwnd, SW_HIDE);
                    }
                    hidden_by_owner = true;
                }
                continue;
            }
            if hidden_by_owner {
                hidden_by_owner = false;
                if WANT_VISIBLE.load(Ordering::SeqCst) {
                    unsafe {
                        ShowWindowAsync(hwnd, SW_SHOWNA);
                    }
                }
                last_rect = None;
            }
            if !WANT_VISIBLE.load(Ordering::SeqCst) {
                continue;
            }
            let mut r = WinRect::default();
            if unsafe { GetWindowRect(owner, &mut r) } == 0 {
                continue;
            }
            let Some((rx, ry, rw, rh)) = REL_BOUNDS.get().and_then(|m| m.lock().ok().map(|g| *g))
            else {
                continue;
            };
            let desired = (r.left + rx, r.top + ry, rw, rh);
            if last_rect != Some(desired) {
                unsafe {
                    SetWindowPos(
                        hwnd,
                        ptr::null_mut(),
                        desired.0,
                        desired.1,
                        desired.2,
                        desired.3,
                        SWP_NOZORDER | SWP_NOACTIVATE | SWP_ASYNCWINDOWPOS,
                    );
                }
                last_rect = Some(desired);
            }
        }
    });
}

fn apply_browser_zoom(zoom: f64) {
    TARGET_ZOOM_BITS.store(zoom.to_bits(), Ordering::SeqCst);
    let br = BROWSER_PTR.load(Ordering::SeqCst) as *mut cef_browser_t;
    if br.is_null() {
        return;
    }
    unsafe {
        if let Some(get_host) = (*br).get_host {
            let host = get_host(br);
            if !host.is_null() {
                if let Some(set_zoom) = (*host).set_zoom_level {
                    set_zoom(host, zoom);
                }
                if let Some(rel) = (*host).base.release {
                    rel(&mut (*host).base);
                }
            }
        }
    }
}

unsafe fn load_sym<T>(module: *mut c_void, name: &CStr) -> Option<T> {
    let raw = unsafe { GetProcAddress(module, name.as_ptr()) };
    if raw.is_null() {
        return None;
    }
    Some(unsafe { std::mem::transmute_copy(&raw) })
}

fn read_cef_userfree_string(ptr: *mut cef_string_t) -> String {
    if ptr.is_null() {
        return String::new();
    }
    let text = unsafe {
        let s = &*ptr;
        if s.str.is_null() || s.length == 0 {
            String::new()
        } else {
            String::from_utf16_lossy(slice::from_raw_parts(s.str, s.length))
        }
    };
    if let Some(api) = CEF_API.get() {
        unsafe { (api.string_userfree_free)(ptr) };
    }
    text
}

// Static singleton ref-counted base callbacks (objects live for the entire process)
unsafe extern "system" fn static_add_ref(_: *mut cef_base_ref_counted_t) {}
unsafe extern "system" fn static_release(_: *mut cef_base_ref_counted_t) -> c_int {
    0
}
unsafe extern "system" fn static_has_one(_: *mut cef_base_ref_counted_t) -> c_int {
    1
}
unsafe extern "system" fn static_has_at_least_one(_: *mut cef_base_ref_counted_t) -> c_int {
    1
}

fn static_base(size: usize) -> cef_base_ref_counted_t {
    cef_base_ref_counted_t {
        size,
        add_ref: Some(static_add_ref),
        release: Some(static_release),
        has_one_ref: Some(static_has_one),
        has_at_least_one_ref: Some(static_has_at_least_one),
    }
}

fn call_bridge_http(path: &str, url: &str, method: &str, body: &[u8]) -> Option<(u16, Vec<u8>)> {
    let (base, token) = BRIDGE_IPC.get()?;
    let host_port = base.strip_prefix("http://")?;
    let mut stream = TcpStream::connect(host_port).ok()?;
    let _ = stream.set_read_timeout(Some(Duration::from_secs(3)));
    let _ = stream.set_write_timeout(Some(Duration::from_secs(3)));

    let header = format!(
        "POST {path} HTTP/1.1\r\nHost: {host_port}\r\nX-YeGuo-Cef-Token: {token}\r\nX-Target-Url: {url}\r\nX-Target-Method: {method}\r\nContent-Length: {}\r\nConnection: close\r\n\r\n",
        body.len()
    );
    stream.write_all(header.as_bytes()).ok()?;
    if !body.is_empty() {
        stream.write_all(body).ok()?;
    }
    stream.flush().ok()?;

    let mut resp = Vec::new();
    stream.read_to_end(&mut resp).ok()?;
    let split = resp.windows(4).position(|w| w == b"\r\n\r\n")?;
    let head = std::str::from_utf8(&resp[..split]).ok()?;
    let status = head
        .lines()
        .next()?
        .split_whitespace()
        .nth(1)?
        .parse::<u16>()
        .ok()?;
    Some((status, resp[split + 4..].to_vec()))
}

// Heap-allocated ref-counted response filter for server-list rewriting
#[repr(C)]
struct ServerListFilter {
    filter: cef_response_filter_t,
    refs: AtomicUsize,
    url: String,
    input: Vec<u8>,
    output: Option<Vec<u8>>,
    offset: usize,
}

unsafe extern "system" fn filter_add_ref(base: *mut cef_base_ref_counted_t) {
    let obj = unsafe { &*(base as *mut ServerListFilter) };
    obj.refs.fetch_add(1, Ordering::Relaxed);
}

unsafe extern "system" fn filter_release(base: *mut cef_base_ref_counted_t) -> c_int {
    let ptr = base as *mut ServerListFilter;
    let prev = unsafe { (*ptr).refs.fetch_sub(1, Ordering::AcqRel) };
    if prev == 1 {
        unsafe { drop(Box::from_raw(ptr)) };
        1
    } else {
        0
    }
}

unsafe extern "system" fn filter_has_one(base: *mut cef_base_ref_counted_t) -> c_int {
    let obj = unsafe { &*(base as *mut ServerListFilter) };
    i32::from(obj.refs.load(Ordering::Acquire) == 1)
}

unsafe extern "system" fn filter_has_at_least_one(base: *mut cef_base_ref_counted_t) -> c_int {
    let obj = unsafe { &*(base as *mut ServerListFilter) };
    i32::from(obj.refs.load(Ordering::Acquire) >= 1)
}

unsafe extern "system" fn filter_init(_: *mut cef_response_filter_t) -> c_int {
    1
}

unsafe extern "system" fn filter_run(
    self_ptr: *mut cef_response_filter_t,
    data_in: *mut c_void,
    data_in_size: usize,
    data_in_read: *mut usize,
    data_out: *mut c_void,
    data_out_size: usize,
    data_out_written: *mut usize,
) -> c_int {
    let obj = unsafe { &mut *(self_ptr as *mut ServerListFilter) };
    unsafe {
        *data_in_read = 0;
        *data_out_written = 0;
    }

    if !data_in.is_null() && data_in_size > 0 {
        let slice = unsafe { slice::from_raw_parts(data_in as *const u8, data_in_size) };
        obj.input.extend_from_slice(slice);
        unsafe { *data_in_read = data_in_size };
        return RESPONSE_FILTER_NEED_MORE_DATA;
    }

    if obj.output.is_none() {
        let rewritten = call_bridge_http("/_private_bridge/rewrite", &obj.url, "GET", &obj.input)
            .and_then(|(status, bytes)| (status == 200 && !bytes.is_empty()).then_some(bytes));
        obj.output = Some(rewritten.unwrap_or_else(|| std::mem::take(&mut obj.input)));
        obj.offset = 0;
    }

    let out_buf = obj.output.as_deref().unwrap_or(&[]);
    if obj.offset >= out_buf.len() {
        return RESPONSE_FILTER_DONE;
    }
    let count = data_out_size.min(out_buf.len() - obj.offset);
    if count > 0 && !data_out.is_null() {
        unsafe {
            ptr::copy_nonoverlapping(
                out_buf.as_ptr().add(obj.offset),
                data_out as *mut u8,
                count,
            );
            *data_out_written = count;
        }
        obj.offset += count;
    }
    if obj.offset >= out_buf.len() {
        RESPONSE_FILTER_DONE
    } else {
        RESPONSE_FILTER_NEED_MORE_DATA
    }
}

fn create_response_filter(url: String) -> *mut cef_response_filter_t {
    let boxed = Box::new(ServerListFilter {
        filter: cef_response_filter_t {
            base: cef_base_ref_counted_t {
                size: std::mem::size_of::<cef_response_filter_t>(),
                add_ref: Some(filter_add_ref),
                release: Some(filter_release),
                has_one_ref: Some(filter_has_one),
                has_at_least_one_ref: Some(filter_has_at_least_one),
            },
            init_filter: Some(filter_init),
            filter: Some(filter_run),
        },
        refs: AtomicUsize::new(1),
        url,
        input: Vec::new(),
        output: None,
        offset: 0,
    });
    Box::into_raw(boxed) as *mut cef_response_filter_t
}

unsafe extern "system" fn on_before_command_line(
    _: *mut cef_app_t,
    _: *const cef_string_t,
    cmd: *mut cef_command_line_t,
) {
    if cmd.is_null() {
        return;
    }
    if let Some(append_sw) = unsafe { (*cmd).append_switch } {
        let sw1 = to_utf16_vec("allow-running-insecure-content");
        unsafe {
            append_sw(cmd, &make_cef_string(&sw1));
        }
    }
    let Some(append_kv) = (unsafe { (*cmd).append_switch_with_value }) else {
        return;
    };
    if let Some(flash) = FLASH_PATH.get() {
        let k1 = to_utf16_vec("ppapi-flash-path");
        let v1 = to_utf16_vec(flash);
        let k2 = to_utf16_vec("ppapi-flash-version");
        let v2 = to_utf16_vec("34.0.0.330");
        let k3 = to_utf16_vec("enable-system-flash");
        let v3 = to_utf16_vec("0");
        let k4 = to_utf16_vec("plugin-policy");
        let v4 = to_utf16_vec("allow");
        let k5 = to_utf16_vec("autoplay-policy");
        let v5 = to_utf16_vec("no-user-gesture-required");
        unsafe {
            append_kv(cmd, &make_cef_string(&k1), &make_cef_string(&v1));
            append_kv(cmd, &make_cef_string(&k2), &make_cef_string(&v2));
            append_kv(cmd, &make_cef_string(&k3), &make_cef_string(&v3));
            append_kv(cmd, &make_cef_string(&k4), &make_cef_string(&v4));
            append_kv(cmd, &make_cef_string(&k5), &make_cef_string(&v5));
        }
    }
}

unsafe extern "system" fn on_before_resource_load(
    _: *mut cef_resource_request_handler_t,
    _: *mut c_void,
    _: *mut c_void,
    request: *mut cef_request_t,
    _: *mut c_void,
) -> c_int {
    if request.is_null() {
        return RV_CONTINUE;
    }
    let is_ro = unsafe { (*request).is_read_only.map(|f| f(request)).unwrap_or(1) };
    if is_ro != 0 {
        return RV_CONTINUE;
    }
    let url = unsafe {
        (*request)
            .get_url
            .map(|f| read_cef_userfree_string(f(request)))
            .unwrap_or_default()
    };
    let method = unsafe {
        (*request)
            .get_method
            .map(|f| read_cef_userfree_string(f(request)))
            .unwrap_or_default()
    };
    if let Some((200, body)) = call_bridge_http("/_private_bridge/check", &url, &method, &[])
        && body.contains(&b'C')
    {
        if let Some(set_hdr) = unsafe { (*request).set_header_by_name } {
            let k1 = to_utf16_vec("Cache-Control");
            let v1 = to_utf16_vec("no-cache, no-store, max-age=0");
            let k2 = to_utf16_vec("Pragma");
            let v2 = to_utf16_vec("no-cache");
            unsafe {
                set_hdr(request, &make_cef_string(&k1), &make_cef_string(&v1), 1);
                set_hdr(request, &make_cef_string(&k2), &make_cef_string(&v2), 1);
            }
        }
        if let (Some(get_flags), Some(set_flags)) =
            (unsafe { (*request).get_flags }, unsafe { (*request).set_flags })
        {
            unsafe {
                let flags = get_flags(request);
                set_flags(request, flags | UR_FLAG_SKIP_CACHE);
            }
        }
    }
    RV_CONTINUE
}

unsafe extern "system" fn get_resource_response_filter(
    _: *mut cef_resource_request_handler_t,
    _: *mut c_void,
    _: *mut c_void,
    request: *mut cef_request_t,
    response: *mut cef_response_t,
) -> *mut cef_response_filter_t {
    if request.is_null() || response.is_null() {
        return ptr::null_mut();
    }
    let status = unsafe { (*response).get_status.map(|f| f(response)).unwrap_or(0) };
    if !(200..300).contains(&status) {
        return ptr::null_mut();
    }
    let url = unsafe {
        (*request)
            .get_url
            .map(|f| read_cef_userfree_string(f(request)))
            .unwrap_or_default()
    };
    if let Some((200, body)) = call_bridge_http("/_private_bridge/check", &url, "GET", &[])
        && body.contains(&b'S')
    {
        return create_response_filter(url);
    }
    ptr::null_mut()
}

static mut RESOURCE_HANDLER: cef_resource_request_handler_t = cef_resource_request_handler_t {
    base: cef_base_ref_counted_t {
        size: std::mem::size_of::<cef_resource_request_handler_t>(),
        add_ref: Some(static_add_ref),
        release: Some(static_release),
        has_one_ref: Some(static_has_one),
        has_at_least_one_ref: Some(static_has_at_least_one),
    },
    get_cookie_access_filter: ptr::null(),
    on_before_resource_load: Some(on_before_resource_load),
    get_resource_handler: ptr::null(),
    on_resource_redirect: ptr::null(),
    on_resource_response: ptr::null(),
    get_resource_response_filter: Some(get_resource_response_filter),
    on_resource_load_complete: ptr::null(),
    on_protocol_execution: ptr::null(),
};

fn is_qq_consult_widget_url(url: &str) -> bool {
    let lower = url.to_ascii_lowercase();
    // Never touch QQ login / QZone / game hosts
    if lower.contains("ptlogin") || lower.contains("graph.qq.com") || lower.contains("qzone.qq.com")
    {
        return false;
    }
    lower.contains("qidian.qq.com")
        || lower.contains("wp.qiye.qq.com")
        || lower.contains("wpa.b.qq.com")
        || lower.contains("wpa.qq.com")
        || lower.contains("crm2.qq.com")
        || lower.contains("b.qq.com/cgi/wpa")
        || lower.contains("b.qq.com/webc.htm")
        || lower.contains("bizapp.qq.com")
        || lower.contains("kf.qq.com")
        || lower.contains("qiyukf.com")
        || lower.contains("cdn.qidian.")
}

unsafe extern "system" fn block_before_resource_load(
    _: *mut cef_resource_request_handler_t,
    _: *mut c_void,
    _: *mut c_void,
    _: *mut cef_request_t,
    _: *mut c_void,
) -> c_int {
    RV_CANCEL
}

static mut BLOCK_RESOURCE_HANDLER: cef_resource_request_handler_t = cef_resource_request_handler_t {
    base: cef_base_ref_counted_t {
        size: std::mem::size_of::<cef_resource_request_handler_t>(),
        add_ref: Some(static_add_ref),
        release: Some(static_release),
        has_one_ref: Some(static_has_one),
        has_at_least_one_ref: Some(static_has_at_least_one),
    },
    get_cookie_access_filter: ptr::null(),
    on_before_resource_load: Some(block_before_resource_load),
    get_resource_handler: ptr::null(),
    on_resource_redirect: ptr::null(),
    on_resource_response: ptr::null(),
    get_resource_response_filter: None,
    on_resource_load_complete: ptr::null(),
    on_protocol_execution: ptr::null(),
};

unsafe extern "system" fn get_resource_request_handler(
    _: *mut cef_request_handler_t,
    _: *mut c_void,
    _: *mut c_void,
    request: *mut cef_request_t,
    _: c_int,
    _: c_int,
    _: *const cef_string_t,
    _: *mut c_int,
) -> *mut cef_resource_request_handler_t {
    if request.is_null() {
        return ptr::null_mut();
    }
    let url = unsafe {
        (*request)
            .get_url
            .map(|f| read_cef_userfree_string(f(request)))
            .unwrap_or_default()
    };
    if is_qq_consult_widget_url(&url) {
        return &raw mut BLOCK_RESOURCE_HANDLER;
    }
    if BRIDGE_IPC.get().is_none() {
        return ptr::null_mut();
    }
    if url.contains("picatown.com")
        || url.contains("4399.com")
        || url.contains("7k7k.com")
        || url.contains("qzone.qq.com")
        || url.contains("2144.cn")
    {
        return &raw mut RESOURCE_HANDLER;
    }
    ptr::null_mut()
}

static mut REQUEST_HANDLER: cef_request_handler_t = cef_request_handler_t {
    base: cef_base_ref_counted_t {
        size: std::mem::size_of::<cef_request_handler_t>(),
        add_ref: Some(static_add_ref),
        release: Some(static_release),
        has_one_ref: Some(static_has_one),
        has_at_least_one_ref: Some(static_has_at_least_one),
    },
    on_before_browse: ptr::null(),
    on_open_urlfrom_tab: ptr::null(),
    get_resource_request_handler: Some(get_resource_request_handler),
    get_auth_credentials: ptr::null(),
    on_quota_request: ptr::null(),
    on_certificate_error: ptr::null(),
    on_select_client_certificate: ptr::null(),
    on_plugin_crashed: ptr::null(),
    on_render_view_ready: ptr::null(),
    on_render_process_terminated: ptr::null(),
    on_document_available_in_main_frame: ptr::null(),
};

unsafe extern "system" fn on_after_created(_: *mut cef_life_span_handler_t, browser: *mut c_void) {
    BROWSER_COUNT.fetch_add(1, Ordering::SeqCst);
    if !browser.is_null() {
        let br = browser as *mut cef_browser_t;
        unsafe {
            if let Some(add_ref) = (*br).base.add_ref {
                add_ref(&mut (*br).base);
            }
            BROWSER_PTR.store(br as usize, Ordering::SeqCst);
            if let Some(get_host) = (*br).get_host {
                let host = get_host(br);
                if !host.is_null() {
                    if let Some(get_hwnd) = (*host).get_window_handle {
                        let hwnd = get_hwnd(host);
                        CHILD_HWND.store(hwnd as usize, Ordering::SeqCst);
                        let owner = OWNER_HWND.load(Ordering::SeqCst);
                        if !hwnd.is_null() && owner != 0 {
                            SetWindowLongPtrW(hwnd, GWLP_HWNDPARENT, owner as isize);
                        }
                    }
                    let zoom = f64::from_bits(TARGET_ZOOM_BITS.load(Ordering::SeqCst));
                    if zoom.is_finite() && zoom.abs() > 0.001
                        && let Some(set_zoom) = (*host).set_zoom_level
                    {
                        set_zoom(host, zoom);
                    }
                    // Re-apply zoom shortly after navigation finishes so initial page load inherits it
                    std::thread::spawn(|| {
                        for delay in [400u64, 1200, 2500] {
                            std::thread::sleep(Duration::from_millis(delay));
                            let z = f64::from_bits(TARGET_ZOOM_BITS.load(Ordering::SeqCst));
                            if z.is_finite() {
                                apply_browser_zoom(z);
                            }
                        }
                    });
                    if let Some(rel) = (*host).base.release {
                        rel(&mut (*host).base);
                    }
                }
            }
        }
    }
}

unsafe extern "system" fn on_before_close(_: *mut cef_life_span_handler_t, _: *mut c_void) {
    let old = BROWSER_PTR.swap(0, Ordering::SeqCst);
    if old != 0 {
        let br = old as *mut cef_browser_t;
        unsafe {
            if let Some(rel) = (*br).base.release {
                rel(&mut (*br).base);
            }
        }
    }
    CHILD_HWND.store(0, Ordering::SeqCst);
    if BROWSER_COUNT.fetch_sub(1, Ordering::SeqCst) <= 1
        && let Some(api) = CEF_API.get()
    {
        unsafe { (api.quit_message_loop)() };
    }
}

unsafe extern "system" fn on_before_popup(
    _: *mut cef_life_span_handler_t,
    browser: *mut cef_browser_t,
    _: *mut cef_frame_t,
    target_url: *const cef_string_t,
    _: *const cef_string_t,
    _: c_int,
    _: c_int,
    _: *const c_void,
    _: *mut cef_window_info_t,
    _: *mut *mut cef_client_t,
    _: *mut cef_browser_settings_t,
    _: *mut *mut c_void,
    _: *mut c_int,
) -> c_int {
    // Keep target="_blank" / window.open navigations (e.g. 2144 server launch) inside the same embedded window.
    if !browser.is_null() && !target_url.is_null() {
        unsafe {
            let s = &*target_url;
            if !s.str.is_null() && s.length > 0 {
                let url_str = String::from_utf16_lossy(slice::from_raw_parts(s.str, s.length));
                if url_str.starts_with("http://") || url_str.starts_with("https://") {
                    if let Some(get_main) = (*browser).get_main_frame {
                        let main_frame = get_main(browser);
                        if !main_frame.is_null() {
                            if let Some(load_url) = (*main_frame).load_url {
                                load_url(main_frame, target_url);
                            }
                            if let Some(rel) = (*main_frame).base.release {
                                rel(&mut (*main_frame).base);
                            }
                        }
                    }
                    return 1; // cancel separate popup window
                }
            }
        }
    }
    0
}

static mut LIFESPAN_HANDLER: cef_life_span_handler_t = cef_life_span_handler_t {
    base: cef_base_ref_counted_t {
        size: std::mem::size_of::<cef_life_span_handler_t>(),
        add_ref: Some(static_add_ref),
        release: Some(static_release),
        has_one_ref: Some(static_has_one),
        has_at_least_one_ref: Some(static_has_at_least_one),
    },
    on_before_popup: Some(on_before_popup),
    on_after_created: Some(on_after_created),
    do_close: ptr::null(),
    on_before_close: Some(on_before_close),
};

unsafe extern "system" fn client_get_lifespan(_: *mut cef_client_t) -> *mut cef_life_span_handler_t {
    &raw mut LIFESPAN_HANDLER
}

unsafe extern "system" fn client_get_request(_: *mut cef_client_t) -> *mut cef_request_handler_t {
    &raw mut REQUEST_HANDLER
}

fn ensure_flash_plugin_preference(cache_dir: &Path) {
    let pref_path = cache_dir.join("Preferences");
    let mut root: serde_json::Value = std::fs::read_to_string(&pref_path)
        .ok()
        .and_then(|s| serde_json::from_str(&s).ok())
        .unwrap_or_else(|| serde_json::json!({}));
    if let Some(obj) = root.as_object_mut() {
        let profile = obj
            .entry("profile")
            .or_insert_with(|| serde_json::json!({}));
        if let Some(p_obj) = profile.as_object_mut() {
            let dcsv = p_obj
                .entry("default_content_setting_values")
                .or_insert_with(|| serde_json::json!({}));
            if let Some(d_obj) = dcsv.as_object_mut() {
                d_obj.insert("plugins".to_owned(), serde_json::json!(1));
            }
        }
    }
    if let Ok(text) = serde_json::to_string(&root) {
        let _ = std::fs::write(&pref_path, text);
    }
}

fn find_cef_root(exe_dir: &Path) -> Option<PathBuf> {
    let candidates = [
        exe_dir.join("Components").join("YeGuoLight").join("Assets").join("CefSharp"),
        exe_dir.join("Assets").join("CefSharp"),
        exe_dir.to_path_buf(),
    ];
    candidates
        .into_iter()
        .find(|d| d.join("libcef.dll").is_file())
}

fn find_flash_dll(exe_dir: &Path) -> Option<PathBuf> {
    let candidates = [
        exe_dir
            .join("Components")
            .join("YeGuoLight")
            .join("Assets")
            .join("Plugins")
            .join("pepflashplayer.dll"),
        exe_dir.join("Assets").join("Plugins").join("pepflashplayer.dll"),
    ];
    candidates.into_iter().find(|p| p.is_file())
}

fn main() {
    // Legacy Adobe Pepper Flash (`pepflashplayer.dll`) invokes `%ComSpec% /c echo NOT SANDBOXED`
    // on startup, which flashes a cmd.exe console window. Pointing `ComSpec` at this GUI-subsystem
    // binary and exiting immediately on `/c` eliminates the flash at the root with zero extra EXEs.
    if std::env::args()
        .skip(1)
        .any(|a| a.eq_ignore_ascii_case("/c") || a.eq_ignore_ascii_case("/k"))
    {
        std::process::exit(0);
    }

    // Match YeGuo.P's Per-Monitor-V2 DPI awareness so physical screen coordinates from
    // `MoveWindow` are never double-scaled on 125%/150%/200% Windows displays.
    enable_high_dpi_awareness();

    let exe_path = std::env::current_exe().expect("current_exe");
    unsafe {
        std::env::set_var("ComSpec", &exe_path);
    }
    let exe_dir = exe_path.parent().expect("exe_dir");
    let Some(cef_dir) = find_cef_root(exe_dir) else {
        eprintln!("YeGuo.Cef84: 未找到 Components\\YeGuoLight\\Assets\\CefSharp\\libcef.dll");
        std::process::exit(2);
    };

    if let Some(flash) = find_flash_dll(exe_dir) {
        let _ = FLASH_PATH.set(flash.display().to_string());
    }

    let cef_dir_w = to_wide_z(cef_dir.as_os_str());
    let libcef_w = to_wide_z(cef_dir.join("libcef.dll").as_os_str());
    unsafe {
        SetDllDirectoryW(cef_dir_w.as_ptr());
    }
    let module = unsafe { LoadLibraryW(libcef_w.as_ptr()) };
    if module.is_null() {
        eprintln!("YeGuo.Cef84: LoadLibraryW(libcef.dll) failed");
        std::process::exit(3);
    }

    unsafe {
        type FnCefEnableHighDpi = unsafe extern "C" fn();
        if let Some(enable_hidpi) =
            load_sym::<FnCefEnableHighDpi>(module, c"cef_enable_highdpi_support")
        {
            enable_hidpi();
        }
    }

    let api = unsafe {
        CefApi {
            execute_process: load_sym(module, c"cef_execute_process").expect("cef_execute_process"),
            initialize: load_sym(module, c"cef_initialize").expect("cef_initialize"),
            run_message_loop: load_sym(module, c"cef_run_message_loop")
                .expect("cef_run_message_loop"),
            quit_message_loop: load_sym(module, c"cef_quit_message_loop")
                .expect("cef_quit_message_loop"),
            shutdown: load_sym(module, c"cef_shutdown").expect("cef_shutdown"),
            create_browser: load_sym(module, c"cef_browser_host_create_browser")
                .expect("cef_browser_host_create_browser"),
            get_global_context: load_sym(module, c"cef_request_context_get_global_context")
                .expect("cef_request_context_get_global_context"),
            value_create: load_sym(module, c"cef_value_create").expect("cef_value_create"),
            string_userfree_free: load_sym(module, c"cef_string_userfree_utf16_free")
                .expect("cef_string_userfree_utf16_free"),
        }
    };
    let _ = CEF_API.set(api);

    let mut app = cef_app_t {
        base: static_base(std::mem::size_of::<cef_app_t>()),
        on_before_command_line_processing: Some(on_before_command_line),
        on_register_custom_schemes: ptr::null(),
        get_resource_bundle_handler: ptr::null(),
        get_browser_process_handler: ptr::null(),
        get_render_process_handler: ptr::null(),
    };

    let main_args = cef_main_args_t {
        instance: unsafe { GetModuleHandleW(ptr::null()) },
    };

    // Subprocess dispatch (renderer / GPU / PPAPI Flash)
    let exit_code = unsafe {
        (CEF_API.get().unwrap().execute_process)(&main_args, &mut app, ptr::null_mut())
    };
    if exit_code >= 0 {
        std::process::exit(exit_code);
    }

    // Parse browser process CLI options
    let mut url = String::new();
    let mut cache_dir = exe_dir
        .join("UserData")
        .join("Light")
        .join("Cef84Cache")
        .display()
        .to_string();
    let mut ipc_url = String::new();
    let mut ipc_token = String::new();
    let mut parent_hwnd: usize = 0;
    let mut bounds: (c_int, c_int, c_int, c_int) = (CW_USEDEFAULT, CW_USEDEFAULT, 986, 620);

    let mut args = std::env::args().skip(1);
    while let Some(arg) = args.next() {
        match arg.as_str() {
            "--url" => {
                if let Some(v) = args.next() {
                    url = v;
                }
            }
            "--cache" => {
                if let Some(v) = args.next() {
                    cache_dir = v;
                }
            }
            "--bridge-ipc-url" => {
                if let Some(v) = args.next() {
                    ipc_url = v;
                }
            }
            "--bridge-ipc-token" => {
                if let Some(v) = args.next() {
                    ipc_token = v;
                }
            }
            "--parent-hwnd" => {
                if let Some(v) = args.next() {
                    parent_hwnd = v.parse::<usize>().unwrap_or(0);
                }
            }
            "--bounds" => {
                if let Some(v) = args.next() {
                    let nums: Vec<c_int> = v
                        .split(',')
                        .filter_map(|s| s.trim().parse::<c_int>().ok())
                        .collect();
                    if nums.len() == 4 {
                        bounds = (nums[0], nums[1], nums[2].max(100), nums[3].max(100));
                    }
                }
            }
            "--zoom" => {
                if let Some(v) = args.next()
                    && let Ok(z) = v.trim().parse::<f64>()
                    && z.is_finite()
                {
                    TARGET_ZOOM_BITS.store(z.to_bits(), Ordering::SeqCst);
                }
            }
            _ => {}
        }
    }
    // Standalone pure-launcher mode (double-clicked directly without YeGuo.P parent):
    // Spin up a lightweight local server providing the 5-channel selector + 5-channel viewport cropping.
    if parent_hwnd == 0
        && ipc_url.is_empty()
        && let Some((base, tok)) = spawn_standalone_server()
    {
        ipc_url = base.clone();
        ipc_token = tok;
        if url.is_empty() {
            url = format!("{base}/");
        }
    }
    if url.is_empty() {
        url = "https://www.picatown.com/info/".to_owned();
    }
    if !ipc_url.is_empty() && !ipc_token.is_empty() {
        let _ = BRIDGE_IPC.set((ipc_url, ipc_token));
    }

    // When embedded as a child window, listen on stdin for RELBOUNDS / BOUNDS / SHOW / RELOAD / CLOSE
    // AND run a 60fps Win32 GetWindowRect(owner) tracker so dragging YeGuo P moves us in lockstep.
    if parent_hwnd != 0 {
        OWNER_HWND.store(parent_hwnd, Ordering::SeqCst);
        update_rel_bounds_from_screen(bounds.0, bounds.1, bounds.2, bounds.3);
        spawn_owner_tracker();
        std::thread::spawn(|| {
            use std::io::BufRead;
            let stdin = std::io::stdin();
            for line in stdin.lock().lines().map_while(Result::ok) {
                let parts: Vec<&str> = line.split_whitespace().collect();
                match parts.first().copied() {
                    Some("RELBOUNDS") if parts.len() == 5 || parts.len() == 6 => {
                        if let (Ok(rx), Ok(ry), Ok(w), Ok(h)) = (
                            parts[1].parse::<c_int>(),
                            parts[2].parse::<c_int>(),
                            parts[3].parse::<c_int>(),
                            parts[4].parse::<c_int>(),
                        ) {
                            set_rel_bounds(rx, ry, w, h);
                            if let Some(z_str) = parts.get(5)
                                && let Ok(z) = z_str.parse::<f64>()
                                && z.is_finite()
                            {
                                let prev = f64::from_bits(TARGET_ZOOM_BITS.load(Ordering::SeqCst));
                                if (z - prev).abs() > 0.002 {
                                    apply_browser_zoom(z);
                                }
                            }
                        }
                    }
                    Some("BOUNDS") if parts.len() == 5 || parts.len() == 6 => {
                        if let (Ok(x), Ok(y), Ok(w), Ok(h)) = (
                            parts[1].parse::<c_int>(),
                            parts[2].parse::<c_int>(),
                            parts[3].parse::<c_int>(),
                            parts[4].parse::<c_int>(),
                        ) {
                            update_rel_bounds_from_screen(x, y, w, h);
                            if let Some(z_str) = parts.get(5)
                                && let Ok(z) = z_str.parse::<f64>()
                                && z.is_finite()
                            {
                                let prev = f64::from_bits(TARGET_ZOOM_BITS.load(Ordering::SeqCst));
                                if (z - prev).abs() > 0.002 {
                                    apply_browser_zoom(z);
                                }
                            }
                        }
                    }
                    Some("SHOW") if parts.len() == 2 => {
                        let show = parts[1] == "1";
                        WANT_VISIBLE.store(show, Ordering::SeqCst);
                        let hwnd = CHILD_HWND.load(Ordering::SeqCst) as *mut c_void;
                        if !hwnd.is_null() {
                            let cmd = if show { SW_SHOWNA } else { SW_HIDE };
                            unsafe {
                                ShowWindowAsync(hwnd, cmd);
                            }
                        }
                    }
                    Some("RELOAD") => {
                        let br = BROWSER_PTR.load(Ordering::SeqCst) as *mut cef_browser_t;
                        if !br.is_null() {
                            unsafe {
                                if let Some(reload) = (*br).reload {
                                    reload(br);
                                }
                            }
                        }
                    }
                    Some("CLOSE") => {
                        let hwnd = CHILD_HWND.load(Ordering::SeqCst) as *mut c_void;
                        if !hwnd.is_null() {
                            unsafe {
                                PostMessageW(hwnd, WM_CLOSE, 0, 0);
                            }
                        }
                        break;
                    }
                    _ => {}
                }
            }
            // Stdin closed (parent exited) -> shut down cleanly so no orphan process remains
            let hwnd = CHILD_HWND.load(Ordering::SeqCst) as *mut c_void;
            if !hwnd.is_null() {
                unsafe {
                    PostMessageW(hwnd, WM_CLOSE, 0, 0);
                }
            }
            std::thread::sleep(Duration::from_millis(250));
            std::process::exit(0);
        });
    }

    let _ = std::fs::create_dir_all(&cache_dir);
    ensure_flash_plugin_preference(Path::new(&cache_dir));

    let subproc_u16 = to_utf16_vec(&exe_path.display().to_string());
    let cache_u16 = to_utf16_vec(&cache_dir);
    let res_u16 = to_utf16_vec(&cef_dir.display().to_string());
    let locales_u16 = to_utf16_vec(&cef_dir.join("locales").display().to_string());
    let locale_u16 = to_utf16_vec("zh-CN");

    let settings = cef_settings_t {
        size: std::mem::size_of::<cef_settings_t>(),
        no_sandbox: 1,
        browser_subprocess_path: make_cef_string(&subproc_u16),
        framework_dir_path: cef_string_t::default(),
        main_bundle_path: cef_string_t::default(),
        multi_threaded_message_loop: 0,
        external_message_pump: 0,
        windowless_rendering_enabled: 0,
        command_line_args_disabled: 0,
        cache_path: make_cef_string(&cache_u16),
        root_cache_path: make_cef_string(&cache_u16),
        user_data_path: make_cef_string(&cache_u16),
        persist_session_cookies: 1,
        persist_user_preferences: 1,
        user_agent: cef_string_t::default(),
        product_version: cef_string_t::default(),
        locale: make_cef_string(&locale_u16),
        log_file: cef_string_t::default(),
        log_severity: 99, // LOGSEVERITY_DISABLE
        javascript_flags: cef_string_t::default(),
        resources_dir_path: make_cef_string(&res_u16),
        locales_dir_path: make_cef_string(&locales_u16),
        pack_loading_disabled: 0,
        remote_debugging_port: 0,
        uncaught_exception_stack_size: 0,
        ignore_certificate_errors: 0,
        background_color: 0xFF22_2230,
        accept_language_list: cef_string_t::default(),
        application_client_id_for_file_scanning: cef_string_t::default(),
    };

    let ok = unsafe {
        (CEF_API.get().unwrap().initialize)(&main_args, &settings, &mut app, ptr::null_mut())
    };
    if ok == 0 {
        eprintln!("YeGuo.Cef84: cef_initialize failed");
        std::process::exit(4);
    }

    // Enable Adobe Flash Player auto-run without click-to-play prompt
    unsafe {
        let api = CEF_API.get().unwrap();
        let ctx = (api.get_global_context)();
        let val = (api.value_create)();
        if !ctx.is_null() && !val.is_null() {
            if let Some(set_int) = (*val).set_int {
                set_int(val, 1);
            }
            if let Some(set_pref) = (*ctx).set_preference {
                let key = to_utf16_vec("profile.default_content_setting_values.plugins");
                let mut err = cef_string_t::default();
                set_pref(ctx, &make_cef_string(&key), val, &mut err);
            }
            if let Some(rel) = (*val).base.release {
                rel(&mut (*val).base);
            }
            if let Some(rel) = (*ctx).base.release {
                rel(&mut (*ctx).base);
            }
        }
    }

    let title_u16 = to_utf16_vec(if parent_hwnd != 0 {
        "YeGuo Light"
    } else {
        "皮卡堂纯净启动器"
    });
    let url_u16 = to_utf16_vec(&url);

    let win_info = cef_window_info_t {
        ex_style: if parent_hwnd != 0 {
            WS_EX_TOOLWINDOW
        } else {
            0
        },
        window_name: make_cef_string(&title_u16),
        style: if parent_hwnd != 0 {
            WS_POPUP | WS_CLIPCHILDREN | WS_VISIBLE
        } else {
            WS_OVERLAPPEDWINDOW | WS_CLIPCHILDREN | WS_CLIPSIBLINGS | WS_VISIBLE
        },
        x: bounds.0,
        y: bounds.1,
        width: bounds.2,
        height: bounds.3,
        parent_window: ptr::null_mut(),
        menu: ptr::null_mut(),
        windowless_rendering_enabled: 0,
        shared_texture_enabled: 0,
        external_begin_frame_enabled: 0,
        window: ptr::null_mut(),
    };

    let browser_settings = cef_browser_settings_t {
        size: std::mem::size_of::<cef_browser_settings_t>(),
        windowless_frame_rate: 0,
        standard_font_family: cef_string_t::default(),
        fixed_font_family: cef_string_t::default(),
        serif_font_family: cef_string_t::default(),
        sans_serif_font_family: cef_string_t::default(),
        cursive_font_family: cef_string_t::default(),
        fantasy_font_family: cef_string_t::default(),
        default_font_size: 0,
        default_fixed_font_size: 0,
        minimum_font_size: 0,
        minimum_logical_font_size: 0,
        default_encoding: cef_string_t::default(),
        remote_fonts: 0,
        javascript: STATE_ENABLED,
        javascript_close_windows: 0,
        javascript_access_clipboard: 0,
        javascript_dom_paste: 0,
        plugins: STATE_ENABLED,
        universal_access_from_file_urls: 0,
        file_access_from_file_urls: 0,
        web_security: 0,
        image_loading: 0,
        image_shrink_standalone_to_fit: 0,
        text_area_resize: 0,
        tab_to_links: 0,
        local_storage: STATE_ENABLED,
        databases: 0,
        application_cache: 0,
        webgl: STATE_ENABLED,
        background_color: 0xFF22_2230,
        accept_language_list: cef_string_t::default(),
    };

    let mut client = cef_client_t {
        base: static_base(std::mem::size_of::<cef_client_t>()),
        get_audio_handler: ptr::null(),
        get_context_menu_handler: ptr::null(),
        get_dialog_handler: ptr::null(),
        get_display_handler: ptr::null(),
        get_download_handler: ptr::null(),
        get_drag_handler: ptr::null(),
        get_find_handler: ptr::null(),
        get_focus_handler: ptr::null(),
        get_jsdialog_handler: ptr::null(),
        get_keyboard_handler: ptr::null(),
        get_life_span_handler: Some(client_get_lifespan),
        get_load_handler: ptr::null(),
        get_render_handler: ptr::null(),
        get_request_handler: Some(client_get_request),
        on_process_message_received: ptr::null(),
    };

    unsafe {
        (CEF_API.get().unwrap().create_browser)(
            &win_info,
            &mut client,
            &make_cef_string(&url_u16),
            &browser_settings,
            ptr::null_mut(),
            ptr::null_mut(),
        );
        (CEF_API.get().unwrap().run_message_loop)();
        (CEF_API.get().unwrap().shutdown)();
    }
}

const LOGO_OFFICIAL: &[u8] = include_bytes!("../../../src/assets/channels/official.png");
const LOGO_QQ: &[u8] = include_bytes!("../../../src/assets/channels/qq.png");
const LOGO_4399: &[u8] = include_bytes!("../../../src/assets/channels/4399.png");
const LOGO_7K7K: &[u8] = include_bytes!("../../../src/assets/channels/7k7k.png");
const LOGO_2144: &[u8] = include_bytes!("../../../src/assets/channels/2144.png");

const LAUNCHER_HTML: &str = r#"<!doctype html>
<html lang="zh-CN">
<head>
<meta charset="utf-8" />
<title>皮卡堂纯净启动器</title>
<style>
*{box-sizing:border-box;margin:0;padding:0;user-select:none}
html,body{width:100vw;height:100vh;overflow:hidden;background:#eef2f7;font-family:"Microsoft YaHei","PingFang SC",sans-serif;display:flex;align-items:center;justify-content:center}
.row{display:flex;flex-wrap:wrap;align-items:center;justify-content:center;gap:24px;padding:24px}
.card{display:flex;flex-direction:column;align-items:center;gap:12px;text-decoration:none;color:#2c3440;cursor:pointer;outline:none}
.tile{width:142px;height:142px;border-radius:22px;background:#fff;padding:16px;display:flex;align-items:center;justify-content:center;box-shadow:0 6px 20px rgba(15,23,42,.07);border:2px solid transparent;transition:transform .16s ease,box-shadow .16s ease,border-color .16s ease}
.card:hover .tile,.card:focus .tile{transform:translateY(-4px);box-shadow:0 12px 28px rgba(15,23,42,.12);border-color:#3a7ca5}
.tile img{max-width:100%;max-height:100%;object-fit:contain;-webkit-user-drag:none}
.label{font-size:14px;font-weight:500}
</style>
</head>
<body>
<div class="row">
  <a class="card" href="https://www.picatown.com/info/"><div class="tile"><img src="/logo/official.png" alt="官方服"/></div><span class="label">官方服</span></a>
  <a class="card" href="https://game.qzone.qq.com/1105053800"><div class="tile"><img src="/logo/qq.png" alt="腾讯服"/></div><span class="label">腾讯服</span></a>
  <a class="card" href="https://my.4399.com/yxpkt/"><div class="tile"><img src="/logo/4399.png" alt="4399"/></div><span class="label">4399</span></a>
  <a class="card" href="https://news.7k7k.com/pkt/"><div class="tile"><img src="/logo/7k7k.png" alt="7k7k"/></div><span class="label">7k7k</span></a>
  <a class="card" href="https://web.2144.cn/pkt"><div class="tile"><img src="/logo/2144.png" alt="2144"/></div><span class="label">2144</span></a>
</div>
</body>
</html>"#;

fn standalone_back_pill(home_url: &str) -> String {
    format!(
        r#"<style id="yg-standalone-back">#yg-back-home{{position:fixed!important;left:10px!important;top:10px!important;z-index:2147483647!important;padding:5px 11px!important;border-radius:999px!important;background:rgba(20,22,32,.72)!important;color:#fff!important;font:500 12px/1 "Microsoft YaHei",sans-serif!important;text-decoration:none!important;opacity:.22!important;transition:opacity .15s ease!important;visibility:visible!important;backdrop-filter:blur(6px)!important;}}#yg-back-home:hover{{opacity:1!important;}}</style><script>(function(){{if(window!==window.top)return;function add(){{if(document.getElementById('yg-back-home')||!document.body)return;var a=document.createElement('a');a.id='yg-back-home';a.href='{home_url}/';a.textContent='← 选服';document.body.appendChild(a);}}document.addEventListener('DOMContentLoaded',add);setInterval(add,1000);add();}})();</script>"#
    )
}

fn is_7k7k_standalone(u: &url::Url) -> bool {
    let host = u.host_str().unwrap_or("").to_ascii_lowercase();
    let path = u.path().trim_end_matches('/').to_ascii_lowercase();
    ((host == "www.7k7k.com" || host == "7k7k.com") && path == "/special/pikatang")
        || (host == "news.7k7k.com" && (path == "/pkt" || path == "/pkt/index.html"))
}

fn inject_head(html_bytes: &[u8], snippet: &str) -> Vec<u8> {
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

fn write_http(stream: &mut TcpStream, status: &str, content_type: &str, body: &[u8]) {
    let head = format!(
        "HTTP/1.1 {status}\r\nContent-Type: {content_type}\r\nContent-Length: {}\r\nCache-Control: no-store\r\nConnection: close\r\n\r\n",
        body.len()
    );
    let _ = stream.write_all(head.as_bytes());
    if !body.is_empty() {
        let _ = stream.write_all(body);
    }
    let _ = stream.flush();
}

fn spawn_standalone_server() -> Option<(String, String)> {
    let listener = TcpListener::bind("127.0.0.1:0").ok()?;
    let port = listener.local_addr().ok()?.port();
    let base_url = format!("http://127.0.0.1:{port}");
    let token = format!("standalone-{port}");
    let base_clone = base_url.clone();
    let tok_clone = token.clone();

    std::thread::spawn(move || {
        for stream in listener.incoming().flatten() {
            let base_c = base_clone.clone();
            let tok_c = tok_clone.clone();
            std::thread::spawn(move || {
                handle_standalone_http(stream, &base_c, &tok_c);
            });
        }
    });
    Some((base_url, token))
}

fn handle_standalone_http(mut stream: TcpStream, base_url: &str, expected_token: &str) {
    let _ = stream.set_read_timeout(Some(Duration::from_secs(5)));
    let _ = stream.set_write_timeout(Some(Duration::from_secs(10)));
    let Ok(cloned) = stream.try_clone() else {
        return;
    };
    let mut reader = BufReader::new(cloned);
    let mut req_line = String::new();
    if reader.read_line(&mut req_line).is_err() || req_line.is_empty() {
        return;
    }

    let mut cef_token = String::new();
    let mut target_url = String::new();
    let mut content_length: usize = 0;
    let mut line = String::new();
    for _ in 0..64 {
        line.clear();
        match reader.read_line(&mut line) {
            Ok(0) | Err(_) => break,
            Ok(_) if line == "\r\n" || line == "\n" => break,
            Ok(_) => {
                if let Some((k, v)) = line.split_once(':') {
                    let key = k.trim();
                    let val = v.trim();
                    if key.eq_ignore_ascii_case("x-yeguo-cef-token") {
                        cef_token = val.to_owned();
                    } else if key.eq_ignore_ascii_case("x-target-url") {
                        target_url = val.to_owned();
                    } else if key.eq_ignore_ascii_case("content-length") {
                        content_length = val.parse::<usize>().unwrap_or(0).min(2 * 1024 * 1024);
                    }
                }
            }
        }
    }

    let mut parts = req_line.split_whitespace();
    let method = parts.next().unwrap_or("");
    let path = parts.next().unwrap_or("/").split('?').next().unwrap_or("/");

    if method.eq_ignore_ascii_case("GET") {
        match path {
            "/" | "/index.html" => {
                write_http(&mut stream, "200 OK", "text/html; charset=utf-8", LAUNCHER_HTML.as_bytes());
            }
            "/logo/official.png" => write_http(&mut stream, "200 OK", "image/png", LOGO_OFFICIAL),
            "/logo/qq.png" => write_http(&mut stream, "200 OK", "image/png", LOGO_QQ),
            "/logo/4399.png" => write_http(&mut stream, "200 OK", "image/png", LOGO_4399),
            "/logo/7k7k.png" => write_http(&mut stream, "200 OK", "image/png", LOGO_7K7K),
            "/logo/2144.png" => write_http(&mut stream, "200 OK", "image/png", LOGO_2144),
            _ => write_http(&mut stream, "404 Not Found", "text/plain", b"not found"),
        }
        return;
    }

    if !method.eq_ignore_ascii_case("POST") || cef_token != expected_token {
        write_http(&mut stream, "403 Forbidden", "text/plain", b"forbidden");
        return;
    }

    if path == "/_private_bridge/check" {
        let matched = url::Url::parse(&target_url).ok().is_some_and(|u| {
            is_7k7k_standalone(&u)
                || yeguo_light_viewport::select_filter(yeguo_light_viewport::ResponseMeta {
                    method: "GET",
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
                .is_some()
        });
        write_http(&mut stream, "200 OK", "text/plain", if matched { b"S" } else { b"" });
        return;
    }

    if path == "/_private_bridge/rewrite" {
        let mut body = vec![0u8; content_length];
        if content_length == 0 || reader.read_exact(&mut body).is_err() {
            write_http(&mut stream, "204 No Content", "text/plain", b"");
            return;
        }
        let back = standalone_back_pill(base_url);
        if let Ok(u) = url::Url::parse(&target_url) {
            if is_7k7k_standalone(&u) {
                let css = format!(
                    r#"<style>html,body{{width:100vw!important;height:100vh!important;margin:0!important;padding:0!important;overflow:hidden!important;background:#1e202c!important;}}body *{{visibility:hidden!important;}}iframe.ifm{{visibility:visible!important;position:fixed!important;left:0!important;top:0!important;width:100vw!important;height:100vh!important;margin:0!important;border:0!important;z-index:2147483000!important;}}</style>{back}"#
                );
                let out = inject_head(&body, &css);
                write_http(&mut stream, "200 OK", "text/html; charset=utf-8", &out);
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
                    let extra = match filter {
                        yeguo_light_viewport::Filter::Official => format!(
                            r#"<style>html,body{{width:100vw!important;height:100vh!important;margin:0!important;padding:0!important;overflow:hidden!important;background:#1e202c!important;}}html[data-yeguo-game-only] body#home,html[data-yeguo-game-only] body#home>.head_box,html[data-yeguo-game-only] body#home>.head_box>.container{{display:flex!important;align-items:center!important;justify-content:center!important;width:100vw!important;height:100vh!important;}}</style>{back}"#
                        ),
                        yeguo_light_viewport::Filter::Qq => format!(
                            r#"<style>html,body{{width:100vw!important;height:100vh!important;margin:0!important;padding:0!important;overflow:hidden!important;background:#1e202c!important;}}iframe[src*='qidian.qq.com'],.top-fix-bar,#top_nav{{display:none!important;}}html[data-yg-qq-ready] body *{{visibility:hidden!important;}}html[data-yg-qq-ready] iframe[data-yg-qq-game]{{visibility:visible!important;position:fixed!important;left:50%!important;top:50%!important;width:950px!important;height:562px!important;border:0!important;transform:translate(-50%,-50%)!important;z-index:2147483000!important;}}</style><script>(function(){{function s(){{var fs=document.querySelectorAll('iframe');for(var i=0;i<fs.length;i++){{var f=fs[i],src=(f.getAttribute('src')||'').toLowerCase();if(src.indexOf('picatown.com')>=0||f.id==='app_canvas_frame'){{f.setAttribute('data-yg-qq-game','1');document.documentElement.setAttribute('data-yg-qq-ready','1');}}}}}}new MutationObserver(s).observe(document.documentElement,{{childList:true,subtree:true,attributes:true}});setInterval(s,800);s();}})();</script>{back}"#
                        ),
                        yeguo_light_viewport::Filter::C4399 => format!(
                            "<script>{}</script>{back}",
                            yeguo_light_viewport::C4399_SCRIPT
                        ),
                        yeguo_light_viewport::Filter::C2144 { post: true } => format!(
                            r#"<style>html,body{{width:100vw!important;height:100vh!important;margin:0!important;padding:0!important;overflow:hidden!important;background:#1e202c!important;}}.wph-header{{display:none!important;height:0!important;overflow:hidden!important;}}.iframeWrap{{position:fixed!important;left:0!important;top:0!important;width:100vw!important;height:100vh!important;margin:0!important;padding:0!important;}}.iframeWrap iframe{{width:100%!important;height:100%!important;border:0!important;display:block!important;}}</style>{back}"#
                        ),
                        yeguo_light_viewport::Filter::C2144 { post: false } => back,
                    };
                    let out = inject_head(&res.bytes, &extra);
                    write_http(&mut stream, "200 OK", "text/html; charset=utf-8", &out);
                    return;
                }
            }
        }
        write_http(&mut stream, "204 No Content", "text/plain", b"");
        return;
    }

    write_http(&mut stream, "404 Not Found", "text/plain", b"not found");
}
