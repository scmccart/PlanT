# Spec Delta

## MODIFIED Requirements

### Requirement: A file is a sequence of clauses
A Planter language text SHALL be a sequence of zero or more clauses, each terminated by a period. A clause SHALL be a fact, a limit, an operator, or a goal, and clauses of different kinds MAY appear in any order. Whitespace and line breaks between tokens SHALL carry no meaning. A `//` outside a quoted string SHALL begin a comment that runs to the end of the line.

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
