# domain-language Specification

## Purpose
The Planter language is a declarative text format in which one file describes a planning domain and
problem: initial facts, limits, operator schemas, and goals. This capability defines what a file may
contain, what loading and writing it produce, how errors are reported, and the shared conformance
suite every implementation passes.

## Requirements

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

### Requirement: Terms are flat and constants type themselves by shape
A term SHALL be a functor optionally followed by a parenthesized, comma-separated list of one or more arguments, and each argument SHALL be a variable or a constant, never another term. A variable SHALL be written `?name`. A bare identifier SHALL be a string constant, an integer literal a 64-bit integer constant, a literal with a decimal point or an exponent a floating-point constant, and `true` and `false` boolean constants.

#### Scenario: Constant kinds
- **WHEN** the fact `reading(sensor1, 42, 4.5, true)` is loaded
- **THEN** its arguments are the string `sensor1`, the integer 42, the floating-point number 4.5, and the boolean true

#### Scenario: Negative and exponent numbers
- **WHEN** the fact `offset(-3, -4.5, 1E+17)` is loaded
- **THEN** its arguments are the integer -3, the floating-point number -4.5, and the floating-point number 1E+17

#### Scenario: Zero-argument term
- **WHEN** the fact `axeAvailable` is loaded
- **THEN** it is a fact with no arguments

#### Scenario: Empty parentheses rejected
- **WHEN** a term is written `hasAxe()`
- **THEN** loading fails with a syntax error

#### Scenario: Nested term rejected
- **WHEN** a term is written `f(g(x))`
- **THEN** loading fails with a syntax error positioned at the nested term's opening parenthesis

#### Scenario: Integer out of range
- **WHEN** an integer literal does not fit in 64 signed bits
- **THEN** loading fails with a syntax error positioned at the literal

### Requirement: Identifiers are ASCII
An identifier SHALL be an ASCII letter followed by zero or more ASCII letters, ASCII digits, or underscores. Functors, variable names, operator names, and goal names SHALL be identifiers. Any other character in a name position SHALL be a syntax error.

#### Scenario: Underscore in a name
- **WHEN** the fact `fire_wood(log_1)` is loaded
- **THEN** it is a fact with functor `fire_wood` and the string argument `log_1`

#### Scenario: Non-ASCII letter in a name
- **WHEN** a functor contains a non-ASCII letter
- **THEN** loading fails with a syntax error positioned at that character

### Requirement: Quoted strings write any string constant
A double-quoted literal SHALL be a string constant whose value is the text between the quotes, with `\"` denoting a quote, `\\` denoting a backslash, and `\n` denoting a line feed; any other backslash sequence SHALL be a syntax error. A quoted literal SHALL close on the line it opens on: a line feed between the quotes SHALL be a syntax error positioned at the opening quote. A quoted literal and a bare identifier with the same text SHALL denote the same constant.

#### Scenario: String that looks like a number
- **WHEN** the fact `code(vault, "0042")` is loaded
- **THEN** its second argument is the string `0042`, not an integer

#### Scenario: String with a space
- **WHEN** the fact `name(guard, "Old Tom")` is loaded
- **THEN** its second argument is the string `Old Tom`

#### Scenario: Quoted and bare forms agree
- **WHEN** the facts `at(guard, lobby)` and `at(guard, "lobby")` are loaded
- **THEN** they are the same fact

#### Scenario: Escapes
- **WHEN** the literal `"say \"hi\" \\ bye"` is loaded
- **THEN** its value is `say "hi" \ bye`

#### Scenario: Line feed escape
- **WHEN** the literal `"Keep out.\nNo chopping."` is loaded
- **THEN** its value is `Keep out.`, a line feed, then `No chopping.`

#### Scenario: Unterminated string
- **WHEN** a quoted literal has no closing quote before the end of the text
- **THEN** loading fails with a syntax error positioned at the opening quote

#### Scenario: Line break inside a string
- **WHEN** a quoted literal has no closing quote before the end of its line, and a `"` appears on a later line
- **THEN** loading fails with the same kind of syntax error as an unterminated string, positioned at the opening quote

