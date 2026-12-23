use serde_json::Value;
#[derive(Clone, Copy, Debug, Eq, PartialEq)]
pub struct Rect {
    pub x: u32,
    pub y: u32,
    pub width: u32,
    pub height: u32,
}
#[derive(Clone, Debug, Eq, PartialEq)]
pub struct Mask {
    pub relative_path: String,
    pub arm: bool,
}
#[derive(Clone, Debug, Eq, PartialEq)]
pub enum Command {
    Clear(Rect),
    Draw {
        layer: usize,
        source: Rect,
        destination: Rect,
        mask: Option<Mask>,
    },
    Expand {
        part: String,
    },
    CopyPose {
        source: Rect,
        destination: Rect,
    },
}
#[derive(Clone, Debug, Eq, PartialEq)]
pub struct ExportPlan {
    pub source_width: u32,
    pub source_height: u32,
    pub output_width: u32,
    pub output_height: u32,
    pub layer_names: Vec<String>,
    pub base_atlas_png: Option<String>,
    pub commands: Vec<Command>,
}
#[derive(Clone, Copy, Debug, Eq, PartialEq)]
pub enum Error {
    InvalidFrame,
    MalformedManifest,
    UnsupportedReference,
    InvalidCanvas,
    NoPaintLayers,
    InvalidRegion,
}
fn number(v: &Value) -> Result<u32, Error> {
    v.as_u64()
        .and_then(|n| u32::try_from(n).ok())
        .ok_or(Error::InvalidRegion)
}
fn array(v: &Value) -> Result<&Vec<Value>, Error> {
    v.as_array().ok_or(Error::MalformedManifest)
}
fn text(v: &Value) -> Result<&str, Error> {
    v.as_str().ok_or(Error::MalformedManifest)
}
fn region_rect(r: &Value) -> Result<(Rect, Rect), Error> {
    let src = array(&r["source"])?;
    let dst = array(&r["target"])?;
    if src.len() < 4 || dst.len() < 2 {
        return Err(Error::InvalidRegion);
    }
    let rect = Rect {
        x: number(&src[0])?,
        y: number(&src[1])?,
        width: number(&src[2])?,
        height: number(&src[3])?,
    };
    Ok((
        rect,
        Rect {
            x: number(&dst[0])?,
            y: number(&dst[1])?,
            ..rect
        },
    ))
}
impl Rect {
    pub fn inside(self, w: u32, h: u32) -> bool {
        self.x.checked_add(self.width).is_some_and(|x| x <= w)
            && self.y.checked_add(self.height).is_some_and(|y| y <= h)
    }
}
pub fn requires_action_reference(part: &str) -> bool {
    matches!(part, "cset" | "clot" | "coat" | "pant")
}
pub fn plan(meta: &Value, frame_index: i32, preview_pose: bool) -> Result<ExportPlan, Error> {
    if frame_index < 0 {
        return Err(Error::InvalidFrame);
    }
    let canonical = array(&meta["regions"])?;
    let pose = meta["poseFrames"].as_array().and_then(|p| {
        p.iter()
            .find(|p| p["frame"].as_i64() == Some(i64::from(frame_index)))
    });
    let regions = if let Some(p) = pose {
        array(&p["regions"])?
    } else {
        canonical
    };
    let source_width = number(&meta["canvas"]["width"])?;
    let source_height = number(&meta["canvas"]["height"])?;
    let layout = meta["layout"].as_str().unwrap_or_default();
    let compact = matches!(
        layout,
        "compact-hair" | "compact-parts" | "compact-reference"
    );
    if layout == "compact-reference" {
        return Err(Error::UnsupportedReference);
    }
    if compact && (!matches!(source_width, 240 | 320) || source_height != 250)
        || !compact && (source_width != 700 || source_height != 840)
    {
        return Err(Error::InvalidCanvas);
    }
    let (output_width, output_height) = (700, 840);
    let mut layer_names = vec![];
    for l in array(&meta["layers"])? {
        if l["export"].as_bool().ok_or(Error::MalformedManifest)? {
            layer_names.push(text(&l["name"])?.to_owned())
        }
    }
    if layer_names.is_empty() {
        return Err(Error::NoPaintLayers);
    }
    let base = meta["baseAtlasFramesPng"]
        .as_array()
        .filter(|v| !v.is_empty())
        .map(|a| {
            &a[if pose.is_some() {
                0
            } else {
                (frame_index as usize).min(a.len() - 1)
            }]
        })
        .unwrap_or(&meta["baseAtlasPng"]);
    let base_atlas_png = base.as_str().map(str::to_owned);
    let mut commands = vec![];
    if base_atlas_png.is_some() {
        for r in regions {
            let (_, d) = region_rect(r)?;
            if !d.inside(output_width, output_height) {
                return Err(Error::InvalidRegion);
            }
            commands.push(Command::Clear(d));
        }
    }
    for (layer, name) in layer_names.iter().enumerate() {
        if compact {
            for r in regions.iter().filter(|r| r["name"].as_str() == Some(name)) {
                let (s, d) = region_rect(r)?;
                if !s.inside(source_width, source_height) || !d.inside(output_width, output_height)
                {
                    return Err(Error::InvalidRegion);
                }
                let mask = match r["split"].as_str() {
                    Some("arm") | Some("body") => Some(Mask {
                        relative_path: text(&r["mask"])?.to_owned(),
                        arm: r["split"] == "arm",
                    }),
                    _ => None,
                };
                commands.push(Command::Draw {
                    layer,
                    source: s,
                    destination: d,
                    mask,
                });
            }
        } else {
            let rect = Rect {
                x: 0,
                y: 0,
                width: source_width,
                height: source_height,
            };
            commands.push(Command::Draw {
                layer,
                source: rect,
                destination: rect,
                mask: None,
            });
        }
    }
    if compact
        && meta["motionExpansion"] == "auto-reference-poses-v1"
        && requires_action_reference(meta["part"].as_str().unwrap_or_default())
    {
        commands.push(Command::Expand {
            part: meta["part"].as_str().unwrap_or_default().to_owned(),
        });
    }
    if preview_pose && pose.is_some() {
        for r in regions {
            let n = text(&r["name"])?;
            let normal = canonical
                .iter()
                .find(|x| x["name"].as_str() == Some(n))
                .ok_or(Error::InvalidRegion)?;
            if normal["target"] == r["target"] {
                continue;
            }
            let (_, s) = region_rect(r)?;
            let (_, d) = region_rect(normal)?;
            let s = Rect {
                width: 40,
                height: 60,
                ..s
            };
            let d = Rect {
                width: 40,
                height: 60,
                ..d
            };
            if !s.inside(output_width, output_height) || !d.inside(output_width, output_height) {
                return Err(Error::InvalidRegion);
            }
            commands.push(Command::CopyPose {
                source: s,
                destination: d,
            });
        }
    }
    Ok(ExportPlan {
        source_width,
        source_height,
        output_width,
        output_height,
        layer_names,
        base_atlas_png,
        commands,
    })
}
