use serde_json::Value;
use std::collections::HashSet;
#[derive(Clone, Debug, PartialEq, Eq)]
pub struct SessionState {
    pub projects: Vec<String>,
    pub active_project: Option<String>,
}
pub fn document_order(state: &Value) -> Option<Vec<i32>> {
    let ids = state
        .get("documents")?
        .as_array()?
        .iter()
        .map(|d| i32::try_from(d.get("id")?.as_i64()?).ok())
        .collect::<Option<Vec<_>>>()?
        .into_iter()
        .filter(|&id| id > 0)
        .collect::<Vec<_>>();
    let Some(views) = state.get("views").and_then(Value::as_array) else {
        return Some(ids);
    };
    let set: HashSet<i32> = ids.iter().copied().collect();
    let view_ids = views
        .iter()
        .map(|v| i32::try_from(v.get("documentId")?.as_i64()?).ok())
        .collect::<Option<Vec<_>>>()?;
    let mut seen = HashSet::new();
    Some(
        view_ids
            .into_iter()
            .filter(|id| set.contains(id))
            .chain(ids)
            .filter(|id| seen.insert(*id))
            .collect(),
    )
}
impl SessionState {
    // The adapter owns path resolution, extension/file validation, and case comparison.
    pub fn resolve(
        &self,
        mut existing: impl FnMut(&str) -> Option<String>,
        same: impl Fn(&str, &str) -> bool,
    ) -> Self {
        let mut projects: Vec<String> = vec![];
        for value in &self.projects {
            if value.trim().is_empty() {
                continue;
            }
            if let Some(path) = existing(value)
                && !projects.iter().any(|p| same(p, &path))
            {
                projects.push(path)
            }
        }
        let active_project = self
            .active_project
            .as_ref()
            .filter(|s| !s.trim().is_empty())
            .and_then(|s| existing(s))
            .filter(|a| projects.iter().any(|p| same(p, a)))
            .or_else(|| projects.last().cloned());
        Self {
            projects,
            active_project,
        }
    }
}
