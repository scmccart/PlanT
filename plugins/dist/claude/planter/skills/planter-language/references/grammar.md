# Planter grammar and lexical rules

This restates the [language design](https://github.com/scmccart/Planter/blob/main/docs/designs/language.md)
for Planter 0.4.0, plus the `limit` clause and the comparisons and sums of later releases. Release 0.4.0
has none of them, and `limit` and `per` are ordinary identifiers there. Where this page and the design
differ, the design is right.

## Grammar

```text
text        := { clause }
clause      := ( fact | limit | operator | goal ) "."

fact        := term                                   // must be ground
limit       := "limit" NUMBER [ "per" VARIABLE { "," VARIABLE } ] terms
operator    := "operator" IDENT [ "(" VARIABLE { "," VARIABLE } ")" ] { section }
section     := "cost" NUMBER
             | "needs" conditions
             | "adds"  effect { "," effect }
             | "drops" terms                          // each section at most once
goal        := [ IDENT ] "?-" [ conditions ]

terms       := term { "," term }
term        := IDENT [ "(" argument { "," argument } ")" ]
argument    := VARIABLE | IDENT | NUMBER | STRING | "true" | "false"

conditions  := condition { "," condition }
condition   := term | comparison
comparison  := expression ( "<" | "<=" | ">" | ">=" ) expression
expression  := operand { ( "+" | "-" ) operand }
operand     := VARIABLE | NUMBER
effect      := IDENT [ "(" computed { "," computed } ")" ]
computed    := argument | expression

IDENT       := ASCII-letter { ASCII-letter | ASCII-digit | "_" }     // not a reserved word
VARIABLE    := "?" IDENT
NUMBER      := [ "-" ] digits [ "." digits ] [ ( "E" | "e" ) [ "+" | "-" ] digits ]
STRING      := '"' { any character except '"', '\', and line feed | '\"' | '\\' | '\n' } '"'
```

- Clauses of the four kinds may appear in any order.
- Whitespace and comments may appear between any two tokens and mean nothing. Whitespace is
  needed only where two tokens would otherwise read as one (`operator Wait`, not `operatorWait`).
  No whitespace is needed after a period: `at(a).at(b).` is two clauses.
- One token of lookahead decides each clause: `operator` starts an operator, `limit` a limit, `?-` an
  anonymous goal, and an identifier followed by `?-` a named goal. Any other identifier starts a fact.
- No comma separates a limit's key from its first pattern: `limit 1 per ?a, ?b on(?a, ?b, ?c)`. A
  comma after a key variable means that another key variable follows.
- An item of `needs` or of a goal that starts with an identifier is a term. One that starts with a
  variable or a number is a comparison.
- A sum is read from left to right, and there are no brackets.
- A section's terms are one or more, comma-separated. `needs` with nothing after it is an error.
- A parameter list holds one or more variables. It may repeat one: `operator Pair(?x, ?x)` has two
  parameters, both `?x`.
- Operators with the same name and different parameter counts are legal overloads. The same name
  and the same count is a `duplicateSchemaSignature`.
- There are no predicate declarations: any predicate may be used anywhere, once or many times.

## What each clause means

- **Fact**: a ground term. The facts form the initial state, a set, so a repeated fact counts
  once. The state is closed-world: a fact not listed is false.
- **Limit**: at most this many facts that match the patterns are true together, counted separately
  for each value of the `per` variables. The count is a whole number from 1 to 2147483647, written
  without a fraction or an exponent. The planner trusts a limit and does not check it against the
  operators.
- **Operator**: one operator schema. `needs` are the preconditions, `adds` the add list, `drops`
  the delete list. Applying a step gives `(state - drops) + adds`. An omitted section is empty.
  Without `cost`, the cost is 1. Within a section, terms keep their written order.
- **Goal**: a conjunction of zero or more terms, read existentially: `?- log(?t).` is satisfied by
  any `log` fact. Goals keep their written order. With two or more goals, every goal must be named
  and the names must be distinct.
- **Comparison**: true when both sides are numbers in that relation. Integers and doubles compare by
  exact value, so `4` and `4.0` are neither greater nor less than each other.
- **Sum**: worked out when the step is made, so facts and plans hold the result. Two integers give an
  integer, and anything with a double gives a double. A step does not apply when a value in a sum is
  not a number or the result does not fit in 64 bits.

All four together load into a **document**: the initial state, the schema set (operators and limits,
each in clause order), and the goals in order.

## Constants

| Written | Constant |
|---|---|
| `oak`, `Lobby`, `item_2` | string (a bare identifier) |
| `"Old Tom"`, `"0042"`, `"cost"` | string (quoted) |
| `42`, `-7`, `007` (= 7) | 64-bit signed integer |
| `4.5`, `4.0`, `1E-3`, `2e+10` | double |
| `true`, `false` | boolean |

A bare identifier and a quoted string with the same text are the same constant:
`at(guard, lobby)` and `at(guard, "lobby")` are one fact. Integer `4` and double `4.0` are
different constants. Uppercase identifiers are constants, not variables; variables start with `?`.

```plant
at(guard, lobby).
at(guard, "lobby").
label(item, "Old Tom", 0042, 4.0, true).

?- at(guard, ?where).
```

## Lexical rules

### Characters, lines, and columns

- Text is a sequence of Unicode code points; columns count code points, not bytes or UTF-16
  units.
- Lines and columns start at 1. Only a line feed starts a new line. A carriage return or a tab is
  one column like any other code point, so CRLF files count lines the same as LF files.
- One leading byte-order mark (U+FEFF) is skipped and takes no column. Anywhere else it is an
  `unexpectedCharacter`.
- A token's position is that of its first code point. The end of the text has a position too:
  after a final line feed it is column 1 of the next line.

### Whitespace and comments

- Whitespace is space, tab, carriage return, and line feed only. A no-break space, form feed, or
  vertical tab outside a string or comment is an `unexpectedCharacter`.
- `//` starts a comment that runs to the next line feed. A comment may hold anything, including
  `"` and `:-`. `//` inside a quoted string is part of the string. There is no block comment and
  no `%` comment.

### How each token begins

| First code point | Token |
|---|---|
| ASCII letter | An identifier or reserved word: the longest run of ASCII letters, digits, and `_` |
| ASCII digit | A number |
| `+` `-` directly after an operand | A sign. An operand is a variable or a number that stands as an argument or in a comparison, so `?a-1`, `?a -1` and `?a - 1` are the same sum |
| `-` elsewhere | A number if a digit follows; otherwise `unexpectedCharacter` |
| `+` elsewhere | `unexpectedCharacter` |
| `<` `>` | `<=` or `>=` if `=` follows; otherwise `<` or `>` |
| `?` | `?-` if `-` follows; a variable if a letter follows; otherwise `unexpectedCharacter` |
| `"` | A string |
| `:` | `rulesNotSupported` if `-` follows; otherwise `unexpectedCharacter` |
| `/` | A comment if `/` follows; otherwise `unexpectedCharacter` |
| `(` `)` `,` `.` | Punctuation. `.` always ends a clause and never starts a number (`.5` is not a number) |
| whitespace | Skipped |
| anything else | `unexpectedCharacter`, including `_`, `;`, `[`, `%`, `\`, and non-ASCII letters |

The lexer reads one token at a time as the parser asks for it, so a lexical error later in the
text never hides a syntax error earlier in it.

### Identifiers and reserved words

- An identifier is an ASCII letter followed by ASCII letters, digits, or `_`. It stops at the
  first other code point: in `café`, `caf` is the identifier and `é` is an `unexpectedCharacter`.
- Reserved words: `operator`, `cost`, `needs`, `adds`, `drops`, `limit`, `per`, `true`, `false`. They
  match exactly and case-sensitively, so `Cost` and `costs` are ordinary identifiers.
- A reserved word where a functor, an operator name, or a goal name is required is a
  `reservedWord`. As an argument, only `true` and `false` are allowed; write `"cost"` for the
  string.

### Variables

A variable is `?` followed directly by an identifier: `?tree`. `? tree` is an
`unexpectedCharacter` at the `?`. A variable named with a reserved word (`?cost`, `?true`) is a
`reservedWord` at the `?`. A variable's scope is its own operator or goal.

### Numbers

1. **Mantissa**: an optional `-` (only directly before a digit, and never directly after an operand,
   where it is a sign), then digits. Leading zeros are
   fine: `007` is 7.
2. **Fraction**: a `.` is part of the number only if a digit follows it. So `cost 4.` is a cost of
   4 ending the clause, and `cost 4.5.` is a cost of 4.5 ending the clause.
3. **Exponent**: `E` or `e`, an optional sign, and at least one digit. An incomplete exponent is
   not taken.
4. **No run-on**: a letter or `_` directly after a number is a `malformedNumber` at the number's
   start (`3rd`, `2E`, `10kg`).
5. **Integers** (no fraction, no exponent) must fit in 64 signed bits, or it is an
   `integerOutOfRange`. `-9223372036854775808` is valid.
6. **Doubles** round to the nearest double. One that overflows to infinity (`1E309`) is a
   `numberOutOfRange`; one that underflows becomes 0 and is fine. `-0` is integer 0.

### Strings

1. A string must close on the line it opens on. A line feed or the end of the text before the
   closing `"` is an `unterminatedString` at the opening quote. `\"` does not close it.
2. The only escapes are `\"`, `\\`, and `\n`. Any other `\x`, including `\t` and `\r`, is an
   `invalidEscape` at the backslash. Other characters, including tabs and non-ASCII text, are
   taken literally.
3. A string whose value is empty or only whitespace (after escapes, so `"\n"` too) is a
   `blankString` at the opening quote.

### Error precedence within a token

An error from a token's own text is raised when the token is read, before the parser decides
whether the token fits there. So `mature(oak3 ?cost).` is a `reservedWord` at the `?`, and
`mature(oak3 3rd).` is a `malformedNumber` at the `3`; neither is an `unexpectedToken`.

```plant fails=malformedNumber@1:13
mature(oak3 3rd).
```

## Loading phases

1. **Syntax phase.** Lexes and parses in one pass. **The first error ends the load** and is the
   only error reported. The checks that need only a clause's own text happen here:
   `nonGroundFact`, `parameterNotVariable`, `duplicateSection`, `invalidCost`, `invalidLimit`, and
   `expressionNotAllowed`. A clause is
   known to be a fact only at its period, so another error inside it is reported first:
   `canChop(?t) :- hasAxe.` is a `rulesNotSupported`, not a `nonGroundFact`.
2. **Semantic phase.** Runs only if the syntax is clean, and reports **every** error, sorted by
   line, then column, then kind name, without exact duplicates. It checks goal naming
   (`unnamedGoal`, `duplicateGoalName`), each operator alone (`unboundEffectVariable`,
   `unusedParameter`, `unbindableParameter`, at the operator's name), the variables of comparisons and
   sums (`unboundNumericVariable`, at the operator's or goal's name), each limit alone
   (`limitKeyNotInPattern`, `limitVariableShared`, at the word `limit`), and repeated signatures
   (`duplicateSchemaSignature`).

## Canonical layout

The writer emits exactly this, with line feeds only:

```text
<fact>.                         one per line, sorted

limit <n> per <?k>, <?l> <term>, <term>.    in clause order, one per line

operator <Name>(<?p>, <?q>) cost <n>
    needs <term>, <term>
    adds <term>
    drops <term>.               operators in clause order, one blank line between them

<name> ?- <term>, <term>.       goals in order, one per line
```

- Facts, limits, operators, and goals in that order, one blank line between groups. An empty group is
  left out with its blank line. A non-empty text ends with exactly one line feed.
- Facts are sorted: by functor (code point), then arity, then arguments left to right, constants
  by kind (string, integer, double, boolean) and then by value.
- `(` and the parameters only if there is at least one parameter; ` cost <n>` only if the cost is
  not 1. Sections in the order `needs`, `adds`, `drops`, each on its own line, four-space
  indent, an empty section left out. `operator Wait.` is one line.
- In `needs` and goals, the terms come first and then the comparisons, each in written order, with one
  space around every sign: `hp(?e, ?h), ?h - 3 <= 0`.
- An empty goal is `?- .` (or `<name> ?- .`).
- Strings are bare when they are an identifier and not a reserved word, otherwise quoted with
  `\"`, `\\`, and `\n` escaped. Doubles always show as doubles (`4.0`, `1E-05`, `1E+17`). Costs
  are written as numbers (`4`, `2.5`, `0`).

The language server's formatter uses the same layout but keeps your clause order and comments.

The firewood domain in canonical layout:

```plant
axeAvailable.
mature(birch7).
mature(oak3).

operator GetAxe cost 2
    needs axeAvailable
    adds hasAxe.

operator ChopLog(?tree) cost 4
    needs mature(?tree), hasAxe
    adds log(?tree), felled(?tree)
    drops mature(?tree).

operator MakeFirewood(?log)
    needs log(?log)
    adds hasFirewood.

?- hasFirewood.
```

## Out of scope

The language has no rules or derived predicates, negation, nested terms, arithmetic beyond `+` and
`-`, tests for equal or unequal, predicate declarations, includes or multi-file documents, planner options, or host cost functions in a
file. An operator with a computed cost is built in host code.
