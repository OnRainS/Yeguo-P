// Tables transcribed from frozen StudioNativeUiBridge.cs; caller supplies current locale map.
pub type Locale = std::collections::HashMap<String, String>;
fn ascii(s: &str) -> bool {
    s.bytes().any(|b| b.is_ascii_alphabetic())
}
fn direct<'a>(locale: &'a Locale, s: &str) -> Option<&'a str> {
    locale
        .get(s)
        .filter(|s| !s.trim().is_empty())
        .map(String::as_str)
}
const MESSAGE_EXACT: &[(&str, &str)] = &[
    (
        "Please close or switch projects from the YeGuo workbench. The embedded template cannot be closed directly.",
        "请在 YeGuo 工作台中关闭或切换工程。嵌入式绘图工程不能从 LibreSprite 内核直接关闭。",
    ),
    (
        "Use the YeGuo workbench to finish the current editing session. The embedded drawing engine will remain open until the workbench closes it.",
        "请通过 YeGuo 工作台结束当前编辑会话。嵌入式绘图内核会保持运行，直到工作台安全关闭它。",
    ),
    (
        "Sharing is handled by the workbench. Export the project from YeGuo instead of opening the engine share UI.",
        "分享与导出由 YeGuo 工作台统一处理。请从 YeGuo 导出工程，不再打开 LibreSprite 原生分享界面。",
    ),
];
const MESSAGE_REPLACEMENTS: &[(&str, &str)] = &[
    ("Loading palette file", "加载调色板文件失败"),
    ("Saving palette file", "保存调色板文件失败"),
    ("You cannot delete all layers.", "不能删除全部图层。"),
    (
        "You cannot delete the last layer.",
        "不能删除最后一个图层。",
    ),
    ("Error saving .msk file", "保存 .msk 文件失败"),
    ("You must save before you share!", "分享前请先保存工程。"),
    (
        "You must restart the program to see your changes to:",
        "以下更改需要重新启动绘图内核后生效：",
    ),
    (
        "You must restart the program to see the selected theme",
        "主题更改需要重新启动绘图内核后生效",
    ),
    ("File exists, overwrite it?", "文件已存在，是否覆盖？"),
    ("Invalid filename:", "文件名无效："),
    ("Invalid folder name:", "文件夹名称无效："),
    ("Invalid or inaccessible path:", "路径无效或无法访问："),
    ("The name contains an invalid", "名称中包含无效字符"),
    ("Cannot access to the clipboard.", "无法访问剪贴板。"),
    (
        "Maybe other application is using it.",
        "可能有其他程序正在占用剪贴板。",
    ),
    (
        "The current clipboard image format is not supported.",
        "当前剪贴板中的图像格式不受支持。",
    ),
    ("The operation failed.", "操作失败。"),
    (
        "There is not enough memory to complete the action.",
        "内存不足，无法完成当前操作。",
    ),
    ("A problem has occurred.", "发生了一个问题。"),
    ("Details:", "详细信息："),
    (
        "LibreSprite crash report UI is disabled inside the YeGuo workbench.",
        "YeGuo P 工作台已接管崩溃处理，不再打开 LibreSprite 原生崩溃报告窗口。",
    ),
    ("Cannot open file:", "无法打开文件："),
    ("Cannot open folder:", "无法打开文件夹："),
    ("Nothing to report", "当前没有可报告的信息"),
    ("File format", "文件格式"),
    ("doesn't support:", "不支持以下内容："),
    (
        "The specified rectangle does not create any tile.",
        "当前选定区域无法生成任何图块。",
    ),
    (
        "Select a rectangle inside the sprite region.",
        "请在精灵图区域内选择一个有效矩形。",
    ),
    (
        "Do you really want to delete them?",
        "确定要删除这些图层吗？",
    ),
    ("Do you really want to delete it?", "确定要删除该图层吗？"),
    ("Do you really want to delete '", "确定要删除快捷键“"),
    ("' keyboard shortcut?", "”吗？"),
    (
        "Do you want to restore all keyboard shortcuts",
        "是否恢复全部快捷键",
    ),
    ("to their original default settings?", "为原始默认设置？"),
    (
        "Restart LibreSprite to apply this change",
        "重新启动绘图内核后此更改才会生效",
    ),
    (
        "One or more of the selected layers are hidden.",
        "一个或多个选中的图层当前处于隐藏状态。",
    ),
    (
        "Do you really want to delete them?",
        "确定要删除这些图层吗？",
    ),
    ("The layer \"", "图层 \""),
    ("\" is hidden.", "\" 当前处于隐藏状态。"),
    ("Do you really want to delete it?", "确定要删除它吗？"),
    (
        "The selected file is read-only. Try with other file.",
        "所选文件为只读文件，请选择其他文件。",
    ),
    ("Possible animation with:", "检测到可能的动画序列："),
    (
        "Do you want to load the sequence of bitmaps?",
        "是否按位图序列方式载入？",
    ),
    ("Do you want to export the animation in", "是否将动画导出为"),
    ("files?", "个文件？"),
    ("Do you want continue with", "是否仍要继续使用"),
    ("anyway?", "？"),
    ("contains layer groups, which", "包含图层组，但"),
    ("does not support.", "不支持图层组。"),
    (
        "Open it anyway? Layers inside groups will become top-level layers",
        "是否仍然打开？组内图层将转换为顶层图层",
    ),
    (
        "named \"Group-Layer\", and the groups will be lost if you save the file.",
        "并命名为“组-图层”；保存后原图层组信息将丢失。",
    ),
    (
        "and the groups will be lost if you save the file.",
        "并且保存文件后原图层组信息将丢失。",
    ),
    (
        "You can use \".ase\" format to keep all this information.",
        "可以使用 .ase 格式保留这些信息。",
    ),
    (
        "Do you really want to delete this backup?",
        "确定要删除这个备份吗？",
    ),
    (
        "Do you want to delete the whole session?",
        "确定要删除整个会话吗？",
    ),
    (
        "You will lost all backups related to this session.",
        "此操作会删除与该会话关联的所有备份。",
    ),
    ("Saving changes to the sprite", "保存精灵图的更改"),
    ("before quitting?", "后退出吗？"),
    ("before closing?", "后关闭吗？"),
    (
        "The remap operation cannot be perfectly done for more than 256 colors.",
        "颜色重映射在颜色数量超过 256 时无法保证完全准确。",
    ),
    ("Do you want to continue anyway?", "是否仍要继续？"),
    (" character.", " 字符。"),
];
pub fn message(s: &str, locale: &Locale) -> String {
    if let Some(v) = direct(locale, s) {
        return v.into();
    }
    if let Some((_, b)) = MESSAGE_EXACT.iter().find(|(a, _)| *a == s) {
        return (*b).into();
    }
    let mut result = s.to_owned();
    for (a, b) in MESSAGE_REPLACEMENTS {
        result = result.replace(a, b);
    }
    if ascii(&result) {
        "该操作未能完成，请检查当前工程、文件权限或所选参数后重试。".into()
    } else {
        result
    }
}
pub fn button(s: &str, locale: &Locale) -> String {
    let x = match s {
        "OK" | "Ok" | "Close" | "确定" => "确定",
        "Cancel" | "取消" => "取消",
        "Yes" | "是" => "是",
        "No" | "否" => "否",
        "Retry" | "重试" => "重试",
        "Go back" => "返回",
        "Open" => "打开",
        "Agree" => "确定",
        "Skip" => "跳过",
        "Overwrite" => "覆盖",
        "Apply" => "应用",
        "Reset" => "重置",
        "Delete" | "Remove" => "删除",
        "Replace" => "替换",
        "Add" => "添加",
        "Continue" | "Continue Anyway" => "继续",
        "Discard" | "Don't Save" => "放弃更改",
        "Save" | "Save All" => "保存",
        "Ignore" => "忽略",
        "Abort" | "Stop" => "中止",
        "Try Again" => "重试",
        "Keep" => "保留",
        "Finish" => "完成",
        "Create" => "创建",
        "Rename" => "重命名",
        "Load" => "加载",
        "Import" => "导入",
        "Export" => "导出",
        "Select" => "选择",
        "Yes to All" => "全部是",
        "No to All" => "全部否",
        _ => {
            return direct(locale, s)
                .unwrap_or(if ascii(s) { "确定" } else { s })
                .into();
        }
    };
    x.into()
}
pub fn title(s: &str, locale: &Locale) -> String {
    if let Some(v) = direct(locale, s) {
        return v.into();
    }
    if s.get(..5).is_some_and(|x| x.eq_ignore_ascii_case("Error")) {
        return "操作失败".into();
    }
    if s.get(..7)
        .is_some_and(|x| x.eq_ignore_ascii_case("Warning"))
    {
        return "请确认".into();
    }
    if s.get(..15)
        .is_some_and(|x| x.eq_ignore_ascii_case("YeGuo Workspace"))
    {
        return "YeGuo P 工作台".into();
    }
    if s.eq_ignore_ascii_case("LibreSprite") {
        return "YeGuo P 工作台".into();
    }
    if s.get(..7)
        .is_some_and(|x| x.eq_ignore_ascii_case("Problem"))
    {
        return "处理异常".into();
    }
    if s.get(..6).is_some_and(|x| x.eq_ignore_ascii_case("Notice")) {
        return "提示".into();
    }
    if s.get(..12)
        .is_some_and(|x| x.eq_ignore_ascii_case("Crash Report"))
    {
        return "崩溃报告".into();
    }
    if s.get(..19)
        .is_some_and(|x| x.eq_ignore_ascii_case("Import Sprite Sheet"))
    {
        return "导入精灵图集".into();
    }
    if s.get(..15)
        .is_some_and(|x| x.eq_ignore_ascii_case("Automatic Remap"))
    {
        return "自动颜色重映射".into();
    }
    if s.eq_ignore_ascii_case("About") {
        return "关于 YeGuo P".into();
    }
    if s.get(..3).is_some_and(|x| x.eq_ignore_ascii_case("New")) {
        return "新建".into();
    }
    if s.get(..4).is_some_and(|x| x.eq_ignore_ascii_case("Open")) {
        return "打开".into();
    }
    if s.get(..4).is_some_and(|x| x.eq_ignore_ascii_case("Save")) {
        return "保存".into();
    }
    if s.get(..6).is_some_and(|x| x.eq_ignore_ascii_case("Export")) {
        return "导出".into();
    }
    if s.get(..6).is_some_and(|x| x.eq_ignore_ascii_case("Import")) {
        return "导入".into();
    }
    if s.get(..7)
        .is_some_and(|x| x.eq_ignore_ascii_case("Palette"))
    {
        return "调色板".into();
    }
    if s.get(..5).is_some_and(|x| x.eq_ignore_ascii_case("Layer")) {
        return "图层".into();
    }
    if s.get(..5).is_some_and(|x| x.eq_ignore_ascii_case("Frame")) {
        return "帧".into();
    }
    if s.get(..6).is_some_and(|x| x.eq_ignore_ascii_case("Sprite")) {
        return "精灵图".into();
    }
    if s.get(..9)
        .is_some_and(|x| x.eq_ignore_ascii_case("Selection"))
    {
        return "选区".into();
    }
    if s.get(..8)
        .is_some_and(|x| x.eq_ignore_ascii_case("Keyboard"))
    {
        return "快捷键".into();
    }
    if s.get(..5).is_some_and(|x| x.eq_ignore_ascii_case("Color")) {
        return "颜色".into();
    }
    if s.get(..3).is_some_and(|x| x.eq_ignore_ascii_case("Tag")) {
        return "标签".into();
    }
    if s.get(..4).is_some_and(|x| x.eq_ignore_ascii_case("Text")) {
        return "文本".into();
    }
    if s.get(..6).is_some_and(|x| x.eq_ignore_ascii_case("Script")) {
        return "脚本".into();
    }
    if s.get(..11)
        .is_some_and(|x| x.eq_ignore_ascii_case("Preferences"))
    {
        return "偏好设置".into();
    }
    if s.get(..8)
        .is_some_and(|x| x.eq_ignore_ascii_case("Settings"))
    {
        return "设置".into();
    }
    if ascii(s) { "提示".into() } else { s.into() }
}
pub fn picker_title(s: &str, locale: &Locale) -> String {
    if let Some(v) = direct(locale, s) {
        return v.into();
    }
    let result = match s {
        "Load .msk File" => "加载 .msk 选区文件",
        "Save .msk File" => "保存 .msk 选区文件",
        "Load Palette" => "加载调色板",
        "Save Palette" => "保存调色板",
        "Save File" => "保存文件",
        "Save As" => "另存为",
        "Save File As" => "另存文件",
        "Save Copy As" => "另存副本",
        "Open File" => "打开文件",
        _ => {
            if !ascii(s) {
                return s.into();
            }
            let lower = s.to_ascii_lowercase();
            if lower.starts_with("save") {
                "保存文件"
            } else if lower.starts_with("open") || lower.starts_with("load") {
                "打开文件"
            } else if lower.starts_with("import") {
                "导入文件"
            } else if lower.starts_with("export") {
                "导出文件"
            } else {
                "文件操作"
            }
        }
    };
    result.into()
}
fn replace_ci(input: &str, a: &str, b: &str) -> String {
    let mut out = String::new();
    let mut rest = input;
    while let Some(i) = rest
        .as_bytes()
        .windows(a.len())
        .position(|x| x.eq_ignore_ascii_case(a.as_bytes()))
    {
        out.push_str(&rest[..i]);
        out.push_str(b);
        rest = &rest[i + a.len()..];
    }
    out.push_str(rest);
    out
}
pub fn progress(s: &str) -> String {
    if s.trim().is_empty() {
        return "当前操作".into();
    }
    let mut result = s.to_owned();
    for (a, b) in &[
        ("LibreSprite - 正在应用效果", "正在应用绘图效果"),
        ("LibreSprite - Applying effect", "正在应用绘图效果"),
        ("LibreSprite", "绘图内核"),
        ("Applying effect", "正在应用效果"),
        ("Applying filter", "正在应用滤镜"),
        ("Exporting", "正在导出"),
        ("Importing", "正在导入"),
        ("Saving", "正在保存"),
        ("Loading", "正在加载"),
        ("Processing", "正在处理"),
        ("Compressing", "正在压缩"),
        ("Rendering", "正在渲染"),
        ("Writing", "正在写入"),
        ("Reading", "正在读取"),
        ("Sprite", "精灵图"),
        ("Frames", "帧"),
        ("Frame", "帧"),
        ("Layers", "图层"),
        ("Layer", "图层"),
        ("Effect", "效果"),
        ("Filter", "滤镜"),
    ] {
        result = replace_ci(&result, a, b)
    }
    result = result.replace(" - ", " · ");
    if ascii(&result) {
        "正在处理".into()
    } else {
        result
    }
}
