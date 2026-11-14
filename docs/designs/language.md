# PlanT Language Design

**Document Type**: Design (Authoritative)  
**Last Updated**: 2026-11-13  
**Decision Record**: [ADR-0011](../adr/0011-plant-language-is-a-shared-contract.md)

## Overview

The PlanT language is a small declarative text format in which one file holds a planning domain
and a problem: the initial facts, the operator schemas, and the goals. Files use the extension
`.plant`. Every implementation **loads** the language (text in, a document or errors out) and
**writes** it (a document in, canonical text out). Both are pure computations: no IO, no
exceptions, no panics.

```text
// facts
mature(oak3).
axeAvailable.

// operators
operator ChopLog(?tree) cost 4
    needs mature(?tree), hasAxe
    adds log(?tree), felled(?tree)
    drops mature(?tree).

// goals
?- hasFirewood.
```

This document is the language-agnostic contract every implementation follows. The values a
document holds (terms, facts, states, operator schemas, goals) are defined by
[planner.md](planner.md). The conformance cases under
[`fixtures/language/`](../../fixtures/language/README.md) pin this document as data. Where the
two disagree, the disagreement is a bug in one of them, and the fix amends both
([ADR-0011](../adr/0011-plant-language-is-a-shared-contract.md)).

The language adds no rule beyond its syntax and the goal-naming rule. A well-formed text loads if
and only if the values it denotes are accepted by the implementation's own term constructors and
schema registration. There are no predicate declarations: a predicate used once, anywhere, is
legal.

## Grammar

```text
text        := { clause }
clause      := ( fact | operator | goal ) "."

fact        := term                                   // must be ground
operator    := "operator" IDENT [ "(" VARIABLE { "," VARIABLE } ")" ] { section }
section     := "cost" NUMBER
             | "needs" terms
             | "adds"  terms
             | "drops" terms                          // each section at most once
goal        := [ IDENT ] "?-" [ terms ]

terms       := term { "," term }
term        := IDENT [ "(" argument { "," argument } ")" ]
argument    := VARIABLE | IDENT | NUMBER | STRING | "true" | "false"

IDENT       := ASCII-letter { ASCII-letter | ASCII-digit | "_" }     // not a reserved word
VARIABLE    := "?" IDENT
NUMBER      := [ "-" ] digits [ "." digits ] [ ( "E" | "e" ) [ "+" | "-" ] digits ]
STRING      := '"' { any character except '"' and '\' | '\"' | '\\' } '"'
```

Clauses of the three kinds may appear in any order. Whitespace and comments may appear between
any two tokens and carry no meaning. Whitespace is needed only where two tokens would otherwise
read as one (`operator Wait`, not `operatorWait`). In particular, no whitespace is required
after a clause's period: `at(agent,camp).at(agent,lobby).` is two clauses.

**What each clause means.**

- A **fact** is a ground term. The facts of a text form the document's initial state, a set, so a
  repeated fact is legal and appears in the state once.
- An **operator** defines one operator schema: its name, its parameters (one or more variables,
  or no parenthesized list at all), and its sections. `needs` gives the preconditions, `adds` the
  add list, and `drops` the delete list, each a comma-separated list of one or more terms. An
  omitted section is empty. `cost` gives a static cost; without it the cost is 1. The sections may
  appear in any order, each at most once. Within a section, terms keep their written order. A
  parameter list may name one variable twice: `operator Pair(?x, ?x)` has two parameters, both
  `?x`, because every implementation's schema registration accepts it.
- A **goal** is a query: a conjunction of zero or more terms, read existentially, optionally
  named. `?- .` is the empty goal. Goals keep their written order. A text with exactly one goal may
  leave it unnamed. In a text with two or more goals every goal must be named, and the names must
  be distinct.

**Terms are flat** ([ADR-0001](../adr/0001-lifted-backward-search-over-prolog-style-fact-store.md)):
an argument is a variable or a constant, never another term. `hasAxe()` is rejected; a term with
no arguments is written as a bare functor.