#### Scenario: Unknown escape
- **WHEN** a quoted literal contains `\t`
- **THEN** loading fails with a syntax error positioned at the backslash

#### Scenario: Blank string
- **WHEN** a quoted literal is empty or holds only code points from the language's fixed list of Unicode White_Space code points, such as a single no-break space (U+00A0) or a single `\n`
- **THEN** loading fails with a syntax error positioned at the opening quote, in every implementation

### Requirement: Fact clauses form the initial state
A fact clause SHALL be a ground term followed by a period, and the facts of a text SHALL form the document's initial state. A fact clause containing a variable SHALL be a syntax error positioned at that variable. Repeating a fact SHALL NOT be an error.

#### Scenario: Facts become the state
- **WHEN** a text holds the clauses `mature(oak3).` and `axeAvailable.`
- **THEN** the document's initial state contains exactly those two facts

#### Scenario: Variable in a fact
- **WHEN** a text holds the clause `mature(?tree).`
- **THEN** loading fails with a syntax error positioned at `?tree`

#### Scenario: Repeated fact
- **WHEN** the same fact clause appears twice
- **THEN** loading succeeds and the state contains the fact once

### Requirement: Operator clauses define operator schemas
An operator clause SHALL begin with `operator`, then a name with an optional parenthesized list of one or more `?variable` parameters, then any of the sections `cost`, `needs`, `adds`, and `drops` in any order, each at most once, then a period. `needs` SHALL give the preconditions, `adds` the add list, and `drops` the delete list, each as a comma-separated list of one or more terms. An omitted section SHALL be empty.

#### Scenario: Full operator
- **WHEN** the clause `operator ChopLog(?tree) cost 4 needs mature(?tree), hasAxe adds log(?tree), felled(?tree) drops mature(?tree).` is loaded
- **THEN** the document holds an operator schema named `ChopLog` with parameter `?tree`, cost 4, those two preconditions, those two add effects, and that delete effect

#### Scenario: Operator without parameters or sections
- **WHEN** the clause `operator Wait.` is loaded
- **THEN** the document holds an operator schema named `Wait` with no parameters, no preconditions, and no effects

#### Scenario: Sections in another order
- **WHEN** an operator's sections are written `drops`, then `adds`, then `needs`, then `cost`
- **THEN** it loads to the same operator schema as the conventional order

#### Scenario: Section repeated
- **WHEN** an operator clause has two `needs` sections
- **THEN** loading fails with a syntax error positioned at the second `needs`

#### Scenario: Parameter that is not a variable
- **WHEN** an operator is written `operator Chop(oak3).`
- **THEN** loading fails with a syntax error positioned at `oak3`

### Requirement: Operator costs are static numbers
A `cost` section SHALL be followed by one integer or floating-point literal that is finite and not negative, giving the operator's static cost. An operator with no `cost` section SHALL have cost 1. The language SHALL have no form for a cost computed by the host.

#### Scenario: Default cost
- **WHEN** an operator clause has no `cost` section
- **THEN** its operator schema has static cost 1

#### Scenario: Fractional cost
- **WHEN** an operator clause has the section `cost 2.5`
- **THEN** its operator schema has static cost 2.5

#### Scenario: Cost before the terminating period
- **WHEN** an operator clause ends `cost 4.`
- **THEN** the cost is 4 and the period terminates the clause

#### Scenario: Negative cost
- **WHEN** an operator clause has the section `cost -1`
- **THEN** loading fails with a syntax error positioned at the literal

#### Scenario: A cost is judged negative by its value
- **WHEN** an operator clause has the section `cost -1E-400`, which underflows to negative zero
- **THEN** its operator schema has static cost 0

### Requirement: Goal clauses are queries
A goal clause SHALL be `?-` followed by a comma-separated list of zero or more terms and a period, optionally preceded by an identifier naming the goal. Its terms MAY contain variables and SHALL form a goal read as an existential conjunction. The document SHALL list its goals in the order they appear.

