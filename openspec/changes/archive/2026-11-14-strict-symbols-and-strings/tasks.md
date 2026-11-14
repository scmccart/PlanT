# Tasks

## 1. Shared contract

- [x] 1.1 Update `docs/designs/planner.md`: state the blank rule for symbols with the list of 25 White_Space code points, and the rule that a variable name does not begin with `?`. Verify: the term-model section states both rules and the list.
- [x] 1.2 Update `docs/designs/language.md`: a string closes on the line it opens on (extent stops at a line feed, `unterminatedString` at the opening quote); the escapes are `\"`, `\\`, `\n`; the writer writes a line feed as `\n`; the blank list is referenced from `planner.md`; `unwritableString` is removed from the error-kind table and the writer rules. Verify: no remaining mention of `unwritableString` or of a string spanning lines.
- [x] 1.3 Update the conformance cases under `fixtures/language/` as listed in design decision 6: replace `load/multi-line-string` with `load/line-break-in-string`, extend `load/string-escapes`, switch `load/unknown-escape` to `\t`, add `load/blank-string-escaped-line-feed` and `write/line-feed-written-as-escape`, remove `write/unwritable-blank-string`. Update `fixtures/language/README.md`: remove the blank-string pass rule and the `unwritableString` kind. Verify: every case file is valid JSON with a matching `.plant` file where the format requires one. The three runners fail on the changed cases until groups 2 to 4 land; that is expected for this task only.

## 2. Rust

- [x] 2.1 `plant-unification`: reject a variable name with a leading `?` with a new `TermError` kind; add a test that the blank test agrees with the list of 25 code points and accepts U+001C. Verify: unit tests for every scenario in the `unification` delta; `cargo test --workspace` passes.
- [x] 2.2 `plant-language`: the lexer ends a string at a line feed and reads `\n`; the writer writes a line feed as `\n`; remove `WriteError`'s `unwritableString` kind and the runner's blank-string pass rule. Verify: the conformance runner passes every case; the round-trip property test generates strings with line feeds; `cargo clippy --workspace --all-targets -- -D warnings` and `cargo fmt --all --check` are clean.
- [x] 2.3 Update `rust/README.md` (three write error kinds, the escapes). Verify: the README examples still compile as doc tests or match the tested behavior.

## 3. .NET

- [x] 3.1 `PlanT` term model: one internal blank test over the list of 25 code points, used by functor, variable name, and string constant construction; `StringConstant` rejects a whitespace-only value; `Variable` rejects a leading `?` with a message naming it. Verify: unit tests for every scenario in the `unification` delta, including U+001C accepted and U+00A0 rejected; `dotnet test PlanT.slnx` passes.
- [x] 3.2 `PlanT.Language`: the lexer ends a string at a line feed and reads `\n`; the writer writes a line feed as `\n`; remove the `UnwritableString` write error kind and the runner's blank-string pass rule; update `PublicAPI.Unshipped.txt`. Verify: the conformance runner passes every case; `dotnet build PlanT.slnx` has no warnings; `dotnet format PlanT.slnx --verify-no-changes` is clean.
- [x] 3.3 Update the root `README.md` and any XML doc comment that describes the old rules. Verify: no doc comment says a string constant need only be non-empty.

## 4. TypeScript

- [x] 4.1 `src/unification`: reject a variable name with a leading `?` with a new `TermErrorKind`; add a test that `isBlank` agrees with the list of 25 code points and accepts U+001C. Verify: unit tests for every scenario in the `unification` delta; `npm run test` passes.
- [x] 4.2 `src/language`: the lexer ends a string at a line feed and reads `\n`; the writer writes a line feed as `\n`; remove the `unwritableString` write error kind and the runner's blank-string pass rule. Verify: the conformance runner passes every case; `npm run check`, `npm run build`, `npm run fmt:check`, and `npm run lint` are clean.
- [x] 4.3 Update `typescript/README.md` (three write error kinds, the escapes) and `tests/surface_test.ts` for the changed surface. Verify: `npm run test` passes.

## 5. Whole-repository checks

- [x] 5.1 Confirm the three conformance runners run the same number of cases and that the scenario corpus still passes unchanged in all three languages. Verify: the case counts and the test totals from each language's test run.
- [x] 5.2 Confirm no code, test, document, or corpus file builds a variable from a name with a leading `?` or describes a multi-line string. Verify: a repository search returns nothing outside archived changes.
- [x] 5.3 Run `openspec validate strict-symbols-and-strings --strict`. Verify: it passes.

## Workflow follow-up

- The pull request title must mark the change as breaking (`feat!: ...`), so the release tool bumps the shared minor version.
