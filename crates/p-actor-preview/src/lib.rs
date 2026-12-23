use image::RgbaImage;
use std::collections::{BTreeMap, HashMap};
use yeguo_appearance::Outfit;
use yeguo_catalog_face::{
    face::is_custom,
    pixels::{Canvas, Rect, is_cutout},
};
use yeguo_light_preview_render::{PARTS, code};
use yeguo_studio_core::motion::{Step, preview_steps, select_frame};
#[derive(Clone, Debug, Default, PartialEq, Eq)]
pub struct Meta {
    pub cover_head: bool,
    pub display_template: bool,
    pub use_mask: bool,
    pub motion_name: String,
}
#[derive(Clone, Debug, PartialEq, Eq)]
pub struct Equipped {
    pub id: i32,
    pub sex: i32,
    pub serial: i32,
    pub path: String,
    pub virtual_asset: bool,
    pub authored: bool,
}
#[derive(Clone, Debug, PartialEq, Eq)]
pub enum FrameSource {
    Packed(String),
    Materialize(String),
    Loose(String),
}
pub trait Assets {
    fn asset(&self, group: &str, file: &str) -> String;
    fn exists(&self, path: &str) -> bool;
    fn costume(&self, code: &str, file: &str) -> Option<String>;
    fn packed_catalog(&self, code: &str) -> bool;
    fn dynamic_files(&mut self, source: &FrameSource, prefix: &str) -> Vec<String>;
    fn original_dynamic_exists(&self, code: &str, file: &str) -> bool;
    fn custom_face(&self, id: i32, file: &str) -> String;
    fn image(&mut self, path: &str) -> Option<RgbaImage>;
}
pub struct Preview<'a> {
    pub outfit: &'a Outfit,
    pub equipped: &'a [Option<Equipped>; 10],
    pub official: &'a HashMap<String, Meta>,
    pub diy: &'a HashMap<i32, Meta>,
    pub motion: &'a HashMap<String, Vec<Step>>,
    pub draft: Option<(usize, &'a str)>,
    pub posed: bool,
    pub baked: bool,
    pub direction: i32,
    pub elapsed: i64,
}
#[derive(Clone, Debug, PartialEq, Eq)]
pub enum Draw {
    Layer { path: String, mask: bool },
    FinalWhiteMask,
}
/// Semantic role of a directional actor draw; permits a private room host to
/// substitute leg/arm pose strips without reimplementing layer ordering.
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub enum SmallRole {
    Ordinary,
    BaseLeg,
    BaseArm,
    CostumeLeg(usize),
    CostumeArm(usize),
}
#[derive(Clone, Debug, PartialEq, Eq)]
pub struct SmallDraw {
    pub role: SmallRole,
    pub draw: Option<Draw>,
}

