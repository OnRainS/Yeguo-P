//! Win32 single-instance and activation adapter. No external DLL loading beyond kernel32.
use crate::InstanceNames;
use std::{ffi::c_void, io, marker::PhantomData, rc::Rc};
type RawHandle = *mut c_void;
#[link(name = "kernel32")]
unsafe extern "system" {
    fn GetLastError() -> u32;
    fn GetFullPathNameW(input: *const u16, size: u32, output: *mut u16, part: *mut *mut u16)
    -> u32;
    fn CreateMutexW(attrs: *const c_void, owner: i32, name: *const u16) -> RawHandle;
    fn ReleaseMutex(handle: RawHandle) -> i32;
    fn CreateEventW(attrs: *const c_void, manual: i32, initial: i32, name: *const u16)
    -> RawHandle;
    fn OpenEventW(access: u32, inherit: i32, name: *const u16) -> RawHandle;
    fn SetEvent(handle: RawHandle) -> i32;
    fn WaitForSingleObject(handle: RawHandle, timeout: u32) -> u32;
    fn CloseHandle(handle: RawHandle) -> i32;
}
fn wide(s: &str) -> io::Result<Vec<u16>> {
    if s.contains('\0') {
        return Err(io::ErrorKind::InvalidInput.into());
    }
    Ok(s.encode_utf16().chain([0]).collect())
}
pub fn full_path(path: &str) -> io::Result<String> {
    let source = wide(path)?;
    let mut buffer = vec![0; 32768];
    let n = unsafe {
        GetFullPathNameW(
            source.as_ptr(),
            buffer.len() as u32,
            buffer.as_mut_ptr(),
            std::ptr::null_mut(),
        )
    };
    if n == 0 {
        return Err(io::Error::last_os_error());
    }
    if n as usize >= buffer.len() {
        return Err(io::ErrorKind::InvalidInput.into());
    }
    String::from_utf16(&buffer[..n as usize]).map_err(|_| io::ErrorKind::InvalidData.into())
}
struct Handle(RawHandle);
impl Drop for Handle {
    fn drop(&mut self) {
        unsafe {
            CloseHandle(self.0);
        }
    }
}
/// The owner is thread-affine (Win32 mutex ownership belongs to its acquiring thread).
pub struct Instance {
    handle: Handle,
    primary: bool,
    _thread: PhantomData<Rc<()>>,
}
impl Instance {
    pub fn claim(names: &InstanceNames) -> io::Result<Self> {
        let name = wide(&names.mutex)?;
        let raw = unsafe { CreateMutexW(std::ptr::null(), 1, name.as_ptr()) };
        let last = unsafe { GetLastError() };
        if raw.is_null() {
            return Err(io::Error::from_raw_os_error(last as i32));
        }
        Ok(Self {
            handle: Handle(raw),
            primary: last != 183,
            _thread: PhantomData,
        })
    }
    pub fn is_primary(&self) -> bool {
        self.primary
    }
    pub fn create_activation(&self, names: &InstanceNames) -> io::Result<Activation> {
        if !self.primary {
            return Err(io::ErrorKind::PermissionDenied.into());
        }
        let name = wide(&names.activation)?;
        let raw = unsafe { CreateEventW(std::ptr::null(), 0, 0, name.as_ptr()) };
        if raw.is_null() {
            return Err(io::Error::last_os_error());
        }
        Ok(Activation(Handle(raw)))
    }
}
impl Drop for Instance {
    fn drop(&mut self) {
        if self.primary {
            unsafe {
                ReleaseMutex(self.handle.0);
            }
        }
    }
}
pub struct Activation(Handle);
impl Activation {
    pub fn wait(&self, millis: u32) -> io::Result<bool> {
        match unsafe { WaitForSingleObject(self.0.0, millis) } {
            0 => Ok(true),
            258 => Ok(false),
            _ => Err(io::Error::last_os_error()),
        }
    }
}
/// Secondary launcher tries signaling a primary; absent event means startup race, as old Program.
pub fn signal(names: &InstanceNames) -> io::Result<bool> {
    let name = wide(&names.activation)?;
    let raw = unsafe { OpenEventW(2, 0, name.as_ptr()) };
    if raw.is_null() {
        let e = io::Error::last_os_error();
        return if e.raw_os_error() == Some(2) {
            Ok(false)
        } else {
            Err(e)
        };
    }
    let event = Handle(raw);
    if unsafe { SetEvent(event.0) } == 0 {
        return Err(io::Error::last_os_error());
    }
    Ok(true)
}
