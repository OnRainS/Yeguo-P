use crate::Outfit;
use std::collections::VecDeque;

#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub struct InvalidOutfit;

#[derive(Default)]
pub struct History {
    current: Outfit,
    undo: VecDeque<Outfit>,
    redo: VecDeque<Outfit>,
}
impl History {
    pub fn current(&self) -> &Outfit {
        &self.current
    }
    pub fn can_undo(&self) -> bool {
        !self.undo.is_empty()
    }
    pub fn can_redo(&self) -> bool {
        !self.redo.is_empty()
    }
    fn push(stack: &mut VecDeque<Outfit>, state: Outfit) {
        if stack.len() >= 100 {
            stack.pop_front();
        }
        stack.push_back(state);
    }
    pub fn apply(&mut self, next: Outfit) -> Result<bool, InvalidOutfit> {
        if !next.valid() {
            return Err(InvalidOutfit);
        }
        if next == self.current {
            return Ok(false);
        }
        Self::push(&mut self.undo, std::mem::replace(&mut self.current, next));
        self.redo.clear();
        Ok(true)
    }
    pub fn undo(&mut self) -> bool {
        if let Some(next) = self.undo.pop_back() {
            Self::push(&mut self.redo, std::mem::replace(&mut self.current, next));
            true
        } else {
            false
        }
    }
    pub fn redo(&mut self) -> bool {
        if let Some(next) = self.redo.pop_back() {
            Self::push(&mut self.undo, std::mem::replace(&mut self.current, next));
            true
        } else {
            false
        }
    }
}
#[cfg(test)]
mod tests {
    use super::*;
    #[test]
    fn history_cap_and_branch_invalidation() {
        let mut h = History::default();
        for n in 1..=101 {
            let mut next = h.current().clone();
            next.slots[0] = n;
            assert!(h.apply(next).unwrap());
        }
        for _ in 0..100 {
            assert!(h.undo());
        }
        assert_eq!(h.current().slots[0], 1);
        assert!(!h.undo());
        assert!(h.redo());
        assert_eq!(h.current().slots[0], 2);
        let mut next = h.current().clone();
        next.slots[0] = 50;
        assert!(h.apply(next).unwrap());
        assert!(!h.redo());
        let invalid = Outfit {
            sex: 0,
            ..h.current().clone()
        };
        assert_eq!(h.apply(invalid), Err(InvalidOutfit));
        assert_eq!(h.current().slots[0], 50);
    }
}
