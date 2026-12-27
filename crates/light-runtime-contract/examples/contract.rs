use std::{
    io::{self, BufRead},
    path::PathBuf,
};
use yeguo_light_runtime_contract::{
    flash_plan, instance_names,
    windows::{Instance, full_path, signal},
};
fn main() {
    let args: Vec<String> = std::env::args().collect();
    if args[1] == "primary" || args[1] == "secondary" {
        let names = instance_names(&full_path(&args[2]).unwrap());
        let i = Instance::claim(&names).unwrap();
        if args[1] == "primary" {
            assert!(i.is_primary());
            let event = i.create_activation(&names).unwrap();
            println!("ready");
            println!(
                "signal:{}:{}",
                event.wait(5000).unwrap(),
                event.wait(0).unwrap()
            );
        } else {
            println!("{}:{}", i.is_primary(), signal(&names).unwrap())
        }
        return;
    }
    for line in io::stdin().lock().lines() {
        let line = line.unwrap();
        let f: Vec<&str> = line.split('|').collect();
        if f[0] == "hash" {
            let n = instance_names(&full_path(f[1]).unwrap());
            println!("{}|{}", n.mutex, n.activation);
        } else {
            let b = PathBuf::from(f[1]);
            let plan = flash_plan(
                &b,
                &b.join("cache"),
                &b.join("logs"),
                &b.join("app.exe"),
                |_| Ok(f[2].into()),
            );
            match plan {
                Err(_) => println!("missing"),
                Ok(p) => println!(
                    "{}|{}|{}|{}|{}|{}|{}|{}|{}|{}|{}|{}",
                    p.flash.display(),
                    p.quiet_shell
                        .as_ref()
                        .map(|x| x.to_string_lossy())
                        .unwrap_or("-".into()),
                    p.cache.display(),
                    p.log_file.display(),
                    p.browser_subprocess.display(),
                    p.resources.display(),
                    p.locales.display(),
                    p.background_color,
                    p.remote_debugging_port,
                    p.command_line_args["enable-system-flash"],
                    p.command_line_args["ppapi-flash-version"],
                    p.command_line_args["autoplay-policy"]
                ),
            }
        }
    }
}
