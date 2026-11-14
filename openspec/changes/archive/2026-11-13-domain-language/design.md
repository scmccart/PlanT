# Design

## Context

See `proposal.md` for motivation and `specs/domain-language/spec.md` for the behavior. This
document fixes the decisions an implementer in any language needs: the grammar, the lexical rules
that are easy to get subtly different, the error kinds, the canonical layout, the document value,
and the conformance case format.

Constraints observed in the repository:

- **One design, three implementations** (ADR-0004). Anything two ports could read differently has
  to be pinned by shared data, as `corpus/` pins the planner and `fixtures/` pins substitution
  equality.
- **A term grammar already exists**, in `corpus/FORMAT.md`, parsed by test-only code in each
  scenario runner. Its identifiers are "a letter followed by letters or digits", where "letter"
  is each runtime's own Unicode table. It has no quoted strings.
- **String constants differ on blankness.** Rust's and TypeScript's symbol constructors reject an
  empty or White_Space-only string; .NET's string constant rejects only the empty string. Schema
  registration already reports four error kinds, collected (ADR-0005).
- **Scenario runners treat every JSON file under `corpus/` as a planning scenario**, so the
  language's cases cannot live there. `fixtures/` is the existing home for shared non-scenario
  data, and every language's CI path filter and test read grant already include it.
- **The core is pure** (ADR-0003) and the TypeScript package must keep zero runtime dependencies.
- **Positions disagree by default.** .NET and TypeScript strings index UTF-16 code units; Rust
  iterates Unicode scalar values. `planner.md`'s canonical condition order exists because of the
  same divergence.

## Goals / Non-Goals

**Goals:**

- A grammar small enough to implement by hand three times with no parser library, and precise
  enough that the three agree on every byte of input.
- A canonical written form that is byte-identical across implementations.
- A clause shape that later features (rules, includes, cost hooks) extend by adding a leading
  word or by using the reserved `:-`, without changing the meaning of any existing file.

**Non-Goals:**

- Error recovery, incremental parsing, or a lossless syntax tree. Those belong to the
  `language-server` change, which may build its own tolerant parser.
- Preserving comments or layout through load and write. The writer emits canonical text from
  values; it is not a formatter for existing files.
- Sharing parser code between implementations, or generating parsers from one grammar file.

## Decisions

### 1. Grammar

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

One token of lookahead decides every production. A clause that starts with `operator` is an
operator, one that starts with `?-` is an anonymous goal, and one that starts with an identifier
is a fact unless the token after a bare identifier is `?-`, which makes it a named goal.

**Alternatives considered.** A symbolic operator form and a brace-block form were rejected during
exploration: the first spends symbols that rules may want, the second reads as a different
language from the clauses around it. Rewrite-rule and effects-in-body forms were rejected because
each misstates STRIPS semantics (deletes of non-preconditions; atomic effects).

### 2. Lexical rules that must agree

These are the places three hand-written lexers would otherwise drift.

- **Characters are Unicode code points.** Each lexer iterates code points, never UTF-16 units or
  bytes, so columns and string contents agree.
- **Identifiers are ASCII.** The corpus grammar's "letter" depends on each runtime's Unicode
  tables, which change between runtime versions; ASCII is the same everywhere. Non-ASCII text is
  written in quoted strings. The cost is that a functor or name with a non-ASCII letter has no
  written form.
- **Whitespace is space, tab, carriage return, and line feed only.** Any other character outside
  a string or comment is an `unexpectedCharacter`.
- **Line and column.** Both start at 1. A line feed increments the line and resets the column to
  1; every other code point, including a carriage return and a tab, advances the column by one.
  A single leading U+FEFF is skipped and occupies no column.
- **A period ends a number only when no digit follows it.** After `digits`, a `.` followed by a
  digit continues the number; otherwise the number ends and the `.` is the clause terminator. So
  `cost 4.` is cost 4, and `cost 4.5.` is cost 4.5. No whitespace is required after a clause's
  period.