**Constants type themselves by shape.** A bare identifier is a string constant. A `NUMBER` with
neither `.` nor an exponent is a 64-bit signed integer constant; any other `NUMBER` is a
floating-point (double) constant. `true` and `false` are boolean constants. A `STRING` is a string
constant, and a quoted string and a bare identifier with the same text are the same constant:
`at(guard, lobby)` and `at(guard, "lobby")` are one fact. Integer `4` and double `4.0` are
different constants.

**One token of lookahead decides every production.** A clause that starts with `operator` is an
operator. One that starts with `?-` is an anonymous goal. One that starts with an identifier is a
named goal if the next token is `?-`, and otherwise a fact whose functor is that identifier.

## Lexical Rules

These are the rules that three hand-written lexers would otherwise implement differently. Each is
pinned by at least one conformance case.

### Characters and positions

- **Text is a sequence of Unicode code points.** Every lexer iterates code points, never UTF-16
  code units or bytes, so columns and string contents agree across implementations. (.NET and
  TypeScript strings can hold an unpaired UTF-16 surrogate. It counts as one code point. No
  shared case can contain one, because a UTF-8 file cannot.)
- **Lines and columns start at 1.** A line feed (U+000A) increments the line and resets the column
  to 1. Every other code point, including a carriage return (U+000D) and a tab (U+0009), advances
  the column by one. A carriage return is never a line break, so a text with carriage-return
  line-feed line endings counts lines exactly as one with line feeds.
- **A single leading U+FEFF is skipped and occupies no column.** The code point after it is at
  line 1, column 1. A U+FEFF anywhere else is an ordinary code point, so outside a string or
  comment it is an `unexpectedCharacter`.
- **A token's position is the position of its first code point.**
- **The end of the text has a position too:** where the next code point would be if there were
  one. After a final line feed that is column 1 of the following line. The empty text ends at
  line 1, column 1.

### Whitespace and comments

- **Whitespace is space (U+0020), tab, carriage return, and line feed only.** Any other code point
  outside a string or comment that does not begin a token is an `unexpectedCharacter`, including
  no-break space (U+00A0), form feed, and vertical tab.
- **`//` begins a comment** that runs to the next line feed or the end of the text. The line feed
  is not part of the comment. A comment may contain any code point, including `"` and `:-`. A
  `//` inside a quoted string is part of the string.

### How each token begins

| First code point | Token, and the rule that decides it |
|---|---|
| ASCII letter | An identifier or a reserved word: the longest run of ASCII letters, ASCII digits, and `_`. |
| ASCII digit | A number. |
| `-` | A number if the next code point is an ASCII digit; otherwise `unexpectedCharacter` at the `-`. |
| `?` | The query token `?-` if the next code point is `-`; a variable if it is an ASCII letter; otherwise `unexpectedCharacter` at the `?`. |
| `"` | A string. |
| `:` | `rulesNotSupported` at the `:` if the next code point is `-`; otherwise `unexpectedCharacter` at the `:`. |
| `/` | A comment if the next code point is `/`; otherwise `unexpectedCharacter` at the `/`. |
| `(` `)` `,` `.` | Punctuation. A `.` is always the clause terminator, never the start of a number (`.5` is not a number). |
| whitespace | Skipped. |
| anything else | `unexpectedCharacter` at that code point, including `_`, a non-ASCII letter, and `;`. |

**The lexer runs on demand,** one token at a time as the parser asks for it, never as a separate
pass over the whole text first. A lexical error later in the text can therefore never preempt a
syntax error earlier in it.

### Identifiers and reserved words

- **An identifier is an ASCII letter followed by ASCII letters, ASCII digits, or `_`.** It ends at
  the first other code point. In `café`, the identifier `caf` ends before `é`, which is then an
  `unexpectedCharacter`.
- **The reserved words** are `operator`, `cost`, `needs`, `adds`, `drops`, `true`, and `false`,
  matched exactly and case-sensitively: `Cost` and `costs` are ordinary identifiers. A reserved
  word is never an identifier. Where a functor, an operator name, or a goal name is required and
  a reserved word appears, the error is `reservedWord`, positioned at the word.
