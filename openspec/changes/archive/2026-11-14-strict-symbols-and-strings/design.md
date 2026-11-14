# Design

## Context

See proposal.md for motivation. The current state, read from the code:

- **Variable names.** Every implementation checks only that a variable name is not blank. `?tree` passes, the `?` stays in the name, and rendering prefixes another `?`.
- **Blank checks.** Rust and TypeScript reject a symbol that is empty or holds only Unicode White_Space code points, for functors, variable names, and string constants alike. .NET rejects only the empty string for a string constant, and for functors and variable names it uses the platform's whitespace test. A test written during implementation showed that on the current .NET runtime that test accepts exactly the 25 White_Space code points, so .NET's functor and variable-name checks already agreed with the other two; only its string constant differed.
- **Strings in the language.** `language.md` reads a string in three steps: extent, escapes, value. The extent runs to the closing quote wherever it is, so a string may span lines. The escapes are `\"` and `\\`. The writer writes a line feed as itself.
- **Blank strings in the language.** Because the constructors disagreed, `language.md` carries its own list of the 25 White_Space code points, the writer has an `unwritableString` error for a blank string constant, and the fixtures format has a special pass rule for the `unwritable-blank-string` write case.
- **Release state.** The language was merged but has not been released, so its error kinds and file format can still change without breaking a released version. The constructors have been released (`0.2.x`).

## Goals / Non-Goals

**Goals:**

- The same input builds the same symbol, or fails, in every implementation.
- A variable's name never contains its own notation.
- A missing closing quote is reported on the line where the string opens.
- Every string constant the term model accepts can be written to a file and read back equal.

**Non-Goals:**

- A general escape syntax. Only `\n` is added.
- Trimming or normalizing symbols. A symbol is kept exactly as given or rejected.
- Changing rendering outside the writer.

## Decisions

### 1. One blank rule, defined by a fixed list

A symbol is blank when it is empty or every code point in it is one of the 25 code points with the Unicode White_Space property. The list already in `language.md` becomes the term model's definition: `planner.md` states the rule and the list, and `language.md` refers to it instead of owning it.

Each implementation applies the rule to functors, variable names, and string constants at construction. Every implementation checks against the fixed list and not its platform's whitespace test, so the rule cannot drift when a runtime's Unicode tables change. The only behavior change is that .NET starts rejecting whitespace-only string constants. U+001C, a control character that some other platforms count as whitespace and that is not on the list, is accepted everywhere and is used as the test input that guards the list.

*Alternative: use each platform's whitespace test.* Rejected: the tests agree today, but nothing keeps them agreeing, and the contract would then be whatever three runtimes happen to ship.

*Alternative: loosen Rust and TypeScript to accept whitespace-only strings.* Rejected by the user. Such constants would exist everywhere and could never be written to a file.

### 2. A leading `?` in a variable name is a construction failure

Construction fails when the first code point of the name is `?`. A `?` later in the name is allowed: it cannot be confused with the marker, and the language's writer already refuses any name that is not an identifier.

The failure is distinguishable from the blank-symbol failure, so a caller sees why the name was refused. In the implementations whose construction failures are values with a kind, this is a new kind. In the implementation whose construction failures are exceptions, it is the same exception type with a message that names the leading `?`.

The rule applies to the public construction of authored variables only. Standardize-apart renaming builds a fresh copy from an existing variable's name, which already passed the check, so the internal path needs no check and renaming is unchanged.

*Alternative: strip the `?`.* Rejected by the user. Two spellings would build one variable, and existing `?x` variables would silently change identity.

### 3. A string closes on the line it opens on

The extent step changes: the scan for the closing quote stops at the first line feed as well as at the end of the text. Either way the string is an `unterminatedString`, positioned at the opening quote. No new error kind is needed, and the order of the three steps is unchanged: extent is still decided before escapes, so a string with a bad escape and no closing quote on its line reports `unterminatedString`.