fn parent(path: &str) -> String {
    path.rsplit_once(['\\', '/'])
        .map_or(String::new(), |(p, _)| p.to_owned())
}
fn join(p: &str, n: &str) -> String {
    if p.is_empty() {
        n.to_string()
    } else {
        format!("{p}/{n}")
    }
}
fn stem(path: &str) -> &str {
    let base = path.rsplit(['\\', '/']).next().unwrap_or(path);
    base.rsplit_once('.').map_or(base, |(s, _)| s)
}
pub fn parse_frames(paths: &[String], prefix: &str, large: bool) -> BTreeMap<i32, String> {
    let mut files = BTreeMap::new();
    for path in paths {
        let name = stem(path);
        let name = if name
            .to_ascii_lowercase()
            .starts_with(&prefix.to_ascii_lowercase())
        {
            &name[prefix.len()..]
        } else {
            name
        };
        if (2..=3).contains(&name.len())
            && let Ok(index) = name.parse::<i32>()
            && index >= 0
        {
            files.insert(index + 1, path.clone());
        }
    }
    if large && files.is_empty() {
        for path in paths {
            let n = stem(path);
            if n.to_ascii_lowercase().starts_with("head_front_eye_")
                && let Ok(i) = n[15..].parse::<i32>()
                && (0..i32::MAX).contains(&i)
            {
                files.insert(i + 1, path.clone());
            }
        }
    }
    files
}
type Animation = (BTreeMap<i32, String>, Vec<Step>);
#[derive(Default)]
pub struct Frames {
    cached: HashMap<(String, String), Animation>,
}
impl Frames {
    pub fn clear(&mut self) {
        self.cached.clear();
    }
}
impl Preview<'_> {
    fn variant(&self, slot: usize) -> i32 {
        self.equipped[slot]
            .as_ref()
            .map_or(self.outfit.variants[slot], |i| i.sex)
    }
    fn cost_code(&self, i: usize) -> String {
        code(self.variant(i), PARTS[i], self.outfit.slots[i])
    }
    pub fn meta(&self, i: usize) -> Option<Meta> {
        if i >= 10 {
            return None;
        }
        if self.draft.is_some_and(|(part, _)| part == i) {
            return Some(Meta {
                display_template: true,
                ..Default::default()
            });
        }
        if self.outfit.slots[i] <= 0 {
            return None;
        }
        if let Some(v) = self.equipped[i].as_ref().and_then(|e| self.diy.get(&e.id)) {
            return Some(v.clone());
        }
        self.official.get(&self.cost_code(i)).cloned()
    }
    pub fn file(&self, a: &impl Assets, i: usize, file: &str) -> Option<String> {
        if i >= 10 || self.outfit.slots[i] <= 0 {
            return None;
        }
        if let Some((_, path)) = self.draft.filter(|(p, _)| *p == i) {
            let f = join(&parent(path), file);
            return a.exists(&f).then_some(f);
        }
        a.costume(&self.cost_code(i), file)
    }
    pub fn dynamic(
        &self,
        a: &mut impl Assets,
        frames: &mut Frames,
        i: usize,
        small: Option<&str>,
    ) -> Option<String> {
        if i >= 10 || self.outfit.slots[i] <= 0 || self.draft.is_some_and(|(p, _)| p == i) {
            return None;
        }
        let e = self.equipped[i].as_ref()?;
        let c = code(e.sex, PARTS[i], e.serial);
        let source = if e.virtual_asset && self.baked && small.is_none() && a.packed_catalog(&c) {
            FrameSource::Packed(c)
        } else if e.virtual_asset {
            FrameSource::Materialize(c)
        } else {
            FrameSource::Loose(parent(&e.path))
        };
        let key1 = match &source {
            FrameSource::Packed(_) => e.path.clone(),
            FrameSource::Materialize(c) => format!("materialize:{c}"),
            FrameSource::Loose(p) => p.clone(),
        };
        let prefix = small.map_or(String::new(), |layer| {
            format!("small_dir{}_{}_", self.direction, layer)
        });
        let entry = frames
            .cached
            .entry((key1, prefix.clone()))
            .or_insert_with(|| {
                let files =
                    parse_frames(&a.dynamic_files(&source, &prefix), &prefix, small.is_none());
                let meta = self.meta(i);
                let name = meta.as_ref().map(|m| m.motion_name.as_str());
                let steps = preview_steps(
                    name,
                    &files.keys().copied().collect::<Vec<_>>(),
                    name.and_then(|n| self.motion.get(n))
                        .map_or(&[], Vec::as_slice),
                    e.authored,
                );
                (files, steps)
            });
        if entry.0.len() <= 1 {
            return None;
        }
        entry.0.get(&select_frame(&entry.1, self.elapsed)).cloned()
    }
    pub fn signature(&self, a: &mut impl Assets, f: &mut Frames, small: bool) -> String {
        (0..10)
            .filter_map(|i| {
                self.dynamic(
                    a,
                    f,
                    i,
                    small.then_some(if i == 0 { "body" } else { "head" }),
                )
                .map(|p| format!("{i}:{p}"))
            })
            .collect::<Vec<_>>()
            .join("|")
    }
    fn flag(&self, i: usize, f: impl FnOnce(&Meta) -> bool) -> bool {
        self.meta(i).as_ref().is_some_and(f)
    }
    fn large_layer(
        &self,
        a: &mut impl Assets,
        f: &mut Frames,
        i: usize,
        region: &str,
    ) -> Option<String> {
        if self.outfit.slots[i] <= 0 {
            return None;
        }
        if region != "head_back"
            && region != "wing_mask"
            && let Some(p) = self.dynamic(a, f, i, None)
        {
            return Some(p);
        }
        if region.starts_with("head_")
            && self.flag(i, |m| m.use_mask)
            && let Some(p) = self.file(a, i, &format!("{region}_masked.png"))
        {
            return Some(p);
        }
        self.file(a, i, &format!("{region}.png"))
            .or_else(|| match region {
                "head_front" => self.file(a, i, "dir3_head.png"),
                "head_back" => self.file(a, i, "dir7_head.png"),
                _ => None,
            })
    }
    pub fn large(&self, a: &mut impl Assets, f: &mut Frames) -> Vec<Draw> {
        let mut d = vec![];
        let slots = self.outfit.slots;
        let suit = slots[0] > 0;
        let suit_head = suit && self.flag(0, |m| m.cover_head);
        let sex = if self.outfit.sex == 1 { "m" } else { "f" };
        macro_rules! layer {
            ($i:expr,$r:expr,$mask:expr) => {
                if let Some(p) = self.large_layer(a, f, $i, $r) {
                    d.push(Draw::Layer {
                        path: p,
                        mask: $mask,
                    })
                }
            };
        }
        macro_rules! base {
            ($file:expr) => {
                d.push(Draw::Layer {
                    path: a.asset("ActorBase", &$file),
                    mask: false,
                })
            };
        }
        if !suit_head {
            layer!(1, "head_back", false);
        }
        layer!(9, "body", false);
        let draft_suit = self.draft.is_some_and(|(p, _)| p == 0);
        if draft_suit || !suit && (slots[2] == 0 || self.flag(2, |m| m.display_template)) {
            base!(format!("model_{sex}body.png"));
        }
        if draft_suit || !suit && (slots[3] == 0 || self.flag(3, |m| m.display_template)) {
            base!(format!("model_{sex}leg.png"));
        }
        base!(format!("model_{sex}head.png"));
        let face = if is_custom(self.outfit.face) {
            a.custom_face(self.outfit.face, "large.png")
        } else {
            a.asset("FaceLooks", &format!("{:03}_{sex}.png", self.outfit.face))
        };
        d.push(Draw::Layer {
            path: if a.exists(&face) {
                face
            } else {
                a.asset("ActorBase", &format!("face_default_{sex}.png"))
            },
            mask: false,
        });
        if !suit {
            layer!(3, "body", false);
            layer!(2, "body", self.flag(2, |m| m.use_mask));
            layer!(4, "body", self.flag(4, |m| m.use_mask));
        }
        layer!(6, "head_front", false);
        layer!(7, "head_front", false);
        if suit {
            layer!(
                0,
                "body",
                self.flag(0, |m| m.use_mask) && self.dynamic(a, f, 0, None).is_none()
            );
        }
        if !suit_head {
            layer!(1, "head_front", false);
        }
        layer!(8, "head_front", false);
        if !suit_head && !self.flag(1, |m| m.cover_head) {
            layer!(5, "head_front", false);
        }
        if !suit {
            layer!(9, "wing_mask", false);
        }
        d
    }
    fn base_small(&self, a: &impl Assets, layer: &str) -> String {
        let dir = self.direction;
        if self.posed
            && let Some((_, p)) = self.draft
        {
            let p = join(&parent(p), &format!("actor_dir{dir}_{layer}.png"));
            if a.exists(&p) {
                return p;
            }
        }
        if layer == "head" && !is_custom(self.outfit.face) && [3, 5].contains(&dir) {
            let p = a.asset(
                "FaceLooksDirectional",
                &format!("{:03}_dir{dir}.png", self.outfit.face),
            );
            if a.exists(&p) {
                return p;
            }
        }
        a.asset("ActorDirections", &format!("dir{dir}_{layer}.png"))
    }
    fn small_layer(
        &self,
        a: &mut impl Assets,
        f: &mut Frames,
        i: usize,
        layer: &str,
    ) -> Option<String> {
        if ((i == 0 && layer == "body") || (i != 0 && layer == "head"))
            && let Some(p) = self.dynamic(a, f, i, Some(layer))
        {
            return Some(p);
        }
        self.file(a, i, &format!("dir{}_{layer}.png", self.direction))
    }
    pub fn small(&self, a: &mut impl Assets, f: &mut Frames) -> Vec<Draw> {
        self.small_with_roles(a, f)
            .into_iter()
            .filter_map(|d| d.draw)
            .collect()
    }
    pub fn small_with_roles(&self, a: &mut impl Assets, f: &mut Frames) -> Vec<SmallDraw> {
        let mut d = vec![];
        let suit = self.outfit.slots[0] > 0;
        let suit_head = suit && self.flag(0, |m| m.cover_head);
        let show_hat = !suit_head && !self.flag(1, |m| m.cover_head) && self.outfit.slots[5] > 0;
        let defer = show_hat && !self.flag(5, |m| m.use_mask);
        let hat = if show_hat {
            self.small_layer(a, f, 5, "head")
        } else {
            None
        };
        let has_dyn = suit
            && self.flag(0, |m| !m.motion_name.trim().is_empty())
            && a.original_dynamic_exists(&self.cost_code(0), "00.png");
        let mask = suit && self.flag(0, |m| m.use_mask) && !has_dyn
            || !suit && (self.flag(2, |m| m.use_mask) || self.flag(4, |m| m.use_mask))
            || show_hat && self.flag(5, |m| m.use_mask);
        macro_rules! push {
            ($p:expr) => {
                if let Some(path) = $p {
                    d.push(SmallDraw {
                        role: SmallRole::Ordinary,
                        draw: Some(Draw::Layer { path, mask: false }),
                    })
                }
            };
        }
        macro_rules! layer {
            ($i:expr,$l:expr) => {
                let role = match $l {
                    "leg" => SmallRole::CostumeLeg($i),
                    "arm" => SmallRole::CostumeArm($i),
                    _ => SmallRole::Ordinary,
                };
                let draw = self
                    .small_layer(a, f, $i, $l)
                    .map(|path| Draw::Layer { path, mask: false });
                if draw.is_some() || role != SmallRole::Ordinary {
                    d.push(SmallDraw { role, draw });
                }
            };
        }
        macro_rules! base {
            ($l:expr) => {
                let role = match $l {
                    "leg" => SmallRole::BaseLeg,
                    "arm" => SmallRole::BaseArm,
                    _ => SmallRole::Ordinary,
                };
                d.push(SmallDraw {
                    role,
                    draw: Some(Draw::Layer {
                        path: self.base_small(a, $l),
                        mask: false,
                    }),
                });
            };
        }
        macro_rules! head {
            () => {
                layer!(6, "head");
                if suit_head {
                    layer!(0, "head");
                } else {
                    layer!(1, "head");
                    layer!(8, "head");
                }
            };
        }
        macro_rules! body {
            () => {
                base!("body");
                base!("leg");
                if suit {
                    layer!(0, "leg");
                    layer!(0, "body");
                } else {
                    layer!(3, "leg");
                    layer!(2, "body");
                    layer!(4, "body");
                }
                base!("arm");
                if suit {
                    layer!(0, "arm");
                } else {
                    layer!(2, "arm");
                    layer!(4, "arm");
                }
            };
        }
        if [3, 5].contains(&self.direction) {
            layer!(9, "wing");
            base!("head");
            if is_custom(self.outfit.face) {
                push!(Some(a.custom_face(
                    self.outfit.face,
                    &format!("small{}.png", self.direction)
                )))
            }
            layer!(7, "head");
            head!();
            body!();
        } else {
            base!("head");
            body!();
            layer!(9, "wing");
            head!();
        }
        if !defer {
            push!(hat.clone());
        }
        if mask {
            d.push(SmallDraw {
                role: SmallRole::Ordinary,
                draw: Some(Draw::FinalWhiteMask),
            });
        }
        if defer {
            push!(hat);
        }
        d
    }
}
pub fn render(draws: &[Draw], a: &mut impl Assets, small: bool) -> RgbaImage {
    let (w, h) = if small { (40, 60) } else { (100, 150) };
    let mut canvas = Canvas::new(w, h);
    for d in draws {
        match d {
            Draw::FinalWhiteMask => {
                let mut img = canvas.finish();
                for p in img.pixels_mut() {
                    if is_cutout(*p) {
                        p.0 = [0; 4]
                    }
                }
                canvas = Canvas::from_image(&img);
            }
            Draw::Layer { path, mask } => {
                if let Some(img) = a.image(path) {
                    if img.dimensions() == (w, h) {
                        canvas.draw(&img, 0, 0, *mask)
                    } else if !small && img.dimensions() == (40, 60) {
                        canvas.draw_rect(
                            &img,
                            Rect {
                                left: 0.,
                                top: 0.,
                                right: w as f32,
                                bottom: h as f32,
                            },
                            *mask,
                        )
                    }
                }
            }
        }
    }
    canvas.finish()
}

