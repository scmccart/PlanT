# Spec Delta

## MODIFIED Requirements

### Requirement: Public API documented and quality gates pass
The public API SHALL be documented and the TypeScript project SHALL pass its type-check, test, format, lint, and doc-lint gates on a pinned Node.js toolchain with no Deno installed, each runnable by one documented command from the TypeScript folder; the formatter SHALL keep the existing style settings; an exported symbol without a doc comment SHALL fail the doc-lint gate; and any behavioral divergence from the .NET or Rust implementation SHALL be resolved by fixing the deviating side or by a new or amended ADR, never left as silent drift.

#### Scenario: Gates pass
- **WHEN** the type-check, test, format, lint, and doc-lint commands run from the TypeScript folder
- **THEN** all pass

#### Scenario: Gates pass on Node
- **WHEN** the type-check, test, format, lint, and doc-lint commands run on the pinned Node version
- **THEN** all pass, and the test run reports the same number of tests as before the migration

#### Scenario: Undocumented export fails
- **WHEN** an exported symbol lacks a doc comment
- **THEN** the doc-lint gate fails

#### Scenario: Divergence resolved
- **WHEN** a behavioral divergence from another implementation is found
- **THEN** it is resolved by a fix or an ADR rather than left in place

### Requirement: Published package carries the port
The published npm package SHALL be built directly from the TypeScript source and SHALL ship the unification, fact-store, and planner layers with type declarations under the same package name, ESM only, usable from Node-compatible tooling with no Deno toolchain, with an entry point keeping the three-namespace shape, a README taking a user from install to a first plan on a small worked domain, and an exported API identical to the last Deno-built release; the package build SHALL fail if the published manifest declares any runtime dependency, and a consumer type-check against the built package SHALL pass.

#### Scenario: Install and plan
- **WHEN** a user installs the package from the GitHub Packages feed and follows the README
- **THEN** they obtain a first plan on the worked domain without a Deno toolchain

#### Scenario: Entry point shape
- **WHEN** a consumer imports the package entry point
- **THEN** it exposes the `unification`, `factStore`, and `planner` namespaces with type declarations

#### Scenario: Runtime dependency rejected
- **WHEN** the published manifest declares a runtime dependency
- **THEN** the package build fails

#### Scenario: Consumer type-check
- **WHEN** a consumer type-checks against the built package
- **THEN** the check passes and the entry point exposes the `unification`, `factStore`, and `planner` namespaces

## ADDED Requirements

### Requirement: Tests run on the built-in Node runner with a restricted read grant
The TypeScript tests SHALL run on Node's built-in test runner, SHALL run the full shared scenario corpus and shared fixtures with results agreeing with the .NET and Rust implementations, SHALL be allowed to read only the port's own folder plus the shared corpus and fixtures, and SHALL keep the property-based tests' generators and run counts; the layering and public-surface checks SHALL still fail when a layer imports upward or the exported surface changes.

#### Scenario: Read beyond the grant fails
- **WHEN** a test reads a path outside the port's folder, the corpus, or the fixtures
- **THEN** the test fails

#### Scenario: Corpus parity on Node
- **WHEN** the suite runs on Node
- **THEN** every corpus case and fixture passes

#### Scenario: Non-strippable syntax rejected
- **WHEN** source, tests, or build configuration use TypeScript syntax that Node cannot run by stripping types
- **THEN** the type-only check fails

### Requirement: Toolchain components are pinned in one place
Every toolchain component SHALL be pinned to an exact version, CI SHALL use the same pins as local development, and the Node version SHALL be pinned in one place that both CI and local tooling read.

#### Scenario: Single Node pin
- **WHEN** the pinned Node version is changed in its single declaration
- **THEN** CI and local tooling both use the new version without another edit
