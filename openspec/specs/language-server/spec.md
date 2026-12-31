# language-server Specification

## Purpose

Editor support for Planter language (`.plant`) files: a language server that reports load errors and lint warnings, navigates and explains a file's predicates, operators and variables, and formats it, while always agreeing with the loader.

## Requirements

### Requirement: The server speaks LSP over stdio
The language server SHALL be a standalone executable that implements the Language Server Protocol over standard input and output for documents with the `.plant` extension, and SHALL treat each document independently: no feature SHALL read or depend on another document.

#### Scenario: Initialize and open a document
- **WHEN** a client starts the server, completes the `initialize` handshake, and opens a `.plant` document
- **THEN** the server advertises the features this capability defines and publishes diagnostics for that document

#### Scenario: Clean shutdown
- **WHEN** the client sends `shutdown` followed by `exit`
- **THEN** the server process exits with status 0

### Requirement: Positions are converted, never reinterpreted
The server SHALL negotiate the position encoding, choosing UTF-32 when the client offers it and UTF-16 otherwise, and SHALL convert every position between the language's code-point columns and the negotiated encoding, so a position always denotes the same character in both.

#### Scenario: A character outside the Basic Multilingual Plane
- **WHEN** a line holds `"🌲" x` followed by an error at `x`, and the client negotiated UTF-16
- **THEN** the reported column counts the tree as two code units, and under UTF-32 as one, and both point at `x`

### Requirement: Load errors are diagnostics that agree with the loader
The server SHALL report a document's load errors as error diagnostics whose code is the load error's kind and whose start position is the load error's position. When the document has a syntax error, the earliest reported error SHALL be exactly the error the loader returns. When it has none, the semantic errors SHALL be exactly the loader's.

#### Scenario: Agreement on every conformance case
- **WHEN** the server diagnoses the source of each load case in `fixtures/language/`
- **THEN** for an error case its earliest error diagnostic has the kind and position the case expects, and for a valid case it reports no error diagnostic

#### Scenario: Semantic errors together
- **WHEN** a syntactically valid document has an unnamed goal among two goals and an operator with an unused parameter
- **THEN** both errors are reported, at the positions the loader reports

### Requirement: Later syntax errors are reported after recovery
The server SHALL report, as error diagnostics, every syntax error the language layer's recovering parser records: the first one, plus the first error of each later clause that has one. Errors after the first SHALL NOT change the first.

#### Scenario: Two broken clauses
- **WHEN** a document holds `mature(?x).`, then `tree(oak).`, then `operator 3.`
- **THEN** it reports `nonGroundFact` at the variable and an error at the `3`, and no error for `tree(oak).`

### Requirement: Lints report likely mistakes as configurable diagnostics
When a document has no syntax error, the server SHALL evaluate the lints `PLANT001` through `PLANT006`, keyed on predicate name and arity, and report each finding as a diagnostic whose code is the lint's ID, with default severity warning. Lints SHALL NOT be reported for a document with a syntax error, and SHALL NOT alter any load error.

#### Scenario: A clean domain has no lints
- **WHEN** every needed or queried predicate is supplied, every added predicate is read, every dropped predicate is supplied, each name has one arity, every initial fact is read, and every limit is on a supplied predicate
- **THEN** no lint diagnostic is reported

#### Scenario: Lints stay silent on a broken document
- **WHEN** a document has a syntax error
- **THEN** only error diagnostics are reported

### Requirement: PLANT001 flags a predicate nothing supplies
`PLANT001` SHALL report each occurrence, in a `needs` section or a goal, of a predicate that no initial fact holds and no operator adds.

#### Scenario: A misspelled precondition
- **WHEN** an operator needs `hasAxe` but the only supplier adds `hasAx`
- **THEN** `PLANT001` is reported at `hasAxe` in the `needs` section

### Requirement: PLANT002 flags an effect nothing reads
`PLANT002` SHALL report each occurrence, in an `adds` section, of a predicate that no `needs` section and no goal reads.

