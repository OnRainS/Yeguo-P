#[derive(Debug, Clone, Copy, PartialEq, Eq)]
#[repr(u8)]
pub enum FrameAction {
    Cancel,
    SelectRange,
    NoOp,
    Transfer,
}
#[derive(Debug, PartialEq, Eq)]
pub struct FrameRelease {
    pub action: FrameAction,
    pub first: i32,
    pub last: i32,
    pub anchor: i32,
    pub target: i32,
    pub copy: bool,
    pub before: bool,
}
#[derive(Debug)]
pub struct FrameInput {
    pub source: i32,
    pub target: i32,
    pub anchor: i32,
    pub shift: bool,
    pub dragging: bool,
    pub copy: bool,
    pub range_type: i32,
    pub selected: Option<(i32, i32)>,
    pub before: bool,
}
pub fn select_frame_range(
    source: i32,
    target: i32,
    anchor: i32,
    shift: bool,
    dragging: bool,
) -> (i32, i32, i32) {
    let a = if shift && anchor > 0 { anchor } else { source };
    let end = if dragging && target > 0 {
        target
    } else {
        source
    };
    (a.min(end), a.max(end), if shift { a } else { source })
}
pub fn transfer_frame_range(
    source: i32,
    range_type: i32,
    selected: Option<(i32, i32)>,
) -> (i32, i32) {
    selected
        .filter(|&(first, last)| range_type == 2 && (first..=last).contains(&source))
        .unwrap_or((source, source))
}
pub fn resolve_frame_release(v: FrameInput) -> FrameRelease {
    let (action, first, last, anchor) = if v.dragging && v.target <= 0 {
        (FrameAction::Cancel, 0, 0, v.anchor)
    } else if !v.dragging || v.shift {
        let (a, b, c) = select_frame_range(v.source, v.target, v.anchor, v.shift, v.dragging);
        (FrameAction::SelectRange, a, b, c)
    } else if v.target == v.source && !v.copy {
        (FrameAction::NoOp, 0, 0, v.anchor)
    } else {
        let (a, b) = transfer_frame_range(v.source, v.range_type, v.selected);
        (FrameAction::Transfer, a, b, a)
    };
    FrameRelease {
        action,
        first,
        last,
        anchor,
        target: v.target,
        copy: v.copy,
        before: v.before,
    }
}
pub fn tag_frame_delta(pixels: f64, cell_width: f64) -> i32 {
    if cell_width <= 0.0 {
        0
    } else {
        (pixels / cell_width).round() as i32
    }
}
pub fn visible_tag_range(
    from: i32,
    to: i32,
    page_start: i32,
    page_size: i32,
) -> Option<(i32, i32)> {
    let start = page_start.max(1);
    let a = from.max(start);
    let b = to.min(start.wrapping_add(page_size.max(1)).wrapping_sub(1));
    (a <= b).then_some((a, b))
}
pub fn move_tag_range(from: i32, to: i32, delta: i32, mode: i32, frame_count: i32) -> (i32, i32) {
    let max = frame_count.max(1);
    let mut from = from.clamp(1, max);
    let mut to = to.clamp(from, max);
    if mode < 0 {
        from = from.wrapping_add(delta).clamp(1, to);
    } else if mode > 0 {
        to = to.wrapping_add(delta).clamp(from, max);
    } else {
        let len = to - from;
        from = from.wrapping_add(delta).clamp(1, (max - len).max(1));
        to = from + len;
    }
    (from, to)
}
pub fn is_cel_in_range(
    layer: i32,
    frame: i32,
    range_type: i32,
    range: Option<(i32, i32, i32, i32)>,
) -> bool {
    range_type == 1
        && range.is_some_and(|(l0, f0, l1, f1)| {
            (l0..=l1).contains(&layer) && (f0..=f1).contains(&frame)
        })
}
