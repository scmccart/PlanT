# Tasks: Persistent Storage Abstraction

> Formerly Epic 08's implementation plan. All tasks complete. Proposal: [proposal.md](proposal.md); design: [design.md](design.md).

---

## Overview

Pure before imperative: the serializer is a pure function pair with no IO and lands first with
its full round-trip/rejection matrix and the version-1 golden file. The contract and its
in-memory reference implementation come next — `InMemoryStateStore` is the executable
specification the shared contract suite is written against — so that when `FileStateStore`
arrives it has both a serializer and a conformance suite waiting for it. Packaging and
architecture enforcement close the epic. Every task keeps the verification gates green.

---

## Verification Gates

Every task must leave the following passing before it is committed:

- `dotnet build PlanT.slnx`
- `dotnet test PlanT.slnx`
- `dotnet format PlanT.slnx --verify-no-changes`

---

## 1. `PlanT.Storage` port project and the state serializer

- [x] 1.1 Create `src/PlanT.Storage` — the **port** package (references `PlanT`, zero package
  dependencies, no IO, `dotnet-packaging-and-docs`'s packaging conventions from day one) — and
  `tests/PlanT.Storage.Tests`, both in `PlanT.slnx`. Implement `StorageError`/`StorageErrorKind` and `StateSerializer`: `Serialize` (pure, total —
  the `format`/`version: 1` header and typed-arg fact encoding `s`/`i`/`f`/`b`) and
  `Deserialize` returning `Result<State, StorageError>` with full validation (well-formed JSON,
  known version, ground flat facts, known type tags, finite doubles, non-empty functors — each
  violation naming the offending fact index and field). Done: the round-trip matrix passes
  (`Deserialize(Serialize(s)) == s` for every constant type, zero-arity, large states, plus
  equal `Match` results), the rejection matrix produces the exact error kinds with positioned
  messages, and the checked-in version-1 golden file deserializes.

## 2. `IStateStore` contract and `InMemoryStateStore`

_Depends on: 1_

- [x] 2.1 Implement `IStateStore : IAsyncDisposable` (synchronous `Current` snapshot;
  `ApplyAsync`/`ReplaceAsync` as `ValueTask<Result<State, StorageError>>` with
  `CancellationToken`) and `InMemoryStateStore` with synchronous `ValueTask` completion and
  `Interlocked`/lock single-writer semantics. Write the **shared contract test suite** (an
  abstract class parameterized by store factory): `ApplyAsync` semantics match `State.Apply`;
  `ReplaceAsync`; sequential batches under concurrent writers; reader-snapshot consistency
  under a concurrent writer (stress test in the spirit of `StateConcurrencyTests`);
  cancellation observed before the commit point leaves the old state intact. Done: the
  in-memory store passes the whole suite and its operations report `ValueTask.IsCompleted`.

## 3. `PlanT.Storage.Files` adapter — `FileStateStore`

_Depends on: 1, 2_

- [x] 3.1 Create `src/PlanT.Storage.Files` — the **file-system adapter** package (references
  `PlanT.Storage`; the only storage project that touches `System.IO`) — and implement
  `FileStateStore.OpenAsync` (load-and-validate or initialize empty; exclusive
  `.lock` sibling held for the store's lifetime; stale `.tmp` cleanup) and its
  `ApplyAsync`/`ReplaceAsync`: serialize to `{path}.tmp` with true async IO, `Flush(true)`,
  atomic `File.Replace`/`File.Move`, then publish `Current`; concurrent callers serialized by
  an async-aware mutex; IO exceptions caught at the IO call site and returned as
  `IoFailure` results. Done: the shared contract suite passes against the file store; the
  kill-point simulation (stop before replace via the internal test seam) reloads the old state;
  a second `OpenAsync` on a locked path fails with `IoFailure`; a corrupt file yields its exact
  validation error; `Flush(true)`-before-replace is observable via the seam.

## 4. Packaging and architecture enforcement

_Depends on: 3_

- [x] 4.1 Finish both new packages: metadata per `dotnet-packaging-and-docs` conventions (ids `PlanT.Storage` and
  `PlanT.Storage.Files`, XML docs under CS1591-as-error, Public API analyzer with seeded
  surface files per project, packaged READMEs — the port's documents the serialization format
  and the contract semantics; the adapter's documents durability and the single-writer lock),
  extend the PR-validation pack step to all three packages, and add the architecture rules:
  `PlanT` never references either storage package (ADR-0003); `PlanT.Storage.Files` depends on
  `PlanT.Storage`, never the reverse; only the adapter touches `System.IO` — the port
  (including `StateSerializer` and `InMemoryStateStore`) stays IO-free. Done: all packages
  pack warning-clean in CI and the new ArchUnitNET rules pass (with the one-time test-the-test
  violation check).

---

## Notes

- Non-negotiable design decisions: async-from-the-start contract with a synchronous `Current`;
  whole-file rewrite per batch (no journaling — a backend evolution if `benchmarking-and-performance`-style evidence
  ever demands it); the `.lock` sibling is kept; cancellation of a store write throws
  `OperationCanceledException` per ADR-0002's decision rule (host-initiated IO — unlike the
  planner), and is only observed before the atomic replace so state can never tear.
- The golden-file test from Task 1 is the format-stability canary: changing the writer without
  bumping the version must break it. Treat a red golden test as a design conversation, not a
  file to regenerate.
- `System.Text.Json` is BCL on net10.0 — both storage packages stay at zero package
  dependencies (the adapter's only reference is the port); the pack smoke test should assert
  it for both.
- The port/adapter split is the resolved shape of design Open Question 1: custom backends
  reference only `PlanT.Storage`; future adapters follow the `PlanT.Storage.{Backend}` naming
  pattern.
- This epic depends only on `fact-store` and the `dotnet-packaging-and-docs` packaging conventions; it can be scheduled
  independently of `regressive-planner` through `scenario-test-corpus` if priorities shift (it is the lowest-priority epic in the set).
