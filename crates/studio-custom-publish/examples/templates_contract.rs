use serde_json::{Value, json};
use std::{fs, io, path::Path};
use yeguo_studio_custom_publish::templates;
fn main() -> io::Result<()> {
    let args = std::env::args().collect::<Vec<_>>();
    let root = Path::new(&args[1]);
    let out = Path::new(&args[2]);
    fs::create_dir_all(out)?;
    let mut rows = Vec::new();
    let mut cases = fs::read_dir(root)?.collect::<io::Result<Vec<_>>>()?;
    cases.sort_by_key(|e| e.file_name());
    for c in cases {
        if !c.path().is_dir() {
            continue;
        }
        let path = c.path().join("project.ase");
        let result = templates::validate(&path, "fixture");
        rows.push(json!({"case":c.file_name().to_string_lossy(),"valid":result.is_ok(),"part":result.as_ref().map(|x|x.part.as_str()).ok(),"sex":result.as_ref().map(|x|x.sex.as_str()).ok()}));
    }
    let root_templates = out.join("templates");
    let good = root.join("good").join("project.ase");
    let mut names = Vec::<Value>::new();
    for n in [
        " zeta ",
        "Alpha",
        " beta ",
        "",
        "bad:name",
        "中文",
        "xxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxx",
    ] {
        let result = templates::save(&root_templates, &good, n);
        names.push(json!({"name":n,"saved":result.is_ok(),"bytes_equal":result.as_ref().map(|t|fs::read(&t.project).unwrap()==fs::read(&good).unwrap()&&fs::read(t.project.with_extension("yeguo.json")).unwrap()==fs::read(good.with_extension("yeguo.json")).unwrap()).ok()}));
    }
    let culture = yeguo_text_icu::IcuText::new("en-US").map_err(io::Error::other)?;
    let list = templates::list(&root_templates, &culture)?;
    let work = templates::working_copy(&list[0], &out.join("work"))?;
    let copied = fs::read(&work)? == fs::read(&list[0].project)?
        && fs::read(work.with_extension("yeguo.json"))?
            == fs::read(list[0].project.with_extension("yeguo.json"))?;
    println!(
        "{}",
        json!({"rows":rows,"save":names,"list":list.iter().map(|t|&t.name).collect::<Vec<_>>(),"working_copy":copied})
    );
    Ok(())
}
