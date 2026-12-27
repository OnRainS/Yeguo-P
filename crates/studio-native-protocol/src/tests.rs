use super::*;
use std::fs;
use uuid::Uuid;
fn hex(s: &str) -> String {
    yeguo_editor_core::hex_utf8(s)
}
#[test]
fn hex_and_alert() {
    let l = Locale::new();
    assert_eq!(decode_hex("E4B8AD"), "中");
    assert_eq!(decode_hex("GG"), "");
    let a = alert(
        &format!("x\n{}\n", hex("Error<<File exists, overwrite it?||Yes||No")),
        &l,
    )
    .unwrap();
    assert_eq!(a.title, "操作失败");
    assert_eq!(a.buttons, ["是", "否"]);
    assert_eq!(alert_response(&a, 2).unwrap(), "x\n2\n");
    assert!(alert_response(&a, 3).is_err());
}
#[test]
fn picker_and_options() {
    let l = Locale::new();
    let p = picker(
        &format!(
            "p\nsave\n{}\n{}\n{}\n1\n0.25\n",
            hex("Save Copy As"),
            hex("unapproved"),
            hex(".png,PNG;*.gif")
        ),
        &l,
    )
    .unwrap();
    assert_eq!(p.patterns, ["*.png", "*.gif"]);
    assert_eq!(picker_response(&p, None, None).unwrap(), "p\n-\n0.25\n");
    assert_eq!(
        picker_response(&p, Some("approved"), Some(2.)).unwrap(),
        format!("p\n{}\n2\n", hex("approved"))
    );
    assert!(picker_response(&p, Some("approved"), Some(1.5)).is_err());
    let a = options("o\nwebp\n5\n1\n1000\n-2\n10\n10\n").unwrap();
    assert_eq!(a.initial, [1, 100, 0, 3, 5]);
    assert_eq!(options_response(&a, None).unwrap(), "o\ncancel\n0\n");
    assert!(options_response(&a, Some(&[1, 101, 0, 3, 5])).is_err());
    assert!(options("o\nwebp\n1\n1\n").is_none());
}
#[test]
fn private_session_atomic_protocol() {
    let root = std::env::temp_dir().join(Uuid::new_v4().simple().to_string());
    fs::create_dir(&root).unwrap();
    let mut s = Session::new(&root, Locale::new()).unwrap();
    fs::write(
        root.join("alert-request.txt"),
        format!("a\n{}\n", hex("Warning||Yes||No")),
    )
    .unwrap();
    fs::write(
        root.join("file-picker-request.txt"),
        format!(
            "p\nopen\n{}\n{}\n{}\n0\n1\n",
            hex("Open File"),
            hex("do not open"),
            hex("ase")
        ),
    )
    .unwrap();
    fs::write(root.join("options-request.txt"), "o\njpeg\n1\n8\n").unwrap();
    fs::write(
        root.join("progress-state.txt"),
        format!("j\nrunning\n0.35\n{}\n", hex("Exporting")),
    )
    .unwrap();
    let v = s.poll();
    assert_eq!(v.len(), 4);
    assert!(s.poll().is_empty());
    assert!(s.answer_alert("wrong", 1).is_err());
    assert!(!root.join("alert-response.txt").exists());
    s.answer_alert("a", 1).unwrap();
    s.answer_picker("p", None, None).unwrap();
    s.answer_options("o", Some(&[8])).unwrap();
    s.cancel_progress("j").unwrap();
    assert_eq!(
        fs::read_to_string(root.join("alert-response.txt")).unwrap(),
        "a\n1\n"
    );
    assert_eq!(
        fs::read_to_string(root.join("file-picker-response.txt")).unwrap(),
        "p\n-\n1\n"
    );
    assert_eq!(
        fs::read_to_string(root.join("options-response.txt")).unwrap(),
        "o\nok\n1\n8\n"
    );
    assert_eq!(
        fs::read_to_string(root.join("progress-cancel.txt")).unwrap(),
        "j\n"
    );
    assert!(s.cancel_progress("j").is_err());
    assert!(s.poll().is_empty());
    fs::write(
        root.join("progress-state.txt"),
        format!("j\ndone\n1\n{}\n", hex("Exporting")),
    )
    .unwrap();
    assert_eq!(s.poll().len(), 1);
    assert!(s.poll().is_empty());
    fs::write(
        root.join("alert-request.txt"),
        format!("b\n{}\n", hex("Warning||OK")),
    )
    .unwrap();
    assert_eq!(s.poll().len(), 1);
    assert!(s.answer_alert("a", 0).is_err());
    s.answer_alert("b", 0).unwrap();
    fs::write(root.join("options-request.txt"), "bad\nwebp\n1\n1\n").unwrap();
    assert!(s.poll().is_empty());
    assert_eq!(
        fs::read_to_string(root.join("options-response.txt")).unwrap(),
        "bad\ncancel\n0\n"
    );
    drop(s);
    fs::remove_dir_all(root).unwrap();
}
#[test]
fn session_does_not_read_untrusted_initial_file() {
    let p = picker("id\nopen\n\n433A5C756E74727573746564\n\n", &Locale::new()).unwrap();
    assert_eq!(p.initial_path, "C:\\untrusted");
    assert_eq!(picker_response(&p, None, None).unwrap(), "id\n-\n1\n");
}
