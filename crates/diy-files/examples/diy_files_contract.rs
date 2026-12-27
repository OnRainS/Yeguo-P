use serde_json::{Value, json};
use std::{
    fs,
    io::{self, BufRead},
    path::{Path, PathBuf},
};
use yeguo_diy_core::{
    self as core, CostumeKey, Garment,
    related::{self, Costume, OutfitSlots},
};
use yeguo_diy_files::{
    self as files,
    import::{self, Processor},
};
struct Fixture;
impl Processor for Fixture {
    fn supported_image(&mut self, png: &Path, _: &str) -> io::Result<bool> {
        Ok(png.file_name().unwrap() != "bad.png")
    }
    fn process_loose(&mut self, png: &Path, _: &str, _: &str, d: &Path, _: bool) -> io::Result<()> {
        process(png, d, false)
    }
    fn process_package(
        &mut self,
        zip: &Path,
        _: &str,
        _: &str,
        d: &Path,
        _: bool,
        _: Option<&str>,
    ) -> io::Result<()> {
        process(zip, d, true)
    }
    fn create_single_package(&mut self, _: &Garment, _: &Path, d: &Path) -> io::Result<()> {
        fs::write(d, "synthetic package")
    }
}
fn process(src: &Path, d: &Path, package: bool) -> io::Result<()> {
    fs::write(d.join("catalog.png"), "catalog")?;
    if ["fail.png", "fail.zip"]
        .iter()
        .any(|name| src.file_name().unwrap() == *name)
    {
        return Err(io::Error::other("synthetic failure"));
    }
    fs::write(d.join("dir1_2.png"), "frame")?;
    fs::write(d.join("source.png"), "source")?;
    if package {
        fs::copy(src, d.join("asset.zip"))?;
    }
    Ok(())
}
fn n(v: &Value, key: &str) -> i32 {
    v[key].as_i64().unwrap() as i32
}
fn s<'a>(v: &'a Value, key: &str) -> &'a str {
    v[key].as_str().unwrap()
}
fn nums(v: &Value) -> Vec<i32> {
    v.as_array()
        .unwrap()
        .iter()
        .map(|n| n.as_i64().unwrap() as i32)
        .collect()
}
fn run(root: &Path, v: &Value) -> Result<Value, Box<dyn std::error::Error>> {
    let p = |k: &str| root.join(s(v, k));
    let out=match s(v,"op"){
 "load"=>Value::Array(files::load(&p("data"))?.iter().map(files::garment_json).collect()),
 "workshop"=>files::manifest_json(&files::workshop(&p("data"),&p("costumes"))?),
 "resolve"=>{let mut resolver=files::NameResolver::default();Value::Array(v["codes"].as_array().unwrap().iter().map(|x|resolver.resolve(&p("index"),x.as_str().unwrap_or("")).map(|x|json!(x))).collect::<io::Result<_>>()?)},
 "render"=>Value::Array(v["codes"].as_array().unwrap().iter().map(|c|files::read_render(&p("data"),c.as_str()).map_or(Value::Null,|x|json!({"CoverHead":x.cover_head,"DisplayTemplate":x.display_template,"UseMask":x.use_mask,"MotionName":x.motion_name}))).collect()),
 "fill"=>{let changed=files::fill_missing_official_names(&p("data"),&p("costumes"),&p("index"),|path|fs::read_to_string(path))?;
 json!({"Changed":changed,"Items":files::load(&p("data"))?.iter().map(files::garment_json).collect::<Vec<_>>(),"Backup":p("data").join("diy_garments.json.before-official-names.bak").exists()})},
 "related"=>{let rows=v["rows"].as_array().unwrap().iter().map(|x|Costume{id:n(x,"Id"),serial:n(x,"Serial"),sex:n(x,"Sex"),part:s(x,"Part").into(),name:s(x,"Name").into(),path:s(x,"Path").into()}).collect::<Vec<_>>();
 Value::Array(related::build(&rows,|c|c.path=="yes").iter().map(files::outfit_json).collect())},
 "apply"=>{let rows=files::parse_related(&json!([v["outfit"]]))?;
 if rows.is_empty(){json!({"Valid":false})}else{let st=&v["state"];let current=OutfitSlots{slots:nums(&st["Slots"]).try_into().unwrap(),sexes:nums(&st["CostumeSexes"]).try_into().unwrap()};let (next,removed)=rows[0].apply_to(&current).unwrap();json!({"Valid":true,"Matches":rows[0].matches(&current),"Removed":removed,"Slots":next.slots,"Sexes":next.sexes})}},
 "parse_related"=>Value::Array(files::parse_related(&v["json"]).unwrap_or_default().iter().map(files::outfit_json).collect()),
 "find"=>files::find(s(v,"code"),&p("data"),&p("costumes"))?.map_or(Value::Null,|x|files::asset_json(&x)),
 "validyg"=>json!(v["code"].as_str().is_some_and(|code|core::valid_yg_code(code,s(v,"part")))),
 "import"=>{let data=p("data");let costumes=p("costumes");let png=p("png");let package=v["package"].as_str().map(|x|root.join(x));
 let official=v["official"].as_array().unwrap().iter().map(|x|CostumeKey{id:n(x,"Id"),serial:n(x,"Serial"),sex:n(x,"Sex"),part:s(x,"Part").into()}).collect::<Vec<_>>();
 let item=import::import(&mut Fixture,import::Request{png:&png,name:v["name"].as_str().unwrap_or(""),part:s(v,"part"),sex:n(v,"sex"),data:&data,costumes:&costumes,official:&official,source_package:package.as_deref(),source_symbol:v["symbol"].as_str(),source_yg:v["yg"].as_str(),render:None,auto_generated_action_poses:v["poses"].as_bool().unwrap_or(false)})?;
 files::garment_json(&item)},_=>unreachable!()};
    Ok(out)
}
fn main() {
    let root = PathBuf::from(std::env::args_os().nth(1).unwrap());
    for line in io::stdin().lock().lines() {
        let line = line.unwrap();
        let v: Value = serde_json::from_str(&line).unwrap();
        println!(
            "{}",
            run(&root, &v).unwrap_or_else(|_| json!({"error":true}))
        );
    }
}
