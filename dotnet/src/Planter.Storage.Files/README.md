# Planter.Storage.Files

The file-system **adapter** for [`Planter.Storage`](https://www.nuget.org/packages/Planter.Storage):
`FileStateStore`, a single-file, durable, single-writer `IStateStore` implementation. This is the
only Planter storage package that touches `System.IO` — the port package stays IO-free.

```csharp
var opened = await FileStateStore.OpenAsync("world.json");
if (!opened.IsSuccess)
{
    // opened.Error.Kind: IoFailure (lock conflict, permissions, disk) or a StateSerializer
    // validation error (MalformedDocument / UnsupportedFormatVersion / InvalidFact) if the
    // existing file is corrupt.
    return;
}

await using var store = opened.Value;
var result = await store.ApplyAsync(retractions: [at(agent, camp)], assertions: [at(agent, forest)]);
```

## Durability model

Every commit (`ApplyAsync`/`ReplaceAsync`) follows the same write-ahead sequence:

1. Serialize the new state and write it to a `{path}.tmp` sibling file with true async IO.
2. Force it to disk with `FileStream.Flush(true)` (an OS-level fsync) — the write is now durable,
   but not yet visible under the real name.
3. Atomically promote it onto `{path}` with `File.Move(overwrite: true)`. On Windows this is
   `MoveFileEx` with `MOVEFILE_REPLACE_EXISTING` (a same-volume rename); on POSIX platforms it is
   `rename(2)`. Both are atomic at the filesystem level: a crash at any point leaves either the
   complete previous file or the complete new file on disk — never a torn one. Only after the
   promote succeeds does `Current` observe the new state, so a reader can never see a state that
   isn't durable.

`File.Move` was chosen over `File.Replace` specifically because `Replace` requires the destination
to already exist; `FileStateStore.OpenAsync` on a brand-new path needs to create that first file,
which `Move` handles identically to every later replace.

**Whole-file rewrite per batch is the deliberate v1 model** — no append-only log, no incremental
updates. GOAP-scale states (hundreds to low thousands of facts, tens of KB of JSON) make rewrite
cost irrelevant, and the crash-consistency story stays one paragraph long.

**The crash story, end to end:** `OpenAsync` on a truncated or hand-edited file returns the exact
`StateSerializer` validation error (never a half-loaded state); a leftover `.tmp` from a write
interrupted before the promote is stale by construction (a successful commit always consumes it)
and is deleted the next time the path is opened.

## The `.lock` sibling: single-writer, enforced

`OpenAsync` takes an exclusive OS lock on a `{path}.lock` sibling file for the returned store's
entire lifetime (hence `IAsyncDisposable`) — a second `OpenAsync` on the same path, from this
process or another, fails immediately with `StorageErrorKind.IoFailure` naming the conflict rather
than risking two writers corrupting one file. `DisposeAsync` releases the lock (and deletes the
lock file) so a subsequent `OpenAsync` on that path succeeds. Within one already-open store,
concurrent `ApplyAsync`/`ReplaceAsync` callers are serialized by an async-aware mutex, so a host
writing from multiple call sites gets sequential batches rather than corruption.

## What `IoFailure` covers

`StorageErrorKind.IoFailure` is this adapter's catch-all for environmental IO trouble, always
carrying the underlying exception's message: a lock conflict on `OpenAsync`, permission errors,
disk-full conditions, or any other `IOException`/`UnauthorizedAccessException` raised at an IO call
site. It is never produced by validation (that is a `StateSerializer` error kind instead) and never
masks a genuine `OperationCanceledException` — cancellation is a distinct outcome, observed only
before a write's commit point, and always throws rather than returning a `Result`.
