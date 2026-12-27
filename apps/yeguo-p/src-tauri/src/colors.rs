use crate::{dto::CatalogFilterDto, worker::AppWorker};
use base64::Engine;
use std::collections::{HashMap, HashSet};
use yeguo_resource_pack::PackStore;

const FAMILIES: [&str; 12] = [
    "黑", "灰", "白", "棕", "红", "橙", "黄", "绿", "青", "蓝", "紫", "粉",
];

fn family(r: u8, g: u8, b: u8) -> usize {
    let (r, g, b) = (r as f32, g as f32, b as f32);
    let hi = r.max(g).max(b);
    let d = hi - r.min(g).min(b);
    if hi < 52. {
        return 0;
    }
    if d < 12. || d < hi * 0.13 {
        return if hi < 87. {
            0
        } else if hi > 211. {
            2
        } else {
            1
        };
    }
    let h = 60.
        * (if hi == r {
            ((g - b) / d).rem_euclid(6.)
        } else if hi == g {
            2. + (b - r) / d
        } else {
            4. + (r - g) / d
        });
    if h >= 310. || (h < 15. && hi > 195. && g > 103.) {
        return if h > 348. && g < 105. { 4 } else { 11 };
    }
    if h < 13. {
        4
    } else if h < 46. && hi < 178. {
        3
    } else if h < 40. {
        5
    } else if h < 71. {
        6
    } else if h < 165. {
        7
    } else if h < 195. {
        8
    } else if h < 255. {
        9
    } else {
        10
    }
}

fn dominant(rgba: &[u8]) -> Option<&'static str> {
    let mut weights = [0u64; 12];
    for p in rgba.as_chunks::<4>().0.iter().filter(|p| p[3] >= 96) {
        let k = family(p[0], p[1], p[2]);
        // Reduce outline and exposed skin influence on clothing swatches.
        let skin = p[0] > 215
            && p[1] > 142
            && p[0] > p[1]
            && p[1] > p[2]
            && p[0] - p[1] > 18
            && p[1] - p[2] > 12;
        weights[k] += u64::from(p[3])
            * if skin {
                1
            } else if k == 0 {
                2
            } else {
                4
            };
    }
    (0..12)
        .filter(|&k| weights[k] > 0)
        .max_by_key(|&k| weights[k])
        .map(|k| FAMILIES[k])
}

#[derive(serde::Serialize)]
pub struct CatalogPalette {
    available: Vec<i32>,
    colors: HashMap<i32, &'static str>,
    icons: HashMap<&'static str, String>,
}

fn icon(store: &PackStore, code: &str) -> Option<String> {
    let bytes = store.read_entry(code, "catalog.png").ok()??;
    let img = yeguo_raster::decode_image(&bytes).ok()?;
    let (mut l, mut t, mut r, mut b) = (img.width(), img.height(), 0, 0);
    for (x, y, _) in img.enumerate_pixels().filter(|(_, _, p)| p[3] > 0) {
        l = l.min(x);
        t = t.min(y);
        r = r.max(x + 1);
        b = b.max(y + 1);
    }
    if r <= l || b <= t {
        return None;
    }
    let crop = yeguo_raster::crop(&img, l, t, r - l, b - t).ok()?;
    let png = yeguo_raster::encode_png(&crop).ok()?;
    Some(format!(
        "data:image/png;base64,{}",
        base64::engine::general_purpose::STANDARD.encode(png)
    ))
}

