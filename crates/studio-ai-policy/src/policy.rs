use serde::Serialize;
use serde_json::{Value, json};
use std::io;
fn invalid(s: &str) -> io::Error {
    io::Error::new(io::ErrorKind::InvalidData, s)
}
#[derive(Clone, Copy, Debug, Eq, PartialEq, Serialize)]
#[serde(rename_all = "camelCase")]
pub struct Target {
    pub document_id: i64,
    pub layer_id: i64,
    pub generation: i64,
}
#[derive(Debug, Clone, Eq, PartialEq)]
pub enum Request {
    State,
    Render { source: String, fresh: bool },
    Apply { render_id: String },
}
pub fn parse_request(raw: &[u8]) -> io::Result<Request> {
    if raw.len() > 262144 {
        return Err(invalid("Request exceeds 256 KiB"));
    }
    let data: Value = serde_json::from_slice(raw).map_err(io::Error::other)?;
    if data.get("version").and_then(Value::as_i64) != Some(1) {
        return Err(invalid("Unsupported protocol version"));
    }
    match data.get("operation").and_then(Value::as_str) {
        Some("state") => Ok(Request::State),
        Some("render") => {
            let source = data
                .get("source")
                .and_then(Value::as_str)
                .ok_or_else(|| invalid("Missing source"))?;
            if source.len() > 131072 {
                return Err(invalid("Source exceeds 128 KiB"));
            }
            let fresh = match data.get("fresh") {
                None => false,
                Some(v) => v.as_bool().ok_or_else(|| invalid("Invalid fresh flag"))?,
            };
            Ok(Request::Render {
                source: source.into(),
                fresh,
            })
        }
        Some("apply") => Ok(Request::Apply {
            render_id: data
                .get("renderId")
                .and_then(Value::as_str)
                .unwrap_or_default()
                .into(),
        }),
        _ => Err(invalid("Unknown operation; use state, render or apply")),
    }
}
#[derive(Default)]
pub struct Session {
    pub session_id: Option<String>,
    pub latest: Option<RenderToken>,
}
#[derive(Clone, Debug, Eq, PartialEq)]
pub struct RenderToken {
    pub render_id: String,
    pub session_id: String,
    pub bridge_id: u64,
    pub target: Option<Target>,
}
impl Session {
    pub fn start(&mut self, id: String) {
        if self.session_id.is_none() {
            self.session_id = Some(id)
        }
    }
    pub fn stop(&mut self) {
        self.session_id = None;
        self.latest = None
    }
    pub fn begin_render(
        &self,
        render_id: String,
        bridge_id: u64,
        previous_bridge: Option<u64>,
        target: Option<Target>,
        fresh: bool,
    ) -> io::Result<RenderToken> {
        Ok(RenderToken {
            render_id,
            session_id: self
                .session_id
                .clone()
                .ok_or_else(|| invalid("Session ended"))?,
            bridge_id,
            target: if fresh || previous_bridge != Some(bridge_id) {
                None
            } else {
                target
            },
        })
    }
    pub fn complete_render(
        &mut self,
        token: RenderToken,
        current_bridge: Option<u64>,
        cancelled: bool,
    ) -> io::Result<()> {
        if cancelled
            || self.session_id.as_deref() != Some(&token.session_id)
            || current_bridge != Some(token.bridge_id)
        {
            return Err(invalid("Session ended; result was not applied"));
        }
        self.latest = Some(token);
        Ok(())
    }
    pub fn apply(&self, id: &str, bridge: Option<u64>) -> io::Result<&RenderToken> {
        let r = self
            .latest
            .as_ref()
            .filter(|x| x.render_id == id)
            .ok_or_else(|| invalid("Render expired; render again before applying"))?;
        if bridge != Some(r.bridge_id) {
            return Err(invalid("Workbench session changed"));
        }
        Ok(r)
    }
    pub fn applied(&mut self) {
        self.latest = None
    }
}
pub fn connection(folder: &str, pid: u32) -> Value {
    json!({"version":1,"directory":folder,"pid":pid,"operations":["state","render","apply"],"scriptTimeoutSeconds":20})
}
pub fn state_response(
    state: Option<Value>,
    render_id: Option<&str>,
    context: Option<Value>,
    target: Option<Target>,
) -> Value {
    json!({"version":1,"ok":true,"state":state,"renderId":render_id,"scope":"ordinary-animation-document","garmentMapping":false,"templateContext":context,"target":target})
}
pub fn commit_args(target: Option<Target>, id: &str) -> String {
    let t = target.unwrap_or(Target {
        document_id: 0,
        generation: 0,
        layer_id: 0,
    });
    format!("{} {} {} {}", t.document_id, t.generation, t.layer_id, id)
}
pub fn parse_receipt(text: &str) -> io::Result<Target> {
    let mut s = text
        .lines()
        .map(|x| x.trim().parse::<i64>().map_err(io::Error::other));
    let mut next = || s.next().ok_or_else(|| invalid("Missing receipt field"))?;
    Ok(Target {
        document_id: next()?,
        layer_id: next()?,
        generation: next()?,
    })
}
pub fn template_context(
    project: &str,
    manifest: &str,
    text: &str,
    parts: &[&str],
) -> io::Result<Option<Value>> {
    let root: Value = serde_json::from_str(text).map_err(io::Error::other)?;
    let (Some(canvas), Some(part), Some(sex)) = (
        root.get("canvas").filter(|v| v.is_object()),
        root.get("part").and_then(Value::as_str),
        root.get("sex").and_then(Value::as_str),
    ) else {
        return Ok(None);
    };
    if !parts.contains(&part) || !matches!(sex, "m" | "f") {
        return Ok(None);
    }
    let mut export = vec![];
    for layer in root
        .get("layers")
        .and_then(Value::as_array)
        .ok_or_else(|| invalid("invalid layers"))?
    {
        if layer
            .get("export")
            .and_then(Value::as_bool)
            .ok_or_else(|| invalid("invalid export flag"))?
        {
            let n = layer.get("name").ok_or_else(|| invalid("missing name"))?;
            if !n.is_null() && !n.is_string() {
                return Err(invalid("invalid name"));
            }
            if let Some(name) = n.as_str().filter(|x| !x.trim().is_empty()) {
                export.push(name)
            }
        }
    }
    for field in ["layout", "motionExpansion"] {
        if root
            .get(field)
            .is_some_and(|x| !x.is_null() && !x.is_string())
        {
            return Err(invalid("invalid context field"));
        }
    }
    Ok(Some(
        json!({"available":true,"binding":"context-only","project":project,"manifest":manifest,"part":part,"sex":sex,"canvas":canvas,"layout":root.get("layout"),"exportLayers":export,"regions":root.get("regions"),"motionExpansion":root.get("motionExpansion"),"limitation":"Pyxel render/apply still creates ordinary animation frames; it does not yet map pixels to these garment regions or publish a dynamic costume."}),
    ))
}
#[cfg(test)]
mod tests {
    use super::*;
    #[test]
    fn guards() {
        let mut s = Session::default();
        s.start("session".into());
        let t = Target {
            document_id: 11,
            layer_id: 12,
            generation: 13,
        };
        let r = s
            .begin_render("render".into(), 1, Some(1), Some(t), false)
            .unwrap();
        assert_eq!(r.target, Some(t));
        assert!(s.complete_render(r.clone(), Some(2), false).is_err());
        s.complete_render(r, Some(1), false).unwrap();
        assert!(s.apply("expired", Some(1)).is_err());
        assert!(s.apply("render", Some(2)).is_err());
        assert_eq!(commit_args(Some(t), "r"), "11 13 12 r");
        assert_eq!(parse_receipt("11\n12\n13\n").unwrap(), t);
        s.applied();
        assert!(s.apply("render", Some(1)).is_err());
        s.stop();
        assert!(s.begin_render("x".into(), 1, Some(1), None, false).is_err());
    }
}
