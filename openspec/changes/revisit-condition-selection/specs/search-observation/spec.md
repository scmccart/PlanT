# Spec Delta

## ADDED Requirements

### Requirement: Each later pass is announced
When a search starts a pass after its first, the planner SHALL report a pass-started event carrying that pass's revisit limit and its share of the iteration cap, before the pass's root is reported. The first pass SHALL be reported exactly as a search was reported before passes existed, with no pass-started event.

#### Scenario: A search that ends in its first pass
- **WHEN** an observed search finds a plan in its first pass
- **THEN** no pass-started event is delivered, and the events are those of the same search with `maxSelectionRevisits` 0

#### Scenario: A search that goes to a second pass
- **WHEN** the first pass ends without a plan and the search goes on
- **THEN** a pass-started event with revisit limit 1 is delivered, followed by a root node whose open conditions are the goal's conditions

### Requirement: An alternative is reported as a selection
When the planner regresses an open condition other than the preferred one, it SHALL report that condition with a selection event marked as an alternative, after the preferred condition's selection and candidates, and before what the alternative led to.

#### Scenario: Preferred, then alternatives
- **WHEN** a node with two open conditions is expanded in a pass that allows a revisit
- **THEN** the preferred condition's selection and candidates are reported first, then a selection marked as an alternative for the other condition, then its candidates

#### Scenario: No alternatives in the first pass
- **WHEN** a node is expanded in the first pass
- **THEN** no selection marked as an alternative is reported

## MODIFIED Requirements

### Requirement: Node creation is reported
The planner SHALL report every node it adds to the open list, the root of each pass included, with an identifier unique within the call, its parent, its open conditions, its cost so far, its heuristic estimate, and its partial plan's length. Conditions SHALL be reported with the node's bindings applied.

#### Scenario: Root
- **WHEN** a search starts
- **THEN** the first event reports a node with no parent whose open conditions are the goal's conditions

#### Scenario: Tree reconstruction
- **WHEN** a host collects every node-creation event
- **THEN** each node other than a pass's root names a parent already reported in the same pass

#### Scenario: A later pass has its own root
- **WHEN** a search starts a second pass
- **THEN** that pass's root is reported with no parent and an identifier no earlier node used
