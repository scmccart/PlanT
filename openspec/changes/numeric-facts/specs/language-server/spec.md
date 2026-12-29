# Spec Delta

## ADDED Requirements

### Requirement: Comparisons and sums are part of every editor feature
Variables in comparisons and sums SHALL navigate, complete and hover like any other occurrence in their clause. Formatting SHALL set their spaces as the canonical writer does and SHALL keep the order of the items in the source. A comparison SHALL NOT count as a predicate for any lint.

#### Scenario: From a comparison to its fact
- **WHEN** go-to-definition is requested on `?a` in `?a >= 1`
- **THEN** the result is the first occurrence of `?a` in that clause

#### Scenario: Formatting keeps the order
- **WHEN** a document with `needs ?a>=1,ammo(?a)` is formatted
- **THEN** the section reads `needs ?a >= 1, ammo(?a)`

#### Scenario: Hover on an operator
- **WHEN** the cursor is on an operator with a comparison
- **THEN** the hover shows the comparison among its `needs`
