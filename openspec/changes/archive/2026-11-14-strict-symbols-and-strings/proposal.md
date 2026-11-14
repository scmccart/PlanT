# Proposal

## Why

The `domain-language` change exposed three places where a value can be built or written in a way that surprises its author. A variable built from the name `?tree` keeps the `?` in its name, renders as `??tree`, and is a different variable from `tree`. The .NET string constant accepts a whitespace-only string that Rust and TypeScript reject, so the same host code builds a constant in one language and fails in the others. A quoted string in a `.plant` file may run across lines, so one missing closing quote swallows the rest of the file into a string. All three are cheapest to fix now, before the language's first release and while the version is `0.x`.

## What Changes

- **BREAKING** A variable name that begins with `?` is rejected at construction in every implementation. The `?` is notation added when a variable is rendered; it is never part of the name.
- **BREAKING** One blank rule for every symbol (functor, variable name, string constant) in every implementation: a symbol is blank when it is empty or holds only code points with the Unicode White_Space property, and a blank symbol is rejected at construction. Today .NET accepts a whitespace-only string constant. Every implementation now checks against the same fixed list instead of its platform's whitespace test.
- **BREAKING** A raw line feed inside a quoted string is a syntax error (`unterminatedString`, positioned at the opening quote). Until now the string continued onto the next line.
- A new escape `\n` denotes a line feed inside a quoted string. The escapes are now `\"`, `\\`, and `\n`. The writer writes a line feed in a string as `\n`, so every string constant still has a written form.
- The write error kind `unwritableString` is removed. Its only cause was a blank string constant, which no implementation can build any more.
- The conformance cases under `fixtures/language/` change to match: the multi-line string case becomes an error case, the escape cases cover `\n`, a write case pins `\n` on output, and the `unwritable-blank-string` case and its special pass rule are removed.
- `docs/designs/language.md` and `docs/designs/planner.md` are updated to state the new rules.

## Capabilities

### New Capabilities

None.

### Modified Capabilities

- `unification`: adds the construction rules for symbols (no blank symbol, one definition of blank) and for variable names (no leading `?`).
- `domain-language`: the quoted-string requirement no longer lets a string span lines and gains the `\n` escape; the writer requirement writes a line feed as `\n`; the unwritable-document requirement drops the blank-string case.

## Impact

- **APIs:** the variable and string constant constructors in `dotnet/`, `rust/`, and `typescript/` reject inputs they accepted before. Rust and TypeScript gain one construction error kind for the variable-name rule. The language's write error loses `unwritableString` in all three.
- **Code:** the term model, lexer, and writer in each implementation, and each language's tests.
- **Shared inputs:** `docs/designs/language.md`, `docs/designs/planner.md`, `fixtures/language/` and its `README.md`.
- **Release:** a breaking change. Under ADR-0007 a breaking change while the version is `0.x` bumps the shared minor version and releases every language.
- **ADRs relied on:** ADR-0004 (one design, every implementation agrees), ADR-0007 (versioning of breaking changes before 1.0), ADR-0011 (the language is a shared contract defined by `language.md` and the conformance cases). None is amended or superseded.

**Out of scope:** the language server; any other escape (`\t`, `\r`, Unicode escapes); making a raw carriage return or tab inside a string an error; non-ASCII identifiers; changing how terms render outside the writer; the scenario corpus format and the scenario runners' own term parsers.