#### Scenario: An unread effect
- **WHEN** `ChopLog` adds `felled(?tree)` and no operator needs `felled/1` and no goal queries it
- **THEN** `PLANT002` is reported at `felled(?tree)`

### Requirement: PLANT003 flags a drop that can have no effect
`PLANT003` SHALL report each occurrence, in a `drops` section, of a predicate that no initial fact holds and no operator adds.

#### Scenario: Dropping a fact that is never true
- **WHEN** an operator drops `wet` and no fact or operator supplies `wet/0`
- **THEN** `PLANT003` is reported at `wet`

### Requirement: PLANT004 flags one name used with different arities
`PLANT004` SHALL report each occurrence of a functor whose arity differs from that functor's most frequent arity in the document, ties going to the arity that occurs first.

#### Scenario: A missing argument
- **WHEN** `mature(oak)` and `mature(elm)` are facts and an operator needs `mature`
- **THEN** `PLANT004` is reported at the `mature` with no arguments, and not at the facts

### Requirement: PLANT005 flags an initial fact nothing reads
`PLANT005` SHALL report each initial fact whose predicate no `needs` section and no goal reads.

#### Scenario: A stray fact
- **WHEN** `raining.` is a fact and nothing needs or queries `raining/0`
- **THEN** `PLANT005` is reported at `raining`

### Requirement: Lint severity is configured through .editorconfig
The server SHALL read `plant_diagnostic.<ID>.severity` from the `.editorconfig` properties that apply to the document's path, with the values `none`, `suggestion`, `warning`, and `error`. `none` SHALL suppress the lint, and `suggestion` SHALL report it as information. An absent or unrecognized value SHALL leave the default. Load errors SHALL NOT be configurable.

#### Scenario: Turning a lint off for a folder
- **WHEN** an `.editorconfig` has a section `[host/*.plant]` with `plant_diagnostic.PLANT005.severity = none`
- **THEN** `PLANT005` is not reported for `host/world.plant`, and is still reported for other `.plant` files

#### Scenario: Raising a lint to an error
- **WHEN** `plant_diagnostic.PLANT001.severity = error` applies
- **THEN** `PLANT001` findings are reported with error severity

### Requirement: Host predicates can be excluded per lint
The server SHALL read `plant_diagnostic.<ID>.excluded_predicates` as a comma-separated list of `name/arity` entries and SHALL NOT report that lint for any listed predicate. A malformed entry SHALL be ignored and logged, and SHALL NOT affect the other entries.

#### Scenario: An effect the host reads
- **WHEN** `plant_diagnostic.PLANT002.excluded_predicates = felled/1` applies and `felled(?tree)` is an unread effect
- **THEN** `PLANT002` is not reported for it, and is still reported for other unread effects

### Requirement: Configuration changes take effect without a restart
When an `.editorconfig` that applies to an open document changes, the server SHALL re-resolve that document's configuration and republish its diagnostics. When the client supports dynamically registered file watching, the server SHALL watch `**/.editorconfig` and refresh on each reported change. When the client does not support it, or rejects the registration, the server SHALL instead refresh every open document's configuration when a Planter document is saved or opened.

#### Scenario: Editing .editorconfig
- **WHEN** an open document shows `PLANT005`, and the applying `.editorconfig` is saved with `plant_diagnostic.PLANT005.severity = none`, and the client reports the change through its file watcher
- **THEN** the document's diagnostics are republished without `PLANT005`

#### Scenario: Client without file watching
- **WHEN** the client rejects the watcher registration, the applying `.editorconfig` then gains `plant_diagnostic.PLANT005.severity = none`, and the Planter document is saved
- **THEN** the document's diagnostics are republished without `PLANT005`

### Requirement: The outline lists facts, operators, and goals
The server SHALL provide document symbols for every fact, limit, operator, and goal in the document, each spanning its clause, in source order. A goal's symbol SHALL be named after the goal, or shown as anonymous when it has no name.

