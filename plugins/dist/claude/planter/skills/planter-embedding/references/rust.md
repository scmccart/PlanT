# Planter for Rust (0.4.0)

The Rust port is a Cargo workspace of four library crates: `planter-unification` (terms and facts), `planter-fact-store` (states), `planter-planner` (the planner and plan values), and `planter-language` (load and write `.plant` text). They share one version and are released together. MSRV is Rust **1.85**, edition 2024. None of them has a third-party runtime dependency.

## Install

The crates are not on crates.io or any other registry. Depend on the release tag; Cargo fetches it from GitHub, and no token is needed:

```toml
[dependencies]
planter-language = { git = "https://github.com/scmccart/Planter", tag = "rust-v0.4.0" }
planter-planner = { git = "https://github.com/scmccart/Planter", tag = "rust-v0.4.0" }
planter-unification = { git = "https://github.com/scmccart/Planter", tag = "rust-v0.4.0" }
```

Use the same tag for every Planter crate. The crates of one release pin each other exactly (`=0.4.0`) and are only tested together. Add `planter-fact-store` only if the host names `State` in its own types. The GitHub Release `rust-v0.4.0` also attaches the packaged `.crate` files, for vendoring.

## Imports

```rust
use std::process::ExitCode;
use std::sync::Arc;
use std::time::Duration;

use planter_language::{Document, load, write};
use planter_planner::{
    PlanValidity, PlannerOptions, PlanningFailureKind, PlanningStrategy, SearchEvent, plan,
};
use planter_unification::GroundFact;

fn join<T: std::fmt::Display>(items: &[T]) -> String {
    items.iter().map(ToString::to_string).collect::<Vec<_>>().join(", ")
}
```

Every fallible call returns a `std::result::Result`. The outcome enums (`LoadErrorKind`, `PlanningFailureKind`, `PlanValidity`, `WriteErrorKind`) are exhaustive, so a `match` needs no wildcard arm. Facts, steps, plans, and errors implement `Display`.

The snippets below are the body of `fn main() -> ExitCode`.

## Load, and handle load errors

`load(&str)` returns `Result<Document, LoadErrors>`.

```rust
const TEXT: &str = "\
axeAvailable.
mature(oak).

operator GetAxe cost 2
    needs axeAvailable
    adds hasAxe.

operator ChopLog(?tree) cost 4
    needs mature(?tree), hasAxe
    adds log(?tree)
    drops mature(?tree).

operator MakeFirewood(?log)
    needs log(?log)
    adds hasFirewood.

firewood ?- hasFirewood.
";

let document = match load(TEXT) {
    Ok(document) => document,
    Err(errors) => {
        // errors.phase() is Syntax or Semantic; each LoadError has a kind and a position.
        for error in &errors {
            eprintln!(
                "{} at {}:{}: {}",
                error.kind().name(),
                error.line(),
                error.column(),
                error.message()
            );
        }
        return ExitCode::FAILURE;
    }
};
```

`LoadErrors` has `phase()` (`LoadPhase::Syntax` or `LoadPhase::Semantic`) and `errors()` (a slice of `LoadError`, never empty), and `&LoadErrors` iterates. Each `LoadError` has `kind()`, `line()`, `column()`, `position()`, and `message()`. `kind().name()` (or `Display`) gives the design's camel-case name; `LoadErrorKind::from_name` goes the other way. `LoadErrors` implements `std::error::Error`, so `?` into `Box<dyn Error>` works too.

```rust
if let Err(errors) = load("mature(?tree).") {
    let first = &errors.errors()[0];
    println!("{}: {} at {}:{}", errors.phase(), first.kind(), first.line(), first.column());
    println!("{first}"); // the kind, position, and message as one line
}
```

prints

```text
syntax: nonGroundFact at 1:8
nonGroundFact at 1:8: a fact must be ground, but it holds the variable '?tree'
```

## Plan for a named goal

