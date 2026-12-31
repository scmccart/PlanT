# Planter (Rust)

The Rust port of Planter: an A\* planner over a Prolog-style fact store, searching forward from the
state or backward from the goal. It implements the same language-agnostic design as the .NET implementation (`dotnet/`) — see
[`docs/designs/planner.md`](../docs/designs/planner.md) and
[ADR-0004](../docs/adr/0004-multi-language-implementations-in-one-repository.md) — and passes the
same shared scenario corpus ([`corpus/`](../corpus/)), which is the behavioral contract every port
is judged against.

This workspace covers the shared design's current scope: unification, the fact store, operator
schemas and goals, the planner's three strategies (`Forward`, the default, `ForwardFast` and
`Backward`), plan values with simulate and validate, and full corpus conformance. It also implements
the Planter language ([`docs/designs/language.md`](../docs/designs/language.md)), which loads a
domain and problem from text and writes one back, and passes the shared language conformance
suite ([`fixtures/language/`](../fixtures/language/)).

## Usage

```rust
use std::time::Duration;

use planter_fact_store::State;
use planter_planner::{Goal, OperatorSchema, PlannerOptions, SchemaSet, plan};
use planter_unification::{Fact, GroundFact};

let state = State::from_facts([GroundFact::new("axeAvailable", []).unwrap()]);
let get_axe = OperatorSchema::new(
    "GetAxe",
    [],
    [Fact::new("axeAvailable", []).unwrap()],
    [Fact::new("hasAxe", []).unwrap()],
    [],
)
.unwrap();
let schemas = SchemaSet::create([get_axe]).unwrap();
let goal = Goal::of([Fact::new("hasAxe", []).unwrap()]);

let options = PlannerOptions::default().with_timeout(Some(Duration::from_secs(1)));
match plan(&state, &schemas, &goal, &options) {
    Ok(success) => println!("{}", success.plan()),
    Err(failure) => eprintln!("planning failed: {:?}", failure.kind()),
}
```

### Choosing a search

`with_strategy` names the search a call runs:

- `PlanningStrategy::Forward`, the default, searches from the start state and returns the cheapest
  plan.
- `PlanningStrategy::ForwardFast` also searches from the start state. It is often faster, and its plan
  need not be the cheapest.
- `PlanningStrategy::backward()` searches from the goal. The heuristic, the candidate ordering,
  `branch_over_tied_conditions` and `max_selection_revisits` belong to it, in `BackwardSettings`,
  which `with_strategy` also accepts.