#[tauri::command]
pub async fn catalog_colors(worker: tauri::State<'_, AppWorker>) -> Result<CatalogPalette, String> {
    let worker = worker.inner().clone();
    tauri::async_runtime::spawn_blocking(move || {
        let storage = worker.snapshot()?.storage;
        let store = PackStore::new(storage.resource_root, storage.active_data_root);
        let rows = worker.filter_catalog(CatalogFilterDto {
            favorites_only: false,
            part: None,
            search: None,
            sex: "all".into(),
            order: "idAsc".into(),
        })?;
        let stock: HashMap<_, _> = include_str!("stock_colors.txt")
            .lines()
            .filter_map(|line| line.split_once(' '))
            .collect();
        let packs: HashSet<_> = store
            .packed_codes()
            .map_err(|e| e.to_string())?
            .into_iter()
            .collect();
        let loose: HashSet<_> = std::fs::read_dir(store.costume_cache())
            .into_iter()
            .flatten()
            .flatten()
            .map(|entry| entry.file_name().to_string_lossy().into_owned())
            .collect();
        let icons = [
            ("all", "u_hats1734"),
            ("cset", "u_cset5049"),
            ("hair", "u_hair5521"),
            ("clot", "m_clot074"),
            ("pant", "f_pant059"),
            ("coat", "m_coat004"),
            ("hats", "u_hats1751"),
            ("bear", "m_bear012"),
            ("glas", "u_glas292"),
            ("mask", "u_mask1565"),
            ("wing", "u_wing012"),
        ]
        .into_iter()
        .filter_map(|(key, code)| Some((key, icon(&store, code)?)))
        .collect();
        let mut available = Vec::new();
        let colors = rows
            .into_iter()
            .filter(|g| !g.unavailable)
            .filter_map(|g| {
                let code = yeguo_diy_core::runtime_code(g.sex, &g.part, g.serial);
                if !loose.contains(&code) {
                    if !packs.contains(&code) {
                        return None;
                    }
                    if let Some(color) = code
                        .get(..6)
                        .and_then(|prefix| stock.get(prefix))
                        .and_then(|line| line.as_bytes().get(g.serial as usize))
                        .and_then(|k| k.checked_sub(b'A'))
                        .and_then(|k| FAMILIES.get(k as usize))
                    {
                        available.push(g.id);
                        return Some((g.id, *color));
                    }
                }
                let bytes = store.read_entry(&code, "catalog.png").ok()??;
                let img = yeguo_raster::decode_image(&bytes).ok()?;
                available.push(g.id);
                Some((g.id, dominant(img.as_raw())?))
            })
            .collect();
        Ok(CatalogPalette {
            available,
            colors,
            icons,
        })
    })
    .await
    .map_err(|e| e.to_string())?
}

#[cfg(test)]
mod tests {
    use super::*;
    #[test]
    fn ignores_clear_pixels_and_downweights_outlines() {
        assert_eq!(dominant(&[255, 0, 0, 0]), None);
        assert_eq!(dominant(&[0, 0, 0, 255, 50, 100, 225, 255]), Some("蓝"));
        for (i, p) in [
            [0, 0, 0],
            [120, 120, 120],
            [255, 255, 255],
            [120, 70, 30],
            [250, 10, 10],
            [255, 115, 0],
            [250, 220, 0],
            [35, 180, 50],
            [25, 210, 220],
            [60, 90, 215],
            [160, 65, 210],
            [250, 150, 190],
        ]
        .iter()
        .enumerate()
        {
            assert_eq!(family(p[0], p[1], p[2]), i);
        }
    }
}

// Regenerate the compact stock palette only when the official resource set changes.
#[test]
#[ignore]
fn export_stock_palette() {
    let root = std::env::var("YEGUO_RESOURCE_ROOT").unwrap();
    let store = PackStore::new(&root, &root);
    let codes = store.packed_codes().unwrap();
    let mut index = std::collections::BTreeMap::<String, Vec<u8>>::new();
    std::thread::scope(|scope| {
        let jobs: Vec<_> = codes
            .chunks(codes.len().div_ceil(8))
            .map(|chunk| {
                let store = &store;
                scope.spawn(move || {
                    chunk
                        .iter()
                        .filter_map(|code| {
                            let raw = store.read_entry(code, "catalog.png").ok()??;
                            let img = yeguo_raster::decode_image(&raw).ok()?;
                            let name = dominant(img.as_raw())?;
                            let k = FAMILIES.iter().position(|s| *s == name)?;
                            Some((code, k as u8))
                        })
                        .collect::<Vec<_>>()
                })
            })
            .collect();
        for job in jobs {
            for (code, k) in job.join().unwrap() {
                let Some((prefix, serial)) = code.split_at_checked(6) else {
                    continue;
                };
                let Ok(n) = serial.parse::<u16>() else {
                    continue;
                };
                let line = index.entry(prefix.to_owned()).or_default();
                line.resize(line.len().max(n as usize + 1), b'.');
                line[n as usize] = b'A' + k;
            }
        }
    });
    let lines = index
        .into_iter()
        .map(|(prefix, data)| format!("{} {}", prefix, String::from_utf8(data).unwrap()))
        .collect::<Vec<_>>();
    std::fs::write("src/stock_colors.txt", lines.join("\n")).unwrap();
}