A `Document` has `state()`, `schemas()`, and `goals()` (a slice of `NamedGoal`, each with `name() -> Option<&str>` and `goal()`). `plan(&state, &schemas, &goal, &options)` returns `Result<PlanningSuccess, PlanningFailure>`.

```rust
let Some(named) = document.goals().iter().find(|g| g.name() == Some("firewood")) else {
    eprintln!("no goal named firewood");
    return ExitCode::FAILURE;
};
let options = PlannerOptions::default().with_timeout(Some(Duration::from_secs(1)));
```

`PlannerOptions` is a builder: `with_max_iterations` (default `Some(20_000)` nodes expanded), `with_max_nodes_created` (default `Some(200_000)` nodes created), `with_max_ground_steps` (default `Some(500_000)` steps a forward search may list), `with_timeout`, `with_max_plan_length`, `with_strategy`, `with_clock`, `with_cancellation`, and `with_observer`. `with_strategy` takes `PlanningStrategy::Forward` (the default), `PlanningStrategy::ForwardFast`, `PlanningStrategy::backward()`, or a `BackwardSettings` for the backward search with settings of its own: `BackwardSettings::default().with_max_selection_revisits(Some(0))`, and `with_heuristic`, `with_candidate_ordering`, and `with_branch_over_tied_conditions`. Pass a `CancellationToken` and call `cancel()` on a clone from another thread to stop a search. It returns a `Cancelled` failure.

## Read the plan or the failure

```rust
let success = match plan(document.state(), document.schemas(), named.goal(), &options) {
    Ok(success) => success,
    Err(failure) => {
        match failure.kind() {
            PlanningFailureKind::SearchExhausted => eprintln!("This search found no plan."),
            PlanningFailureKind::IterationLimitReached
            | PlanningFailureKind::NodeLimitReached
            | PlanningFailureKind::GroundStepLimitReached
            | PlanningFailureKind::TimeoutReached
            | PlanningFailureKind::Cancelled => eprintln!("Stopped early: {}", failure.kind()),
            PlanningFailureKind::StrategyCannotHandleModel => {
                eprintln!("Wrong strategy: {failure}");
            }
            PlanningFailureKind::LimitBroken => eprintln!("False limit: {failure}"),
            PlanningFailureKind::UngroundPlanStep => eprintln!("Unground step: {failure}"),
        }
        let d = failure.diagnostics();
        eprintln!(
            "nodes {}, elapsed {:?}, closest goal set [{}]",
            d.nodes_expanded(),
            d.elapsed(),
            join(d.closest_goal_set())
        );
        return ExitCode::FAILURE;
    }
};
let found = success.plan();
println!(
    "Plan: {found} (cost {}, nodes {})",
    found.total_cost(),
    success.diagnostics().nodes_expanded()
);
for step in found.steps() {
    // schema_name() and arguments() are what a host maps to its own actions.
    println!("  {}({}) cost {}", step.schema_name(), join(step.arguments()), step.cost());
}
```

prints

```text
Plan: GetAxe → ChopLog(oak) → MakeFirewood(oak) (cost 7, nodes 3)
  GetAxe() cost 2
  ChopLog(oak) cost 4
  MakeFirewood(oak) cost 1
```

`PlanningDiagnostics` also has `nodes_created()`, `ground_steps()`, `closest_partial_plan_length()`, and `plan_length_bound_pruned()`. `failure.ungrounded()` is `Some(UngroundedStep)` (with `schema_name()` and `offending_symbol()`) only for `UngroundPlanStep`, `failure.refusal()` only for `StrategyCannotHandleModel`, and `failure.breach()` only for `LimitBroken`. A `Plan` has `steps()`, `goal()`, `total_cost()`, and `is_empty()`. Each `PlanStep` has `schema_name()`, `arguments()`, `preconditions()`, `add_list()`, `delete_list()`, and `cost()`. `plan` is `#[must_use]`.

## Watch the search

`with_observer(Some(Arc::new(...)))` takes a closure that gets each `&SearchEvent` as a backward search runs. A forward search reports none. The skill's main page says what each event means and what an observer must not do. The closure is `Fn + Send + Sync`, so collect into a `Mutex` or an atomic.

