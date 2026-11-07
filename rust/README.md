# PlanT (Rust)

The Rust port of PlanT: a lifted backward (regressive) A\* planner over a Prolog-style fact store.
It implements the same language-agnostic design as the .NET implementation (`dotnet/`) — see
[`docs/designs/planner.md`](../docs/designs/planner.md) and
[ADR-0004](../docs/adr/0004-multi-language-implementations-in-one-repository.md) — and passes the
same shared scenario corpus ([`corpus/`](../corpus/)), which is the behavioral contract every port
is judged against.

This workspace covers the shared design's current scope: unification, the fact store, operator
schemas and goals, the regressive planner (step reuse, reuse-aware condition selection, the
complete clobber check with disequality constraints, and the optional `branch_over_tied_conditions`
widening), plan values with simulate and validate, and full corpus conformance.

## Usage

```rust
use std::time::Duration;

use plant_fact_store::State;
use plant_planner::{Goal, OperatorSchema, PlannerOptions, SchemaSet, plan};
use plant_unification::{Fact, GroundFact};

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

The default iteration cap (20,000 nodes) counts nodes, not time, so a domain whose expansions are
slow can run far longer than the cap suggests; set a timeout as above.

## Crates

The layering is the same in every port: the unification engine has no dependencies, the fact store
depends only on it, and the planner depends on both.

| Crate | Depends on |
|-------|-----------|
| `plant-unification` — unification engine over flat terms | nothing |
| `plant-fact-store` — Prolog-style fact store and immutable fact-set states | `plant-unification` |
| `plant-planner` — the regressive A\* planner | both |

All three share one version (`[workspace.package] version` in `Cargo.toml`) and are always
released together at that version.

## Install

GitHub Packages has no Cargo registry, so the crates are not published to a registry at all
(crates.io is deferred — [ADR-0007](../docs/adr/0007-shared-minor-versions-with-per-language-patch-releases.md)
§7). There are two ways to consume a release, and neither needs a token.

### Depend on the release tag (recommended)

Each Rust release is tagged `rust-vX.Y.Z`. Point Cargo at the repository and that tag:

```toml
[dependencies]
plant-planner = { git = "https://github.com/scmccart/PlanT", tag = "rust-v0.2.0" }
```

Cargo resolves `plant-planner` at the tagged version, together with the `plant-unification` and
`plant-fact-store` it was released with — the workspace pins its internal dependencies exactly
(`=X.Y.Z`), because the crates of one release are only ever tested against each other. Depend on
`plant-unification` or `plant-fact-store` the same way if you only need a lower layer.

### Take the packaged `.crate` files

Every Rust release also attaches `plant-unification-X.Y.Z.crate`, `plant-fact-store-X.Y.Z.crate`,
and `plant-planner-X.Y.Z.crate` to its GitHub Release, built and verified by
`cargo package --workspace --locked`. Download them from the release page if you need the packaged
form — for a vendoring step or an internal registry of your own.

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
