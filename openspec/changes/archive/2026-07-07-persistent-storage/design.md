# Design: Persistent Storage Abstraction

> Formerly Epic 08's technical design. Archived as Implemented (2026-07-07). Written 2026-07-06.

---

## Context

See [proposal.md](proposal.md) for motivation. This design depends only on `fact-store`: persistence wraps the immutable `State`. The planner is untouched by
design — it takes `State` values and neither knows nor cares where they came from, so the
"backend-agnostic planning" criterion is satisfied by the existing architecture rather than by
new abstraction inside the core.

---

## Goals

- A storage contract (`IStateStore`) a host can implement for any backend, with two shipped
  implementations: in-memory (zero setup) and file-based (simple durable persistence). The
  contract is **async from the start** (`ValueTask`-based writes), so database/server backends
  fit without a v2 contract; snapshot reads stay synchronous.
- A documented, versioned JSON serialization for `State` that round-trips to an equal state
  (same facts, same query results), rejects corrupt or non-ground input with clear errors, and
  fails loudly with a migration-worthy error on unknown format versions.
- Atomic batch updates: a batch of retractions and assertions lands entirely or not at all, even
  across a crash; concurrent readers always see a consistent snapshot.
- All of it outside the core package, split along the port/adapter line into **two packages**:
  `PlanT.Storage` is the port — `IStateStore`, `StorageError`, the documented `StateSerializer`
  format, and the zero-IO `InMemoryStateStore` reference implementation; `PlanT.Storage.Files`
  is the file-system adapter (`FileStateStore`). A host implementing a custom backend references
  only the port package, and future adapters follow the `PlanT.Storage.{Backend}` naming
  pattern. The core's zero-dependency, pure-value character stays intact.

## Non-Goals

- Plan or schema serialization — states only; schemas are code (cost functions cannot serialize)
  and plans are `plan-values-and-execution-support` values a host can persist by its own means if needed.
- A database backend — the contract admits one (that is the point), but PlanT ships none.
- Multi-writer coordination, distributed consistency, or cross-process locking — one writer per
  store instance is the documented contract; hosts needing more bring their own backend.
- History/versioning of states (undo, time travel) — the store holds *the current* state.
- A parallel synchronous contract — game-loop hosts that want sync semantics use the
  synchronously-completing `InMemoryStateStore` or block on the file store's small writes;
  a dedicated sync interface would double the surface for no new capability.

---

## Architecture Overview

Following functional-core-imperative-shell: the port package (`PlanT.Storage`) is itself
IO-free — the contract, the pure serializer, and the in-memory reference implementation; actual
IO lives only in the adapter package (`PlanT.Storage.Files`). The adapter is PlanT's first
imperative-shell component, which is exactly why neither package is part of the core.

| Project / Module | Role in this epic |
|------------------|-------------------|
| `src/PlanT.Storage/` (new project → `PlanT.Storage` NuGet package) | The **port**: `IStateStore`, `StorageError`, `StateSerializer`, `InMemoryStateStore`. References `PlanT`. |
| `src/PlanT.Storage.Files/` (new project → `PlanT.Storage.Files` NuGet package) | The **file-system adapter**: `FileStateStore`. References `PlanT.Storage`. |
| `src/PlanT/` | Untouched. |
| `tests/PlanT.Storage.Tests/` (new) | Serialization round-trip/rejection matrix, the shared contract suite, atomicity (including crash simulation), concurrency. References both storage projects. |
| `tests/PlanT.ArchitectureTests/` | New rules: nothing in `PlanT` may depend on either storage package; `PlanT.Storage.Files` may depend on `PlanT.Storage`, never the reverse. |
| `.github/workflows/pr-validation.yml` | Pack step extends to the two new packages. |

Cross-cutting: `System.Text.Json` is BCL on net10.0, so `PlanT.Storage` also carries **zero
package dependencies**. `dotnet-packaging-and-docs`'s packaging conventions (metadata, Public API analyzer, XML
docs) apply to the new project from day one.

