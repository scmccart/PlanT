# Planter.Storage

The storage **port**: the `IStateStore` contract, the documented `plant-state` JSON serialization
format, and the zero-IO `InMemoryStateStore` reference implementation. This package carries zero
runtime package dependencies and performs no IO of its own — persistence backends are separate
adapter packages (`Planter.Storage.Files` for the file system; future backends follow the same
`Planter.Storage.{Backend}` naming pattern). A host implementing a custom backend needs only this
package.

## The contract

```csharp
public interface IStateStore : IAsyncDisposable
{
    State Current { get; }

    ValueTask<Result<State, StorageError>> ApplyAsync(
        IEnumerable<GroundFact> retractions, IEnumerable<GroundFact> assertions,
        CancellationToken cancellationToken = default);

    ValueTask<Result<State, StorageError>> ReplaceAsync(
        State state, CancellationToken cancellationToken = default);
}
```

- **`Current` is a synchronous, non-blocking snapshot read.** Because `State` is already an
  immutable value, a consistent read while a write is in flight costs one reference read — there
  is nothing to lock and nothing to await.
- **Writes are atomic and async from the start.** `ApplyAsync` computes
  `(Current − retractions) ∪ assertions` via `State.Apply`, durably commits it, then publishes the
  result as the new `Current`. `ReplaceAsync` wholesale-overwrites instead. Concurrent callers on
  one store instance are serialized into sequential batches — a batch never interleaves with or
  loses another.
- **Cancellation throws, not a `Result`.** A store write is host-initiated IO, not a bounded
  search, so a canceled `CancellationToken` surfaces as `OperationCanceledException` — the
  opposite of the planner's `Cancelled` failure value (see
  [ADR-0002](https://github.com/scmccart/Planter/blob/main/docs/adr/0002-bounded-search-exits-are-failure-values.md), decision rule 3).
  Cancellation is only ever observed *before* a write's commit point; once a batch begins
  committing it always lands complete, so a canceled write can never tear the state.
- **`InMemoryStateStore`** implements the same contract with zero IO and synchronous `ValueTask`
  completion, so callers on a hot path (game loops) pay no async tax. It is also the contract's
  executable specification: the shared contract test suite runs against it first, then again,
  unmodified, against every durable backend.

## The serialization format

`StateSerializer.Serialize`/`Deserialize` convert a `State` to and from a versioned JSON document:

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

Each argument is tagged with a single-letter key naming its constant type, mapping one-to-one onto
Planter's `Constant` hierarchy:

| Tag | Constant type    | JSON value           |
|-----|-------------------|-----------------------|
| `s` | `StringConstant`  | a JSON string         |
| `i` | `LongConstant`    | a JSON integer        |
| `f` | `DoubleConstant`  | a JSON number         |
| `b` | `BoolConstant`    | a JSON boolean        |

Explicit typed args exist because the format optimizes for unambiguous, stable persistence rather
than human authoring — a corpus-style string like `count(3)` cannot distinguish long `3` from
double `3.0` without re-lexing rules that would themselves become format-stability hazards.

**Deserialization validates everything** crossing the process edge: well-formed JSON, the
`format`/`version`/`facts` header, every fact's functor, every argument's known type tag, and
every argument's value: a functor or an `s` value that is blank (empty or whitespace only, which
the term model rejects) is an `InvalidFact`, and so is an `f` value that is not finite. A `State` returned by `Deserialize` is as trustworthy as one built in
process — callers never need to re-check it. Every violation is reported as a `StorageError`
naming the offending fact's index and field, with a message stating what is wrong and then how to
act.

## Version and migration policy

The `format`/`version` header is the migration seam. `Serialize` always writes the current
version; `Deserialize` fails loudly with `StorageErrorKind.UnsupportedFormatVersion` (naming the
found and supported versions) on any version it does not recognize — silent reinterpretation of an
old or newer document is forbidden by rule. A future format change bumps the version and adds an
explicit upgrade path rather than guessing at compatibility.