```rust
let watched = PlannerOptions::default()
    .with_timeout(Some(Duration::from_secs(1)))
    .with_strategy(PlanningStrategy::backward())
    .with_observer(Some(Arc::new(|event| match event {
        SearchEvent::ConditionSelected { node, condition, .. } => {
            println!("node {node}: {condition}");
        }
        SearchEvent::CandidateRejected { node, reason, .. } => {
            println!("node {node}: rejected, {reason:?}");
        }
        _ => {}
    })));
let _ = plan(document.state(), document.schemas(), named.goal(), &watched);
```

prints

```text
node 0: hasFirewood
node 1: log(?log#2)
node 2: hasAxe
node 3: axeAvailable
node 4: mature(?tree#3)
```

A number after `#` marks a fresh copy of an operator's variable.

`SearchEvent`, `SearchMove`, `SearchCandidate`, and `RejectionReason` are `#[non_exhaustive]`, so a `match` on them needs a wildcard arm.

## Simulate and validate

`found.simulate(&state)` returns `Result<SimulationTrace, SimulationFailure>`. `found.validate(&state)` returns a `PlanValidity` enum, which is always an answer.

```rust
let trace = match found.simulate(document.state()) {
    Ok(trace) => trace,
    Err(failure) => {
        eprintln!(
            "Step {} ({}) is missing [{}]",
            failure.failed_step_index(),
            failure.failed_step(),
            join(failure.missing_preconditions())
        );
        return ExitCode::FAILURE;
    }
};
let final_state = trace.final_state().clone(); // states() holds the start, then one per step

let drifted = document.state().remove(&GroundFact::new("axeAvailable", []).unwrap());
match found.validate(&drifted) {
    PlanValidity::Valid => println!("Still valid."),
    PlanValidity::PreconditionsNotMet { first_failing_step, missing } => {
        println!("Replan: step {first_failing_step} is missing [{}]", join(&missing));
    }
    PlanValidity::GoalNotSatisfied { missing } => {
        println!("Replan: the goal no longer holds, missing [{}]", join(&missing));
    }
}
```

prints `Replan: step 0 is missing [axeAvailable]`.

`GroundFact::new` returns a `Result` because a blank functor is rejected. The `unwrap()` above is safe for a literal name. Build a fact with arguments as `GroundFact::new("log", [Constant::str("oak")?])`. `State` has `add`, `remove`, `contains`, and `facts()`, and `add` and `remove` return a new state.

## Write a document back

`Document::new(state, schemas, goals)` returns `Result<Document, DocumentError>`. It fails only when the goals break the goal-naming rule. `write(&document)` returns `Result<String, WriteError>`.

```rust
let updated = match Document::new(
    final_state,
    document.schemas().clone(),
    document.goals().iter().cloned(),
) {
    Ok(updated) => updated,
    Err(error) => {
        eprintln!("{error}");
        return ExitCode::FAILURE;
    }
};
match write(&updated) {
    Ok(text) => print!("{text}"),
    Err(error) => {
        eprintln!("{}: {}", error.kind(), error.message());
        return ExitCode::FAILURE;
    }
}
```

The output starts with the facts in canonical order (`axeAvailable.`, `hasAxe.`, `hasFirewood.`, `log(oak).`), then the operators and the goal unchanged. Writing the loaded `document` itself gives back `TEXT` exactly, because `TEXT` is canonical. Build goals in code with `NamedGoal::named(Symbol::new("name")?, goal)` or `NamedGoal::anonymous(goal)`.

Every public type is `Send + Sync`, so a document can be shared across threads behind an `Arc`.

## More depth

- The Rust README: https://github.com/scmccart/Planter/blob/main/rust/README.md
- API docs: run `cargo doc --open` in the host project after adding the dependency.
- The execution loop: https://github.com/scmccart/Planter/blob/main/docs/guide/tutorials/05-execution-loop.md
