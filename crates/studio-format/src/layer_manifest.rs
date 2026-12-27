use serde_json::Value;
use std::collections::{HashMap, HashSet};
#[derive(Clone, Debug, Eq, PartialEq)]
pub struct Binding {
    pub index: usize,
    pub name: String,
}
#[derive(Clone, Copy, Debug, Eq, PartialEq)]
pub enum ManifestError {
    Malformed,
    DeletedLayer,
    IncompleteBinding,
    DuplicateName,
}
// Returns whether an actual mutation occurred. Input is validated before mutation.
pub fn update(root: &mut Value, bindings: &[Binding]) -> Result<bool, ManifestError> {
    let layers = root
        .get("layers")
        .and_then(Value::as_array)
        .ok_or(ManifestError::Malformed)?;
    let mut exported = vec![];
    for (index, layer) in layers.iter().enumerate() {
        if layer
            .get("export")
            .and_then(Value::as_bool)
            .ok_or(ManifestError::Malformed)?
        {
            let old = layer
                .get("name")
                .and_then(Value::as_str)
                .ok_or(ManifestError::Malformed)?;
            exported.push((index, old.to_string()));
        }
    }
    if bindings.len() != exported.len() {
        return Err(ManifestError::DeletedLayer);
    }
    let indices: HashSet<_> = bindings.iter().map(|b| b.index).collect();
    if indices.len() != exported.len() || indices.iter().any(|&i| i >= exported.len()) {
        return Err(ManifestError::IncompleteBinding);
    }
    let names: HashSet<_> = bindings.iter().map(|b| b.name.as_str()).collect();
    if names.len() != bindings.len() || names.iter().any(|s| s.trim().is_empty()) {
        return Err(ManifestError::DuplicateName);
    }
    let renamed: HashMap<_, _> = bindings
        .iter()
        .map(|b| (exported[b.index].1.clone(), b.name.clone()))
        .collect();
    if renamed.iter().all(|(a, b)| a == b) {
        return Ok(false);
    }
    let mut region_changes = vec![];
    if let Some(regions) = root.get("regions").and_then(Value::as_array) {
        for (i, region) in regions.iter().enumerate() {
            let old = region
                .get("name")
                .and_then(Value::as_str)
                .ok_or(ManifestError::Malformed)?;
            if let Some(new) = renamed.get(old) {
                region_changes.push((i, new.clone()))
            }
        }
    }
    let layers = root.get_mut("layers").unwrap().as_array_mut().unwrap();
    for b in bindings {
        layers[exported[b.index].0]["name"] = Value::String(b.name.clone());
    }
    if let Some(regions) = root.get_mut("regions").and_then(Value::as_array_mut) {
        for (i, name) in region_changes {
            regions[i]["name"] = Value::String(name);
        }
    }
    Ok(true)
}
