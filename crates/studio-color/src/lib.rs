pub type Rgba = [u8; 4];
#[derive(Debug, Clone, Copy, PartialEq)]
pub struct Hsv {
    pub h: f64,
    pub s: f64,
    pub v: f64,
    pub a: u8,
}
fn round(x: f64) -> u8 {
    x.round_ties_even().clamp(0., 255.) as u8
}
fn wrap(x: f64) -> f64 {
    ((x % 360.) + 360.) % 360.
}
fn hsv_base(p: Rgba) -> (f64, f64, f64, f64) {
    let [r, g, b] = [p[0], p[1], p[2]].map(|x| f64::from(x) / 255.);
    let max = r.max(g.max(b));
    let min = r.min(g.min(b));
    let d = max - min;
    (r, g, b, d)
}
pub fn palette_hsv(p: Rgba) -> Hsv {
    let (r, g, b, d) = hsv_base(p);
    let max = r.max(g.max(b));
    let mut h = if d <= 0. {
        0.
    } else if max == r {
        60. * (((g - b) / d) % 6.)
    } else if max == g {
        60. * ((b - r) / d + 2.)
    } else {
        60. * ((r - g) / d + 4.)
    };
    if h < 0. {
        h += 360.
    }
    Hsv {
        h,
        s: if max <= 0. { 0. } else { d / max * 100. },
        v: max * 100.,
        a: p[3],
    }
}
fn from_hsv(h: f64, s: f64, v: f64, a: u8, palette: bool) -> Rgba {
    let h = wrap(h);
    let c = v * s;
    let x = c * (1. - ((h / 60.) % 2. - 1.).abs());
    let m = v - c;
    let (r, g, b) = if h < 60. {
        (c, x, 0.)
    } else if h < 120. {
        (x, c, 0.)
    } else if h < 180. {
        (0., c, x)
    } else if h < 240. {
        (0., x, c)
    } else if h < 300. {
        (x, 0., c)
    } else {
        (c, 0., x)
    };
    let _ = palette;
    [
        round((r + m) * 255.),
        round((g + m) * 255.),
        round((b + m) * 255.),
        a,
    ]
}
pub fn palette_from(h: Hsv) -> Rgba {
    from_hsv(
        h.h,
        h.s.clamp(0., 100.) / 100.,
        h.v.clamp(0., 100.) / 100.,
        h.a,
        true,
    )
}
pub fn absolute(mut p: Rgba, channel: i32, value: i32, hsv: bool) -> Rgba {
    if !hsv {
        if let Ok(i) = usize::try_from(channel)
            && i < 4
        {
            p[i] = value.clamp(0, 255) as u8
        }
        return p;
    }
    let mut h = palette_hsv(p);
    match channel {
        0 => h.h = f64::from(value.clamp(0, 360)),
        1 => h.s = f64::from(value.clamp(0, 100)),
        2 => h.v = f64::from(value.clamp(0, 100)),
        3 => h.a = value.clamp(0, 255) as u8,
        _ => {}
    }
    palette_from(h)
}
pub fn relative(mut p: Rgba, d: [Option<i32>; 4], hsv: bool) -> Rgba {
    if !hsv {
        for i in 0..4 {
            if let Some(v) = d[i] {
                p[i] = i32::from(p[i]).wrapping_add(v).clamp(0, 255) as u8
            }
        }
        return p;
    }
    let mut h = palette_hsv(p);
    if let Some(v) = d[0] {
        h.h += f64::from(v);
        if h.h < 0. {
            h.h += 360.
        } else if h.h > 360. {
            h.h -= 360.
        }
    }
    if let Some(v) = d[1] {
        h.s = (h.s + f64::from(v)).clamp(0., 100.)
    }
    if let Some(v) = d[2] {
        h.v = (h.v + f64::from(v)).clamp(0., 100.)
    }
    if let Some(v) = d[3] {
        h.a = i32::from(h.a).wrapping_add(v).clamp(0, 255) as u8
    }
    palette_from(h)
}
pub fn channels(p: Rgba, hsv: bool) -> [i32; 4] {
    if !hsv {
        return p.map(i32::from);
    }
    let h = palette_hsv(p);
    [
        h.h.round_ties_even() as i32,
        h.s.round_ties_even() as i32,
        h.v.round_ties_even() as i32,
        i32::from(h.a),
    ]
}
pub fn hex_rgb(p: Rgba, text: &str) -> Option<Rgba> {
    let s = text.trim().trim_start_matches('#');
    if s.len() != 6 {
        return None;
    }
    let n = u32::from_str_radix(s, 16).ok()?;
    Some([(n >> 16) as u8, (n >> 8) as u8, n as u8, p[3]])
}
pub fn payload(document: i64, frame: i32, selection: &[usize], working: &[Rgba]) -> Option<String> {
    let mut out = format!("{document} {frame} {}", selection.len());
    for &i in selection {
        let [r, g, b, a] = *working.get(i)?;
        out.push_str(&format!(" {i} {r:02X}{g:02X}{b:02X}{a:02X}"))
    }
    Some(out)
}
pub type Point = [f64; 2];
pub fn normalize_curve(points: &[Point]) -> Vec<Point> {
    let mut p: Vec<_> = points
        .iter()
        .map(|v| v.map(|x| x.clamp(0., 255.)))
        .collect();
    p.sort_by(|a, b| a[0].total_cmp(&b[0]));
    if p.len() < 2 {
        p = vec![[0., 0.], [255., 255.]]
    }
    if p[0][0] > 0. {
        p.insert(0, [0., p[0][1]])
    }
    let last = *p.last().unwrap();
    if last[0] < 255. {
        p.push([255., last[1]])
    }
    p[0][0] = 0.;
    p.last_mut().unwrap()[0] = 255.;
    p
}
pub fn move_curve(p: &mut [Point], i: usize, data: Point) -> bool {
    if i >= p.len() {
        return false;
    }
    let x = if i == 0 {
        0.
    } else if i == p.len() - 1 {
        255.
    } else {
        let min = p[i - 1][0] + 1.;
        let max = p[i + 1][0] - 1.;
        if min > max {
            return false;
        }
        data[0].clamp(min, max)
    };
    p[i] = [x, data[1].clamp(0., 255.)];
    true
}
pub fn curve_string(p: &[Point]) -> String {
    p.iter()
        .map(|v| format!("{},{}", round(v[0]), round(v[1])))
        .collect::<Vec<_>>()
        .join(";")
}
const RYB: [f64; 8] = [0., 60., 122., 165., 218., 275., 330., 360.];
const RGB: [f64; 8] = [0., 35., 60., 120., 180., 240., 300., 360.];
pub fn map_hue(h: f64, ryb_to_rgb: bool, ryb: bool) -> f64 {
    let h = wrap(h);
    if !ryb {
        return h;
    }
    let (src, dst) = if ryb_to_rgb {
        (&RYB, &RGB)
    } else {
        (&RGB, &RYB)
    };
    for i in 0..7 {
        if h <= src[i + 1] {
            let f = (h - src[i]) / (src[i + 1] - src[i]);
            return dst[i] + (dst[i + 1] - dst[i]) * f;
        }
    }
    0.
}
pub fn spectrum_color(h: f64, s: f64, v: f64) -> Rgba {
    from_hsv(h, s, v, 255, false)
}
pub fn spectrum_apply(previous_hue: f64, p: Rgba) -> Hsv {
    let (r, g, b, d) = hsv_base(p);
    let max = r.max(g.max(b));
    let h = if d <= 0. {
        previous_hue
    } else if max == r {
        60. * (((g - b) / d + 6.) % 6.)
    } else if max == g {
        60. * ((b - r) / d + 2.)
    } else {
        60. * ((r - g) / d + 4.)
    };
    Hsv {
        h,
        s: if max <= 0. { 0. } else { d / max },
        v: max,
        a: 255,
    }
}
pub fn tone(h: f64, amount: f64, mode: usize) -> Rgba {
    let pure = spectrum_color(h, 1., 1.);
    let t = match mode {
        0 => 255.,
        1 => 0.,
        _ => 128.,
    };
    let x = |c| round(f64::from(c) + (t - f64::from(c)) * amount);
    [x(pure[0]), x(pure[1]), x(pure[2]), 255]
}
const HARMONY: &[&[(f64, f64)]] = &[
    &[(0., 1.)],
    &[(0., 1.), (180., 1.)],
    &[(0., 1.), (0., 0.5)],
    &[(0., 1.), (30., 1.), (330., 1.)],
    &[(0., 1.), (150., 1.), (210., 1.)],
    &[(0., 1.), (120., 1.), (240., 1.)],
    &[(0., 1.), (120., 1.), (180., 1.), (300., 1.)],
    &[(0., 1.), (90., 1.), (180., 1.), (270., 1.)],
];
pub fn harmony(h: f64, s: f64, v: f64, ryb: bool, mode: usize, index: i32) -> Option<Rgba> {
    let d = HARMONY.get(mode)?;
    let (offset, sat) = d[index.clamp(0, d.len() as i32 - 1) as usize];
    let hue = (map_hue(h, false, ryb) + offset) % 360.;
    Some(spectrum_color(
        map_hue(hue, true, ryb),
        (s * sat).clamp(0., 1.),
        v,
    ))
}
pub fn spectrum_pick(x: f64, y: f64) -> Hsv {
    let x = x.clamp(0., 1.);
    let y = y.clamp(0., 1.);
    let (s, v) = if y <= 0.5 {
        (y * 2., 1.)
    } else {
        (1., 1. - (y - 0.5) * 2.)
    };
    Hsv {
        h: x * 360.,
        s,
        v,
        a: 255,
    }
}
pub fn wheel_pick(angle: f64, saturation: f64, ryb: bool, discrete: bool) -> Hsv {
    let mut h = wrap(angle + 30.);
    if discrete {
        h = ((h + 15.) / 30.).floor() * 30. % 360.
    }
    let mut s = saturation.clamp(0., 1.);
    if discrete {
        s = (s * 6.).floor() / 6.
    }
    Hsv {
        h: map_hue(h, true, ryb),
        s,
        v: 1.,
        a: 255,
    }
}
#[cfg(test)]
mod tests {
    use super::*;
    #[test]
    fn selection_and_hex() {
        assert_eq!(hex_rgb([1, 2, 3, 4], " #FF00AA "), Some([255, 0, 170, 4]));
        assert_eq!(hex_rgb([1, 2, 3, 4], "#xxx"), None);
        assert_eq!(
            spectrum_pick(0.5, 0.25),
            Hsv {
                h: 180.,
                s: 0.5,
                v: 1.,
                a: 255
            }
        );
        assert_eq!(
            spectrum_pick(1., 0.75),
            Hsv {
                h: 360.,
                s: 1.,
                v: 0.5,
                a: 255
            }
        );
        assert_eq!(
            wheel_pick(0., 0.49, false, true),
            Hsv {
                h: 30.,
                s: 2. / 6.,
                v: 1.,
                a: 255
            }
        );
        assert_eq!(spectrum_apply(123., [80, 80, 80, 255]).h, 123.);
        let mut p = normalize_curve(&[[30., 10.], [60., 255.]]);
        assert!(move_curve(&mut p, 1, [70., 100.]));
        assert_eq!(p[1], [59., 100.]);
        assert!(payload(1, 0, &[4], &[[1, 2, 3, 4]]).is_none());
    }
}