- **An argument may not be a reserved word** other than `true` and `false`. `label(item, cost)`
  is a `reservedWord` at `cost`; the string is written `"cost"`.

### Variables

A variable is `?` followed directly by an identifier: `?tree`. Its name is the identifier. A
variable whose name is a reserved word (`?cost`, `?true`) is a `reservedWord`, positioned at the
`?`.

### Numbers

A number's extent is found first, then its value:

1. **Mantissa.** An optional `-` (only when an ASCII digit follows it), then one or more ASCII
   digits. Leading zeros are allowed: `007` is the integer 7.
2. **Fraction.** If the next code point is `.` **and the one after it is an ASCII digit**, the `.`
   and the digits that follow are part of the number. Otherwise the number ends and the `.` is
   the clause terminator. So `cost 4.` is a cost of 4 that ends the clause, and `cost 4.5.` is a
   cost of 4.5 that ends the clause. In `1.e5`, the number is `1` and the `.` ends the clause.
3. **Exponent.** If the next code point is `E` or `e`, followed by an optional `+` or `-`,
   followed by at least one ASCII digit, all of it is the exponent. An exponent is taken only when
   complete; otherwise the number ends before the `E` or `e`.
4. **No run-on.** If the code point after the number is an ASCII letter or `_`, the text is a
   `malformedNumber`, positioned at the number's first code point (its `-`, if any). This is
   checked before the value, so `3rd` and `2E` (an incomplete exponent followed by a letter) are
   both `malformedNumber`.
5. **Integer value.** A number with neither a fraction nor an exponent is a 64-bit signed integer,
   read with its sign, so `-9223372036854775808` is valid. One outside
   `[-9223372036854775808, 9223372036854775807]` is an `integerOutOfRange` at its first code point.
6. **Double value.** Any other number is converted to the nearest double, ties to even. A
   number that converts to an infinity (`1E309`) is a `numberOutOfRange` at its first code point.
   A number that underflows converts to zero and is not an error. `-0.0` is the double negative
   zero, which every implementation treats as equal to `0.0`. `-0` is the integer 0.

### Strings

A string is read in three steps, which together decide which error a malformed string reports:

1. **Extent.** From the opening `"`, the lexer scans for the closing `"`. A `\` and the code point
   after it are taken together, so `\"` never closes the string. If the text ends first, the
   string is an `unterminatedString`, positioned at the opening quote. A string may span lines.
2. **Escapes.** The first `\` followed by a code point other than `"` or `\` is an
   `invalidEscape`, positioned at the backslash. `\n` and `\t` are invalid; a line break is
   written as a literal line break inside the string.
3. **Value.** The value is the text between the quotes with `\"` read as `"` and `\\` read as
   `\`. Every other code point, including line feed, carriage return, tab, and non-ASCII text, is
   taken as it stands. A value that is **blank** is a `blankString`, positioned at the opening
   quote, because the language has no blank string constant.

**A string is blank** when it is empty or every code point in it is on this fixed list. The list
is the 25 code points with the Unicode White_Space property:

| Code points | Characters |
|---|---|
| U+0009, U+000A, U+000B, U+000C, U+000D | tab, line feed, vertical tab, form feed, carriage return |
| U+0020 | space |
| U+0085 | next line |
| U+00A0 | no-break space |
| U+1680 | Ogham space mark |
| U+2000, U+2001, U+2002, U+2003, U+2004, U+2005, U+2006, U+2007, U+2008, U+2009, U+200A | en quad, em quad, en space, em space, three-per-em space, four-per-em space, six-per-em space, figure space, punctuation space, thin space, hair space |
| U+2028, U+2029 | line separator, paragraph separator |
| U+202F | narrow no-break space |
| U+205F | medium mathematical space |
| U+3000 | ideographic space |

No other code point is blank, including the zero width space (U+200B) and the Mongolian vowel
separator (U+180E). Every lexer and writer checks this list as written, never a runtime's Unicode
table, so the rule cannot change with a runtime's Unicode version. It does not depend on any
symbol constructor either. The constructors differ: Rust's and TypeScript's reject an empty or
White_Space-only string, and .NET's string constant rejects only the empty string. A blank string
fails to load in every implementation all the same, and a document that holds one cannot be
written (`unwritableString`, under Writing).

### Verified by a spike

The Rust lexer's tests (task 2.2 of the `domain-language` change) execute every rule above:
the period-versus-decimal rule (`cost 4.`, `cost 4.5.`, `f(1).g(2).`, `1.e5`), complete and
incomplete exponents, a number running into a name, `?-` versus `?name`, `:-`, `//`, the leading
U+FEFF, and code-point columns. The rules hold as designed and needed no amendment.

