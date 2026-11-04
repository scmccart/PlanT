# persistent-storage Specification

## Purpose
Pluggable persistence for world state: a backend-agnostic storage contract, a documented serialization format, and atomic state updates, so long-running applications can carry facts across restarts.

## Requirements

### Requirement: Storage backend is pluggable
The system SHALL separate where state lives from how planning works, offering in-memory storage, file-based storage, and a contract a host can implement for its own backend.

#### Scenario: Backend choice
- **WHEN** a user selects the in-memory, file-based, or a custom backend
- **THEN** each works through the same storage contract

#### Scenario: Planning logic unchanged
- **WHEN** the storage backend is swapped
- **THEN** no change is needed to planning logic, schemas, or queries

### Requirement: States round-trip through a documented format
The system SHALL serialize a state and deserialize it into an equal state with the same facts and query results, in a documented format that is stable across library versions or fails loudly with a migration-worthy error.

#### Scenario: Round trip
- **WHEN** a state is serialized and then deserialized
- **THEN** the result is equal to the original and answers queries identically

#### Scenario: Unsupported format version
- **WHEN** persisted data carries an unsupported format version
- **THEN** deserialization fails with a clear, migration-worthy error

### Requirement: Deserialization rejects bad input
Deserialization SHALL validate its input and reject corrupt or non-ground data with clear errors as failure values, never producing a silently wrong state.

#### Scenario: Corrupt or non-ground data
- **WHEN** the input is corrupt or contains non-ground facts
- **THEN** deserialization returns a failure describing what is wrong

### Requirement: Batches persist atomically
A batch of assertions and retractions SHALL persist atomically so that, after a crash or failure, the stored state reflects all of the batch or none of it, and concurrent readers SHALL see a consistent snapshot during an update.

#### Scenario: Failure mid-batch
- **WHEN** a failure or crash occurs while persisting a batch
- **THEN** the stored state is either entirely the prior state or entirely the updated state

#### Scenario: Reader during update
- **WHEN** a reader loads state while an update is in progress
- **THEN** it sees a consistent snapshot
