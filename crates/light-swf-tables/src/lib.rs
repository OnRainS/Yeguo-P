use serde_json::Value;
use std::collections::{BTreeMap, HashSet};
pub mod xml;
fn value<'a>(v: &'a Value, key: &str) -> Option<&'a Value> {
    v.as_object()?
        .iter()
        .find_map(|(k, v)| k.eq_ignore_ascii_case(key).then_some(v))
}
fn cs_string(v: &Value) -> String {
    match v {
        Value::Null => String::new(),
        Value::String(s) => s.clone(),
        Value::Bool(v) => {
            if *v {
                "True".into()
            } else {
                "False".into()
            }
        }
        Value::Number(n) => n
            .as_i64()
            .map_or_else(|| n.as_f64().unwrap_or(0.0).to_string(), |n| n.to_string()),
        Value::Array(_) => "System.Collections.Generic.List`1[System.Object]".into(),
        Value::Object(_) => {
            "System.Collections.Generic.Dictionary`2[System.String,System.Object]".into()
        }
    }
}
fn int_value(v: &Value) -> i32 {
    match v {
        Value::Bool(x) => i32::from(*x),
        Value::Number(n) => {
            if let Some(n) = n.as_i64() {
                i32::try_from(n).unwrap_or(0)
            } else {
                let f = n.as_f64().unwrap_or(0.0).round_ties_even();
                if f >= i32::MIN as f64 && f <= i32::MAX as f64 {
                    f as i32
                } else {
                    0
                }
            }
        }
        Value::String(s) => s.trim().parse().unwrap_or(0),
        _ => 0,
    }
}
fn objint(v: &Value, key: &str) -> i32 {
    value(v, key).map_or(0, int_value)
}
fn objstr(v: &Value, key: &str) -> String {
    value(v, key).map_or(String::new(), cs_string)
}
fn first_objint(v: &Value, keys: &[&str]) -> i32 {
    keys.iter()
        .map(|k| objint(v, k))
        .find(|v| *v > 0)
        .unwrap_or(0)
}
fn first_objstr(v: &Value, keys: &[&str]) -> String {
    keys.iter()
        .map(|k| objstr(v, k))
        .find(|v| !v.trim().is_empty())
        .unwrap_or_default()
}
#[derive(Clone, Debug, PartialEq, Eq)]
pub struct Table {
    pub headers: Vec<String>,
    pub rows: Vec<Vec<String>>,
}
fn table(headers: &[&str], rows: Vec<Vec<String>>) -> Table {
    Table {
        headers: headers.iter().map(|s| (*s).into()).collect(),
        rows,
    }
}
fn csv_escape(s: &str) -> String {
    if s.contains([',', '"', '\r', '\n']) {
        format!("\"{}\"", s.replace('"', "\"\""))
    } else {
        s.into()
    }
}
impl Table {
    pub fn csv(&self) -> String {
        let mut out = String::new();
        for row in std::iter::once(&self.headers).chain(self.rows.iter()) {
            out.push_str(
                &row.iter()
                    .map(|x| csv_escape(x))
                    .collect::<Vec<_>>()
                    .join(","),
            );
            out.push_str("\r\n")
        }
        out
    }
}
fn split_csv(line: &str) -> Vec<String> {
    let mut out = vec![];
    let mut field = String::new();
    let mut quote = false;
    let mut chars = line.chars().peekable();
    while let Some(c) = chars.next() {
        match c {
            '"' => {
                if quote && chars.peek() == Some(&'"') {
                    field.push('"');
                    chars.next();
                } else {
                    quote = !quote
                }
            }
            ',' if !quote => out.push(std::mem::take(&mut field)),
            _ => field.push(c),
        }
    }
    out.push(field);
    out
}
type Fields = BTreeMap<String, String>;
fn field(v: &Fields, keys: &[&str]) -> String {
    keys.iter()
        .find_map(|k| v.get(&k.to_ascii_lowercase()).map(|v| v.trim().to_owned()))
        .unwrap_or_default()
}
fn num(v: &Fields, keys: &[&str]) -> i32 {
    field(v, keys).parse().unwrap_or(0)
}
fn first_num(v: &Fields, keys: &[&str]) -> i32 {
    keys.iter()
        .map(|k| num(v, &[*k]))
        .find(|x| *x > 0)
        .unwrap_or(0)
}
fn csv_rows(text: &str, required: &[&str], any: &[&str]) -> Vec<Fields> {
    if !text.contains(',') || !text.contains('\n') {
        return vec![];
    }
    let mut lines = text.lines();
    let Some(head) = lines.next() else {
        return vec![];
    };
    let keys = split_csv(head)
        .into_iter()
        .map(|x| x.trim().to_ascii_lowercase())
        .collect::<Vec<_>>();
    if required
        .iter()
        .any(|k| !keys.iter().any(|x| x.eq_ignore_ascii_case(k)))
        || !any.is_empty()
            && !any
                .iter()
                .any(|k| keys.iter().any(|x| x.eq_ignore_ascii_case(k)))
    {
        return vec![];
    }
    lines
        .filter(|l| !l.trim().is_empty())
        .map(|l| keys.iter().cloned().zip(split_csv(l)).collect())
        .collect()
}
fn documents(texts: &[String]) -> Vec<String> {
    let mut out = vec![];
    for t in texts {
        let t = t.trim();
        if t.is_empty() {
            continue;
        }
        out.push(t.into());
        let d = t
            .replace("\\r\\n", "\n")
            .replace("\\n", "\n")
            .replace("\\t", "\t")
            .replace("\\\"", "\"")
            .replace("&quot;", "\"")
            .replace("&lt;", "<")
            .replace("&gt;", ">")
            .replace("&amp;", "&");
        if d != t {
            out.push(d)
        }
    }
    out
}
pub fn props(objects: &[Value], texts: &[String]) -> Table {
    let mut rows = BTreeMap::new();
    for o in objects {
        let id = objint(o, "type");
        let name = objstr(o, "name");
        if id > 0 && !name.trim().is_empty() && !name.eq_ignore_ascii_case("name") {
            rows.insert(
                id,
                vec![
                    id.to_string(),
                    name,
                    objint(o, "bagClassID").to_string(),
                    objint(o, "coin").to_string(),
                    objstr(o, "description"),
                ],
            );
        }
    }
    for t in documents(texts) {
        for v in xml::fields(&t)
            .into_iter()
            .chain(csv_rows(&t, &["type", "name"], &[]))
        {
            let id = num(&v, &["type", "id", "propId", "propID"]);
            let name = field(&v, &["name", "propName"]);
            if id > 0 && !name.is_empty() {
                rows.insert(
                    id,
                    vec![
                        id.to_string(),
                        name,
                        num(&v, &["bagClassID", "bagClassId", "bagClass"]).to_string(),
                        num(&v, &["coin", "price"]).to_string(),
                        field(&v, &["description", "desc"]),
                    ],
                );
            }
        }
    }
    table(
        &["type", "name", "bagClassID", "coin", "description"],
        rows.into_values().collect(),
    )
}
fn item_record(
    id: i32,
    sub: String,
    fun: String,
    code: String,
    class: String,
    vehicle: i32,
) -> Option<Vec<String>> {
    (id > 0
        && (![&sub, &fun, &code, &class]
            .iter()
            .all(|x| x.trim().is_empty())
            || vehicle > 0))
        .then(|| {
            vec![
                id.to_string(),
                sub,
                fun,
                code,
                class,
                if vehicle > 0 {
                    vehicle.to_string()
                } else {
                    String::new()
                },
            ]
        })
}
pub fn items(objects: &[Value], texts: &[String]) -> Table {
    let mut rows = BTreeMap::new();
    for o in objects {
        let id = objint(o, "type");
        if let Some(v) = item_record(
            id,
            objstr(o, "subType"),
            objstr(o, "functionType"),
            objstr(o, "code"),
            objstr(o, "className"),
            objint(o, "vehicleType"),
        ) {
            rows.insert(id, v);
        }
    }
    for t in documents(texts) {
        for v in xml::fields(&t)
            .into_iter()
            .chain(csv_rows(&t, &["type"], &[]))
        {
            let id = num(&v, &["type", "id", "itemId", "itemID"]);
            if let Some(r) = item_record(
                id,
                field(&v, &["subType", "subtype"]),
                field(&v, &["functionType", "functiontype"]),
                field(&v, &["code"]),
                field(&v, &["className", "classname", "class"]),
                num(&v, &["vehicleType", "vehicletype"]),
            ) {
                rows.insert(id, r);
            }
        }
    }
    table(
        &[
            "type",
            "subType",
            "functionType",
            "code",
            "className",
            "vehicleType",
        ],
        rows.into_values().collect(),
    )
}
pub fn categories(objects: &[Value], texts: &[String]) -> Table {
    let mut rows = BTreeMap::new();
    for o in objects {
        let id = objint(o, "type");
        let n = objstr(o, "name");
        if id > 0 && !n.trim().is_empty() && n.encode_utf16().count() < 100 {
            rows.insert(id, n);
        }
    }
    for t in documents(texts) {
        for v in xml::fields(&t) {
            let id = num(&v, &["id", "type", "bagClassID", "bagClassId"]);
            let n = field(&v, &["name", "title", "label"]);
            if id > 0 && !n.is_empty() && n.encode_utf16().count() < 100 {
                rows.insert(id, n);
            }
        }
        for v in csv_rows(&t, &["name"], &[]) {
            let id = num(&v, &["id", "type", "bagClassID", "bagClassId"]);
            let n = field(&v, &["name", "title", "label"]);
            if id > 0 && !n.is_empty() {
                rows.insert(id, n);
            }
        }
    }
    table(
        &["type", "name"],
        rows.into_iter()
            .map(|(k, n)| vec![k.to_string(), n])
            .collect(),
    )
}