- **An exponent is taken only when complete.** After the mantissa, `E` or `e` followed by an
  optional sign and at least one digit is an exponent.
- **A number may not run into a name.** A number immediately followed by an ASCII letter or `_`
  is a `malformedNumber`, positioned at the number's first character.
- **Number typing.** A literal with neither `.` nor an exponent is a 64-bit signed integer
  (`integerOutOfRange` if it does not fit). Any other literal is a double, converted with
  round-to-nearest-even; a literal that converts to an infinity is `numberOutOfRange`.
- **`-`, `?`, `:`, `/` have one legal continuation each.** `-` must start a number. `?` followed
  by `-` is the query token and `?` followed by an ASCII letter starts a variable. `:-` is
  `rulesNotSupported`. `//` starts a comment. Anything else is an `unexpectedCharacter`.
- **Strings.** A string runs to the next unescaped `"`, across line breaks. A `\` followed by
  anything other than `"` or `\` is an `invalidEscape` at the backslash. End of text inside a
  string is an `unterminatedString` at the opening quote. A string whose value is blank is a
  `blankString`: empty, or only code points from a fixed list, the 25 with the Unicode White_Space
  property, which `docs/designs/language.md` lists one by one. Each lexer checks that list rather
  than a runtime Unicode table or its own symbol constructor, so the rule is the same in every
  implementation whatever the constructors accept.
- **Reserved words** are matched exactly and case-sensitively: `operator`, `cost`, `needs`,
  `adds`, `drops`, `true`, `false`. Where an identifier is required and a reserved word appears,
  the error is `reservedWord`.

**Alternative considered: Unicode identifiers.** Rejected because Unicode letter tables differ by
runtime version, so conformance would depend on which .NET, Rust, and Node are installed.

**Alternative considered: Prolog's end-of-clause rule** (a period must be followed by
whitespace). Rejected: the digit rule above removes the ambiguity without making layout
significant.

### 3. Two phases, two error policies

Loading runs in two phases.

1. **Syntax phase.** Lex and parse the whole text, building clause values with the position of
   each clause's name token. The first error ends the load with that single error. Checks that
   need only the clause's own text happen here: `nonGroundFact`, `parameterNotVariable`,
   `duplicateSection`, `invalidCost`.
2. **Semantic phase.** Reached only if the syntax phase succeeds. It collects every error, then
   sorts by line, column, and kind name, removing exact duplicates:
   - **Goal naming.** With two or more goals: `unnamedGoal` at each anonymous goal's `?-`, and
     `duplicateGoalName` at the name of each goal after the first with that name.
   - **Schema registration.** Each operator schema is registered **alone** to obtain its
     per-schema errors (`unboundEffectVariable`, `unusedParameter`, `unbindableParameter`),
     positioned at that clause's name. `duplicateSchemaSignature` is computed by the loader: one
     error at the name of each clause after the first with a given name and parameter count.
     If no errors were found, all schemas are registered together to build the document's schema
     set.

**Why register each schema alone.** Registration errors identify a schema by name and arity, which
is ambiguous exactly when signatures collide. The three per-schema kinds depend only on the one
schema, so registering it alone gives an unambiguous position at the cost of registering twice.

**Why first-error for syntax.** Recovery after a syntax error is where three parsers diverge, and
the conformance suite could not pin it without specifying the recovery algorithm.

Error kinds, fixed:

| Phase | Kinds |
|---|---|
| Syntax | `unexpectedCharacter`, `unexpectedToken`, `unexpectedEndOfText`, `unterminatedString`, `invalidEscape`, `blankString`, `malformedNumber`, `integerOutOfRange`, `numberOutOfRange`, `reservedWord`, `rulesNotSupported`, `nestedTerm`, `emptyArguments`, `nonGroundFact`, `parameterNotVariable`, `duplicateSection`, `invalidCost` |
| Semantic | `unnamedGoal`, `duplicateGoalName`, `unboundEffectVariable`, `duplicateSchemaSignature`, `unusedParameter`, `unbindableParameter` |
| Write | `unwritableName`, `unwritableVariable`, `unwritableCost`, `unwritableString` |

