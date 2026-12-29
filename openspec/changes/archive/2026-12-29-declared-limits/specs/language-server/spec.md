# Spec Delta

## ADDED Requirements

### Requirement: PLANT006 flags a limit on a predicate nothing supplies
`PLANT006` SHALL report each pattern of a limit whose predicate no initial fact holds and no operator adds, because such a limit never does anything. A limit SHALL NOT count as a reader or a supplier for any other lint.

#### Scenario: A misspelled limit
- **WHEN** a document supplies `holding/1` and states `limit 2 hoding(?item)`
- **THEN** `PLANT006` is reported at `hoding(?item)`

#### Scenario: A limit does not read an effect
- **WHEN** an operator adds `felled(?tree)` and only a limit mentions `felled/1`
- **THEN** `PLANT002` is still reported at the effect

### Requirement: Limits are explained and formatted
Hover on the word `limit` SHALL state the limit in a plain sentence with its count and key. Whole-document formatting SHALL lay out a limit clause on one line as the canonical writer does.

#### Scenario: Hover on a limit
- **WHEN** the cursor is on `limit` in `limit 1 per ?item in(?item, ?room), holding(?item).`
- **THEN** the hover says that for each `?item` at most 1 fact matches `in(?item, ?room)` or `holding(?item)`

#### Scenario: A limit spread over lines
- **WHEN** a document whose limit is spread over three lines is formatted
- **THEN** the limit is on one line, and its comments keep their place

## MODIFIED Requirements

### Requirement: Lints report likely mistakes as configurable diagnostics
When a document has no syntax error, the server SHALL evaluate the lints `PLANT001` through `PLANT006`, keyed on predicate name and arity, and report each finding as a diagnostic whose code is the lint's ID, with default severity warning. Lints SHALL NOT be reported for a document with a syntax error, and SHALL NOT alter any load error.

#### Scenario: A clean domain has no lints
- **WHEN** every needed or queried predicate is supplied, every added predicate is read, every dropped predicate is supplied, each name has one arity, every initial fact is read, and every limit is on a supplied predicate
- **THEN** no lint diagnostic is reported

#### Scenario: Lints stay silent on a broken document
- **WHEN** a document has a syntax error
- **THEN** only error diagnostics are reported

### Requirement: The outline lists facts, operators, and goals
The server SHALL provide document symbols for every fact, limit, operator, and goal in the document, each spanning its clause, in source order. A goal's symbol SHALL be named after the goal, or shown as anonymous when it has no name.

#### Scenario: Outline of a small domain
- **WHEN** a document holds two facts, the limit `limit 1 at(?place)`, the operators `GetAxe` and `ChopLog`, and the goal `warm`
- **THEN** the outline lists the two facts, `limit 1 at(?place)`, `GetAxe`, `ChopLog`, and `warm` in that order

### Requirement: Variables navigate within their clause
For a `?variable` occurrence, go-to-definition SHALL return its first occurrence in the enclosing limit, operator, or goal clause, and find-references SHALL return every occurrence of that name in that clause only.

#### Scenario: Same name in two operators
- **WHEN** find-references is requested on `?tree` in `ChopLog`, and `Plant` also uses `?tree`
- **THEN** only `ChopLog`'s occurrences are returned

### Requirement: Completion offers what may come next
Completion SHALL offer the reserved words valid at the cursor's place in a clause, the predicates the document already uses (shown with their arity), and, after `?` inside a limit, operator, or goal, the variables already used in that clause.

#### Scenario: Completing a precondition
- **WHEN** completion is requested after `needs ` in an operator, in a document whose other clauses use `hasAxe` and `mature/1`
- **THEN** the items include `hasAxe` and `mature`, and do not include `operator`

#### Scenario: Completing a limit
- **WHEN** completion is requested after `limit 1 `
- **THEN** the items include `per` and the predicates the document uses

#### Scenario: Completing a variable
- **WHEN** completion is requested after `?` in an operator whose parameters are `?tree` and `?axe`
- **THEN** the items are `tree` and `axe`
