//! Public dynamic C-ABI v1 loader for an optional local private bridge DLL (`yeguo_light_bridge.dll`).
//! Contains zero private protocol, cipher, or endpoint details.

use std::{
    ffi::{CStr, OsStr, c_void},
    os::windows::ffi::OsStrExt,
    path::{Path, PathBuf},
    ptr, slice,
    sync::Mutex,
};

use serde::Deserialize;
pub type Slots = [i32; 10];

const EXPECTED_ABI_VERSION: u32 = 1;

#[cfg(windows)]
#[link(name = "kernel32")]
unsafe extern "system" {
    fn LoadLibraryW(lp_lib_file_name: *const u16) -> *mut c_void;
    fn GetProcAddress(h_module: *mut c_void, lp_proc_name: *const i8) -> *mut c_void;
    fn FreeLibrary(h_lib_module: *mut c_void) -> i32;
}

type FnAbiVersion = unsafe extern "C" fn() -> u32;
type FnCreate = unsafe extern "C" fn() -> *mut c_void;
type FnDestroy = unsafe extern "C" fn(*mut c_void);
type FnStart = unsafe extern "C" fn(*mut c_void) -> i32;
type FnStop = unsafe extern "C" fn(*mut c_void);
type FnIsPotentialServerList = unsafe extern "C" fn(*const u8, usize) -> i32;
type FnShouldDisableCache = unsafe extern "C" fn(*const u8, usize, *const u8, usize) -> i32;
type FnRewriteServerList = unsafe extern "C" fn(
    *mut c_void,
    *const u8,
    usize,
    *const u8,
    usize,
    *mut *mut u8,
    *mut usize,
) -> i32;
type FnGetStateJson = unsafe extern "C" fn(*mut c_void, *mut *mut u8, *mut usize) -> i32;
type FnApplyLocalOutfit = unsafe extern "C" fn(*mut c_void, i64, *const i32, usize) -> i32;
type FnRestoreOriginal = unsafe extern "C" fn(*mut c_void, i64) -> i32;
type FnFreeBuf = unsafe extern "C" fn(*mut u8, usize);

#[derive(Debug, Clone, Deserialize)]
#[serde(rename_all = "camelCase")]
#[allow(dead_code)]
pub struct PrivateBridgeState {
    pub running: bool,
    pub connected: bool,
    pub can_apply: bool,
    pub generation: u64,
    pub actor_id: Option<i64>,
    #[serde(default)]
    pub actor_name: Option<String>,
    pub original_slots: Option<Vec<i32>>,
    pub effective_slots: Option<Vec<i32>>,
    pub status: String,
}

struct LoadedBridge {
    module: *mut c_void,
    handle: *mut c_void,
    destroy: FnDestroy,
    stop: FnStop,
    is_potential_server_list: FnIsPotentialServerList,
    should_disable_cache: FnShouldDisableCache,
    rewrite_server_list: FnRewriteServerList,
    get_state_json: FnGetStateJson,
    apply_local_outfit: FnApplyLocalOutfit,
    restore_original: FnRestoreOriginal,
    free_buf: FnFreeBuf,
}

unsafe impl Send for LoadedBridge {}

impl Drop for LoadedBridge {
    fn drop(&mut self) {
        unsafe {
            (self.stop)(self.handle);
            (self.destroy)(self.handle);
            #[cfg(windows)]
            FreeLibrary(self.module);
        }
    }
}

pub struct PrivateBridgeRuntime {
    inner: Mutex<Option<LoadedBridge>>,
}

#[cfg(windows)]
unsafe fn load_sym<T>(module: *mut c_void, name: &CStr) -> Option<T> {
    let raw = unsafe { GetProcAddress(module, name.as_ptr()) };
    if raw.is_null() {
        return None;
    }
    Some(unsafe { std::mem::transmute_copy(&raw) })
}