const FISH_IDS: &[&str] = &[
    "type", "fishType", "fishId", "fishID", "itemId", "itemID", "id",
];
const FISH_NAMES: &[&str] = &["name", "fishName", "title", "label"];
fn fish_id(id: i32) -> bool {
    (70000..=79999).contains(&id)
}
pub fn fish(objects: &[Value], texts: &[String]) -> Table {
    let mut rows = BTreeMap::new();
    for o in objects {
        let id = first_objint(o, FISH_IDS);
        if fish_id(id) {
            rows.insert(id, first_objstr(o, FISH_NAMES).trim().to_owned());
        }
    }
    for t in documents(texts) {
        for v in xml::fields(&t) {
            let id = num(&v, FISH_IDS);
            if fish_id(id) {
                rows.insert(id, field(&v, FISH_NAMES));
            }
        }
        for v in csv_rows(&t, &[], FISH_IDS) {
            let id = first_num(&v, FISH_IDS);
            if fish_id(id) {
                rows.insert(id, field(&v, FISH_NAMES));
            }
        }
        if t.to_ascii_lowercase().contains("fish") || t.contains(['鱼', '钓']) {
            let mut current = String::new();
            for c in t.chars().chain(Some(' ')) {
                if c.is_ascii_digit() {
                    current.push(c)
                } else {
                    if current.len() == 5
                        && current.starts_with('7')
                        && let Ok(id) = current.parse()
                    {
                        rows.entry(id).or_default();
                    }
                    current.clear();
                }
            }
        }
    }
    table(
        &["type", "name", "catalogKind", "source"],
        rows.into_iter()
            .map(|(id, n)| vec![id.to_string(), n, "fish".into(), "fishConfig9".into()])
            .collect(),
    )
}
fn keyed_value<'a>(s: &'a str, key: &str) -> Option<&'a str> {
    let lower = s.to_ascii_lowercase();
    let key = key.to_ascii_lowercase();
    for (i, _) in lower.match_indices(&key) {
        let mut v = &s[i + key.len()..];
        if v.starts_with(['"', '\'']) {
            let q = v.as_bytes()[0];
            if i == 0 || s.as_bytes()[i - 1] != q {
                continue;
            }
            v = &v[1..];
        }
        if let Some(rest) = v.trim_start().strip_prefix(['=', ':']) {
            return Some(rest.trim_start());
        }
    }
    None
}
fn keyed_int(s: &str, k: &str) -> i32 {
    let Some(mut t) = keyed_value(s, k) else {
        return 0;
    };
    if t.starts_with(['"', '\'']) {
        t = &t[1..]
    }
    let n = t
        .char_indices()
        .take_while(|(i, c)| c.is_ascii_digit() || *i == 0 && *c == '-')
        .last()
        .map_or(0, |(i, c)| i + c.len_utf8());
    t[..n].parse().unwrap_or(0)
}
fn keyed_str(s: &str, k: &str) -> String {
    let Some(t) = keyed_value(s, k) else {
        return String::new();
    };
    if !t.starts_with(['"', '\'']) {
        return String::new();
    }
    let s = &t[1..];
    s.find(['"', '\''])
        .map_or(String::new(), |i| s[..i].trim().into())
}
pub fn vehicles(objects: &[Value], texts: &[String]) -> Table {
    let mut rows = BTreeMap::new();
    for o in objects {
        let id = first_objint(
            o,
            &["codeType", "codetype", "vehicleCodeType", "vehiclecodetype"],
        );
        let name = first_objstr(o, &["name", "vehicleName", "title"])
            .trim()
            .to_owned();
        if id > 0 && !name.is_empty() {
            rows.insert(
                id,
                vec![
                    first_objint(o, &["type", "vehicleType"]).to_string(),
                    name,
                    objint(o, "life").to_string(),
                    objint(o, "speed").to_string(),
                    objint(o, "memberType").to_string(),
                    objint(o, "fitPlace").to_string(),
                    id.to_string(),
                    first_objstr(o, &["rideMotion", "motion", "moveStyle"]),
                    "vehicleConfig39".into(),
                ],
            );
        }
    }
    for t in texts {
        if !t.to_ascii_lowercase().contains("codetype") {
            continue;
        }
        let mut s = t.as_str();
        while let Some(i) = s.find(['<', '{']) {
            s = &s[i..];
            let end = if s.starts_with('<') { '>' } else { '}' };
            let Some(n) = s.find(end) else { break };
            let block = &s[..=n];
            s = &s[n + 1..];
            let id = keyed_int(block, "codeType");
            let name = keyed_str(block, "name");
            if id <= 0 || name.is_empty() || rows.contains_key(&id) {
                continue;
            }
            rows.insert(
                id,
                vec![
                    keyed_int(block, "type").to_string(),
                    name,
                    keyed_int(block, "life").to_string(),
                    keyed_int(block, "speed").to_string(),
                    keyed_int(block, "memberType").to_string(),
                    keyed_int(block, "fitPlace").to_string(),
                    id.to_string(),
                    keyed_str(block, "rideMotion"),
                    "vehicleConfig39".into(),
                ],
            );
        }
    }
    table(
        &[
            "type",
            "name",
            "life",
            "speed",
            "memberType",
            "fitPlace",
            "codeType",
            "rideMotion",
            "source",
        ],
        rows.into_values().collect(),
    )
}
fn scalar_id(o: &Value) -> Option<String> {
    let id = value(o, "type").or_else(|| value(o, "id"))?;
    let id = cs_string(id);
    id.trim().parse::<i32>().ok().filter(|x| *x > 0).map(|_| id)
}
fn schema(objects: &[&Value]) -> Vec<String> {
    let mut seen = HashSet::new();
    let mut keys = vec!["type".to_string()];
    for o in objects {
        if let Some(m) = o.as_object() {
            for k in m.keys() {
                let lower = k.to_ascii_lowercase();
                if !k.trim().is_empty() && lower != "type" && lower != "id" && seen.insert(lower) {
                    keys.push(k.clone())
                }
            }
        }
    }
    keys[1..].sort_by_key(|k| k.to_ascii_lowercase());
    keys
}
pub fn domain(objects: &[Value], kind: &str, source: &str) -> Table {
    let valid = objects
        .iter()
        .filter(|o| scalar_id(o).is_some())
        .collect::<Vec<_>>();
    let mut headers = schema(&valid);
    let rows = valid
        .iter()
        .map(|o| {
            let mut row = vec![scalar_id(o).unwrap()];
            for k in &headers[1..] {
                row.push(objstr(o, k))
            }
            row.extend([kind.into(), source.into()]);
            row
        })
        .collect();
    headers.extend(["catalogKind".into(), "source".into()]);
    Table { headers, rows }
}
pub fn furniture(objects: &[Value]) -> Table {
    let mut seen = HashSet::new();
    let valid = objects
        .iter()
        .filter(|o| {
            value(o, "gridW").is_some()
                && value(o, "gridH").is_some()
                && scalar_id(o).is_some_and(|id| seen.insert(id))
        })
        .collect::<Vec<_>>();
    let mut headers = schema(&valid);
    let mut rows = valid
        .iter()
        .map(|o| {
            let mut row = vec![scalar_id(o).unwrap()];
            for k in &headers[1..] {
                row.push(objstr(o, k))
            }
            row.push("furniConfig".into());
            row
        })
        .collect::<Vec<_>>();
    rows.sort_by(|a, b| a[0].cmp(&b[0]));
    headers.push("source".into());
    Table { headers, rows }
}
