//! Windows system ICU adapter for the explicit TextComparison port.
//! Collation tailoring follows the IgnoreCase-only behavior in .NET runtime,
//! src/native/libs/System.Globalization.Native/pal_collation.c (MIT).
//! System ICU data stays with the OS; the application does not bundle .NET.
#[cfg(windows)]
mod system {
    use std::{
        cmp::Ordering,
        ffi::{CString, c_char, c_void},
        ptr::{self, NonNull},
        sync::OnceLock,
    };
    use yeguo_text::TextComparison;

    #[link(name = "kernel32")]
    unsafe extern "system" {
        fn LoadLibraryExW(name: *const u16, file: *mut c_void, flags: u32) -> *mut c_void;
        fn GetProcAddress(module: *mut c_void, name: *const u8) -> *mut c_void;
        fn FreeLibrary(module: *mut c_void) -> i32;
    }
    type Open = unsafe extern "C" fn(*const c_char, *mut i32) -> *mut c_void;
    type GetRules = unsafe extern "C" fn(*const c_void, *mut i32) -> *const u16;
    type OpenRules =
        unsafe extern "C" fn(*const u16, i32, i32, i32, *mut c_void, *mut i32) -> *mut c_void;
    type Compare = unsafe extern "C" fn(*const c_void, *const u16, i32, *const u16, i32) -> i32;
    type Close = unsafe extern "C" fn(*mut c_void);
    type Upper = unsafe extern "C" fn(i32) -> i32;
    type SearchOpen = unsafe extern "C" fn(
        *const u16,
        i32,
        *const u16,
        i32,
        *const c_void,
        *mut c_void,
        *mut i32,
    ) -> *mut c_void;
    type SearchFirst = unsafe extern "C" fn(*mut c_void, *mut i32) -> i32;
    type SearchClose = unsafe extern "C" fn(*mut c_void);
    struct Api {
        open: Open,
        get_rules: GetRules,
        open_rules: OpenRules,
        compare: Compare,
        close: Close,
        upper: Upper,
        search_open: SearchOpen,
        search_first: SearchFirst,
        search_close: SearchClose,
    }
    static API: OnceLock<Result<Api, &'static str>> = OnceLock::new();
    fn api() -> Result<&'static Api, &'static str> {
        API.get_or_init(|| unsafe {
            let name: Vec<u16> = "icu.dll\0".encode_utf16().collect();
            let lib = LoadLibraryExW(name.as_ptr(), ptr::null_mut(), 0x800);
            if lib.is_null() {
                return Err("Windows system ICU unavailable");
            }
            macro_rules! symbol {
                ($name:literal,$typ:ty) => {{
                    let p = GetProcAddress(lib, concat!($name, "\0").as_ptr());
                    if p.is_null() {
                        FreeLibrary(lib);
                        return Err(concat!("ICU symbol missing: ", $name));
                    }
                    std::mem::transmute::<*mut c_void, $typ>(p)
                }};
            }
            // Successful load is held for the process lifetime, including live collators.
            Ok(Api {
                open: symbol!("ucol_open", Open),
                get_rules: symbol!("ucol_getRules", GetRules),
                open_rules: symbol!("ucol_openRules", OpenRules),
                compare: symbol!("ucol_strcoll", Compare),
                close: symbol!("ucol_close", Close),
                upper: symbol!("u_toupper", Upper),
                search_open: symbol!("usearch_openFromCollator", SearchOpen),
                search_first: symbol!("usearch_first", SearchFirst),
                search_close: symbol!("usearch_close", SearchClose),
            })
        })
        .as_ref()
        .map_err(|e| *e)
    }
    pub struct IcuText {
        api: &'static Api,
        collator: NonNull<c_void>,
    }
    impl IcuText {
        pub fn new(culture: &str) -> Result<Self, &'static str> {
            let api = api()?;
            let locale = CString::new(culture).map_err(|_| "invalid culture")?;
            unsafe {
                let mut status = 0;
                let base = NonNull::new((api.open)(locale.as_ptr(), &mut status))
                    .ok_or("ICU locale unavailable")?;
                if status > 0 {
                    (api.close)(base.as_ptr());
                    return Err("ICU locale error");
                }
                let mut len = 0;
                let raw = (api.get_rules)(base.as_ptr(), &mut len);
                let mut rules = if len > 0 && !raw.is_null() {
                    std::slice::from_raw_parts(raw, len as usize).to_vec()
                } else {
                    Vec::new()
                };
                (api.close)(base.as_ptr());
                rules.extend(include_str!("tailoring.txt").encode_utf16());
                status = 0;
                let result = NonNull::new((api.open_rules)(
                    rules.as_ptr(),
                    i32::try_from(rules.len()).map_err(|_| "ICU rule length")?,
                    -1,
                    1,
                    ptr::null_mut(),
                    &mut status,
                ))
                .ok_or("ICU tailoring unavailable")?;
                if status > 0 {
                    (api.close)(result.as_ptr());
                    return Err("ICU tailoring error");
                }
                Ok(Self {
                    api,
                    collator: result,
                })
            }
        }
        /// CurrentCulture IgnoreCase substring search with the same locale collator.
        pub fn culture_contains(&self, haystack: &str, needle: &str) -> bool {
            if needle.is_empty() || self.name_equal("", needle) {
                return true;
            }
            if haystack.is_empty() {
                return false;
            }
            let h: Vec<u16> = haystack.encode_utf16().collect();
            let n: Vec<u16> = needle.encode_utf16().collect();
            let (Ok(hl), Ok(nl)) = (i32::try_from(h.len()), i32::try_from(n.len())) else {
                return false;
            };
            unsafe {
                let mut status = 0;
                let p = (self.api.search_open)(
                    n.as_ptr(),
                    nl,
                    h.as_ptr(),
                    hl,
                    self.collator.as_ptr(),
                    ptr::null_mut(),
                    &mut status,
                );
                if p.is_null() {
                    return false;
                }
                let found =
                    status <= 0 && (self.api.search_first)(p, &mut status) >= 0 && status <= 0;
                (self.api.search_close)(p);
                found
            }
        }
        fn upper(&self, s: &str) -> String {
            s.chars()
                .map(|c| match c {
                    // .NET ordinal casing does not merge these non-ASCII codepoints with ASCII.
                    '\u{0131}' | '\u{017f}' => c,
                    _ => char::from_u32(unsafe { (self.api.upper)(c as i32) } as u32).unwrap_or(c),
                })
                .collect()
        }
    }
    impl TextComparison for IcuText {
        fn ordinal_eq(&self, a: &str, b: &str) -> bool {
            self.upper(a) == self.upper(b)
        }
        fn ordinal_contains(&self, a: &str, b: &str) -> bool {
            self.upper(a).contains(&self.upper(b))
        }
        fn name_order(&self, a: &str, b: &str) -> Ordering {
            let a: Vec<_> = a.encode_utf16().collect();
            let b: Vec<_> = b.encode_utf16().collect();
            unsafe {
                (self.api.compare)(
                    self.collator.as_ptr(),
                    a.as_ptr(),
                    i32::try_from(a.len()).expect("collation text too long"),
                    b.as_ptr(),
                    i32::try_from(b.len()).expect("collation text too long"),
                )
            }
            .cmp(&0)
        }
    }
    impl Drop for IcuText {
        fn drop(&mut self) {
            unsafe { (self.api.close)(self.collator.as_ptr()) }
        }
    }
}
#[cfg(windows)]
pub use system::IcuText;
