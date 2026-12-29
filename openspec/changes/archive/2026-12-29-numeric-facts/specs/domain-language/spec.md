# Spec Delta

## ADDED Requirements

### Requirement: Comparisons may stand in needs and in goals
An item of an operator's `needs` and of a goal SHALL be a term or a comparison. A comparison SHALL be two expressions with `<`, `<=`, `>` or `>=` between them, and an expression SHALL be variables and numbers joined by `+` and `-`. An item that starts with a variable or a number SHALL be a comparison.

#### Scenario: A comparison in needs
- **WHEN** an operator holds `needs ammo(?a), ?a >= 1`
- **THEN** its schema has one fact precondition and one comparison

#### Scenario: A comparison in a goal
- **WHEN** the clause `down ?- hp(goblin, ?h), ?h <= 0.` is loaded
- **THEN** the goal `down` holds one fact condition and one comparison

#### Scenario: A variable on its own
- **WHEN** an operator holds `needs ?a, ammo(?a)`
- **THEN** loading fails with a syntax error positioned at the comma

### Requirement: Sums may stand in adds
An argument of a term in `adds` SHALL be a constant, a variable, or an expression.

#### Scenario: A sum in adds
- **WHEN** an operator holds `adds hp(?e, ?h - 3)`
- **THEN** the second argument of that effect is the expression `?h - 3`

### Requirement: Sums elsewhere are rejected by name
A `+` or `-` directly after a variable or a number in any argument list other than one of `adds` SHALL be the syntax error `expressionNotAllowed`, positioned at that `+` or `-`.

#### Scenario: A sum in needs
- **WHEN** an operator holds `needs slot(?n + 1)`
- **THEN** loading fails with `expressionNotAllowed` positioned at `+`

#### Scenario: A sum in a fact
- **WHEN** a text holds the clause `hp(goblin, 10 - 3).`
- **THEN** loading fails with `expressionNotAllowed` positioned at `-`

### Requirement: A minus after an operand subtracts
Where an expression may continue, a `-` SHALL be the subtraction sign also when a digit follows it directly. Where an operand is expected, a `-` directly before a digit SHALL begin a negative number.

#### Scenario: No spaces
- **WHEN** an operator's `adds` holds `ammo(?a-1)`, `ammo(?a -1)` or `ammo(?a - 1)`
- **THEN** all three load as the same expression

#### Scenario: A negative number
- **WHEN** a goal holds `?h <= -5` or `?h - -5 <= 0`
- **THEN** `-5` is a negative number in both

### Requirement: Unbound variables in expressions are semantic errors
A variable in a comparison or a sum that no fact condition of its clause holds SHALL be the semantic error `unboundNumericVariable`, positioned at the name of the operator or goal, or at the `?-` of an unnamed goal. It SHALL be collected with every other semantic error.

#### Scenario: In a goal
- **WHEN** the clause `down ?- hp(goblin, ?h), ?x <= 0.` is loaded
- **THEN** loading fails with `unboundNumericVariable` positioned at `down`

### Requirement: Comparisons and sums are written canonically
The canonical layout SHALL write the comparisons of `needs` and of a goal after their terms, each group in document order, with one space on either side of every comparison sign, `+` and `-`. Two documents SHALL be equal only when their comparisons and expressions are equal as written, without working anything out.

#### Scenario: Order in needs
- **WHEN** an operator loaded from `needs ?a>=1, ammo(?a)` is written
- **THEN** the section reads `needs ammo(?a), ?a >= 1`

#### Scenario: Nothing is simplified
- **WHEN** a document with `?h - 2 - 1` is written and loaded
- **THEN** it equals the original, and does not equal a document with `?h - 3`
