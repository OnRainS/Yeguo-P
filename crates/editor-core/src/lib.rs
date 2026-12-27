//! Headless runtime protocol rules; no OS, filesystem, or process calls.
pub const DEFAULT_INI: &str = "[GfxMode]\nMaximized = false\nWidth = 1200\nHeight = 720\n\n[general]\nlanguage = zh\nscreen_scale = 1\nvisible_timeline = true\n\n[experimental]\nui_scale = 2\n\n[MiniEditor]\nEnabled = false\n\n[layout:main_window]\ncolor_bar_splitter = 80\npalette_spectrum_splitter = 80\ntimeline_splitter = 72\n";
pub fn chinese_ini(text: &str, newline: &str) -> String {
    let text = text.replace("\r\n", "\n").replace('\r', "\n");
    let mut lines: Vec<String> = text.split_terminator('\n').map(str::to_owned).collect();
    let (mut general, mut found_general, mut found_language) = (false, false, false);
    let mut i = 0;
    while i < lines.len() {
        let trimmed = lines[i].trim();
        if trimmed.starts_with('[') && trimmed.ends_with(']') {
            let next = trimmed.eq_ignore_ascii_case("[general]");
            if general && !found_language {
                lines.insert(i, "language = zh".into());
                found_language = true;
                i += 1;
            }
            general = next;
            found_general |= next;
            i += 1;
            continue;
        }
        if general {
            let l = &lines[i];
            let trimmed = l.trim_start();
            if trimmed
                .get(..8)
                .is_some_and(|s| s.eq_ignore_ascii_case("language"))
                && trimmed[8..].trim_start().starts_with('=')
            {
                let eq = l.find('=').unwrap();
                let rest = &l[eq + 1..];
                let whitespace = rest.len() - rest.trim_start().len();
                lines[i] = format!("{}zh", &l[..eq + 1 + whitespace]);
                found_language = true;
            }
        }
        i += 1;
    }
    if general && !found_language {
        lines.push("language = zh".into());
    }
    if !found_general {
        if lines.last().is_some_and(|s| !s.trim().is_empty()) {
            lines.push(String::new());
        }
        lines.push("[general]".into());
        lines.push("language = zh".into());
    }
    lines.join(newline) + newline
}
pub fn preference_filename(project: &str) -> String {
    project
        .chars()
        .map(|c| {
            if matches!(c, ' ' | '/' | '\\' | ':' | '.') {
                '-'
            } else {
                c
            }
        })
        .collect::<String>()
        + ".ini"
}
pub fn supported_file(ext: &str) -> bool {
    matches!(
        ext.to_ascii_lowercase().as_str(),
        "ase" | "aseprite" | "png" | "gif" | "jpg" | "jpeg"
    )
}
pub fn project_file(ext: &str) -> bool {
    matches!(ext.to_ascii_lowercase().as_str(), "ase" | "aseprite")
}
pub const BRIDGE_MAGIC: &str = "YEGUO-BRIDGE-1";
#[derive(Clone, Debug, PartialEq, Eq)]
pub struct State {
    pub revision: i64,
    pub dirty: bool,
    pub reply: String,
    pub error: String,
    pub layer: String,
    pub untranslated_error: bool,
}
pub fn parse_state(text: &str) -> Option<State> {
    let normalized = text.replace('\r', "");
    let mut lines = normalized.split('\n');
    if lines.next()? != BRIDGE_MAGIC {
        return None;
    }
    let revision = lines
        .next()?
        .trim()
        .trim_end_matches('\0')
        .trim_end()
        .parse()
        .ok()?;
    let dirty = lines.next()? == "1";
    let reply = lines.next()?.into();
    let (error, untranslated_error) = localize_error(lines.next()?);
    let layer = lines.next()?.into();
    Some(State {
        revision,
        dirty,
        reply,
        error,
        layer,
        untranslated_error,
    })
}
pub fn localize_error(error: &str) -> (String, bool) {
    if error.trim().is_empty() {
        return (String::new(), false);
    }
    let translations = [
        ("Invalid Pyxel request", "Pyxel 请求无效。"),
        ("Truncated Pyxel package", "Pyxel 文件包不完整或已损坏。"),
        ("Invalid Pyxel package", "Pyxel 文件包格式无效。"),
        (
            "Invalid Pyxel dimensions",
            "Pyxel 画布尺寸、帧数或时长超出允许范围。",
        ),
        ("Truncated Pyxel pixels", "Pyxel 像素数据不完整。"),
        (
            "Unexpected Pyxel trailing data",
            "Pyxel 文件包含无法识别的多余数据。",
        ),
        (
            "Missing Pyxel source association",
            "缺少 Pyxel 源工程关联信息。",
        ),
        (
            "Pyxel: document changed; create a new code project to keep your edits",
            "源工程已发生变化。请新建代码项目以保留当前修改。",
        ),
        (
            "Pyxel: dimensions or frame count changed; create a new code project",
            "源工程的尺寸或帧数已变化。请新建代码项目。",
        ),
        (
            "Pyxel generated layer was removed or locked",
            "Pyxel 生成图层已被删除或锁定。",
        ),
        (
            "Invalid new Pyxel document target",
            "新建 Pyxel 工程的目标无效。",
        ),
        (
            "Pyxel document context unavailable",
            "无法取得 Pyxel 工程上下文。",
        ),
        ("Invalid filter channel target", "滤镜作用通道无效。"),
        ("Invalid setting", "绘图设置参数无效。"),
        ("Invalid brush pattern", "画笔图案设置无效。"),
        ("Setting outside allowed range", "设置值超出允许范围。"),
        ("Unknown setting", "不支持此绘图设置。"),
        ("Cannot write bridge state", "无法写入绘图内核状态。"),
        (
            "Bridge state is busy; retry the operation",
            "绘图内核正忙，请稍后重试。",
        ),
        ("Command unavailable", "当前操作不可用。"),
        (
            "Unsupported RGBA snapshot dimensions",
            "当前画布尺寸不受快照导出支持。",
        ),
        ("Cannot write snapshot pixels", "无法写入画布快照像素。"),
        ("Missing session configuration", "缺少绘图会话配置。"),
        ("Save did not finish", "保存尚未完成。"),
        ("Unknown tool", "未知的绘图工具。"),
        ("Invalid color", "颜色值无效。"),
        ("Invalid user data", "画格用户数据参数无效。"),
        ("Invalid user data text", "画格用户数据文本编码无效。"),
        ("No active document", "当前没有打开的绘图工程。"),
        ("Layer no longer exists", "目标图层已不存在。"),
        (
            "Menu changed; reopen the menu",
            "菜单内容已变化，请重新打开菜单后再操作。",
        ),
        (
            "Unknown selection transform algorithm",
            "不支持此选区变换算法。",
        ),
        ("Open a document first", "请先打开一个绘图工程。"),
        (
            "Grid bounds must use valid integer coordinates and dimensions",
            "网格位置与尺寸必须使用有效的整数。",
        ),
        (
            "Transparent color is only available for indexed sprites",
            "透明色设置仅适用于索引色精灵图。",
        ),
        ("Frame no longer exists", "目标帧已不存在。"),
        ("Invalid cel range", "画格范围无效。"),
        ("Cannot access to the clipboard.", "无法访问剪贴板。"),
        ("Invalid color index", "颜色索引无效。"),
    ];
    let mut result = error.to_owned();
    for (a, b) in translations {
        result = result.replace(a, b);
    }
    if result.bytes().any(|b| b.is_ascii_alphabetic()) {
        (
            "绘图操作未能完成，请检查当前画布、图层和参数后重试。".into(),
            true,
        )
    } else {
        (result, false)
    }
}
pub fn request(id: &str, command: &str, argument: &str) -> String {
    format!("{id}\n{command}\n{argument}\n")
}
pub fn poll_policy(command: &str) -> (u64, usize) {
    let fast = matches!(
        command,
        "tool"
            | "palette-pick"
            | "palette-range"
            | "color"
            | "background-color"
            | "open-document"
            | "bind-template"
            | "layer-index"
            | "zoom"
            | "document"
            | "stop"
            | "transform-commit"
            | "save-document-as"
            | "close-document"
            | "shutdown-empty"
            | "exit-prepare"
            | "exit-select"
            | "exit-close-saved"
            | "exit-cancel"
    );
    let ms = if fast { 25 } else { 100 };
    (
        ms,
        if command == "menu" {
            6000
        } else {
            15000 / ms as usize
        },
    )
}
pub fn revision_output(name: &str) -> Option<i64> {
    name.strip_prefix("snapshot-")
        .or_else(|| name.strip_prefix("preview-"))?
        .trim()
        .parse()
        .ok()
}
pub fn hex_utf8(s: &str) -> String {
    s.as_bytes().iter().map(|b| format!("{b:02X}")).collect()
}
pub fn rgba_bytes(w: i32, h: i32, frames: i32, duration: i32) -> Option<usize> {
    if !(1..=512).contains(&w)
        || !(1..=512).contains(&h)
        || !(1..=64).contains(&frames)
        || !(10..=65535).contains(&duration)
    {
        return None;
    }
    Some(w as usize * h as usize * frames as usize * 4)
}
pub fn pyxel_header_length(bytes: [u8; 4]) -> Option<usize> {
    let n = i32::from_le_bytes(bytes);
    (2..=65536).contains(&n).then_some(n as usize)
}
