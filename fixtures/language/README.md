# Language Conformance Cases

This folder is the shared conformance suite for the Planter language. It pins
[`docs/designs/language.md`](../../docs/designs/language.md) as data: every implementation's normal
test run executes every case here, and a case that fails in one implementation is a bug in that
implementation, never a valid variation
([ADR-0011](../../docs/adr/0011-plant-language-is-a-shared-contract.md)).

This document is written for a contributor adding a case. You should not need to read a parser to
author one, but you do need `language.md`, because every expected position and canonical text is
worked out by hand from it.

## Layout

```text
fixtures/language/
  README.md                       this document
  load/<name>.plant               source text, byte-exact
  load/<name>.json                the expectation
  load/<name>.canonical.plant     optional: the expected written text
  write/<name>.json               a document and its expected text or write failure
```

- A **load case** is the family `load/<name>.plant`, `load/<name>.json`, and, for a case that
  expects a document, optionally `load/<name>.canonical.plant`.
- A **write case** is the single file `write/<name>.json`.
- `<name>` is lowercase words joined by `-`. The case's `name` property equals it.

`.plant` files are UTF-8 and are marked `-text` in the root `.gitattributes`, so a checkout never
rewrites the line endings that position cases depend on. A runner reads a `.plant` file's bytes
and decodes them as UTF-8 **without stripping a byte order mark**: skipping a leading U+FEFF is
the loader's job, and `leading-bom` tests it. (.NET's `File.ReadAllText` strips one; decode the
bytes with `Encoding.UTF8.GetString` instead.)

## Load cases

The `.plant` file is the text handed to the loader. The `.json` file says what loading it must
produce.

```json
{
  "name": "firewood",
  "description": "What this case pins, for the next reader.",
  "expect": { "kind": "document", "facts": [], "operators": [], "goals": [] }
}
```

| Field | Type | Required | Meaning |
|---|---|---|---|
| `name` | string | yes | The case's identity: the file's base name. Every failure names it. |
| `description` | string | no | What the case pins. Never read by a runner beyond its type. |
| `expect` | object | yes | One of the two expectation kinds below. |

### `document` expectations

Loading must succeed with this document.

| Field | Type | Required | Meaning |
|---|---|---|---|
| `kind` | `"document"` | yes | |
| `facts` | fact[] | yes | The initial state, **compared as a set**. Listing a fact twice is a malformed case. |
| `limits` | limit[] | no (none) | The schema set's limits, **compared in order**. Left out, the document must hold none. |
| `operators` | operator[] | yes | The schema set's operators, **compared in order**. |
| `goals` | goal[] | yes | The goals, **compared in order**. |

A runner also checks the writer on every `document` case:

1. Writing the loaded document must give exactly the text of `<name>.canonical.plant`, or the
   source `<name>.plant` itself when no `.canonical.plant` exists (the source is then already
   canonical).
2. Loading that written text must give a document equal to the loaded one.

A `.canonical.plant` file that matches its source byte for byte is a malformed case: delete it.

### `errors` expectations

Loading must fail with exactly these errors.

```json
{ "kind": "errors", "phase": "syntax",
  "errors": [ { "kind": "unterminatedString", "line": 3, "column": 14 } ] }
```

| Field | Type | Required | Meaning |
|---|---|---|---|
| `kind` | `"errors"` | yes | |
| `phase` | `"syntax"` or `"semantic"` | yes | Which policy applies. A `syntax` expectation lists exactly one error. |
| `errors` | error[] | yes | The expected errors, **compared as an ordered list** of kind, line, and column. |

Each error is `{ "kind": <kind>, "line": <int>, "column": <int> }`. The kind is a load error kind
from `language.md`'s Error kinds table, spelled as there. Lines and columns are 1-based, columns
counted in code points (`language.md`, Characters and positions). Message wording is never
compared.

A runner rejects a case whose `phase` disagrees with an error's kind (every kind belongs to one
phase), a `syntax` case that lists other than one error, a semantic list that is not sorted by
line, column, and kind name, and an `errors` case that has a `.canonical.plant`.

## Write cases

A write case holds a document as data. The runner builds the document from values through the
public API (term constructors, the fact-store state, schema registration, the document
constructor) and writes it.

```json
{
  "name": "default-cost-omitted",
  "description": "What this case pins.",
  "document": { "facts": [], "operators": [], "goals": [] },
  "expect": { "kind": "text", "text": "operator Rest\n    adds rested.\n" }
}
```

| Field | Type | Required | Meaning |
|---|---|---|---|
| `name` | string | yes | The file's base name. |
| `description` | string | no | What the case pins. |
| `document` | object | yes | `facts`, `operators`, and `goals`, all required, and optionally `limits`, in the vocabulary below. |
| `expect` | object | yes | `{ "kind": "text", "text": <string> }` or `{ "kind": "writeError", "errorKind": <kind> }`. |

- **`text`**: writing must succeed with exactly this text. The runner then loads the text and
  checks the result equals the case's document, so every `text` case is also a round-trip case.
- **`writeError`**: writing must fail, and the failure's kind must be `errorKind`: one of
  `unwritableName`, `unwritableVariable`, or `unwritableCost`. Only the kind is compared.

The document must be constructible: its schemas must register and its goals must obey the
goal-naming rule. A document the API rejects is a malformed case, never a passing one.

## Vocabulary

Both case kinds describe documents with the same objects.

### Terms

A term is an object with **exactly one** key. This is the shape
[`fixtures/README.md`](../README.md) defines for the substitution fixture, so no runner needs a
term parser to read an expectation, with two differences: integers are carried as strings, and
write cases may use `renamedVariable`.

