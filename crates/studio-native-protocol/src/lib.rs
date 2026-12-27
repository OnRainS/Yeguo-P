use serde::{Deserialize, Serialize};
use std::{
    io,
    path::{Path, PathBuf},
};
mod locale;
pub use locale::Locale;
use yeguo_storage_fs::{atomic, paths as safe};
const MAX_REQUEST: usize = 128 * 1024;
fn invalid(s: &str) -> io::Error {
    io::Error::new(io::ErrorKind::InvalidData, s)
}
fn lines(s: &str) -> Option<Vec<String>> {
    if s.len() > MAX_REQUEST {
        return None;
    }
    let v = s
        .replace('\r', "")
        .split('\n')
        .map(str::to_owned)
        .collect::<Vec<_>>();
    if v.first()?.trim().is_empty() || v[0].len() > 256 || v[0].contains('\0') {
        None
    } else {
        Some(v)
    }
}
pub fn decode_hex(s: &str) -> String {
    if !s.len().is_multiple_of(2) || !s.is_ascii() {
        return String::new();
    }
    let bytes = s
        .as_bytes()
        .as_chunks::<2>()
        .0
        .iter()
        .map(|c| {
            let h = (c[0] as char).to_digit(16)?;
            let l = (c[1] as char).to_digit(16)?;
            Some((h * 16 + l) as u8)
        })
        .collect::<Option<Vec<_>>>();
    bytes
        .map(|b| String::from_utf8_lossy(&b).into_owned())
        .unwrap_or_default()
}
#[derive(Debug, Clone, PartialEq, Serialize, Deserialize)]
pub struct Alert {
    pub id: String,
    pub title: String,
    pub message: String,
    pub buttons: Vec<String>,
}
fn alert_buttons(s: &str, l: &Locale) -> Vec<String> {
    let mut v = s
        .split("||")
        .map(|s| s.trim().trim_start_matches('&').replace("&&", "&"))
        .filter(|s| !s.is_empty())
        .take(5)
        .map(|s| locale::button(&s, l))
        .collect::<Vec<_>>();
    if v.is_empty() {
        v.push("确定".into())
    }
    v
}
pub fn alert(s: &str, l: &Locale) -> Option<Alert> {
    let p = lines(s)?;
    let mut raw = decode_hex(p.get(1)?);
    if raw.is_empty() {
        raw = "操作未能完成。".into()
    }
    let marker = ["<<", ">>", "==", "--", "||"]
        .iter()
        .filter_map(|m| raw.find(m).map(|i| (i, *m)))
        .min_by_key(|(i, _)| *i);
    let (title, message, buttons) = if let Some((i, m)) = marker {
        let title = raw[..i].trim();
        let rest = &raw[i + 2..];
        let title = if title.is_empty() { "YeGuo P" } else { title };
        if m == "||" {
            (title.to_owned(), String::new(), alert_buttons(rest, l))
        } else {
            let (body, b) = rest.split_once("||").unwrap_or((rest, ""));
            let body = body
                .replace("<<", "\n")
                .replace(">>", "\n")
                .replace("==", "\n")
                .replace("--", "\n");
            (
                title.to_owned(),
                locale::message(body.trim(), l),
                alert_buttons(b, l),
            )
        }
    } else {
        ("YeGuo".into(), raw.trim().into(), vec!["确定".into()])
    };
    Some(Alert {
        id: p[0].clone(),
        title: locale::title(&title, l),
        message,
        buttons,
    })
}
#[derive(Debug, Clone, PartialEq, Serialize, Deserialize)]
pub struct FilePicker {
    pub id: String,
    pub save: bool,
    pub title: String,
    pub initial_path: String,
    pub patterns: Vec<String>,
    pub resize: bool,
    pub initial_scale: f64,
}
pub const SCALES: [f64; 11] = [0.25, 0.5, 1., 2., 3., 4., 5., 6., 7., 8., 9.];
pub fn picker(s: &str, l: &Locale) -> Option<FilePicker> {
    let p = lines(s)?;
    let save = match p.get(1)?.as_str() {
        "open" => false,
        "save" => true,
        _ => return None,
    };
    let title = locale::picker_title(&decode_hex(p.get(2)?), l);
    let initial_path = decode_hex(p.get(3)?);
    let extensions = decode_hex(p.get(4)?);
    let mut patterns = Vec::<String>::new();
    for e in extensions
        .split([',', ';'])
        .map(|e| e.trim().trim_start_matches('.'))
        .filter(|e| !matches!(*e, "" | "*" | "*.*"))
    {
        let pattern = if e.starts_with("*.") {
            e.into()
        } else {
            format!("*.{e}")
        };
        if !patterns.iter().any(|p| p.eq_ignore_ascii_case(&pattern)) {
            patterns.push(pattern)
        }
    }
    if patterns.is_empty() {
        patterns.push("*.*".into())
    }
    let resize = p.get(5).is_some_and(|x| x == "1");
    let v = p
        .get(6)
        .and_then(|s| s.trim().parse::<f64>().ok())
        .unwrap_or(1.);
    let initial_scale = if (0.25..=9.).contains(&v) { v } else { 1. };
    Some(FilePicker {
        id: p[0].clone(),
        save,
        title,
        initial_path,
        patterns,
        resize,
        initial_scale,
    })
}
#[derive(Debug, Clone, Copy, PartialEq, Eq, Serialize, Deserialize)]
#[serde(rename_all = "snake_case")]
pub enum Format {
    Gif,
    Jpeg,
    Webp,
}
#[derive(Debug, Clone, PartialEq, Serialize, Deserialize)]
pub struct Options {
    pub id: String,
    pub kind: Format,
    pub initial: Vec<i32>,
}
fn expected(k: Format) -> usize {
    match k {
        Format::Gif => 2,
        Format::Jpeg => 1,
        Format::Webp => 5,
    }
}
fn normalize(k: Format, v: &[i32]) -> Option<Vec<i32>> {
    if v.len() < expected(k) {
        return None;
    }
    Some(match k {
        Format::Gif => vec![i32::from(v[0] != 0), i32::from(v[1] != 0)],
        Format::Jpeg => vec![v[0].clamp(0, 10)],
        Format::Webp => vec![
            i32::from(v[0] != 0),
            v[1].clamp(0, 100),
            v[2].clamp(0, 9),
            v[3].clamp(0, 3),
            v[4].clamp(0, 5),
        ],
    })
}
fn options_raw(s: &str) -> Option<Options> {
    let p = lines(s)?;
    let kind = match p.get(1)?.as_str() {
        "gif" => Format::Gif,
        "jpeg" => Format::Jpeg,
        "webp" => Format::Webp,
        _ => return None,
    };
    let n = p.get(2)?.trim().parse::<usize>().ok()?;
    if !(1..=8).contains(&n) {
        return None;
    }
    let v = p
        .get(3..3 + n)?
        .iter()
        .map(|v| v.trim().parse::<i32>().ok())
        .collect::<Option<Vec<_>>>()?;
    Some(Options {
        id: p[0].clone(),
        kind,
        initial: v,
    })
}
pub fn options(s: &str) -> Option<Options> {
    let mut v = options_raw(s)?;
    v.initial = normalize(v.kind, &v.initial)?;
    Some(v)
}
#[derive(Debug, Clone, Copy, PartialEq, Eq, Serialize, Deserialize)]
#[serde(rename_all = "snake_case")]
pub enum ProgressStatus {
    Running,
    Done,
    Canceled,
    Error,
}
#[derive(Debug, Clone, PartialEq, Serialize, Deserialize)]
pub struct Progress {
    pub id: String,
    pub status: ProgressStatus,
    pub percent: f64,
    pub display: String,
}
pub fn progress(s: &str) -> Option<Progress> {
    let p = lines(s)?;
    let status = match p.get(1)?.as_str() {
        "running" => ProgressStatus::Running,
        "done" => ProgressStatus::Done,
        "canceled" => ProgressStatus::Canceled,
        "error" => ProgressStatus::Error,
        _ => return None,
    };
    let v = p.get(2)?.trim().parse::<f64>().unwrap_or(0.);
    Some(Progress {
        id: p[0].clone(),
        status,
        percent: if v.is_finite() {
            (v * 100.).clamp(0., 100.)
        } else {
            0.
        },
        display: locale::progress(&decode_hex(p.get(3)?)),
    })
}
#[derive(Debug, Clone, PartialEq, Serialize, Deserialize)]
#[serde(tag = "type", rename_all = "snake_case")]
pub enum Event {
    Alert(Alert),
    Picker(FilePicker),
    Options(Options),
    Progress(Progress),
}
pub fn alert_response(a: &Alert, button: usize) -> io::Result<String> {
    if button > a.buttons.len() {
        return Err(invalid("button out of range"));
    }
    Ok(format!("{}\n{}\n", a.id, button))
}
pub fn picker_response(
    p: &FilePicker,
    path: Option<&str>,
    scale: Option<f64>,
) -> io::Result<String> {
    // Selection must be supplied from the approved host dialog, never from initial_path.
    if let Some(v) = scale
        && (!p.resize || !SCALES.contains(&v))
    {
        return Err(invalid("invalid selected scale"));
    }
    let value = path
        .filter(|s| !s.trim().is_empty() && (!p.resize || scale.is_some()))
        .map(yeguo_editor_core::hex_utf8)
        .unwrap_or_else(|| "-".into());
    let scale = scale.unwrap_or(p.initial_scale);
    let s = format!("{scale:.2}");
    let s = s.trim_end_matches('0').trim_end_matches('.');
    Ok(format!("{}\n{}\n{}\n", p.id, value, s))
}
pub fn options_response(p: &Options, selected: Option<&[i32]>) -> io::Result<String> {
    let Some(v) = selected else {
        return Ok(format!("{}\ncancel\n0\n", p.id));
    };
    if v.len() != expected(p.kind) || normalize(p.kind, v).as_deref() != Some(v) {
        return Err(invalid("invalid selected format options"));
    }
    Ok(format!(
        "{}\nok\n{}\n{}\n",
        p.id,
        v.len(),
        v.iter().map(i32::to_string).collect::<Vec<_>>().join("\n")
    ))
}
#[derive(Default)]
struct Slot<T> {
    last: Option<String>,
    pending: Option<T>,
}
impl<T: Clone> Slot<T> {
    fn accept(&mut self, id: &str, v: T) -> Option<T> {
        if self.pending.is_some() || self.last.as_deref() == Some(id) {
            return None;
        }
        self.last = Some(id.into());
        self.pending = Some(v.clone());
        Some(v)
    }
}
pub struct Session {
    path: PathBuf,
    locale: Locale,
    alerts: Slot<Alert>,
    pickers: Slot<FilePicker>,
    options: Slot<Options>,
    progress: Option<Progress>,
    terminal: Option<String>,
    cancel_requested: bool,
}
impl Session {
    pub fn new(private_session: &Path, locale: Locale) -> io::Result<Self> {
        safe::reject_link_ancestors(private_session)?;
        let path = private_session.canonicalize()?;
        if !path.is_dir() {
            return Err(invalid("not a private editor session"));
        }
        Ok(Self {
            path,
            locale,
            alerts: Slot {
                last: None,
                pending: None,
            },
            pickers: Slot {
                last: None,
                pending: None,
            },
            options: Slot {
                last: None,
                pending: None,
            },
            progress: None,
            terminal: None,
            cancel_requested: false,
        })
    }
    fn read(&self, n: &str) -> Option<String> {
        let p = self.path.join(n);
        safe::reject_link_ancestors(&p).ok()?;
        if std::fs::metadata(&p).ok()?.len() > MAX_REQUEST as u64 {
            return None;
        }
        yeguo_editor_fs::bridge::read_shared(&p).ok()
    }
    fn write(&self, n: &str, value: &str) -> io::Result<()> {
        let p = self.path.join(n);
        safe::reject_link_ancestors(&p)?;
        atomic::write_protocol(&p, value)
    }
    pub fn poll(&mut self) -> Vec<Event> {
        let mut result = vec![];
        if let Some(v) = self
            .read("alert-request.txt")
            .and_then(|s| alert(&s, &self.locale))
            && let Some(v) = self.alerts.accept(&v.id.clone(), v)
        {
            result.push(Event::Alert(v))
        }
        if let Some(v) = self
            .read("file-picker-request.txt")
            .and_then(|s| picker(&s, &self.locale))
            && let Some(v) = self.pickers.accept(&v.id.clone(), v)
        {
            result.push(Event::Picker(v))
        }
        if let Some(mut v) = self
            .read("options-request.txt")
            .and_then(|s| options_raw(&s))
        {
            if let Some(initial) = normalize(v.kind, &v.initial) {
                v.initial = initial;
                if let Some(v) = self.options.accept(&v.id.clone(), v) {
                    result.push(Event::Options(v))
                }
            } else if self.options.pending.is_none()
                && self.options.last.as_deref() != Some(&v.id)
                && self
                    .write("options-response.txt", &format!("{}\ncancel\n0\n", v.id))
                    .is_ok()
            {
                self.options.last = Some(v.id)
            }
        }
        if let Some(v) = self.read("progress-state.txt").and_then(|s| progress(&s)) {
            if v.status == ProgressStatus::Running {
                if self.progress.as_ref().is_none_or(|old| old.id != v.id) {
                    self.cancel_requested = false
                }
                if self.progress.as_ref() != Some(&v) {
                    result.push(Event::Progress(v.clone()));
                }
                self.progress = Some(v);
            } else if self.terminal.as_deref() != Some(&v.id) {
                self.terminal = Some(v.id.clone());
                self.progress = Some(v.clone());
                self.cancel_requested = false;
                result.push(Event::Progress(v))
            }
        }
        result
    }
    pub fn answer_alert(&mut self, id: &str, button: usize) -> io::Result<()> {
        let p = self
            .alerts
            .pending
            .as_ref()
            .filter(|p| p.id == id)
            .ok_or_else(|| invalid("stale alert reply"))?;
        self.write("alert-response.txt", &alert_response(p, button)?)?;
        self.alerts.pending = None;
        Ok(())
    }
    pub fn answer_picker(
        &mut self,
        id: &str,
        path: Option<&str>,
        scale: Option<f64>,
    ) -> io::Result<()> {
        let p = self
            .pickers
            .pending
            .as_ref()
            .filter(|p| p.id == id)
            .ok_or_else(|| invalid("stale picker reply"))?;
        self.write(
            "file-picker-response.txt",
            &picker_response(p, path, scale)?,
        )?;
        self.pickers.pending = None;
        Ok(())
    }
    pub fn answer_options(&mut self, id: &str, selected: Option<&[i32]>) -> io::Result<()> {
        let p = self
            .options
            .pending
            .as_ref()
            .filter(|p| p.id == id)
            .ok_or_else(|| invalid("stale options reply"))?;
        self.write("options-response.txt", &options_response(p, selected)?)?;
        self.options.pending = None;
        Ok(())
    }
    pub fn cancel_progress(&mut self, id: &str) -> io::Result<()> {
        if self.cancel_requested
            || self
                .progress
                .as_ref()
                .is_none_or(|p| p.id != id || p.status != ProgressStatus::Running)
        {
            return Err(invalid("stale or already canceled progress"));
        }
        self.write("progress-cancel.txt", &format!("{id}\n"))?;
        self.cancel_requested = true;
        Ok(())
    }
}

#[cfg(test)]
mod tests;

#[cfg(feature = "animation-bridge")]
pub mod animation_bridge;
