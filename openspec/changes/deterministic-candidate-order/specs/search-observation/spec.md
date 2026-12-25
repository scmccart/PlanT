# Spec Delta

## ADDED Requirements

### Requirement: Trace fixtures hold without a candidate ordering
Every implementation SHALL deliver the events of each shared trace fixture when it plans the fixture with no candidate ordering, exactly as it does under the canonical order, ascending. The fixtures SHALL include a case in which one condition matches at least eight facts that the scenario lists out of canonical order.

#### Scenario: A fixture planned with no ordering
- **WHEN** an implementation plans a shared trace fixture with no candidate ordering
- **THEN** its events match the fixture exactly after variables are renumbered by first appearance

#### Scenario: Many matching facts written out of order
- **WHEN** an implementation plans the fixture whose condition matches at least eight facts, with no candidate ordering
- **THEN** the nodes created by that resolve name the facts in canonical order, ascending, whatever order the scenario lists them in
