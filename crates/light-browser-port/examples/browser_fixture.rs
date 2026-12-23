use std::{
    io,
    path::Path,
    process::{Command, Stdio},
};
use yeguo_light_browser_port::{FixturePort, FixtureServer, FixtureUrl, fixture_chromium_plan};
fn main() -> io::Result<()> {
    let args = std::env::args().collect::<Vec<_>>();
    match args.get(1).map(String::as_str) {
        Some("serve") if args.len() == 4 => {
            let server = FixtureServer::start(Path::new(&args[2]))?;
            let mut port = FixturePort::new(Path::new(&args[3]), server.url())?;
            port.serve(&mut io::stdin().lock(), &mut io::stdout().lock())
        }
        Some("launch-test-browser") if args.len() == 5 => {
            let addr: std::net::SocketAddr = args[4].parse().map_err(io::Error::other)?;
            let url = FixtureUrl::from_bound_loopback(addr)?;
            let plan = fixture_chromium_plan(Path::new(&args[2]), Path::new(&args[3]), &url)?;
            let status = Command::new(plan.program)
                .args(plan.args)
                .current_dir(plan.working_dir)
                .stdin(Stdio::null())
                .stdout(Stdio::null())
                .stderr(Stdio::inherit())
                .status()?;
            if status.success() {
                Ok(())
            } else {
                Err(io::Error::other("browser exited unsuccessfully"))
            }
        }
        _ => Err(io::Error::new(
            io::ErrorKind::InvalidInput,
            "serve ASSETS PROFILES or launch-test-browser EXE PROFILE LOOPBACK_ADDR",
        )),
    }
}
