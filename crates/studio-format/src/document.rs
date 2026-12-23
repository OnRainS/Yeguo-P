use std::collections::VecDeque;
pub type Pixel = [u8; 4]; // BGRA, unpremultiplied
#[derive(Clone, Debug, PartialEq, Eq)]
pub struct Layer {
    pub name: String,
    pub visible: bool,
    pub editable: bool,
    frames: Vec<Vec<u8>>,
}
impl Layer {
    pub fn from_frames(name: String, visible: bool, editable: bool, frames: Vec<Vec<u8>>) -> Self {
        Self {
            name,
            visible,
            editable,
            frames,
        }
    }
    pub fn frames(&self) -> &[Vec<u8>] {
        &self.frames
    }
}
#[derive(Clone)]
struct Edit {
    layer: usize,
    frame: usize,
    pixels: Vec<u8>,
}
pub struct Document {
    width: usize,
    height: usize,
    layers: Vec<Layer>,
    active_layer: usize,
    active_frame: usize,
    durations: Vec<u32>,
    dirty: bool,
    reference: Option<Vec<u8>>,
    undo: Vec<Edit>,
    redo: Vec<Edit>,
    pending: Option<Edit>,
}
impl Document {
    pub fn new(width: usize, height: usize) -> Option<Self> {
        if width == 0
            || height == 0
            || width.checked_mul(height)?.checked_mul(4)? > i32::MAX as usize
        {
            return None;
        }
        Some(Self {
            width,
            height,
            layers: vec![],
            active_layer: 0,
            active_frame: 0,
            durations: vec![100],
            dirty: false,
            reference: None,
            undo: vec![],
            redo: vec![],
            pending: None,
        })
    }
    pub fn from_parts(
        width: usize,
        height: usize,
        layers: Vec<Layer>,
        mut durations: Vec<u32>,
        active_layer: usize,
        active_frame: usize,
        reference: Option<Vec<u8>>,
    ) -> Option<Self> {
        let mut d = Self::new(width, height)?;
        if durations.is_empty() {
            durations.push(100)
        }
        durations.iter_mut().for_each(|v| *v = (*v).clamp(1, 60000));
        let len = d.buffer_len();
        if layers
            .iter()
            .any(|l| l.frames.len() != durations.len() || l.frames.iter().any(|f| f.len() != len))
        {
            return None;
        }
        d.reference = reference.filter(|p| p.len() == len);
        d.active_layer = active_layer.min(layers.len().saturating_sub(1));
        d.active_frame = active_frame.min(durations.len() - 1);
        d.layers = layers;
        d.durations = durations;
        Some(d)
    }
    pub fn width(&self) -> usize {
        self.width
    }
    pub fn height(&self) -> usize {
        self.height
    }
    pub fn layers(&self) -> &[Layer] {
        &self.layers
    }
    pub fn active_layer(&self) -> usize {
        self.active_layer
    }
    pub fn active_frame(&self) -> usize {
        self.active_frame
    }
    pub fn frame_durations(&self) -> &[u32] {
        &self.durations
    }
    pub fn frame_count(&self) -> usize {
        self.durations.len()
    }
    pub fn dirty(&self) -> bool {
        self.dirty
    }
    pub fn reference_pixels(&self) -> Option<&[u8]> {
        self.reference.as_deref()
    }
    pub fn can_undo(&self) -> bool {
        !self.undo.is_empty()
    }
    pub fn can_redo(&self) -> bool {
        !self.redo.is_empty()
    }
    pub fn mark_clean(&mut self) {
        self.dirty = false
    }
    fn buffer_len(&self) -> usize {
        self.width * self.height * 4
    }
    pub fn set_active_frame(&mut self, index: i32) -> bool {
        if !(0..self.frame_count() as i32).contains(&index) {
            return false;
        }
        self.active_frame = index as usize;
        true
    }
    pub fn add_frame(&mut self, copy_current: bool) -> usize {
        let insert = self.active_frame + 1;
        let bytes = self.buffer_len();
        for l in &mut self.layers {
            let pixels = if copy_current {
                l.frames[self.active_frame].clone()
            } else {
                vec![0; bytes]
            };
            l.frames.insert(insert, pixels)
        }
        self.durations
            .insert(insert, self.durations[self.active_frame]);
        self.active_frame = insert;
        self.undo.clear();
        self.redo.clear();
        self.dirty = true;
        insert
    }
    pub fn remove_active_frame(&mut self) -> bool {
        if self.frame_count() <= 1 {
            return false;
        }
        for l in &mut self.layers {
            l.frames.remove(self.active_frame);
        }
        self.durations.remove(self.active_frame);
        self.active_frame = self.active_frame.saturating_sub(1);
        self.undo.clear();
        self.redo.clear();
        self.dirty = true;
        true
    }
    pub fn set_frame_duration(&mut self, ms: i32) {
        self.durations[self.active_frame] = ms.clamp(1, 60000) as u32;
        self.dirty = true
    }
    pub fn add_layer(&mut self, name: &str) -> usize {
        let name = name.trim();
        let safe_name = if name.is_empty() {
            "新建图层"
        } else {
            name
        };
        let index = (self.active_layer + 1).min(self.layers.len());
        self.layers.insert(
            index,
            Layer::from_frames(
                safe_name.to_owned(),
                true,
                true,
                vec![vec![0; self.buffer_len()]; self.frame_count()],
            ),
        );
        self.active_layer = index;
        self.dirty = true;
        index
    }
    pub fn duplicate_active_layer(&mut self) -> usize {
        if self.layers.is_empty() {
            return self.add_layer("图层副本");
        }
        let mut l = self.layers[self.active_layer].clone();
        l.name.push_str(" 副本");
        self.active_layer += 1;
        self.layers.insert(self.active_layer, l);
        self.dirty = true;
        self.active_layer
    }
    pub fn remove_active_layer(&mut self) -> bool {
        if self.layers.len() <= 1 {
            return false;
        }
        self.layers.remove(self.active_layer);
        self.active_layer = self.active_layer.saturating_sub(1);
        self.dirty = true;
        true
    }
    pub fn set_active_layer(&mut self, index: i32) -> bool {
        if !(0..self.layers.len() as i32).contains(&index) {
            return false;
        }
        self.active_layer = index as usize;
        true
    }
    pub fn toggle_layer_visible(&mut self, index: i32) -> bool {
        let Some(l) = self.layers.get_mut(index as usize) else {
            return false;
        };
        l.visible = !l.visible;
        self.dirty = true;
        true
    }
    pub fn toggle_layer_editable(&mut self, index: i32) -> bool {
        let Some(l) = self.layers.get_mut(index as usize) else {
            return false;
        };
        l.editable = !l.editable;
        self.dirty = true;
        true
    }
    pub fn rename_active_layer(&mut self, name: &str) -> bool {
        let Some(l) = self.layers.get_mut(self.active_layer) else {
            return false;
        };
        let name = name.trim();
        if name.is_empty() {
            return false;
        }
        l.name = name.to_owned();
        self.dirty = true;
        true
    }
    pub fn begin_edit(&mut self) {
        if self.pending.is_some() {
            return;
        }
        if let Some(l) = self.layers.get(self.active_layer) {
            self.pending = Some(Edit {
                layer: self.active_layer,
                frame: self.active_frame,
                pixels: l.frames[self.active_frame].clone(),
            });
        }
    }
    pub fn end_edit(&mut self) {
        let Some(edit) = self.pending.take() else {
            return;
        };
        if edit.layer >= self.layers.len() || edit.frame >= self.frame_count() {
            return;
        }
        self.active_frame = edit.frame;
        if self.layers[edit.layer].frames[edit.frame] == edit.pixels {
            return;
        }
        self.undo.push(edit);
        self.redo.clear();
        self.dirty = true
    }
    pub fn undo(&mut self) -> bool {
        let Some(edit) = self.undo.pop() else {
            return false;
        };
        if edit.layer >= self.layers.len() || edit.frame >= self.frame_count() {
            return false;
        }
        self.active_frame = edit.frame;
        self.active_layer = edit.layer;
        let old = std::mem::replace(&mut self.layers[edit.layer].frames[edit.frame], edit.pixels);
        self.redo.push(Edit {
            layer: edit.layer,
            frame: edit.frame,
            pixels: old,
        });
        self.dirty = true;
        true
    }
    pub fn redo(&mut self) -> bool {
        let Some(edit) = self.redo.pop() else {
            return false;
        };
        if edit.layer >= self.layers.len() || edit.frame >= self.frame_count() {
            return false;
        }
        self.active_frame = edit.frame;
        self.active_layer = edit.layer;
        let old = std::mem::replace(&mut self.layers[edit.layer].frames[edit.frame], edit.pixels);
        self.undo.push(Edit {
            layer: edit.layer,
            frame: edit.frame,
            pixels: old,
        });
        self.dirty = true;
        true
    }
    // Historical API checks alpha of all layers regardless of editable flag.
    pub fn has_any_editable_pixels(&self) -> bool {
        self.layers.iter().any(|l| {
            l.frames[self.active_frame]
                .iter()
                .skip(3)
                .step_by(4)
                .any(|&a| a != 0)
        })
    }
    pub fn try_set_reference_underlay(&mut self, pixels: Vec<u8>) -> bool {
        if self.reference.is_some() || pixels.len() != self.buffer_len() {
            return false;
        }
        self.reference = Some(pixels);
        true
    }
    fn index(&self, x: i32, y: i32) -> Option<usize> {
        if x < 0 || y < 0 || x as usize >= self.width || y as usize >= self.height {
            return None;
        }
        Some((y as usize * self.width + x as usize) * 4)
    }
    fn editable_frame(&mut self) -> Option<&mut [u8]> {
        self.layers
            .get_mut(self.active_layer)
            .filter(|l| l.editable)
            .map(|l| l.frames[self.active_frame].as_mut_slice())
    }
    pub fn set_pixel(&mut self, x: i32, y: i32, pixel: Pixel) {
        let Some(i) = self.index(x, y) else { return };
        let Some(frame) = self.editable_frame() else {
            return;
        };
        frame[i..i + 4].copy_from_slice(&pixel);
        self.dirty = true
    }
    pub fn erase_pixel(&mut self, x: i32, y: i32) {
        self.set_pixel(x, y, [0; 4])
    }
    pub fn sample(&self, x: i32, y: i32) -> Option<Pixel> {
        let i = self.index(x, y)?;
        let mut dst = self
            .reference
            .as_ref()
            .map_or([0; 4], |p| p[i..i + 4].try_into().unwrap());
        for l in self.layers.iter().filter(|l| l.visible) {
            blend(
                &mut dst,
                l.frames[self.active_frame][i..i + 4].try_into().unwrap(),
            );
        }
        Some(dst)
    }
    pub fn composite(&self) -> Vec<u8> {
        let mut out = self
            .reference
            .clone()
            .unwrap_or_else(|| vec![0; self.buffer_len()]);
        for l in self.layers.iter().filter(|l| l.visible) {
            for (dst, src) in out
                .as_chunks_mut::<4>()
                .0
                .iter_mut()
                .zip(l.frames[self.active_frame].as_chunks::<4>().0.iter())
            {
                blend(dst, *src)
            }
        }
        out
    }
    pub fn flood_fill(&mut self, x: i32, y: i32, pixel: Pixel) -> bool {
        let Some(start) = self.index(x, y) else {
            return false;
        };
        let (w, h) = (self.width, self.height);
        let Some(frame) = self.editable_frame() else {
            return false;
        };
        let target: Pixel = frame[start..start + 4].try_into().unwrap();
        if target == pixel {
            return false;
        }
        // Mark by recoloring on enqueue: same 4-connectivity, no duplicate queue or visited buffer.
        let mut q = VecDeque::new();
        q.push_back(start / 4);
        frame[start..start + 4].copy_from_slice(&pixel);
        while let Some(i) = q.pop_front() {
            let (x, y) = (i % w, i / w);
            let neighbors = [
                (x > 0).then(|| i - 1),
                (x + 1 < w).then(|| i + 1),
                (y > 0).then(|| i - w),
                (y + 1 < h).then(|| i + w),
            ];
            for j in neighbors.into_iter().flatten() {
                let off = j * 4;
                if frame[off..off + 4] == target {
                    frame[off..off + 4].copy_from_slice(&pixel);
                    q.push_back(j)
                }
            }
        }
        self.dirty = true;
        true
    }
    pub fn blur_pixel(&mut self, x: i32, y: i32) {
        let Some(i) = self.index(x, y) else { return };
        let (w, h) = (self.width, self.height);
        let Some(frame) = self.editable_frame() else {
            return;
        };
        let mut sum = [0u32; 4];
        let mut count = 0;
        for py in (y - 1).max(0)..=(y + 1).min(h as i32 - 1) {
            for px in (x - 1).max(0)..=(x + 1).min(w as i32 - 1) {
                let off = (py as usize * w + px as usize) * 4;
                for (c, s) in sum.iter_mut().enumerate() {
                    *s += u32::from(frame[off + c]);
                }
                count += 1;
            }
        }
        frame[i..i + 4].copy_from_slice(&sum.map(|s| (s / count) as u8));
        self.dirty = true
    }
    pub fn swap_pixels(&mut self, x1: i32, y1: i32, x2: i32, y2: i32) {
        let (Some(a), Some(b)) = (self.index(x1, y1), self.index(x2, y2)) else {
            return;
        };
        let Some(frame) = self.editable_frame() else {
            return;
        };
        for c in 0..4 {
            frame.swap(a + c, b + c)
        }
        self.dirty = true
    }
    pub fn translate_active_layer(&mut self, dx: i32, dy: i32) -> bool {
        if dx == 0 && dy == 0 {
            return false;
        }
        let (w, h) = (self.width, self.height);
        let Some(frame) = self.editable_frame() else {
            return false;
        };
        let src = frame.to_vec();
        frame.fill(0);
        for y in 0..h {
            for x in 0..w {
                let nx = (x as i32).wrapping_add(dx);
                let ny = (y as i32).wrapping_add(dy);
                if nx < 0 || ny < 0 || nx as usize >= w || ny as usize >= h {
                    continue;
                }
                let a = (y * w + x) * 4;
                if src[a + 3] == 0 {
                    continue;
                }
                let b = (ny as usize * w + nx as usize) * 4;
                frame[b..b + 4].copy_from_slice(&src[a..a + 4]);
            }
        }
        self.dirty = true;
        true
    }
}
fn blend(dst: &mut Pixel, src: Pixel) {
    let sa = u32::from(src[3]);
    if sa == 0 {
        return;
    }
    if sa == 255 {
        *dst = src;
        return;
    }
    let da = u32::from(dst[3]);
    let oa = sa + (da * (255 - sa) + 127) / 255;
    for c in 0..3 {
        dst[c] = ((u32::from(src[c]) * sa + u32::from(dst[c]) * da * (255 - sa) / 255 + oa / 2)
            / oa) as u8;
    }
    dst[3] = oa as u8
}
