//! Read PE FileVersion metadata with Windows version.dll. Never load/execute the target.
#[cfg(windows)]
mod win {
    use std::{ffi::c_void, io, os::windows::ffi::OsStrExt, path::Path};
    #[link(name = "version")]
    unsafe extern "system" {
        fn GetFileVersionInfoSizeW(path: *const u16, handle: *mut u32) -> u32;
        fn GetFileVersionInfoW(path: *const u16, handle: u32, len: u32, data: *mut c_void) -> i32;
        fn VerQueryValueW(
            data: *const c_void,
            block: *const u16,
            value: *mut *mut c_void,
            len: *mut u32,
        ) -> i32;
    }
    fn query(data: &[u8], name: &str, element_size: usize) -> Option<Vec<u8>> {
        let name: Vec<u16> = name.encode_utf16().chain([0]).collect();
        let mut value = std::ptr::null_mut();
        let mut len = 0;
        if unsafe { VerQueryValueW(data.as_ptr().cast(), name.as_ptr(), &mut value, &mut len) } == 0
            || value.is_null()
        {
            return None;
        }
        let n = (len as usize).checked_mul(element_size)?;
        let offset = (value as usize).checked_sub(data.as_ptr() as usize)?;
        Some(data.get(offset..offset.checked_add(n)?)?.to_vec())
    }
    fn version_string(data: &[u8], language: u16, codepage: u16) -> Option<String> {
        let block = format!("\\StringFileInfo\\{language:04x}{codepage:04x}\\FileVersion");
        let bytes = query(data, &block, 2)?;
        let units: Vec<u16> = bytes
            .as_chunks::<2>()
            .0
            .iter()
            .map(|x| u16::from_le_bytes([x[0], x[1]]))
            .take_while(|&x| x != 0)
            .collect();
        Some(String::from_utf16_lossy(&units))
    }
    pub fn file_version(path: &Path) -> io::Result<Option<String>> {
        // Match FileVersionInfo.GetVersionInfo's missing file error; no version resource returns None.
        if !path.is_file() {
            return Err(io::ErrorKind::NotFound.into());
        }
        let path: Vec<u16> = path.as_os_str().encode_wide().chain([0]).collect();
        if path[..path.len() - 1].contains(&0) {
            return Err(io::ErrorKind::InvalidInput.into());
        }
        let mut discarded = 0;
        let size = unsafe { GetFileVersionInfoSizeW(path.as_ptr(), &mut discarded) };
        if size == 0 {
            return Ok(None);
        }
        if size > 64 * 1024 * 1024 {
            return Err(io::ErrorKind::InvalidData.into());
        }
        let mut data = vec![0; size as usize];
        if unsafe { GetFileVersionInfoW(path.as_ptr(), 0, size, data.as_mut_ptr().cast()) } == 0 {
            return Ok(None);
        }
        let translation = query(&data, "\\VarFileInfo\\Translation", 1)
            .filter(|v| v.len() >= 4)
            .map(|v| {
                (
                    u16::from_le_bytes([v[0], v[1]]),
                    u16::from_le_bytes([v[2], v[3]]),
                )
            });
        for (language, codepage) in
            translation
                .into_iter()
                .chain([(0x0409, 0x04b0), (0x0409, 0x04e4), (0x0409, 0)])
        {
            if let Some(version) = version_string(&data, language, codepage) {
                return Ok(Some(version));
            }
        }
        Ok(Some(String::new()))
    }
}
#[cfg(windows)]
pub use win::file_version;
#[cfg(not(windows))]
pub fn file_version(_path: &std::path::Path) -> std::io::Result<Option<String>> {
    Err(std::io::ErrorKind::Unsupported.into())
}
/// MainWindow.StartFlash originally requires FileVersionInfo.FileVersion to be present.
/// FlashPlan owns the subsequent comma-to-dot conversion.
pub fn required_file_version(path: &std::path::Path) -> std::io::Result<String> {
    file_version(path)?.ok_or_else(|| std::io::ErrorKind::InvalidData.into())
}