| Term | Example | Meaning |
|---|---|---|
| `variable` | `{ "variable": "tree" }` | A variable, as a **bare** name without the `?` sigil. |
| `string` | `{ "string": "Old Tom" }` | A string constant. |
| `long` | `{ "long": "-9223372036854775808" }` | A 64-bit integer constant, as a **decimal string**, because JSON numbers cannot hold every 64-bit integer exactly in every runtime. |
| `double` | `{ "double": 4.5 }` | A finite double constant, as a JSON number. `{ "long": "4" }` and `{ "double": 4.0 }` are different constants. |
| `bool` | `{ "bool": true }` | A boolean constant. |
| `renamedVariable` | `{ "renamedVariable": "x" }` | Write cases only: the variable `?x` after standardize-apart renaming, so it carries a nonzero generation. The runner makes one renaming per case and renames `Variable("x")` through it, so every `renamedVariable` with the same name in one case is the same variable. |

Double values are written as plain JSON numbers whose value any correctly rounding JSON parser
reads exactly. A Rust runner enables serde_json's `float_roundtrip` feature so that guarantee
holds. Prefer short values over ones at the edge of the double range.

### Sums and comparisons

```json
{ "sum": { "first": { "variable": "h" },
           "rest": [ { "sign": "-", "operand": { "long": "2" } },
                     { "sign": "+", "operand": { "double": 0.5 } } ] } }

{ "left": { "variable": "a" }, "relation": ">=", "right": { "long": "1" } }
```

A **sum** is one more object with exactly one key, `sum`. It has a `first` operand and a `rest`: a
list, never empty, of objects with a `sign`, `+` or `-`, and an `operand`. An operand is a term with
the key `variable`, `long`, `double` or, in a write case, `renamedVariable`. A sum may stand only as
an argument in `adds` and as a side of a comparison.

A **comparison** has a `left` and a `right`, each an operand or a sum, and a `relation`: `<`, `<=`,
`>` or `>=`. Sums and comparisons are compared as written: `?h - 2 - 1` is not `?h - 3`.

### Facts, limits, operators, and goals

```json
{ "functor": "mature", "args": [ { "string": "oak3" } ] }

{ "count": 1, "key": ["item"],
  "patterns": [ { "functor": "in", "args": [ { "variable": "item" }, { "variable": "room" } ] },
                { "functor": "holding", "args": [ { "variable": "item" } ] } ] }

{ "name": "ChopLog", "parameters": ["tree"], "cost": 4,
  "needs": [ { "functor": "mature", "args": [ { "variable": "tree" } ] },
             { "functor": "hasAxe", "args": [] } ],
  "adds":  [ { "functor": "log", "args": [ { "variable": "tree" } ] } ],
  "drops": [] }

{ "name": "warm", "conditions": [ { "functor": "hasFirewood", "args": [] } ] }
```

| Object | Field | Type | Meaning |
|---|---|---|---|
| fact | `functor` | string | The functor. |
| fact | `args` | term[] | The arguments, in order. Empty for a zero-argument fact. |
| limit | `count` | number | How many matching facts can hold together: an integer. |
| limit | `key` | string[] | The key variables' names, bare. Empty for a limit with no `per`. The key is a set, so its order here does not matter. |
| limit | `patterns` | fact[] | The patterns, in order. |
| operator | `name` | string | The operator's name. |
| operator | `parameters` | string[] | Parameter names, bare, in order. |
| operator | `cost` | number or object | A static cost as a JSON number (`1` when the source has no `cost` section). In write cases only, `{ "host": true }` is a host-computed cost: the runner supplies any cost function. |
| operator | `needs` | fact[] | The preconditions, in order. |
| operator | `comparisons` | comparison[] | The comparisons of `needs`, in order, apart from its terms. May be left out when there are none. |
| operator | `adds` | fact[] | The add list, in order. An argument may be a sum. |
| operator | `drops` | fact[] | The delete list, in order. |
| goal | `name` | string or `null` | The goal's name, or `null` for an anonymous goal. |
| goal | `conditions` | fact[] | The goal's conditions, in order. Empty for the empty goal. |
| goal | `comparisons` | comparison[] | The goal's comparisons, in order. May be left out when there are none. |

Every field in these tables is required, except `comparisons`. A runner compares an operator field
by field (name, parameters, cost, the three lists, and the comparisons), not through schema equality
alone, because some schema equalities exclude the cost.

## Malformed cases fail the run

As in the scenario corpus, a runner never skips what it does not understand. Each of these fails
the run, naming the file:

- a `.json` file that does not parse, or whose `name` differs from its base name;
- an unknown property at any level, a missing required property, or a value of the wrong type;
- a term object with zero keys or more than one key, or `renamedVariable` in a load case;
- a sum anywhere but in `adds` or a comparison, a sum with an empty `rest`, an operand that is not a
  variable or a number, or an unknown `sign` or `relation`;
- a load `.json` without its `.plant`, a `.plant` without its `.json`, or a `.canonical.plant`
  without both;
- any other file in `load/` or `write/`;
- a document the API rejects in a write case, or an expectation that breaks the checks above.

## Adding a case

1. Write the source (for a load case) with an editor or tool that keeps its bytes exactly,
   including line endings. Check a case that depends on bytes (a carriage return, a byte order
   mark, a non-ASCII character) with a hex dump.
2. Work out the expectation by hand from `language.md`: the document, every error's line and
   column, and the canonical text. Do not copy an implementation's output; the case exists to
   judge implementations.
3. If the source is not canonical, add `<name>.canonical.plant` with the exact written text,
   ending in one line feed.
4. Say in `description` which rule the case pins.
