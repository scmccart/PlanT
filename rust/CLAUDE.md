# Rust build, test, format

Run from `rust/`:

```bash
cargo build --workspace
cargo test --workspace
cargo clippy --workspace --all-targets -- -D warnings
cargo fmt --all --check
```

`cargo test --workspace` includes the solve-rate measurement (ADR-0018), the `solve_rate` test of
`planter-language` (`crates/planter-language/tests/solve_rate/`). It plans every measured goal of
`../fixtures/solve-rate/` on at most 4 threads, compares what was solved with the recorded
baselines, and writes `target/tmp/solve-rate/summary.json` (git-ignored; under `CARGO_TARGET_DIR`
when that is set) before it reports a failure. Run it alone, with the runner's own tests, with
`cargo test -p planter-language --test solve_rate`. A change to the search updates the baselines with
the tool (`tools/solve-rate/CLAUDE.md`, `baseline`), never by hand.

So that the measurement fits its time budget, the workspace's test profile optimises
`planter-unification`, `planter-fact-store`, and `planter-planner` (`opt-level = 1`); debug assertions and
overflow checks stay on. `cargo build` is not affected.