#### Scenario: Outline of a small domain
- **WHEN** a document holds two facts, the limit `limit 1 at(?place)`, the operators `GetAxe` and `ChopLog`, and the goal `warm`
- **THEN** the outline lists the two facts, `limit 1 at(?place)`, `GetAxe`, `ChopLog`, and `warm` in that order

### Requirement: Predicates navigate by name and arity
For a predicate occurrence, go-to-definition SHALL return every place that supplies the predicate (initial facts and `adds` occurrences), and find-references SHALL return every occurrence of the same name and arity in the document.

#### Scenario: From a precondition to its supplier
- **WHEN** go-to-definition is requested on `hasAxe` in `ChopLog`'s `needs`
- **THEN** the result is `hasAxe` in `GetAxe`'s `adds`

#### Scenario: Arity separates predicates
- **WHEN** find-references is requested on `mature(oak)`
- **THEN** every `mature/1` occurrence is returned and no `mature/0` occurrence

### Requirement: Variables navigate within their clause
For a `?variable` occurrence, go-to-definition SHALL return its first occurrence in the enclosing limit, operator, or goal clause, and find-references SHALL return every occurrence of that name in that clause only.

#### Scenario: Same name in two operators
- **WHEN** find-references is requested on `?tree` in `ChopLog`, and `Plant` also uses `?tree`
- **THEN** only `ChopLog`'s occurrences are returned

### Requirement: Hover explains the symbol under the cursor
Hover SHALL show, for an operator name, its signature, cost, and sections; for a predicate occurrence, its name and arity with the number of suppliers, readers, and droppers; and for a variable, the clause it belongs to and where it first occurs.

#### Scenario: Hover on an operator
- **WHEN** the cursor is on `ChopLog` in `operator ChopLog(?tree) cost 4 …`
- **THEN** the hover shows `ChopLog(?tree)`, cost 4, and its `needs`, `adds`, and `drops` terms

### Requirement: Completion offers what may come next
Completion SHALL offer the reserved words valid at the cursor's place in a clause, the predicates the document already uses (shown with their arity), and, after `?` inside a limit, operator, or goal, the variables already used in that clause.

#### Scenario: Completing a precondition
- **WHEN** completion is requested after `needs ` in an operator, in a document whose other clauses use `hasAxe` and `mature/1`
- **THEN** the items include `hasAxe` and `mature`, and do not include `operator`

#### Scenario: Completing a limit
- **WHEN** completion is requested after `limit 1 `
- **THEN** the items include `per` and the predicates the document uses

#### Scenario: Completing a variable
- **WHEN** completion is requested after `?` in an operator whose parameters are `?tree` and `?axe`
- **THEN** the items are `tree` and `axe`

### Requirement: Formatting lays out each clause canonically and keeps comments
Whole-document formatting SHALL lay out every clause as the canonical writer lays out a clause of its kind, keep the clauses in source order, keep every comment in order at its place between tokens, and keep at most one blank line between clauses. A document with a syntax error SHALL NOT be formatted.

#### Scenario: Comments survive
- **WHEN** a document with a leading comment line, a comment between two sections of an operator, and a comment after a fact on the same line is formatted
- **THEN** all three comments remain, in order, next to the same tokens

#### Scenario: Refused on a syntax error
- **WHEN** formatting is requested for a document with a syntax error
- **THEN** no edits are returned

### Requirement: Formatting never changes meaning and is stable
For every document without a syntax error, loading the formatted text SHALL yield the same result as loading the original, formatting the formatted text SHALL change nothing, and a text the canonical writer produced SHALL be returned unchanged.

#### Scenario: Round trip on the conformance cases
- **WHEN** every load case in `fixtures/language/` that has no syntax error is formatted
- **THEN** each formatted text loads to the same document or the same semantic errors as its source, and formatting it again returns it unchanged