#### Scenario: Anonymous goal
- **WHEN** the clause `?- hasFirewood.` is loaded
- **THEN** the document holds one unnamed goal with the condition `hasFirewood`

#### Scenario: Named goal with variables
- **WHEN** the clause `home ?- at(agent, camp), log(?any).` is loaded
- **THEN** the document holds a goal named `home` with those two conditions, sharing the variable `?any`

#### Scenario: Empty goal
- **WHEN** the clause `?- .` is loaded
- **THEN** the document holds a goal with no conditions

### Requirement: Several goals must all be named
A text with exactly one goal MAY leave it unnamed. In a text with two or more goals, every goal SHALL have a name and the names SHALL be distinct; an unnamed goal or a repeated name SHALL be a semantic error. A text with no goals SHALL be valid.

#### Scenario: One anonymous goal
- **WHEN** a text holds exactly one goal and it is unnamed
- **THEN** loading succeeds

#### Scenario: Unnamed goal among several
- **WHEN** a text holds one named goal and one unnamed goal
- **THEN** loading fails with a semantic error positioned at the unnamed goal

#### Scenario: Repeated goal name
- **WHEN** two goals in a text share a name
- **THEN** loading fails with a semantic error positioned at the second goal's name

#### Scenario: No goals
- **WHEN** a text holds facts and operators and no goal
- **THEN** loading succeeds with an empty list of goals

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

### Requirement: Loading yields a document or errors
Loading SHALL take a text and return either a document, holding the initial state, a validated set of operator schemas, and the goals, or a failure value holding one or more errors. Loading SHALL perform no IO and SHALL NOT raise an exception or panic for any input text. The language SHALL add no rules beyond its syntax and the goal-naming rule: a well-formed text SHALL load if and only if the values it denotes are accepted by the implementation's own constructors and schema registration.

#### Scenario: Loaded document plans
- **WHEN** a text describing the firewood domain with the goal `hasFirewood` is loaded and its state, schemas, and goal are passed to the planner
- **THEN** the planner returns the same plan as for the same domain built through the API

#### Scenario: No declarations needed
- **WHEN** a text uses a predicate in one operator's `needs` that appears nowhere else
- **THEN** loading succeeds

#### Scenario: Arbitrary input never throws
- **WHEN** any text, including one that is not valid in any way, is loaded
- **THEN** a document or a failure value is returned

### Requirement: The first syntax error stops loading
When a text is not syntactically valid, loading SHALL fail with exactly one error: the syntax error at the earliest position. Checks decidable from a clause's own text (a variable in a fact, a parameter that is not a variable, a repeated section, an invalid cost) SHALL be syntax errors.

#### Scenario: Two syntax errors
- **WHEN** a text has a syntax error on line 2 and another on line 5
- **THEN** the failure holds one error, positioned on line 2

#### Scenario: Syntax error hides semantic errors
- **WHEN** a text has a schema-validation error on line 1 and a syntax error on line 9
- **THEN** the failure holds only the syntax error

### Requirement: Semantic errors are collected
When a text is syntactically valid, loading SHALL report every semantic error together: each goal-naming error and each error from operator schema registration (unbound effect variable, duplicate schema signature, unused parameter, unbindable parameter). A schema-registration error SHALL be positioned at the name of the operator clause it concerns; for a duplicate signature, at each clause after the first with that signature.

#### Scenario: Several semantic errors
- **WHEN** a text has an operator with an unbound effect variable and two goals of which one is unnamed
- **THEN** the failure holds both errors

#### Scenario: Unbound effect variable
- **WHEN** an operator's `adds` uses a variable that appears in neither its parameters nor its `needs`
- **THEN** loading fails with an unbound-effect-variable error positioned at that operator's name

#### Scenario: Duplicate signature
- **WHEN** two operator clauses have the same name and the same number of parameters
- **THEN** loading fails with a duplicate-signature error positioned at the second clause's name