---

## Key Types and Interfaces

### New Types

| Type | Kind | Namespace | Purpose |
|------|------|-----------|---------|
| `IStateStore` | interface | `PlanT.Storage` (port) | The backend contract: snapshot read + atomic batch update. |
| `InMemoryStateStore` | sealed class | `PlanT.Storage` (port) | Ephemeral zero-IO store; also the reference semantics for the contract. |
| `FileStateStore` | sealed class | `PlanT.Storage.Files` (adapter) | Single-file durable store with atomic replace. |
| `StateSerializer` | static class | `PlanT.Storage` (port) | Pure `State` ⇄ JSON (`Serialize`, `Deserialize`) — the documented interchange format, reusable by custom backends. |
| `StorageError` | sealed record | `PlanT.Storage` (port) | Expected failure value: kind + detail + optional inner exception message. |
| `StorageErrorKind` | enum | `PlanT.Storage` (port) | `MalformedDocument`, `UnsupportedFormatVersion`, `InvalidFact`, `IoFailure`. |

### Type sketches

```csharp
public interface IStateStore : IAsyncDisposable
{
    /// Consistent snapshot — an immutable State; synchronous, never blocks behind a writer.
    State Current { get; }

    /// Atomically replace the state: all-or-nothing durable effect, then Current observes it.
    ValueTask<Result<State, StorageError>> ApplyAsync(
        IEnumerable<GroundFact> retractions, IEnumerable<GroundFact> assertions,
        CancellationToken cancellationToken = default);

    /// Overwrite with a full state (initial load, host-side rebuild).
    ValueTask<Result<State, StorageError>> ReplaceAsync(
        State state, CancellationToken cancellationToken = default);
}

public static class StateSerializer
{
    public static string Serialize(State state);                       // pure, total
    public static Result<State, StorageError> Deserialize(string json); // pure, validating
}

public sealed class FileStateStore : IStateStore
{
    public static ValueTask<Result<FileStateStore, StorageError>> OpenAsync(
        string path, CancellationToken cancellationToken = default);   // loads or initializes
}
```

The serialized document (format contract, documented in the package README):

```json
{
  "format": "plant-state",
  "version": 1,
  "facts": [
    { "functor": "at", "args": [{ "s": "agent" }, { "s": "camp" }] },
    { "functor": "count", "args": [{ "i": 3 }] },
    { "functor": "axeAvailable", "args": [] }
  ]
}
```

Constants are typed by single-letter key — `s` string, `i` long, `f` double, `b` bool — mapping
one-to-one onto `unification-engine`'s constant hierarchy.

### Design decisions

1. **The contract is snapshot-read plus atomic-apply, nothing more.** `Current` returns the
   immutable `State` the store last committed — because `State` is already an immutable snapshot,
   "concurrent readers see a consistent state while an update is in progress" costs one volatile
   reference read; there is nothing to lock and nothing to await on the read path. `ApplyAsync`
   computes `(current − retractions) ∪ assertions` via `State.Apply` (`fact-store`), makes it durable,
   then publishes the new reference. Queries, planning, simulation all keep working on plain
   `State` values — the epic's "no changes to planning logic" criterion needs no adapter code.

   **Writes are async from the start** (`ValueTask`-based, `CancellationToken`-accepting):
   durable writes are IO, and a contract that pretends otherwise forces database backends into
   sync-over-async from day one. `InMemoryStateStore` completes synchronously (a `ValueTask`
   costs nothing on the synchronous path), so game-loop hosts using it pay no async tax; the
   file store uses true async file IO. Cancellation is observed only *before* the atomic
   replace step — once the replace begins the batch lands complete, so cancellation can never
   produce a torn state; a cancelled write surfaces as `OperationCanceledException` per .NET
   convention (unlike the planner, a store write is host-initiated IO, not a bounded search).

