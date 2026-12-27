# Spec Delta

## ADDED Requirements

### Requirement: A bound tripped inside an expansion ends the events
When a call ends on cancellation, the timeout, or the created-node limit tripped inside an expansion, the events delivered SHALL be the first events of the same search run without that bound, in the same order, and no event SHALL follow the point where the bound tripped. The documentation SHALL say that the last selection of such a call may be missing candidates.

#### Scenario: Created-node limit
- **WHEN** the shared trace fixture that plans `firewood-basic` with a created-node limit of 4 is run
- **THEN** the events are the first twelve events of the `firewood-basic` trace, ending with the selection of `axeAvailable` at node 3

#### Scenario: Cancelled from inside an event
- **WHEN** an observer triggers cancellation during a node-created event that is not the last event of its expansion
- **THEN** that event is the last one delivered and the call returns the cancelled failure

#### Scenario: Reading the last selection
- **WHEN** a host reads the observer documentation
- **THEN** it says that a selection with nothing after it means nothing could supply the condition, unless it is the last selection of a call that ended on cancellation, the timeout, or the created-node limit

### Requirement: Node-creation events equal nodes created
The number of node-creation events an observer receives SHALL equal the nodes-created diagnostic of the outcome, however the call ends.

#### Scenario: Counts agree on a plan
- **WHEN** each shared trace fixture is run
- **THEN** the node-creation events received equal the outcome's nodes created

#### Scenario: Counts agree at the limit
- **WHEN** an observed call ends on the created-node limit
- **THEN** the node-creation events received equal the limit