One consequence of the rules is stated here so no lexer reads it differently. Each error above
that comes from a token's own text is raised when that token is read, before the parser decides
whether the token is acceptable where it stands. Those errors are `unexpectedCharacter`,
`malformedNumber`, `integerOutOfRange`, `numberOutOfRange`, `unterminatedString`,
`invalidEscape`, `blankString`, `rulesNotSupported`, and `reservedWord` for a variable such as
`?cost`. So `mature(oak3 ?cost).` is a `reservedWord` at the `?`, and `mature(oak3 3rd).` is a
`malformedNumber` at the `3`; neither is an `unexpectedToken`.

## Loading

Loading runs in two phases with two error policies.

### The syntax phase stops at the first error

The syntax phase lexes and parses the whole text in one left-to-right pass, building clause
values that carry the position of each clause's **name token**: the operator's name, the goal's
name, or, for an anonymous goal, its `?-`. **The first error ends the load with that single
error.** Error recovery is where three parsers would diverge, so there is none.

The checks that need only a clause's own text happen in this phase: `nonGroundFact`,
`parameterNotVariable`, `duplicateSection`, and `invalidCost`.

The table below fixes, for every place in a clause, which tokens are accepted and which error any
other token raises. Wherever a token is required and the text has ended, the error is
`unexpectedEndOfText` at the end position instead of `unexpectedToken`.

| Where | Accepted | Any other token |
|---|---|---|
| Start of a clause | `operator`; `?-`; an identifier; the end of the text (the load is complete) | A reserved word other than `operator`: `reservedWord`. Otherwise `unexpectedToken`. |
| After a clause-start identifier | `?-` makes a named goal. Anything else continues a fact whose functor is the identifier. | — |
| A term's functor (in a section or a goal) | An identifier | A reserved word: `reservedWord`. Otherwise `unexpectedToken`. |
| After a functor | `(` opens an argument list. Anything else ends a term with no arguments. | — |
| After an argument list's `(` | An argument | `)`: `emptyArguments` at the `)`. A reserved word other than `true` or `false`: `reservedWord`. Otherwise `unexpectedToken`. |
| After `,` in an argument list | An argument | A reserved word other than `true` or `false`: `reservedWord`. Otherwise `unexpectedToken`. |
| After an argument | `,` or `)` | `(`: `nestedTerm` at the `(`. Otherwise `unexpectedToken`. |
| After a fact's term | `.` | `unexpectedToken` |
| After `operator` | An identifier (the name) | A reserved word: `reservedWord`. Otherwise `unexpectedToken`. |
| After the operator's name | `(`, a section word, or `.` | `unexpectedToken` |
| After a parameter list's `(` | A variable | `)`: `emptyArguments` at the `)`. An identifier, a reserved word, a number, or a string: `parameterNotVariable`. Otherwise `unexpectedToken`. |
| After `,` in a parameter list | A variable | An identifier, a reserved word, a number, or a string: `parameterNotVariable`. Otherwise `unexpectedToken`. |
| After a parameter | `,` or `)` | `unexpectedToken` |
| After the parameter list, or after a section | A section word, or `.` | A section word already used in this clause: `duplicateSection` at the word. Otherwise `unexpectedToken`. |
| After `cost` | A number | A negative number: `invalidCost` at the number. Any other token: `unexpectedToken`. |
| After `needs`, `adds`, or `drops` | A term | As for a term's functor |
| After a term in a section | `,` is followed by another term. Anything else ends the section. | — |
| After `?-` | `.` (the empty goal), or a term | As for a term's functor |
| After a term in a goal | `,` (another term follows) or `.` | `unexpectedToken` |