`unexpectedToken` is positioned at the offending token; `unexpectedEndOfText` at the position one
past the last code point. `nestedTerm` is at the inner `(`; `emptyArguments` at the `)`.

### 4. The document value

A **document** is an immutable value with structural equality holding:

- the **initial state** (a fact-store state);
- the **schema set** (validated, in clause order);
- the **goals**, an ordered list of pairs of an optional name and a goal.

Its construction enforces the goal-naming rule, so a document that violates it cannot exist and
the writer never re-checks it. Hosts may construct a document from values as well as load one,
which is how a write-only host and the conformance suite's write cases reach the writer.

Two documents are equal when their states are equal, their operator schemas are pairwise equal in
order **with equal costs**, and their goals are pairwise equal in order with equal names. Operator
schema equality ignores cost in every implementation, so document equality compares costs itself:
two static costs are equal when their values are equal, and a host-computed cost is equal only to
the same function. Without this, two documents differing only in a cost would compare equal and
the write-then-load property would not detect a lost cost.

### 5. Canonical layout

The writer emits exactly this, with line feeds only:

```text
<fact>.                         one per line, in planner.md's canonical condition order

operator <Name>(<?p>, <?q>) cost <n>
    needs <term>, <term>
    adds <term>
    drops <term>.               operators in schema-set order, one blank line between them

<name> ?- <term>, <term>.       goals in document order, one per line
```

- The three groups appear in that order, separated by one blank line. An empty group is omitted
  with its separator. A non-empty text ends with one line feed; an empty document writes the
  empty text.
- Sections appear in the order `cost`, `needs`, `adds`, `drops`, each on its own line indented by
  four spaces, except `cost`, which stays on the `operator` line. An empty section is omitted.
  `cost` is omitted when the cost is 1. The period follows the last thing written.
- List items are separated by a comma and one space. An empty goal is written `?- .`.
- **Strings** are written bare when the value is an identifier and not a reserved word, otherwise
  quoted with `"` and `\` escaped.
- **Integers** are written in decimal. **Doubles** use `planner.md`'s canonical double rendering,
  with `.0` appended when that rendering contains neither `.` nor `E`, so the value reads back as
  a double. Zero of either sign is written `0.0`.
- **Costs** use the canonical cost rendering unchanged (`4`, `2.5`); a cost has no integer or
  double distinction to preserve.

Write failures: `unwritableName` for a functor, operator name, or goal name that is not an
identifier or is reserved; `unwritableVariable` for a variable whose name is not an identifier,
is reserved, or carries a standardize-apart generation; `unwritableCost` for a host-computed
cost; `unwritableString` for a blank string constant (decision 2's rule), which quoted would load
as a `blankString`. Only a string constant constructor that accepts a blank value (.NET's) lets a
document reach `unwritableString`, but every writer checks. The writer reports the first failure
in writing order.

### 6. Conformance cases live under `fixtures/language/`

```text
fixtures/language/
  README.md                       the case format, for a contributor adding a case
  load/<name>.plant               source text, byte-exact
  load/<name>.json                the expectation
  load/<name>.canonical.plant     optional: expected written text
  write/<name>.json               a document and its expected text or write failure
```

A `load` expectation is one of:

```json
{ "name": "firewood", "expect": { "kind": "document",
    "facts": [ { "functor": "mature", "args": [ { "string": "oak3" } ] } ],
    "operators": [ { "name": "ChopLog", "parameters": ["tree"], "cost": 4,
                     "needs": [], "adds": [], "drops": [] } ],
    "goals": [ { "name": "warm", "conditions": [] } ] } }

{ "name": "unterminated-string", "expect": { "kind": "errors", "phase": "syntax",
    "errors": [ { "kind": "unterminatedString", "line": 3, "column": 14 } ] } }