#[derive(Default)]
pub struct WardrobeCache {
    values: std::collections::VecDeque<(String, RgbaImage)>,
}
impl WardrobeCache {
    pub fn clear(&mut self) {
        self.values.clear()
    }
    pub fn bake(&mut self, view: &Preview<'_>, a: &mut impl Assets, f: &mut Frames) -> RgbaImage {
        let key = format!(
            "{}:{}:{}",
            view.outfit.sex,
            view.outfit.face,
            view.outfit
                .share(true)
                .unwrap_or_else(|| format!("{:?}", view.outfit))
        );
        if let Some((_, image)) = self.values.iter().find(|(k, _)| *k == key) {
            return image.clone();
        }
        let v = Preview {
            outfit: view.outfit,
            equipped: view.equipped,
            official: view.official,
            diy: view.diy,
            motion: view.motion,
            draft: None,
            posed: false,
            baked: true,
            direction: 5,
            elapsed: 0,
        };
        let plan = v.large(a, f);
        let image = render(&plan, a, false);
        if self.values.len() >= 128 {
            self.values.pop_front();
        }
        self.values.push_back((key, image.clone()));
        image
    }
}
#[cfg(test)]
mod tests {
    use super::*;
    #[derive(Default)]
    struct Fake {
        paths: Vec<String>,
        queries: Vec<(FrameSource, String)>,
    }
    impl Assets for Fake {
        fn asset(&self, g: &str, f: &str) -> String {
            format!("{g}/{f}")
        }
        fn exists(&self, p: &str) -> bool {
            self.paths.iter().any(|x| x == p)
        }
        fn costume(&self, c: &str, f: &str) -> Option<String> {
            let p = format!("{c}/{f}");
            self.exists(&p).then_some(p)
        }
        fn packed_catalog(&self, _: &str) -> bool {
            true
        }
        fn dynamic_files(&mut self, s: &FrameSource, p: &str) -> Vec<String> {
            self.queries.push((s.clone(), p.to_string()));
            vec!["x/00.png".into(), "x/01.png".into()]
        }
        fn original_dynamic_exists(&self, _: &str, _: &str) -> bool {
            false
        }
        fn custom_face(&self, i: i32, f: &str) -> String {
            format!("{i}/{f}")
        }
        fn image(&mut self, _: &str) -> Option<RgbaImage> {
            None
        }
    }
    #[test]
    fn draft_is_exclusive_and_disables_dynamic_and_uses_pose() {
        let outfit = Outfit {
            slots: [1, 0, 0, 0, 0, 0, 0, 0, 0, 0],
            variants: [1; 10],
            sex: 1,
            face: 1,
        };
        let eq = std::array::from_fn(|_| None);
        let mut a = Fake {
            paths: vec![
                "draft/dir3_body.png".into(),
                "draft/actor_dir3_head.png".into(),
                "m_cset001/body.png".into(),
            ],
            ..Default::default()
        };
        let v = Preview {
            outfit: &outfit,
            equipped: &eq,
            official: &HashMap::new(),
            diy: &HashMap::new(),
            motion: &HashMap::new(),
            draft: Some((0, "draft/project.png")),
            posed: true,
            baked: false,
            direction: 3,
            elapsed: 0,
        };
        assert!(v.meta(0).unwrap().display_template);
        assert!(v.file(&a, 0, "body.png").is_none());
        assert!(v.dynamic(&mut a, &mut Frames::default(), 0, None).is_none());
        let d = v.small(&mut a, &mut Frames::default());
        assert!(d.contains(&Draw::Layer {
            path: "draft/actor_dir3_head.png".into(),
            mask: false
        }));
    }
    #[test]
    fn pack_only_baked_large_and_materialize_for_small_and_live() {
        let outfit = Outfit {
            slots: [1, 0, 0, 0, 0, 0, 0, 0, 0, 0],
            variants: [2; 10],
            sex: 1,
            face: 1,
        };
        let eq = std::array::from_fn(|i| {
            (i == 0).then(|| Equipped {
                id: 1,
                sex: 1,
                serial: 1,
                path: "packed://m_cset001/catalog.png".into(),
                virtual_asset: true,
                authored: false,
            })
        });
        let mut a = Fake::default();
        let mut v = Preview {
            outfit: &outfit,
            equipped: &eq,
            official: &HashMap::new(),
            diy: &HashMap::new(),
            motion: &HashMap::new(),
            draft: None,
            posed: false,
            baked: true,
            direction: 3,
            elapsed: 0,
        };
        let mut f = Frames::default();
        assert_eq!(v.cost_code(0), "m_cset001");
        v.dynamic(&mut a, &mut f, 0, None);
        v.dynamic(&mut a, &mut f, 0, None);
        v.dynamic(&mut a, &mut f, 0, Some("body"));
        v.baked = false;
        v.dynamic(&mut a, &mut f, 0, None);
        assert_eq!(
            a.queries,
            vec![
                (FrameSource::Packed("m_cset001".into()), "".into()),
                (
                    FrameSource::Materialize("m_cset001".into()),
                    "small_dir3_body_".into()
                ),
                (FrameSource::Materialize("m_cset001".into()), "".into())
            ]
        );
    }
    #[test]
    fn eye_fallback_and_numeric_names() {
        let paths = vec!["x/head_front_eye_12.png".into(), "x/other.png".into()];
        assert_eq!(
            parse_frames(&paths, "", true)
                .keys()
                .copied()
                .collect::<Vec<_>>(),
            vec![13]
        );
        let paths = vec![
            "x/00.png".into(),
            "x/002.png".into(),
            "x/1000.png".into(),
            "x/head_front_eye_12.png".into(),
        ];
        assert_eq!(
            parse_frames(&paths, "", true)
                .keys()
                .copied()
                .collect::<Vec<_>>(),
            vec![1, 3]
        );
    }
}