Some rules need a sentence more than the table gives them:

- **`nonGroundFact` is raised at the fact's period** and positioned at the fact's first variable.
  A clause is known to be a fact only when its period is read. Until then, variables are
  accepted, and any other error in the clause is reported instead. So `canChop(?t) :- hasAxe.`
  is a `rulesNotSupported` at the `:`, not a `nonGroundFact` at `?t`.
- **`invalidCost` is a negative cost, judged by value.** A cost literal must not be negative, and
  it is negative when the number it converts to is less than zero, whatever its sign. `-0` and
  `-0.0` are not negative, so they are a cost of 0. Neither is `-1E-400`, which underflows to
  negative zero (step 6 of Numbers), so it is a cost of 0 and is written `cost 0`. An infinite
  literal has already failed as `numberOutOfRange`, and the grammar cannot express NaN. An integer
  cost becomes the double of the same value.
- **`duplicateSection` is raised when the repeated word is read,** before its contents are
  parsed.

### The semantic phase collects every error

The semantic phase is reached only when the syntax phase succeeds. It collects every error, then
sorts them by line, then column, then kind name (ordinal comparison of the names as written in
the table below), and removes exact duplicates (the same kind at the same line and column).

- **Goal naming.** If the text has two or more goals, `unnamedGoal` is reported at each anonymous
  goal's `?-`. `duplicateGoalName` is reported at the name of each goal after the first one with
  that name.
- **Schema registration.** Each operator schema is registered **alone** to obtain its per-schema
  errors (`unboundEffectVariable`, `unusedParameter`, `unbindableParameter`), each positioned at
  that clause's name. Registration identifies a schema by name and arity, which is ambiguous
  exactly when signatures collide. The three per-schema kinds depend on one schema only, so
  registering it alone gives an unambiguous position. A parameter that appears nowhere is both
  unused and unbindable, so it reports both kinds. Two stray effect variables in one schema
  report `unboundEffectVariable` twice at the same position, and de-duplication leaves one.
- **Duplicate signatures** are computed by the loader, not by registration: one
  `duplicateSchemaSignature` at the name of each operator clause after the first with the same
  name and parameter count. Operators with the same name and different parameter counts are
  legal overloads.
- **Building the schema set.** If no error was found, all schemas are registered together, in
  clause order, to build the document's schema set.

### Error kinds

Every load error carries a kind from this fixed list, a 1-based line, and a 1-based column,
identically in every implementation. Message wording is not part of the contract.

