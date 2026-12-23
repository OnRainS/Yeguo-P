use serde_json::{Value, json};
#[derive(Clone, Copy, Debug, Eq, PartialEq)]
pub struct GenerationToken {
    pub bridge_id: u64,
    pub document_id: i64,
    pub edit_generation: i64,
    pub source_frame: i32,
}
#[derive(Clone, Copy, Debug, Eq, PartialEq)]
pub enum Completion {
    SwitchToDraft,
    KeepDraftWithoutSwitch,
}
pub fn can_generate(busy: bool, has_bridge: bool, session_project: bool, part: &str) -> bool {
    !busy && has_bridge && session_project && matches!(part, "clot" | "pant")
}
impl GenerationToken {
    pub fn still_matches(self, bridge: u64, document: i64, generation: i64) -> bool {
        self.bridge_id == bridge
            && self.document_id == document
            && self.edit_generation == generation
    }
    pub fn completed(self, bridge: u64, document: i64, generation: i64) -> Completion {
        if self.still_matches(bridge, document, generation) {
            Completion::SwitchToDraft
        } else {
            Completion::KeepDraftWithoutSwitch
        }
    }
    pub fn restore_frame_on_error(
        self,
        bridge: u64,
        document: i64,
        generation: i64,
    ) -> Option<i32> {
        (self.edit_generation >= 0 && self.still_matches(bridge, document, generation))
            .then_some(self.source_frame)
    }
}
pub fn generated_actions_metadata(name: &str, absolute_source_manifest: &str) -> Value {
    json!({"algorithm":"two-bone-nearest-v1","name":name,"sourceManifest":absolute_source_manifest,"needsManualReview":true})
}
/// Actor's directions: 3/5 use front row, 1/7 use back; directions 1/5 mirrored.
pub fn direction_plan(x: u32, front: u32, back: u32, direction: i32) -> (u32, u32, bool) {
    (
        x,
        if matches!(direction, 3 | 5) {
            front
        } else {
            back
        },
        matches!(direction, 1 | 5),
    )
}

#[cfg(test)]
mod tests {
    use super::*;
    #[test]
    fn stale_session_preserves_original_and_draft() {
        let token = GenerationToken {
            bridge_id: 4,
            document_id: 20,
            edit_generation: 9,
            source_frame: 12,
        };
        assert_eq!(token.completed(4, 20, 9), Completion::SwitchToDraft);
        for (bridge, document, generation) in [(5, 20, 9), (4, 21, 9), (4, 20, 10)] {
            assert_eq!(
                token.completed(bridge, document, generation),
                Completion::KeepDraftWithoutSwitch
            );
            assert_eq!(
                token.restore_frame_on_error(bridge, document, generation),
                None
            );
        }
        assert_eq!(token.restore_frame_on_error(4, 20, 9), Some(12));
        assert!(!can_generate(true, true, true, "clot"));
        assert!(!can_generate(false, true, false, "pant"));
        assert!(!can_generate(false, true, true, "coat"));
        assert!(can_generate(false, true, true, "clot"));
    }
}
