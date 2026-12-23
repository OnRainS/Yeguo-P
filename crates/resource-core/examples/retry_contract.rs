use std::io::{self, BufRead};
use yeguo_resource_core::retry::*;
fn error(a: &[&str]) -> Error {
    match a[0] {
        "t" => Error::Timeout,
        "i" => Error::Integrity,
        "d" => Error::InvalidData,
        "l" => Error::LocalIo,
        "o" => Error::Other,
        "h" => Error::Http(
            if a[1] == "-" {
                None
            } else {
                Some(a[1].parse().unwrap())
            },
            match a[2] {
                "s" => TransportError::SecureConnection,
                "a" => TransportError::UserAuthentication,
                "c" => TransportError::ConfigurationLimit,
                _ => TransportError::General,
            },
        ),
        _ => unreachable!(),
    }
}
fn main() {
    for line in io::stdin().lock().lines() {
        let line = line.unwrap();
        let a = line.split('|').collect::<Vec<_>>();
        let out = match a[0] {
            "C" => {
                let f = classify(error(&a[1..]));
                format!(
                    "{}|{}|{}",
                    f.kind,
                    f.status.map_or("-".into(), |s| s.to_string()),
                    f.retryable
                )
            }
            "P" => pacing_ms(a[1].parse().unwrap()).to_string(),
            "D" => {
                let (lo, hi) = delay_range_ms(a[1].parse().unwrap());
                format!("{lo}|{hi}")
            }
            "L" => {
                let mut now = 1;
                let mut l = Limiter::new(a[1].parse().unwrap(), a[2].parse().unwrap(), now, 0);
                let mut out = vec![l.target().to_string()];
                for cmd in a[3].split(';') {
                    let c = cmd.split(',').collect::<Vec<_>>();
                    match c[0] {
                        "S" => l.report_success(now),
                        "F" => l.report_failure(error(&c[1..])),
                        "T" => l.report_throttle(now, 30000, 1000),
                        "X" => now += 100000,
                        _ => unreachable!(),
                    }
                    out.push(l.target().to_string());
                }
                out.join(",")
            }
            _ => unreachable!(),
        };
        println!("{out}");
    }
}