| Kind | Phase | Raised when | Position |
|---|---|---|---|
| `unexpectedCharacter` | Syntax | A code point that cannot begin a token, or a lone `-`, `?`, `:`, or `/` | The code point |
| `unexpectedToken` | Syntax | A token the table above does not accept at that place | The token's first code point |
| `unexpectedEndOfText` | Syntax | The text ends where a token is required | The end of the text |
| `unterminatedString` | Syntax | The text ends inside a string | The opening quote |
| `invalidEscape` | Syntax | A `\` followed by neither `"` nor `\` | The backslash |
| `blankString` | Syntax | A string whose value is blank: empty, or only code points on the list under Strings | The opening quote |
| `malformedNumber` | Syntax | A number directly followed by an ASCII letter or `_` | The number's first code point |
| `integerOutOfRange` | Syntax | An integer literal outside 64 signed bits | The literal's first code point |
| `numberOutOfRange` | Syntax | A double literal that converts to an infinity | The literal's first code point |
| `reservedWord` | Syntax | A reserved word as a functor, operator name, goal name, variable name, or argument other than `true`/`false` | The word, or the variable's `?` |
| `rulesNotSupported` | Syntax | `:-` outside a string or comment | The `:` |
| `nestedTerm` | Syntax | `(` directly after an argument | The inner `(` |
| `emptyArguments` | Syntax | `()` after a functor or an operator name | The `)` |
| `nonGroundFact` | Syntax | A fact clause containing a variable | The fact's first variable |
| `parameterNotVariable` | Syntax | A parameter that is an identifier, reserved word, number, or string | That token |
| `duplicateSection` | Syntax | A section word used twice in one operator clause | The second occurrence |
| `invalidCost` | Syntax | A negative cost literal | The literal's first code point |
| `unnamedGoal` | Semantic | An anonymous goal in a text with two or more goals | The goal's `?-` |
| `duplicateGoalName` | Semantic | A goal name already used by an earlier goal | The later goal's name |
| `unboundEffectVariable` | Semantic | An effect variable in no parameter or precondition (registration) | The operator's name |
| `duplicateSchemaSignature` | Semantic | An operator with the name and parameter count of an earlier one | The later operator's name |
| `unusedParameter` | Semantic | A parameter in no precondition and no effect (registration) | The operator's name |
| `unbindableParameter` | Semantic | A parameter in no precondition and no add effect (registration) | The operator's name |

Writing has its own four kinds (`unwritableName`, `unwritableVariable`, `unwritableCost`,
`unwritableString`), described under Writing below.

## The Document

A **document** is an immutable value with structural equality, holding:

- the **initial state**, a fact-store state built from the text's facts;
- the **schema set**, validated, with the operator schemas in clause order;
- the **goals**, an ordered list of pairs of an optional name and a goal.

Constructing a document enforces the goal-naming rule (with two or more goals, every goal is named
and the names are distinct), so a document that violates it cannot exist and the writer never
re-checks it. Hosts may construct a document from values as well as load one. That is how a
write-only host, and the conformance suite's write cases, reach the writer.

Two documents are **equal** when their states are equal, their operator schemas are pairwise equal
in order **with equal costs**, and their goals are pairwise equal in order with equal names.
Operator schema equality ignores the cost in every implementation, so document equality compares
costs itself. Two static costs are equal when their values are equal, so a cost of `-0` equals a
cost of `0`. A host-computed cost is equal only to the same function, and never to a static cost.
Without this rule, two documents that differ only in a cost would be equal, and the check that a
written text loads back to an equal document could not detect a lost cost.

## Writing

The writer takes a document and returns either canonical text or a write failure. The text loads
back to a document equal to the one written, and writing that document again gives the same text
byte for byte.

### Canonical layout

The writer emits exactly this, with line feeds only and no other whitespace than shown:

```text
<fact>.                         one per line, in planner.md's canonical condition order

operator <Name>(<?p>, <?q>) cost <n>
    needs <term>, <term>
    adds <term>
    drops <term>.               operators in schema-set order, one blank line between them

<name> ?- <term>, <term>.       goals in document order, one per line
```

- **Groups.** The facts, the operators, and the goals appear in that order, separated by one blank
  line. An empty group is omitted along with its separator. A non-empty text ends with exactly one
  line feed. An empty document writes the empty text.
