# Spec Delta

## ADDED Requirements

### Requirement: Rust exposes a lossless syntax tree for tooling
The Rust language layer SHALL provide a public syntax API that turns any text into a tree holding every clause in source order. Each token SHALL carry its start and end position and byte range, and every comment and whitespace run SHALL be kept, so that concatenating the tree's text reproduces the input exactly. The API SHALL be documented as Rust-only tooling, outside the shared language contract.

#### Scenario: Lossless on the conformance sources
- **WHEN** the source of every load case in `fixtures/language/` is parsed into a tree
- **THEN** concatenating the tree's text gives back that source byte for byte, including its comments and line endings

#### Scenario: Spans locate terms and variables
- **WHEN** `operator ChopLog(?tree) needs mature(?tree).` is parsed
- **THEN** the tree holds the operator's name, its parameter `?tree`, its `needs` section, the term `mature(?tree)`, and that term's `?tree`, each with the position and byte range it occupies in the text

### Requirement: The Rust parser recovers per clause
After a syntax error, the Rust parser SHALL keep the partly parsed clause in the tree with its error, resume at the token after the next period outside a quoted string, and record the first syntax error of each later clause that has one. Parsing SHALL terminate and SHALL NOT panic on any input.

#### Scenario: Two broken clauses and a good one
- **WHEN** a text holds `mature(?x).`, then `tree(oak).`, then `operator 3.`
- **THEN** the tree holds three clauses, a `nonGroundFact` error on the first and an error at the `3` on the third, and no error on `tree(oak).`

#### Scenario: Arbitrary input
- **WHEN** any text is parsed, including unterminated quotes, lone punctuation, astral characters, and a text with no period at all
- **THEN** parsing returns a tree without panicking, and the tree's text reproduces the input

### Requirement: Loading is built on the syntax tree with unchanged results
The Rust loader SHALL derive its result from the syntax tree: when the tree records a syntax error, loading SHALL fail with the tree's first error, which is exactly the error the loader reported before this requirement; otherwise the tree's values SHALL go through the semantic phase unchanged. Every load and write result SHALL stay as it was.

#### Scenario: The conformance suite is untouched
- **WHEN** the Rust test run executes every case in `fixtures/language/`
- **THEN** every case passes without any change to the cases or their expectations

#### Scenario: The loader's error is the tree's first
- **WHEN** a text with several broken clauses is loaded, and is also parsed into a tree
- **THEN** the load fails with exactly one error, equal in kind and position to the first error the tree records
