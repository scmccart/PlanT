# Proposal: Persistent Storage Abstraction

> Formerly Epic 08. Archived as Implemented (2026-07-07).

## Why

Delivers pluggable persistence for world state, so long-running applications can carry facts
across restarts and sessions. This is the lowest-priority change in the set: the in-memory store
(`fact-store`) is complete without it, and nothing in the planner depends on it. Depends on `fact-store`.

## What Changes

### Feature: Storage Backend Abstraction

Separates where state lives from how planning works.

- As a user, I can choose in-memory storage for ephemeral planning scenarios with zero setup
- As a user, I can choose file-based storage for simple persistence needs
- As a user, I can supply my own backend (e.g. database-backed) by implementing the storage
  contract
- As a developer, swapping the storage backend requires no changes to planning logic, schemas,
  or queries — the planner and store API are backend-agnostic

### Feature: State Serialization

Round-trips states through a durable, documented format.

- As a user, I can serialize a state and later deserialize it into an equal state — same facts,
  same query results
- As a developer, the serialization format is documented and stable across library versions, so
  persisted states survive upgrades or fail loudly with a migration-worthy error
- As a developer, deserialization validates its input and rejects corrupt or non-ground data
  with clear errors rather than producing a silently wrong state

### Feature: Atomic State Updates

Guarantees persisted state never lands half-written.

- As a user, a batch of assertions and retractions persists atomically: after a crash or
  failure, the stored state reflects either all of the batch or none of it
- As a developer, concurrent readers see a consistent state snapshot while an update is in
  progress

## Capabilities

### New Capabilities

- `persistent-storage`: the storage backend abstraction, state serialization, and atomic state updates

### Modified Capabilities

None.

## Impact

New `PlanT.Storage` (contract, serializer, in-memory store) and `PlanT.Storage.Files` (file-backed store) packages, a sibling graph the core never references (ADR-0003). The planner and fact store are untouched.