fn candidate_dll_paths(install_root: &Path) -> Vec<PathBuf> {
    let mut paths = Vec::new();
    if let Ok(env_path) = std::env::var("YEGUO_PRIVATE_BRIDGE_DLL") {
        let p = PathBuf::from(env_path.trim());
        if p.is_file() {
            paths.push(p);
        }
    }
    if let Ok(exe) = std::env::current_exe()
        && let Some(dir) = exe.parent()
    {
        let p = dir.join("yeguo_light_bridge.dll");
        if p.is_file() {
            paths.push(p);
        }
    }
    let p = install_root.join("yeguo_light_bridge.dll");
    if p.is_file() && !paths.contains(&p) {
        paths.push(p);
    }
    paths
}

impl PrivateBridgeRuntime {
    pub fn try_load(install_root: &Path) -> Self {
        #[cfg(windows)]
        {
            for path in candidate_dll_paths(install_root) {
                if let Some(loaded) = Self::load_from_path(&path) {
                    return Self {
                        inner: Mutex::new(Some(loaded)),
                    };
                }
            }
        }
        Self {
            inner: Mutex::new(None),
        }
    }

    #[cfg(windows)]
    fn load_from_path(path: &Path) -> Option<LoadedBridge> {
        let wide: Vec<u16> = OsStr::new(path)
            .encode_wide()
            .chain(std::iter::once(0))
            .collect();
        let module = unsafe { LoadLibraryW(wide.as_ptr()) };
        if module.is_null() {
            return None;
        }
        let loaded = (|| -> Option<LoadedBridge> {
            unsafe {
                let abi: FnAbiVersion = load_sym(module, c"yeguo_bridge_abi_version")?;
                if abi() != EXPECTED_ABI_VERSION {
                    return None;
                }
                let create: FnCreate = load_sym(module, c"yeguo_bridge_create")?;
                let destroy: FnDestroy = load_sym(module, c"yeguo_bridge_destroy")?;
                let start: FnStart = load_sym(module, c"yeguo_bridge_start")?;
                let stop: FnStop = load_sym(module, c"yeguo_bridge_stop")?;
                let is_potential_server_list: FnIsPotentialServerList =
                    load_sym(module, c"yeguo_bridge_is_potential_server_list_url")?;
                let should_disable_cache: FnShouldDisableCache =
                    load_sym(module, c"yeguo_bridge_should_disable_cache")?;
                let rewrite_server_list: FnRewriteServerList =
                    load_sym(module, c"yeguo_bridge_rewrite_server_list")?;
                let get_state_json: FnGetStateJson =
                    load_sym(module, c"yeguo_bridge_get_state_json")?;
                let apply_local_outfit: FnApplyLocalOutfit =
                    load_sym(module, c"yeguo_bridge_apply_local_outfit")?;
                let restore_original: FnRestoreOriginal =
                    load_sym(module, c"yeguo_bridge_restore_original")?;
                let free_buf: FnFreeBuf = load_sym(module, c"yeguo_bridge_free_buf")?;

                let handle = create();
                if handle.is_null() {
                    return None;
                }
                if start(handle) != 0 {
                    destroy(handle);
                    return None;
                }
                Some(LoadedBridge {
                    module,
                    handle,
                    destroy,
                    stop,
                    is_potential_server_list,
                    should_disable_cache,
                    rewrite_server_list,
                    get_state_json,
                    apply_local_outfit,
                    restore_original,
                    free_buf,
                })
            }
        })();

        if loaded.is_none() {
            unsafe {
                FreeLibrary(module);
            }
        }
        loaded
    }

    #[allow(dead_code)]
    pub fn is_loaded(&self) -> bool {
        self.inner
            .lock()
            .map(|g| g.is_some())
            .unwrap_or(false)
    }

    pub fn is_potential_server_list_url(&self, url: &str) -> bool {
        let Ok(guard) = self.inner.lock() else {
            return false;
        };
        let Some(bridge) = guard.as_ref() else {
            return false;
        };
        unsafe { (bridge.is_potential_server_list)(url.as_ptr(), url.len()) == 1 }
    }

    pub fn should_disable_cache(&self, method: &str, url: &str) -> bool {
        let Ok(guard) = self.inner.lock() else {
            return false;
        };
        let Some(bridge) = guard.as_ref() else {
            return false;
        };
        unsafe {
            (bridge.should_disable_cache)(method.as_ptr(), method.len(), url.as_ptr(), url.len())
                == 1
        }
    }