Only a line feed ends the scan. `language.md` already says a carriage return is never a line break, so a raw carriage return inside a string stays part of the value, as does a raw tab. A file with carriage-return line-feed line endings is still caught, at the line feed.

*Alternative: a new error kind such as `lineBreakInString`.* Rejected: the author's mistake is the same one (no closing quote), the position is the same, and a new kind would be one more thing for every implementation and the language server to carry.

### 4. `\n` is the third escape

`\n` between the quotes denotes a line feed. Any other escape, including `\t` and `\r`, is still an `invalidEscape` at the backslash. The blank check runs on the value after escapes are read, so `"\n"` is a `blankString`.

The writer writes each line feed in a quoted string as `\n`. Every other code point is still written as itself, including a carriage return and a tab. A string holding a line feed is never an identifier, so it is always quoted.

*Alternative: no new escape.* Rejected by the user. A string constant holding a line feed would have no written form.

*Alternative: add `\r` and `\t` as well.* Not done. They are not needed for every string to be writable, because a raw carriage return or tab inside a string still loads. They can be added later without breaking any file.

### 5. Remove `unwritableString`

After decision 1 no implementation can build a blank string constant, and after decision 4 every string constant has a written form. The `unwritableString` write error kind therefore has no cause. It is removed from `language.md`, from each implementation's write error, and from the conformance cases, together with the special pass rule in `fixtures/language/README.md`. The write error kinds return to three: `unwritableName`, `unwritableVariable`, `unwritableCost`.

The loader keeps its `blankString` error. It reports a position, which a constructor failure cannot, and it is decided by the same list.

*Alternative: keep the kind as a defensive check.* Rejected: a check for a state that cannot be built is dead code in three languages, and the kind would stay in the public contract with no way to test it.

### 6. Conformance cases

Under `fixtures/language/`:

| Case | Change |
|---|---|
| `load/multi-line-string` | Replaced by `load/line-break-in-string`: the same text now expects `unterminatedString` at the opening quote. |
| `load/string-escapes` | Gains a string using `\n`. |
| `load/unknown-escape` | Uses `\t` instead of `\n`. |
| `load/blank-string` | Its source held a raw line feed inside the string, which is now unterminated; the line feed is removed and the `blankString` expectation kept. A new `load/blank-string-escaped-line-feed` case pins `"\n"` as `blankString`. |
| `load/unterminated-string` | Files unchanged. Its string is now ended by the line feed on its own line, not by the end of the text. |
| `load/unterminated-string-at-end-of-text` | New: the text ends inside a string with no line feed after it. |
| `load/backslash-before-line-break` | New: a line feed right after a `\` still ends the string; `unterminatedString`, not `invalidEscape`. |
| `load/raw-tab-and-carriage-return-in-string` | New: a raw tab and a raw carriage return stay in the value and are written as themselves. |
| `write/line-feed-written-as-escape` | New: a string with a line feed is written on one line with `\n`. |
| `write/unwritable-blank-string` | Removed. |

The symbol rules of decisions 1 and 2 are construction rules of the term model, not planning behavior, so they are pinned by each implementation's unit tests using the same inputs (the scenarios in the `unification` delta), not by scenario-corpus cases. The scenario corpus and its format do not change.

## Risks / Trade-offs

- **Hosts that pass `?x` to a variable constructor break.** → This is the intended effect: those hosts have variables that render as `??x` today. The failure names the leading `?`. The change is released as a breaking change under ADR-0007.
- **.NET hosts that build whitespace-only string constants break.** → Same release note. No such use exists in this repository's code, tests, or corpus.
- **A `.plant` file with a multi-line string stops loading.** → The language has not been released, so no file outside this repository can depend on it. The error is positioned at the opening quote, and `\n` is the replacement.
- **A string with a raw carriage return still loads.** → Accepted. It keeps the change to the one code point the user asked about and matches the existing rule that a carriage return is not a line break.
- **The White_Space list could change in a future Unicode version.** → The rule is the fixed list of 25 code points, not the live property. Each implementation has a test that checks its blank test against the list.