- **Fact order.** The facts are written in the canonical condition order of
  [planner.md](planner.md#the-canonical-condition-order): functor by code point, then arity, then
  arguments left to right, constants by kind (string, integer, double, boolean) and then by value.
  The order never depends on how a fact renders.
- **Operators.** The head is `operator` and the name, then `(` with the parameters separated by
  `, ` and then `)` only if there is at least one parameter, then ` cost <n>` unless the cost is 1.
  The sections follow in the order `needs`, `adds`, `drops`, each on its own line indented by four
  spaces, with one space after the section word. An empty section is omitted. The period follows
  the last thing written, so `operator Wait.` is one line.
- **Goals.** A named goal is `<name> ?- <terms>.` and an anonymous one `?- <terms>.`. An empty goal
  is written `?- .` (or `<name> ?- .`).
- **Lists.** The items of every list (parameters, arguments, section terms, goal conditions) are
  separated by a comma and one space, and keep the document's order.
- **Terms.** A term with no arguments is its bare functor; otherwise `functor(arg, arg)`.
  A variable is `?name`.
- **Strings** are written bare when the value is an identifier and not a reserved word. Otherwise
  they are quoted with `"`, with each `"` written `\"` and each `\` written `\\`. Every other code
  point, including a line feed, is written as itself. A blank string (Strings, under Lexical
  Rules) has no written form, because quoted it would load as a `blankString`, so it fails with
  `unwritableString`.
- **Integers** are written in decimal, with a leading `-` when negative.
- **Doubles** use planner.md's [canonical double rendering](planner.md#substitutions-and-rendering),
  with `.0` appended when that rendering contains neither `.` nor `E`, so the value reads back as
  a double: `4.0`, `-4.5`, `0.0001`, `10000000000000000.0`, `1E+17`, `1E-05`. Zero of either sign
  is written `0.0`.
- **Booleans** are written `true` and `false`.
- **Costs** use the canonical cost rendering unchanged (`4`, `2.5`, `0`, `1E+17`). A cost has no
  integer or double distinction to preserve, and both forms read back as the same cost.

### Write failures

Writing returns a failure value, never an exception or a panic, when the document holds something
the language cannot express:

| Kind | When |
|---|---|
| `unwritableName` | A functor, operator name, or goal name that is not an identifier or is a reserved word |
| `unwritableVariable` | A variable whose name is not an identifier or is a reserved word, or that carries a standardize-apart generation |
| `unwritableCost` | An operator whose cost is computed by the host |
| `unwritableString` | A string constant that is blank: empty, or only code points on the list under Strings |

The writer reports the **first** failure in writing order: the facts in canonical order, then the
operators in schema-set order (name, parameters, cost, `needs`, `adds`, `drops`), then the goals in
document order (name, then conditions), each left to right.

Only an implementation whose string constant accepts a blank value can build a document that
reaches `unwritableString`; today that is .NET. Rust and TypeScript reject the value when the
constant is built, so there is no document to write. Each writer still checks, so the rule holds
whatever a constructor accepts.

## Display Form and Language Form

A fact or term now has two text forms. The **display form** is the existing rendering used by plan
displays, diagnostics, and each language's `ToString`/`Display`/`toString`. It never quotes a
string, so it is lossy for strings like `0042` or `Old Tom`, and adding the language does not
change it. The **language form** is what the writer produces. It is exact, and it reads back as
the same value.

Use the display form for people (a plan step, a log line, an error message) and the language form
for anything a program will read back (a stored domain, a file exchanged between hosts).

## Conformance

The conformance suite under [`fixtures/language/`](../../fixtures/language/README.md) holds `load`
cases (a `.plant` source with the expected document or errors, and optionally the expected
canonical text) and `write` cases (a document with its expected text or write failure). Its
README specifies the case format. Every implementation's normal test run executes every case and
fails on a case it cannot read. A behavior this document states and no case pins is a gap. When a
gap is found, the fix adds a case.

## Evolution

The clause shape leaves room to grow without changing the meaning of any existing file:

- **`:-` is reserved** for a future rule form. It is recognized and rejected today
  (`rulesNotSupported`), so no file can already use it. Rules and derived predicates, negation,
  and nested terms each need their own ADR.
- **New clause forms start with a new leading word.** A word added at the start of a clause can
  collide only with a zero-argument fact or a goal name of the same spelling, and such a change is
  called out as breaking.
- **Widening identifiers beyond ASCII** would be backward compatible, since every file valid today
  stays valid with the same meaning.

Out of scope for the language as it stands: host cost functions and named cost hooks (an operator
with a computed cost is built in host code), predicate declarations, include directives and
multi-file documents, and planner options or expected outcomes in a file (the scenario corpus
stays JSON).