```

- Terms use the one-key object shape `fixtures/README.md` already defines for the substitution
  fixture, so no runner needs a term parser to read expectations. 64-bit integers are carried as
  decimal strings, because JSON numbers cannot hold them exactly in every runtime.
- Facts are compared as a set; operators and goals in order. Errors are compared as an ordered
  list of kind, line, and column.
- For a `document` case the runner also checks the writer: writing the loaded document must equal
  `<name>.canonical.plant`, or the source itself when that file is absent, and loading that
  written text must give an equal document.
- A `write` case holds a document in the same JSON vocabulary (an operator's `cost` may be
  `{ "host": true }`) and expects either `{ "kind": "text", "text": "..." }` or
  `{ "kind": "writeError", "errorKind": "..." }`.
- `name` must equal the file's base name. Unknown properties and unreadable files fail the run, as
  in the corpus.
- `.plant` files under `fixtures/language/` are marked `-text` in `.gitattributes`, so a checkout
  never rewrites the line endings that position cases depend on.

**Alternative considered: `corpus/language/`.** Rejected because all three scenario runners load
every JSON file under `corpus/` as a planning scenario.

**Alternative considered: source embedded in JSON.** Rejected: multi-line text is unreadable as a
JSON string, and real `.plant` files double as samples for the language server.

### 7. A fourth layer

The language is a layer above the planner: it depends on unification (terms), the fact store
(state), and the planner (operator schemas, schema set, goals), and nothing depends on it. Each
implementation's existing layering check gains this layer. The implementation is a hand-written
lexer and recursive-descent parser with no third-party runtime dependency.

The scenario runners keep their own term parsers. They parse the corpus's term grammar, which
differs from this one (Unicode letters, no quoted strings, no reserved words), and the corpus must
not start depending on the code it will eventually be used to judge.

### 8. Shared contract documents

- `docs/designs/language.md` becomes the authoritative, language-agnostic statement of decisions
  1 to 6. `planner.md` gains a pointer to it.
- **ADR-0011** records that the language's grammar and conformance suite are a shared contract
  under ADR-0004, that divergence between implementations is a failing conformance case, that
  identifiers are ASCII, and that `:-` is reserved for rules, which need their own ADR.

## Risks / Trade-offs

- **[Three lexers disagree on an input no case covers]** → The conformance suite carries a case
  for every rule in decision 2 and every error kind in decision 3. Rust adds a property test that
  loading never panics and that write-then-load is the identity over generated documents; a
  disagreement found later is fixed by adding the case.
- **[The APIs disagree on what they accept]** → "Loads if and only if the API accepts" inherits any
  difference between the three APIs, for example a repeated parameter (`operator A(?x, ?x)`,
  which every registration accepts). Conformance cases pin the cases we know of; a divergence they
  expose is an existing cross-language bug to fix under ADR-0004, not something the language
  papers over. Blank strings are the exception, because the constructors disagree on them: the
  language fixes its own list of blank code points and refuses to write a blank string, so no
  constructor decides the rule.
- **[ASCII-only names exclude existing domains]** → Only names are restricted; any string
  constant can be quoted. A host with non-ASCII functors gets `unwritableName` as a value, not
  silent corruption. Widening the identifier set later is backward compatible.
- **[Two text forms for a fact]** → The display form stays lossy for unusual strings and the
  language form is exact. `language.md` states which to use for what.
- **[Reserved words collide with a domain's predicates]** → A domain with a predicate named
  `cost` or `needs` cannot be written. The list is short and fixed here; any later keyword is
  introduced only at the start of a clause, where an existing file cannot have used it except as
  a zero-argument fact or goal name, and that change would be called out as breaking.
- **[First-error syntax reporting is tedious without tooling]** → Accepted; the language server
  reports many errors at once and must agree with the loader on the first.
- **[Registering schemas twice]** → Linear in the number of operators and paid once per load.

## Migration Plan

Additive: no existing API, file format, or rendering changes. Rollback is removing the new layer,
the fixtures, and the documents. Per ADR-0007 the change is a `feat` and every language releases
at the next shared minor.

## Open Questions

- Whether the three scenario runners should later migrate from their private term parsers to the
  language's term parser. This does not affect this change.
