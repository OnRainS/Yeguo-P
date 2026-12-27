#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub struct Step {
    pub frame: i32,
    pub duration: i32,
}
pub fn select_frame(steps: &[Step], elapsed: i64) -> i32 {
    if steps.is_empty() {
        return 1;
    }
    let total: i64 = steps.iter().map(|s| i64::from(s.duration.max(100))).sum();
    let mut position = elapsed.rem_euclid(total);
    for step in steps {
        let duration = i64::from(step.duration.max(100));
        if position < duration {
            return step.frame.max(1);
        }
        position -= duration;
    }
    steps.last().unwrap().frame.max(1)
}
pub fn preview_steps(
    motion: Option<&str>,
    frames: &[i32],
    known: &[Step],
    authored: bool,
) -> Vec<Step> {
    let result: Vec<_> = known
        .iter()
        .filter(|s| frames.contains(&s.frame))
        .map(|s| Step {
            frame: s.frame,
            duration: if authored {
                s.duration.clamp(100, 60000)
            } else {
                ((f64::from(s.duration) * 1.25) as i32).clamp(150, 60000)
            },
        })
        .collect();
    if !result.is_empty() && frames.iter().all(|f| result.iter().any(|s| s.frame == *f)) {
        return result;
    }
    let durations: &[i32] = match motion.unwrap_or("").to_ascii_lowercase().as_str() {
        "blink4" => &[10000, 400, 600, 400],
        "blink40" => &[5000, 200, 3000, 200],
        "blink6" => &[2000, 300, 300, 300, 5000, 10000],
        "blink8" => &[600; 8],
        "hat4" => &[600, 400, 400, 400],
        "hat4s2" => &[300, 300, 200, 300],
        _ => &[],
    };
    frames
        .iter()
        .enumerate()
        .map(|(i, &frame)| Step {
            frame,
            duration: if durations.len() == frames.len() {
                if authored {
                    durations[i]
                } else {
                    ((durations[i] as f64) * 1.25) as i32
                }
            } else {
                400
            },
        })
        .collect()
}
pub fn frame_file_name(frame: i32) -> String {
    format!("{:02}.png", frame.max(1) - 1)
}
