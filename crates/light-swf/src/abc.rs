use super::{Error, Result};
use serde_json::{Map, Value};
use std::{cell::RefCell, rc::Rc};
struct Reader<'a> {
    b: &'a [u8],
    p: usize,
}
impl<'a> Reader<'a> {
    fn new(b: &'a [u8]) -> Self {
        Self { b, p: 0 }
    }
    fn byte(&mut self) -> Result<u8> {
        Ok(self.take(1)?[0])
    }
    fn take(&mut self, n: usize) -> Result<&'a [u8]> {
        let end = self.p.checked_add(n).ok_or(Error::Truncated)?;
        let v = self.b.get(self.p..end).ok_or(Error::Truncated)?;
        self.p = end;
        Ok(v)
    }
    fn u30(&mut self) -> Result<u32> {
        let mut v = 0;
        for i in 0..5 {
            let b = self.byte()?;
            v |= ((b & 127) as u32) << (7 * i);
            if b & 128 == 0 {
                break;
            }
        }
        Ok(v)
    }
    fn count(&mut self) -> Result<usize> {
        let n = self.u30()? as usize;
        if n > 1_000_000 {
            return Err(Error::Limit);
        }
        Ok(n)
    }
    fn s32(&mut self) -> Result<i32> {
        let mut v = 0;
        let mut shift = 0;
        let mut b = 0;
        for _ in 0..5 {
            b = self.byte()?;
            v |= ((b & 127) as i32) << shift;
            shift += 7;
            if b & 128 == 0 {
                break;
            }
        }
        if shift < 32 && b & 64 != 0 {
            v |= -1 << shift
        }
        Ok(v)
    }
    fn skip(&mut self, n: usize) -> Result<()> {
        for _ in 0..n {
            self.u30()?;
        }
        Ok(())
    }
    fn string(&mut self) -> Result<String> {
        let n = self.u30()? as usize;
        Ok(String::from_utf8_lossy(self.take(n)?).into_owned())
    }
    fn traits(&mut self) -> Result<()> {
        for _ in 0..self.count()? {
            self.u30()?;
            let ka = self.byte()?;
            match ka & 15 {
                0 | 6 => {
                    self.skip(2)?;
                    if self.u30()? != 0 {
                        self.byte()?;
                    }
                }
                1..=5 => self.skip(2)?,
                _ => return Err(Error::UnsupportedAbc),
            }
            if ka & 64 != 0 {
                let n = self.count()?;
                self.skip(n)?
            }
        }
        Ok(())
    }
}
#[derive(Default)]
struct Pools {
    ints: Vec<i32>,
    uints: Vec<u32>,
    doubles: Vec<f64>,
    strings: Vec<String>,
    bodies: Vec<Vec<u8>>,
}
fn pools(r: &mut Reader<'_>) -> Result<Pools> {
    let mut p = Pools {
        ints: vec![0],
        uints: vec![0],
        doubles: vec![0.0],
        strings: vec![String::new()],
        bodies: vec![],
    };
    for _ in 1..r.count()? {
        p.ints.push(r.s32()?)
    }
    for _ in 1..r.count()? {
        p.uints.push(r.u30()?)
    }
    for _ in 1..r.count()? {
        p.doubles
            .push(f64::from_le_bytes(r.take(8)?.try_into().unwrap()))
    }
    for _ in 1..r.count()? {
        p.strings.push(r.string()?)
    }
    Ok(p)
}
pub fn strings(abc: &[u8]) -> Result<Vec<String>> {
    if abc.len() < 4 {
        return Ok(vec![]);
    }
    let mut r = Reader::new(abc);
    r.take(4)?;
    Ok(pools(&mut r)?
        .strings
        .into_iter()
        .filter(|s| !s.trim().is_empty())
        .collect())
}
fn parse(abc: &[u8]) -> Result<Pools> {
    if abc.len() < 4 {
        return Ok(Pools::default());
    }
    let mut r = Reader::new(abc);
    r.take(4)?;
    let mut p = pools(&mut r)?;
    for _ in 1..r.count()? {
        r.byte()?;
        r.u30()?;
    }
    for _ in 1..r.count()? {
        let n = r.count()?;
        r.skip(n)?
    }
    for _ in 1..r.count()? {
        match r.byte()? {
            0x07 | 0x0d | 0x09 | 0x0e => r.skip(2)?,
            0x0f | 0x10 | 0x1b | 0x1c => r.skip(1)?,
            0x11 | 0x12 => {}
            0x1d => {
                r.u30()?;
                let n = r.count()?;
                r.skip(n)?
            }
            _ => return Err(Error::UnsupportedAbc),
        }
    }
    for _ in 0..r.count()? {
        let n = r.count()?;
        r.u30()?;
        r.skip(n)?;
        r.u30()?;
        let flags = r.byte()?;
        if flags & 8 != 0 {
            for _ in 0..r.count()? {
                r.u30()?;
                r.byte()?;
            }
        }
        if flags & 128 != 0 {
            r.skip(n)?
        }
    }
    for _ in 0..r.count()? {
        r.u30()?;
        let n = r.count()?;
        r.skip(n * 2)?
    }
    let classes = r.count()?;
    for _ in 0..classes {
        r.skip(2)?;
        if r.byte()? & 8 != 0 {
            r.u30()?;
        }
        let n = r.count()?;
        r.skip(n)?;
        r.u30()?;
        r.traits()?
    }
    for _ in 0..classes {
        r.u30()?;
        r.traits()?
    }
    for _ in 0..r.count()? {
        r.u30()?;
        r.traits()?
    }
    for _ in 0..r.count()? {
        r.skip(5)?;
        let n = r.u30()? as usize;
        p.bodies.push(r.take(n)?.to_vec());
        let n = r.count()?;
        r.skip(n * 5)?;
        r.traits()?
    }
    Ok(p)
}
type Object = Rc<RefCell<Vec<(String, Val)>>>;
#[derive(Clone)]
enum Val {
    Null,
    Bool(bool),
    Int(i32),
    UInt(u32),
    Double(f64),
    String(String),
    Object(Object),
    Array(Vec<Val>),
}
impl Val {
    fn key(&self) -> String {
        match self {
            Self::Null => String::new(),
            Self::Bool(v) => {
                if *v {
                    "True".into()
                } else {
                    "False".into()
                }
            }
            Self::Int(v) => v.to_string(),
            Self::UInt(v) => v.to_string(),
            Self::Double(v) => v.to_string(),
            Self::String(v) => v.clone(),
            Self::Object(_) => {
                "System.Collections.Generic.Dictionary`2[System.String,System.Object]".into()
            }
            Self::Array(_) => "System.Collections.Generic.List`1[System.Object]".into(),
        }
    }
    fn json(&self, depth: usize) -> Result<Value> {
        if depth > 64 {
            return Err(Error::Limit);
        }
        Ok(match self {
            Self::Null => Value::Null,
            Self::Bool(x) => Value::Bool(*x),
            Self::Int(x) => Value::from(*x),
            Self::UInt(x) => Value::from(*x),
            Self::Double(x) => {
                if x.is_nan() {
                    Value::String("NaN".into())
                } else if *x == f64::INFINITY {
                    Value::String("Infinity".into())
                } else if *x == f64::NEG_INFINITY {
                    Value::String("-Infinity".into())
                } else {
                    Value::from(*x)
                }
            }
            Self::String(x) => Value::String(x.clone()),
            Self::Array(a) => {
                Value::Array(a.iter().map(|x| x.json(depth + 1)).collect::<Result<_>>()?)
            }
            Self::Object(o) => {
                let mut m = Map::new();
                for (k, v) in o.borrow().iter() {
                    m.insert(k.clone(), v.json(depth + 1)?);
                }
                Value::Object(m)
            }
        })
    }
}
fn put(o: &Object, k: String, v: Val) {
    let mut o = o.borrow_mut();
    if let Some(x) = o.iter_mut().find(|x| x.0.eq_ignore_ascii_case(&k)) {
        x.1 = v
    } else {
        o.push((k, v))
    }
}
fn interpret(code: &[u8], p: &Pools) -> Result<Vec<Object>> {
    use Val::*;
    let mut r = Reader::new(code);
    let mut stack = vec![];
    let mut found = vec![];
    while r.p < code.len() {
        match r.byte()? {
            0x2c => stack.push(String(
                p.strings
                    .get(r.u30()? as usize)
                    .cloned()
                    .unwrap_or_default(),
            )),
            0x24 => {
                if r.p >= code.len() {
                    return Ok(found);
                }
                stack.push(Int(r.byte()? as i8 as i32))
            }
            0x25 => stack.push(Int(r.u30()? as i32)),
            0x2d => stack.push(Int(*p.ints.get(r.u30()? as usize).unwrap_or(&0))),
            0x2e => stack.push(UInt(*p.uints.get(r.u30()? as usize).unwrap_or(&0))),
            0x2f => stack.push(Double(*p.doubles.get(r.u30()? as usize).unwrap_or(&0.0))),
            0x20 | 0x21 | 0xd0..=0xd3 => stack.push(Null),
            0x26 => stack.push(Bool(true)),
            0x27 => stack.push(Bool(false)),
            0x28 => stack.push(Double(f64::NAN)),
            0x55 => {
                let n = r.count()?;
                let need = n * 2;
                if need > stack.len() {
                    return Ok(found);
                }
                let pairs = stack.split_off(stack.len() - need);
                let o: super::abc::Object = Rc::new(RefCell::new(vec![]));
                for pair in pairs.as_chunks::<2>().0 {
                    put(&o, pair[0].key(), pair[1].clone())
                }
                if n > 0 {
                    found.push(o.clone())
                }
                stack.push(Object(o));
            }
            0x56 => {
                let n = r.count()?;
                if n > stack.len() {
                    return Ok(found);
                }
                let a = stack.split_off(stack.len() - n);
                stack.push(Array(a))
            }
            0x68 | 0x61 => {
                let idx = r.u30()? as usize;
                if stack.len() >= 2 {
                    let name = p.strings.get(idx).cloned().unwrap_or_default();
                    let value = stack.pop().unwrap();
                    if let Some(Object(o)) = stack.last()
                        && !name.trim().is_empty()
                    {
                        put(o, name, value);
                        if !found.iter().any(|x| Rc::ptr_eq(x, o)) {
                            found.push(o.clone())
                        }
                    } else {
                        stack.pop();
                    }
                }
            }
            0x49 => {
                let n = r.count()?.saturating_add(1);
                stack.truncate(stack.len().saturating_sub(n))
            }
            0x30 => {
                stack.pop();
            }
            0x47 => {}
            _ => return Ok(found),
        }
    }
    Ok(found)
}
pub fn objects(abc: &[u8]) -> Result<Vec<Value>> {
    let p = parse(abc)?;
    let mut result = vec![];
    for body in &p.bodies {
        for o in interpret(body, &p)? {
            result.push(Val::Object(o).json(0)?);
        }
    }
    Ok(result)
}
pub fn swf_objects(raw: &[u8]) -> Result<Vec<Value>> {
    let swf = super::decompress(raw)?;
    let mut out = vec![];
    for a in super::tags(&swf).into_iter().filter_map(super::abc_data) {
        match objects(a) {
            Ok(v) => out.extend(v),
            Err(_) => break,
        }
    }
    Ok(out)
}