    pub fn rewrite_server_list(&self, url: &str, body: &[u8]) -> Option<Vec<u8>> {
        let guard = self.inner.lock().ok()?;
        let bridge = guard.as_ref()?;
        let mut ptr_out: *mut u8 = ptr::null_mut();
        let mut len_out: usize = 0;
        let rc = unsafe {
            (bridge.rewrite_server_list)(
                bridge.handle,
                url.as_ptr(),
                url.len(),
                body.as_ptr(),
                body.len(),
                &mut ptr_out,
                &mut len_out,
            )
        };
        if rc == 1 && !ptr_out.is_null() && len_out > 0 {
            let rewritten = unsafe { slice::from_raw_parts(ptr_out, len_out) }.to_vec();
            unsafe { (bridge.free_buf)(ptr_out, len_out) };
            Some(rewritten)
        } else {
            None
        }
    }

    pub fn state(&self) -> Option<PrivateBridgeState> {
        let guard = self.inner.lock().ok()?;
        let bridge = guard.as_ref()?;
        let mut ptr_out: *mut u8 = ptr::null_mut();
        let mut len_out: usize = 0;
        let rc = unsafe { (bridge.get_state_json)(bridge.handle, &mut ptr_out, &mut len_out) };
        if rc != 0 || ptr_out.is_null() || len_out == 0 {
            return None;
        }
        let json_bytes = unsafe { slice::from_raw_parts(ptr_out, len_out) }.to_vec();
        unsafe { (bridge.free_buf)(ptr_out, len_out) };
        serde_json::from_slice(&json_bytes).ok()
    }

    pub fn apply_local_outfit(&self, actor_id: i64, slots: &Slots) -> Result<(), String> {
        let guard = self
            .inner
            .lock()
            .map_err(|_| "private bridge lock poisoned".to_owned())?;
        let bridge = guard
            .as_ref()
            .ok_or_else(|| "私有 Rust 桥接库未加载".to_owned())?;
        let rc = unsafe {
            (bridge.apply_local_outfit)(bridge.handle, actor_id, slots.as_ptr(), slots.len())
        };
        if rc == 0 {
            Ok(())
        } else {
            Err(format!("私桥本地试穿注入失败 (rc={rc})"))
        }
    }

    pub fn restore_original(&self, actor_id: i64) -> Result<(), String> {
        let guard = self
            .inner
            .lock()
            .map_err(|_| "private bridge lock poisoned".to_owned())?;
        let bridge = guard
            .as_ref()
            .ok_or_else(|| "私有 Rust 桥接库未加载".to_owned())?;
        let rc = unsafe { (bridge.restore_original)(bridge.handle, actor_id) };
        if rc == 0 {
            Ok(())
        } else {
            Err(format!("私桥还原原始穿搭失败 (rc={rc})"))
        }
    }
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn gracefully_handles_missing_private_dll() {
        let rt = PrivateBridgeRuntime::try_load(Path::new(r"C:\nonexistent-yeguo-bridge-dir"));
        if std::env::var("YEGUO_PRIVATE_BRIDGE_DLL").is_err()
            && !std::env::current_exe()
                .ok()
                .and_then(|p| p.parent().map(|d| d.join("yeguo_light_bridge.dll").is_file()))
                .unwrap_or(false)
        {
            assert!(!rt.is_loaded());
            assert!(rt.state().is_none());
        }
    }

    #[test]
    fn dynamically_loads_private_dll_when_present() {
        let sandbox = Path::new(r"F:\Rust\YeGuoRustBuild\dev-sandbox\App");
        if sandbox.join("yeguo_light_bridge.dll").is_file() {
            let rt = PrivateBridgeRuntime::try_load(sandbox);
            assert!(rt.is_loaded(), "should load yeguo_light_bridge.dll");
            let st = rt.state().expect("should return valid state json");
            assert!(st.running);
            assert!(!st.connected);
        }
    }
}
