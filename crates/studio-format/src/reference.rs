use crate::{
    ase::BlankDocument,
    template::{self, Chunk, ImportError},
};
use serde_json::Value;
pub fn extension(path: &str) -> Option<&str> {
    let file = path.rsplit(['/', '\\']).next()?;
    let (_, ext) = file.rsplit_once('.')?;
    if ext.is_empty() { None } else { Some(ext) }
}
pub fn supports(path: &str) -> bool {
    extension(path).is_some_and(|e| {
        [
            "zip", "png", "gif", "ase", "aseprite", "jpg", "jpeg", "bmp", "webp",
        ]
        .iter()
        .any(|x| x.eq_ignore_ascii_case(e))
    })
}
pub fn supports_reference(path: &str) -> bool {
    extension(path).is_some_and(|e| {
        ["png", "jpg", "jpeg", "bmp", "webp"]
            .iter()
            .any(|x| x.eq_ignore_ascii_case(e))
    })
}
pub fn template_kind(meta: &Value, valid_part: impl Fn(&str) -> bool) -> Option<(String, u8)> {
    let w = meta["canvas"]["width"].as_u64()?;
    let h = meta["canvas"]["height"].as_u64()?;
    if !matches!((w, h), (240, 250) | (320, 250) | (700, 840)) {
        return None;
    }
    let part = meta["part"].as_str()?;
    if !valid_part(part) {
        return None;
    }
    let sex = match meta["sex"].as_str()? {
        "m" => 1,
        "f" => 2,
        _ => return None,
    };
    Some((part.to_owned(), sex))
}
fn layer(name: &str, flags: u16) -> Chunk {
    let mut body = Vec::new();
    template::u16_push(&mut body, flags);
    body.extend([0; 10]);
    body.push(255);
    body.extend([0; 3]);
    template::u16_push(&mut body, name.len() as u16);
    body.extend(name.as_bytes());
    Chunk { kind: 0x2004, body }
}
// Equivalent ordinary ASE: two layers, a visible locked reference and an empty editable drawing layer.
// No garment metadata or invented atlas mapping is created. The caller supplies decoded RGBA.
pub fn encode(width: i32, height: i32, rgba: &[u8]) -> Result<Vec<u8>, ImportError> {
    let blank = BlankDocument::new(width, height, 0, 0).ok_or(ImportError::InvalidAtlas)?;
    let encoded = blank.encode()?;
    let mut doc = encoded[..144].to_vec();
    let cels = [
        layer("参考底模", 1),
        layer("绘制", 3),
        Chunk {
            kind: 0x2005,
            body: template::rgba_cel(0, width as u16, height as u16, rgba)?,
        },
    ];
    template::write_chunks(&mut doc, &cels)?;
    let len = u32::try_from(doc.len()).map_err(|_| ImportError::InvalidTemplate)?;
    doc[..4].copy_from_slice(&len.to_le_bytes());
    doc[128..132].copy_from_slice(&(len - 128).to_le_bytes());
    doc[134..136].copy_from_slice(&3u16.to_le_bytes());
    doc[140..144].copy_from_slice(&3u32.to_le_bytes());
    Ok(doc)
}