### Requirement: Errors carry a kind and a position
Every load error SHALL carry a kind drawn from a fixed, documented list, a 1-based line, and a 1-based column, identically in every implementation. Columns SHALL count Unicode code points. A line feed SHALL end a line; a carriage return SHALL count as one ordinary character. Message wording SHALL NOT be part of the contract.

#### Scenario: Position after a non-BMP character
- **WHEN** a syntax error follows, on the same line, a quoted string containing one character outside the Basic Multilingual Plane
- **THEN** the reported column counts that character as one column in every implementation

#### Scenario: Windows line endings
- **WHEN** a text using carriage-return line-feed line endings has a syntax error on its third line
- **THEN** the reported line is 3

#### Scenario: Same kind everywhere
- **WHEN** the same invalid text is loaded by each implementation
- **THEN** each reports the same error kinds at the same lines and columns

### Requirement: Writing produces canonical text that loads back equal
Writing SHALL take a document and return a text in a single documented canonical layout, identical in every implementation, such that loading the text yields a document equal to the one written. A string constant SHALL be written bare when it is an identifier that is not a reserved word and quoted otherwise. A line feed in a quoted string SHALL be written as `\n`. A floating-point constant SHALL be written so that it loads back as a floating-point constant.

#### Scenario: Round trip
- **WHEN** a document is written and the text is loaded
- **THEN** the loaded document equals the original

#### Scenario: Quote only when needed
- **WHEN** a document holding the strings `lobby`, `Old Tom`, `0042`, and `true` is written
- **THEN** they appear as `lobby`, `"Old Tom"`, `"0042"`, and `"true"`

#### Scenario: String holding a line feed
- **WHEN** a document holding a string constant with a line feed in it is written
- **THEN** the string is written on one line with the line feed as `\n`, and it loads back equal

#### Scenario: Integral floating-point constant
- **WHEN** a document holding the floating-point constant 4 is written
- **THEN** it is written `4.0` and loads back as a floating-point constant, not an integer

#### Scenario: Writing is stable
- **WHEN** canonical text is loaded and written again
- **THEN** the second text is identical to the first

#### Scenario: Default cost omitted
- **WHEN** an operator with static cost 1 is written
- **THEN** its clause has no `cost` section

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

### Requirement: Existing rendering is unchanged
Adding the language SHALL NOT change how terms, facts, plans, costs, or diagnostics render outside the writer. A string constant SHALL continue to render without quotes in plan displays and diagnostics.

#### Scenario: Plan display
- **WHEN** a plan with the step `Unlock(vault, 0042)`, whose second argument is a string, is rendered
- **THEN** it reads `Unlock(vault, 0042)` as before, while the writer writes that constant as `"0042"`

### Requirement: A shared conformance suite judges every implementation
The repository SHALL hold one language-neutral set of conformance cases at its root: source texts with the expected document, the expected canonical text, or the expected errors, plus documents with their expected written text or write failure. Every implementation's normal test run SHALL execute every case, report a failing case by name, and fail on a case file it cannot read or does not understand.

#### Scenario: Full conformance
- **WHEN** an implementation's test suite runs
- **THEN** every conformance case passes

#### Scenario: Malformed case fails loudly
- **WHEN** a conformance case file is malformed or has an unknown property
- **THEN** that implementation's test run fails naming the file

#### Scenario: Error case
- **WHEN** a case expects specific error kinds and positions
- **THEN** the implementation's reported kinds, lines, and columns match exactly, and its message wording is not compared

### Requirement: The language is a layer above the planner
In every implementation the language SHALL be a separate layer that depends on the planner, fact-store, and unification layers; none of those layers SHALL depend on it, and a machine check SHALL fail if one does. The language layer SHALL add no third-party runtime dependency to any published package.

#### Scenario: Downward dependency detected
- **WHEN** the planner, fact-store, or unification layer references the language layer
- **THEN** the implementation's layering check fails

#### Scenario: No new runtime dependency
- **WHEN** the published packages are inspected after the language is added
- **THEN** none declares a runtime dependency it did not declare before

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
