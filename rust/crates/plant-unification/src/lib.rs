//! Placeholder crate for the unification engine layer.
//!
//! Per the layering contract (see ADR-0001 and `docs/designs/planner.md`), this crate has no
//! dependencies on the other layers: the fact store depends on it, and the planner depends on
//! both. This is a skeleton crate; the port itself is a future epic.

#[cfg(test)]
mod tests {
    #[test]
    fn placeholder() {
        assert_eq!(1 + 1, 2);
    }
}