#### Scenario: Writer output is already formatted
- **WHEN** the canonical text expected by a write case in `fixtures/language/` is formatted
- **THEN** the text is returned unchanged

### Requirement: The server sits above the language layer
The language server SHALL depend on the language layer and SHALL be the only crate with third-party runtime dependencies; no other crate SHALL depend on it, and a machine check SHALL fail if one does. The server SHALL NOT be published to a package registry.

#### Scenario: Layering check
- **WHEN** a library crate's manifest names the server crate, or names a dependency outside the Planter crates
- **THEN** the Rust test run fails

### Requirement: Installation needs only a shell
The Rust release SHALL offer an install script for Linux, run as `curl -fsSL <url> | bash`, and one for Windows, run as `irm <url> | iex`. Each SHALL download the server binary for the machine's architecture from a Rust release, by default the newest one or a version the user names, verify it against the release's SHA-256 checksums, and install it into a user-writable directory without administrator rights.

#### Scenario: Checksum mismatch
- **WHEN** the downloaded binary's SHA-256 does not match the release's checksum entry
- **THEN** the script exits non-zero, names the mismatch, and installs nothing

#### Scenario: Pinned version
- **WHEN** the user runs the script asking for version `0.3.0`
- **THEN** it installs the server from the `rust-v0.3.0` release

#### Scenario: Unsupported platform
- **WHEN** the script runs on an architecture with no published binary
- **THEN** it exits non-zero, naming the architecture and the supported ones

### Requirement: The server reports its version
The server SHALL report its version, the Rust workspace version, both from `--version` on the command line and in the `serverInfo` of its `initialize` response.

#### Scenario: Version flag
- **WHEN** the installed server is run with `--version`
- **THEN** it prints `planter-language-server` and the Rust release version it was built from, and exits with status 0

### Requirement: PLANT006 flags a limit on a predicate nothing supplies
`PLANT006` SHALL report each pattern of a limit whose predicate no initial fact holds and no operator adds, because such a limit never does anything. A limit SHALL NOT count as a reader or a supplier for any other lint.

#### Scenario: A misspelled limit
- **WHEN** a document supplies `holding/1` and states `limit 2 hoding(?item)`
- **THEN** `PLANT006` is reported at `hoding(?item)`

#### Scenario: A limit does not read an effect
- **WHEN** an operator adds `felled(?tree)` and only a limit mentions `felled/1`
- **THEN** `PLANT002` is still reported at the effect

### Requirement: Limits are explained and formatted
Hover on the word `limit` SHALL state the limit in a plain sentence with its count and key. Whole-document formatting SHALL lay out a limit clause on one line as the canonical writer does.

#### Scenario: Hover on a limit
- **WHEN** the cursor is on `limit` in `limit 1 per ?item in(?item, ?room), holding(?item).`
- **THEN** the hover says that for each `?item` at most 1 fact matches `in(?item, ?room)` or `holding(?item)`

#### Scenario: A limit spread over lines
- **WHEN** a document whose limit is spread over three lines is formatted
- **THEN** the limit is on one line, and its comments keep their place

### Requirement: Comparisons and sums are part of every editor feature
Variables in comparisons and sums SHALL navigate, complete and hover like any other occurrence in their clause. Formatting SHALL set their spaces as the canonical writer does and SHALL keep the order of the items in the source. A comparison SHALL NOT count as a predicate for any lint.

#### Scenario: From a comparison to its fact
- **WHEN** go-to-definition is requested on `?a` in `?a >= 1`
- **THEN** the result is the first occurrence of `?a` in that clause

#### Scenario: Formatting keeps the order
- **WHEN** a document with `needs ?a>=1,ammo(?a)` is formatted
- **THEN** the section reads `needs ?a >= 1, ammo(?a)`

#### Scenario: Hover on an operator
- **WHEN** the cursor is on an operator with a comparison
- **THEN** the hover shows the comparison among its `needs`
