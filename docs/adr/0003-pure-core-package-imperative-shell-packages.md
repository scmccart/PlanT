# 3. Pure core package; imperative shells ship as separate packages

Date: 2026-07-06

## Status

Accepted

## Context

PlanT's core follows [functional core, imperative
shell](../reference/imperative-shell-functional-core.md) at the code level: the unification
engine, fact store, operator layer, planner, and plan values are pure computation over immutable
values, and the `PlanT` package carries zero runtime package dependencies. Everything in it can
be exercised deterministically, is thread-safe by construction, and throws only for bugs and
argument violations.

The persistent storage epic (Epic 08) introduces the library's first genuinely imperative
component: file IO, OS file locks, durability guarantees, `IoFailure` outcomes caused by the
environment rather than by code. That raised a packaging question: does storage live inside the
`PlanT` package as a namespace, or beside it as a separate package? Inside is one install and one
version number; but it means the core package acquires IO failure modes, `IAsyncDisposable`
lifetimes, and platform-sensitive behavior (filesystem atomicity, lock semantics) — and the
statement "the PlanT package is pure computation" stops being checkable at the package boundary.

## Decision

FCIS is adopted at **package granularity**, not just code granularity:

1. **The `PlanT` package is the functional core and contains no IO.** No file system, no
   network, no clock reads beyond the injected `TimeProvider`, no OS handles. Its only expected
   failures are domain results (`SchemaValidationErrors`, `PlanningFailure`, simulation/validation
   outcomes).
2. **Anything that touches the outside world ships as sibling packages** that reference the
   core, split along the **port/adapter** line: the port package carries the contract and any
   pure machinery (Epic 08: `PlanT.Storage` with `IStateStore`, `StateSerializer`, and the
   zero-IO `InMemoryStateStore`), and each backend is its own adapter package (Epic 08:
   `PlanT.Storage.Files` with `FileStateStore`; future backends as `PlanT.Storage.{Backend}`).
   Hosts implementing custom backends reference only the port. Any future shell — hosting or
   diagnostics integrations — follows the same pattern rather than growing the core.
3. **The boundary is enforced, not aspirational**: architecture tests assert that `PlanT` never
   references a shell package, and that within a shell package the pure parts (e.g.
   `StateSerializer`) stay free of IO namespaces.

## Consequences

**Positive:**

- "Zero dependencies, pure computation" is a package-level contract a consumer can verify from
  the package listing, not a claim about internal discipline. Hosts that only plan in memory
  never install IO code.
- Shell packages can evolve on their own cadence (new backends, breaking storage-format
  changes) without forcing a core version bump, and vice versa.
- The layering rules stay mechanical: core packages may not reference shell packages, enforced
  in `PlanT.ArchitectureTests` alongside the existing namespace layering.

**Negative / risks:**

- More packaging surface: each shell is another csproj, test project, package listing, and
  release artifact to maintain (Epic 07's metadata and Public API analyzer conventions apply to
  each).
- Discovery friction: a newcomer looking for persistence in the `PlanT` package won't find it;
  documentation must point across packages.
- Granularity judgment calls remain: small host-facing seams that are *pure* (like plan values)
  stay in core; the test is "does it perform IO or hold OS resources", and borderline cases need
  a decision at design time.