2. **Serialization is structured JSON, not the corpus term syntax.** The `scenario-test-corpus` compact strings
   optimize for human authoring; a persistence format optimizes for unambiguous typing and
   stability — `count(3)` as a string cannot distinguish long `3` from double `3.0` without
   re-lexing rules that then become format-stability hazards. Explicit typed args make every
   value round-trip exactly. The `format`/`version` header is the migration seam: unknown
   version ⇒ `UnsupportedFormatVersion` naming found-vs-supported (the epic's "fail loudly with
   a migration-worthy error"); any future format change bumps the version and adds an upgrade
   path — silent reinterpretation is forbidden by rule.

3. **Deserialization validates everything** (the make-illegal-states boundary for data crossing
   the process edge): well-formed JSON, known version, every fact ground and flat, every
   constant tag known, finite doubles, non-empty functors — each violation an `InvalidFact` /
   `MalformedDocument` error naming the offending fact index and field. A `State` obtained from
   `Deserialize` is as trustworthy as one built in process; consumers never re-check.

4. **File atomicity is write-to-temp + flush + atomic replace.** `FileStateStore.ApplyAsync`
   serializes the new state to `{path}.tmp`, flushes to disk (`FileStream.Flush(true)`), then
   `File.Replace`/`File.Move(overwrite)` onto the target — on every mainstream OS/filesystem the
   replace is atomic, so a crash leaves either the old complete file or the new complete file,
   never a torn one (the epic's all-or-nothing story). Only after the replace succeeds does
   `Current` change, so readers can never observe a state that isn't durable. A leftover `.tmp`
   on `OpenAsync` is stale by construction and deleted.

5. **Whole-file rewrite per batch is the deliberate v1 durability model** — no append-only log,
   no incremental updates. GOAP-scale states (10²–10³ facts, a few tens of KB of JSON) make
   rewrite cost irrelevant, and the crash-consistency story stays one sentence long. If `benchmarking-and-performance`
   ever shows persistence hot paths, journaling is a backend evolution behind the same
   interface.

6. **Single writer per store; enforced, not assumed.** `FileStateStore.OpenAsync` takes an
   exclusive OS file lock on a `.lock` sibling for the store's lifetime (hence
   `IAsyncDisposable`); a second `OpenAsync` on the same path fails with `IoFailure` naming the
   conflict. `ApplyAsync` itself serializes concurrent callers (an async-aware mutex, e.g.
   `SemaphoreSlim(1,1)`) so a host writing from two threads gets sequential batches rather than
   corruption. `InMemoryStateStore` implements the same semantics with `Interlocked`/lock and
   synchronous `ValueTask` completion — it is the executable specification of the contract, and
   the contract test suite runs against both implementations.

7. **Errors are railway values; exceptions stay host bugs.** IO failures (permissions, disk
   full, lock conflicts) are *expected* in a persistence layer, so they surface as
   `StorageError{IoFailure}` results with the underlying message, per the repo's ROP convention
   — a host retries, falls back, or reports; nothing throws for environment trouble. Null
   arguments and use-after-dispose throw, as everywhere else in the repo.

---

## Data Flow / Sequence

### Use Case: Long-running host across a restart

1. Startup: `await FileStateStore.OpenAsync("world.json")` → loads and validates, or
   initializes empty; host plans against `store.Current`.
2. World changes: `await store.ApplyAsync(retractions: [at(agent, camp)], assertions:
   [at(agent, forest)])` — temp write, flush, atomic replace, reference publish; result carries
   the new `State`.
3. Crash at any point: on restart, `OpenAsync` finds either the pre-batch or post-batch file,
   both complete; validation confirms integrity.

### Use Case: Reader during a write

1. Thread A begins `ApplyAsync` (serializing to temp). Thread B reads `store.Current` → gets
   the previous `State`, fully consistent, and can plan/query on it indefinitely — it is a value.
2. A's replace lands; B's *next* read of `Current` sees the new state.

### Use Case: Corrupt file

1. `OpenAsync` on a truncated/hand-edited file → `MalformedDocument` (or `InvalidFact` with
   index) result — never a half-loaded state; the host decides (restore backup, start empty,
   alert).

---

## Error Handling Strategy

- **New error cases**: `StorageError` with the four-kind enum, returned via `Result` from
  `OpenAsync`, `ApplyAsync`, `ReplaceAsync`, `Deserialize`.
- **Error production boundaries**: `StateSerializer.Deserialize` creates validation errors;
  store implementations create `IoFailure` (wrapping caught IO exceptions at the IO call site —
  the only place PlanT catches exceptions, because there they are expected environment outcomes,
  not bugs). `Serialize` is total on valid `State` and returns plainly.
- **User-visible failures**: messages follow the `operator-schemas-and-goals` pattern — what is wrong, then how to
  act: `"world.json: fact[2] argument 1 has unknown type tag 'x'; the file is corrupt or written
  by a newer PlanT.Storage — restore from backup or migrate."`

---

## Testing Approach

- **Unit tests** (`PlanT.Storage.Tests`):
  - **Round-trip matrix**: every constant type, zero-arity facts, large states — `Deserialize(Serialize(s)) == s`
    (`fact-store`'s structural equality is the oracle) and equal query results via `Match` samples.
  - **Rejection matrix**: malformed JSON, wrong `format`, future `version`, unknown type tag,
    non-flat/non-ground fact documents, NaN double — each yields its exact error kind and names
    the offending element; no partially-built state observable.
  - **Contract suite run against both stores** (shared abstract test class): `ApplyAsync`
    semantics match `State.Apply`; `ReplaceAsync`; single-writer lock behavior; reader-snapshot
    behavior under a concurrent writer (stress test in the spirit of `StateConcurrencyTests`);
    `InMemoryStateStore` operations complete synchronously (`ValueTask.IsCompleted`);
    cancellation before the replace step aborts cleanly with the old state intact.
  - **Atomicity/crash**: kill-point simulation — run the temp-write path but stop before the
    replace (via an internal test seam or by inspecting the directory mid-operation), then
    `OpenAsync` again and assert the old state loads; leftover `.tmp` cleanup; `Flush(true)`
    called before replace (observable via the seam).
  - **Format stability**: a checked-in `version: 1` golden file must always deserialize — the
    cross-version compatibility canary; changing the writer without bumping the version breaks
    this test.
- **Architecture tests**: `PlanT` must not reference either storage package;
  `PlanT.Storage.Files` depends on `PlanT.Storage`, never the reverse; only the adapter package
  touches the OS-touching `System.IO` types — the port package (including `StateSerializer` and
  `InMemoryStateStore`) stays IO-free. *(Implementation refinement: the enforced rule names the
  actual OS-touching types — `File`, `Directory`, `FileStream`, etc. — rather than the whole
  `System.IO` namespace, because `StateSerializer` legitimately uses `MemoryStream` as a pure
  in-memory buffer; the namespace is a BCL grouping convention, not itself an IO boundary.)*

---

## Open Questions

Decisions that must be made before or during implementation. Every row must be `Resolved` (with
the decision recorded) or `Deferred` (with a note) before this design can be approved.

| # | Question | Status |
|---|----------|--------|
| 1 | **Separate `PlanT.Storage` package vs. a namespace inside `PlanT`?** | Resolved — **separate, and split along the port/adapter line**: `PlanT.Storage` (port: contract, errors, serializer, in-memory reference) + `PlanT.Storage.Files` (file-system adapter). Custom backends reference only the port; future adapters follow `PlanT.Storage.{Backend}`. Core stays pure/zero-IO (FCIS at package granularity, ADR-0003). |
| 2 | **Sync or async contract?** | Resolved — **async from the start**: `ValueTask`-based writes with `CancellationToken`; `Current` stays a synchronous snapshot read; `InMemoryStateStore` completes synchronously so game loops pay no async tax. |
| 3 | **`FileStateStore` lock file** (decision 6)? | Resolved — **keep the lock**: exclusive `.lock` sibling for the store lifetime; a second open fails loudly instead of silently corrupting. |
