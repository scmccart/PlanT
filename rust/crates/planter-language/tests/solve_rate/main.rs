//! The solve-rate measurement (ADR-0018): `cargo test -p planter-language --test solve_rate`.
//!
//! Plans every measured goal of the shared root-level `fixtures/solve-rate/`, writes the summary
//! to `solve-rate/summary.json` under Cargo's temporary folder for integration tests
//! (`target/tmp/`), and then compares what was solved with the recorded baselines, following
//! `fixtures/solve-rate/README.md`. The other tests in this binary check the runner itself, on
//! made-up outcomes and on copies of the fixture held in memory.

mod compare;
mod fixture;
mod json;
mod planning;
mod run;
mod shell;
mod summary;

mod compare_tests;
mod fixture_tests;
mod run_tests;
mod summary_tests;
mod support;

#[test]
fn measurement() {
    let failures = run::run_measurement(
        &shell::read_snapshot(&shell::fixture_root()),
        &shell::plan_in_threads,
        &mut shell::SummaryFile::new(),
    );
    assert!(
        failures.is_empty(),
        "the measurement failed:\n{}",
        failures.join("\n")
    );
}