Both forward searches first list the ground steps that could ever apply, at most `max_ground_steps` of
them (default `Some(500_000)`), and fail with `GroundStepLimitReached` when there are more. They refuse
a model with an operator parameter that no precondition mentions, with `StrategyCannotHandleModel`.
See [Choosing the search](../docs/guide/concepts.md#choosing-the-search).

A cost function is given the step's arguments and the start state. A forward search asks once for each
step that could be useful, with every argument known. The backward search also asks while an argument is
not yet known, when the function should return the least the step could cost.

### Bounds

Two of the bounds count nodes, and both are on by default. `max_iterations` (default
`Some(20_000)`) caps the nodes the search pops and expands. `max_nodes_created` (default
`Some(200_000)`) caps the nodes it creates, which is the nodes it pushes onto the open list, the
root included. One expansion can create any number of nodes, so the second is the bound on how
much a call holds in memory. It bounds a count, not bytes: nodes differ in size. When a node that passed every other check cannot be pushed because the limit is
reached, the call fails with `PlanningFailureKind::NodeLimitReached`, and
`diagnostics().nodes_created()` equals the limit. To allow a larger search, call
`with_max_nodes_created(Some(n))` with a bigger number, or `with_max_nodes_created(None)` to remove
the limit for the call.

`nodes_created()` is reported in every outcome, plan or failure. It is at least
`nodes_expanded()`, it equals the number of `SearchEvent::NodeCreated` events an observer receives,
and it is zero when the goal already held, because no search ran.

Neither node count bounds time, so a domain whose expansions are slow can run far longer than the
caps suggest; set a timeout as above. The timeout and the cancellation token are checked before
each node is expanded and, inside an expansion, before each condition is selected and before each
candidate is examined, so a call stops within the work of one candidate.

`PlanningFailureKind` is a closed enum, so a `match` on it needs an arm for every kind.

`SearchExhausted` means that no plan exists within `max_plan_length`. Under the backward search that
needs `max_selection_revisits` to be `None`, its default. Ruling everything out can take that search
many nodes, or trip a bound first. For a faster "no" from it, set
`with_max_selection_revisits(Some(0))`; `SearchExhausted` then means only that this search found no
plan. See [Selection commitment](../docs/guide/concepts.md#selection-commitment).

A model may state [limits](../docs/guide/concepts.md#limits-what-you-promise-the-planner), which the
planner trusts. A goal that breaks one fails with `SearchExhausted` at once, and `impossible_by()` names
the limit. `LimitBroken` means that a limit is false, and `breach()` says where.

When the planner misses plans you expect, look at the strategy first and then at the way the problem
is written. The [modelling guide](../docs/guide/modelling.md) has both for each type of problem.

### Watching the search

Give the options an observer to see what the search does as it runs. `SearchEvent` is
`#[non_exhaustive]`, so a match on it needs a wildcard arm. Only the backward search reports events,
so name it.

```rust
use std::sync::Arc;

use planter_planner::{PlannerOptions, PlanningStrategy, SearchEvent};

let options = PlannerOptions::default()
    .with_strategy(PlanningStrategy::backward())
    .with_observer(Some(Arc::new(|event: &SearchEvent| match event {
        SearchEvent::ConditionSelected { node, condition, .. } => {
            println!("node {node}: working on {condition}");
        }
        SearchEvent::CandidateRejected { node, reason, .. } => {
            println!("node {node}: rejected a candidate, {reason:?}");
        }
        _ => {}
    })));
```

See [Watching a search](../docs/guide/concepts.md#watching-a-search) for the events and the rules.

### The Planter language

`planter-language` loads the same domain from text and writes a document back as canonical text.
Both are pure: expected failures are values, and neither panics on any input.

```rust
use planter_language::{load, write};
use planter_planner::{PlannerOptions, plan};

let text = "axeAvailable.\n\noperator GetAxe\n    needs axeAvailable\n    adds hasAxe.\n\n?- hasAxe.\n";
let document = load(text).unwrap();
let goal = document.goals()[0].goal();
let outcome = plan(document.state(), document.schemas(), goal, &PlannerOptions::default());
assert_eq!(outcome.unwrap().plan().steps().len(), 1);

// The text is already canonical, so writing the document gives it back.
assert_eq!(write(&document).unwrap(), text);

match load("mature(?tree).") {
    Ok(_) => unreachable!(),
    // `nonGroundFact` at line 1, column 8: a fact must be ground.
    Err(errors) => eprintln!("{}", errors.errors()[0]),
}
```

The public surface is small:

- `load(&str) -> Result<Document, LoadErrors>`. A syntax failure holds the single first error; a
  semantic failure holds every goal-naming, schema-registration and limit error, sorted by position.
  Each `LoadError` has a `LoadErrorKind` from the design's fixed list and a 1-based line and
  column, the column counted in Unicode code points.
- `write(&Document) -> Result<String, WriteError>`. A `WriteError` is `unwritableName`,
  `unwritableVariable`, or `unwritableCost`. Every string constant has a written form.
- A quoted string closes on the line it opens on. Its escapes are `\"`, `\\`, and `\n` (a line
  feed); any other escape is an `invalidEscape`, and a line feed between the quotes is an
  `unterminatedString`. The writer writes a line feed in a quoted string as `\n`.
- `Document::new(state, schemas, goals)` builds a document from values. It rejects a list of goals
  that breaks the goal-naming rule with a `DocumentError`. Each goal is a `NamedGoal`.

Operators can count. This one takes health and ammunition, and needs a round to do it:

```text
operator Shoot(?e)
    needs hp(?e, ?h), ammo(?a), ?h > 0, ?a >= 1
    adds hp(?e, ?h - 3), ammo(?a - 1)
    drops hp(?e, ?h), ammo(?a).

goblinDown ?- hp(goblin, ?h), ?h <= 0.
```

The forward strategies plan with comparisons and sums. `PlanningStrategy::backward()` refuses them with
`StrategyCannotHandleModel`. [Tutorial 06](../docs/guide/tutorials/06-numbers.md) has the whole example,
and `crates/planter-language/tests/loaded_document_plans.rs` plans it.

## Crates

The layering is the same in every port: the unification engine has no dependencies, the fact store
depends only on it, the planner depends on both, and the language depends on all three. No
library depends on the language; only the language server does, and nothing depends on the
server (`crates/planter-language/tests/layering.rs` checks this).

| Crate | Depends on |
|-------|-----------|
| `planter-unification` — unification engine over flat terms | nothing |
| `planter-fact-store` — Prolog-style fact store and immutable fact-set states | `planter-unification` |
| `planter-planner` — the A\* planner, forward and backward | both |
| `planter-language` — load and write the Planter language | all three |
| `planter-language-server` — the Planter language server, a binary ([guide](../docs/guide/language-server.md)) | the language, the planner, the unification engine, and the LSP and EditorConfig crates |

All five share one version (`[workspace.package] version` in `Cargo.toml`) and are always
released together at that version. The language server is not packaged as a crate
(`publish = false`); it ships as binaries.

## Install

GitHub Packages has no Cargo registry, so the crates are not published to a registry at all
(crates.io is deferred — [ADR-0007](../docs/adr/0007-shared-minor-versions-with-per-language-patch-releases.md)
§7). There are two ways to consume a release, and neither needs a token.

### Depend on the release tag (recommended)

Each Rust release is tagged `rust-vX.Y.Z`. Point Cargo at the repository and that tag:

```toml
[dependencies]
planter-planner = { git = "https://github.com/scmccart/Planter", tag = "rust-v0.2.0" }
```

Cargo resolves `planter-planner` at the tagged version, together with the `planter-unification` and
`planter-fact-store` it was released with — the workspace pins its internal dependencies exactly
(`=X.Y.Z`), because the crates of one release are only ever tested against each other. Depend on
`planter-unification` or `planter-fact-store` the same way if you only need a lower layer, or on
`planter-language` to load and write the language as well.

### Take the packaged `.crate` files

Every Rust release also attaches `planter-unification-X.Y.Z.crate`, `planter-fact-store-X.Y.Z.crate`,
`planter-planner-X.Y.Z.crate`, and `planter-language-X.Y.Z.crate` to its GitHub Release, built and verified by
`cargo package --workspace --locked`. Download them from the release page if you need the packaged
form — for a vendoring step or an internal registry of your own.

### The language server

Every Rust release also attaches the `planter-language-server` binaries (Linux x86_64 and aarch64,
statically linked with musl, and Windows x86_64), a `SHA256SUMS` file over them, and the
`install.sh` and `install.ps1` scripts. See the
[language server guide](../docs/guide/language-server.md) to install one and wire it into an
editor.

## Versioning

The Rust crates carry their own version, and it shares MAJOR.MINOR with the .NET and TypeScript
implementations: **`X.Y` is comparable across languages, patch numbers are not.** A fix that
touches only `rust/` releases only Rust, at its own next patch. See
[`docs/guide/versioning.md`](../docs/guide/versioning.md), and `CHANGELOG.md` in this folder for
what each Rust release contains.

## Toolchain

Stable Rust, MSRV **1.85** (edition 2024). `rust-toolchain.toml` pins an exact stable release and
the `rustfmt` and `clippy` components; CI installs whatever it names, so moving to a newer Rust is
an edit to that file alone.

## Gates

Run from this directory (`rust/`):

```bash
cargo build --workspace --locked
cargo test --workspace --locked
cargo clippy --workspace --all-targets --locked -- -D warnings
cargo fmt --all --check
cargo package --workspace --locked
```

These are exactly what `.github/workflows/rust-validation.yml` runs on every PR touching `rust/`,
`corpus/`, or `fixtures/`, and what the release run repeats before anything is tagged.
