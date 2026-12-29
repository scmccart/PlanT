# Spec Delta

## ADDED Requirements

### Requirement: Limit clauses state limits
A limit clause SHALL be the word `limit`, a whole number, optionally the word `per` followed by one or more variables separated by commas, then one or more terms separated by commas, and a period. The document SHALL hold its limits in the order they appear.

#### Scenario: A limit with a key
- **WHEN** the clause `limit 1 per ?item in(?item, ?room), holding(?item).` is loaded
- **THEN** the document holds one limit with count 1, key `?item`, and those two patterns

#### Scenario: A limit without a key
- **WHEN** the clause `limit 2 holding(?item).` is loaded
- **THEN** the document holds one limit with count 2, no key, and one pattern

#### Scenario: No pattern
- **WHEN** a text holds the clause `limit 1.`
- **THEN** loading fails with a syntax error positioned at the period

### Requirement: Limit counts are whole numbers of one or more
The count of a limit SHALL be an integer literal from 1 to 2147483647. Any other number SHALL be an `invalidLimit` syntax error positioned at the number.

#### Scenario: Zero
- **WHEN** a text holds the clause `limit 0 at(?place).`
- **THEN** loading fails with `invalidLimit` positioned at `0`

#### Scenario: A decimal number
- **WHEN** a text holds the clause `limit 1.5 at(?place).`
- **THEN** loading fails with `invalidLimit` positioned at `1.5`

### Requirement: Limits rejected at registration are semantic errors
A limit that schema registration rejects SHALL be a semantic error positioned at the clause's word `limit`: `limitKeyNotInPattern` for a key variable missing from a pattern, and `limitVariableShared` for a variable outside the key used in two patterns. They SHALL be collected with every other semantic error.

#### Scenario: Two faults in one text
- **WHEN** a text has a limit whose key is missing from a pattern and an operator with an unbound effect variable
- **THEN** the failure holds both errors

### Requirement: Limits are part of a document
Two documents SHALL be equal only when their limits are pairwise equal in order. The canonical layout SHALL write limits after the facts and before the operators, one to a line, in document order, set off by one blank line from the group on either side.

#### Scenario: A lost limit is a difference
- **WHEN** two documents differ only in that one lacks a limit
- **THEN** they are not equal

#### Scenario: Canonical layout
- **WHEN** a document with one fact, the limits `limit 1 at(robot, ?p)` and `limit 1 per ?i in(?i, ?p), holding(?i)`, and one operator is written
- **THEN** the text is the fact, a blank line, the two limits on two lines, a blank line, and the operator

#### Scenario: Round trip
- **WHEN** that text is loaded
- **THEN** the document equals the one written

## MODIFIED Requirements

### Requirement: A file is a sequence of clauses
A PlanT language text SHALL be a sequence of zero or more clauses, each terminated by a period. A clause SHALL be a fact, a limit, an operator, or a goal, and clauses of different kinds MAY appear in any order. Whitespace and line breaks between tokens SHALL carry no meaning. A `//` outside a quoted string SHALL begin a comment that runs to the end of the line.

#### Scenario: Mixed clauses load
- **WHEN** a text holds two facts, one limit, one operator, and one goal in any order
- **THEN** loading yields a document with those two facts, that limit, that operator, and that goal

#### Scenario: Empty text
- **WHEN** an empty text, or a text holding only whitespace and comments, is loaded
- **THEN** loading yields a document with no facts, no limits, no operators, and no goals

#### Scenario: Layout is free
- **WHEN** one clause is written on a single line and again spread over several lines with comments between its tokens
- **THEN** both load to equal documents

#### Scenario: Missing period
- **WHEN** a clause is not terminated by a period
- **THEN** loading fails with a syntax error positioned where the period was expected

### Requirement: Reserved words and reserved syntax are rejected
The words `operator`, `cost`, `needs`, `adds`, `drops`, `limit`, `per`, `true`, and `false` SHALL be reserved: none MAY be used as a functor, a variable name, an operator name, or a goal name. The token `:-` SHALL be reserved for a future rule form and SHALL be a syntax error wherever it appears outside a quoted string or a comment.

#### Scenario: Reserved word as a functor
- **WHEN** a text holds the clause `cost(axe, 5).`
- **THEN** loading fails with a syntax error positioned at `cost`

#### Scenario: A word this change reserves
- **WHEN** a text holds the clause `price(apples, per).`
- **THEN** loading fails with a reserved-word error positioned at `per`, and `price(apples, "per").` loads

#### Scenario: Reserved word as a quoted string
- **WHEN** a text holds the clause `label(item, "cost").`
- **THEN** loading succeeds and the second argument is the string `cost`

#### Scenario: Rule syntax
- **WHEN** a text holds the clause `canChop(?t) :- mature(?t), hasAxe.`
- **THEN** loading fails with a syntax error positioned at `:-` whose kind says rules are not supported

### Requirement: Unwritable documents fail as values
Writing SHALL return a failure value, and SHALL NOT raise an exception or panic, when a document holds something the language cannot express: a functor, variable, operator name, or goal name, in a limit as elsewhere, that is not an identifier or is a reserved word, a variable that is not in its authored form, or an operator whose cost is computed by the host. Every string constant SHALL have a written form.

#### Scenario: Functor with a space
- **WHEN** a document holding a fact whose functor is `has axe` is written
- **THEN** writing fails with an error naming the unwritable name

#### Scenario: Host cost function
- **WHEN** a document holding an operator with a host-computed cost is written
- **THEN** writing fails with an error naming that operator

#### Scenario: Blank string constant
- **WHEN** a host tries to build a document holding a string constant whose only character is a no-break space (U+00A0)
- **THEN** the string constant itself cannot be constructed in any implementation, so no such document reaches the writer and the writer has no error kind for it

#### Scenario: Any string constant is writable
- **WHEN** a document holding string constants with quotes, backslashes, line feeds, tabs, and non-ASCII text is written
- **THEN** writing succeeds and the text loads back equal
