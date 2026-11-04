## MODIFIED Requirements

### Requirement: Public API documented and quality gates pass
The public API SHALL be documented and the TypeScript project SHALL pass its type-check, test, format, lint, and doc-lint gates on a pinned Node.js toolchain with no Deno installed, each runnable by one documented command from the TypeScript folder; the formatter SHALL keep the existing style settings; and an exported symbol without a doc comment SHALL fail the doc-lint gate.

#### Scenario: Gates pass
- **WHEN** the type-check, test, format, lint, and doc-lint commands run from the TypeScript folder
- **THEN** all pass

#### Scenario: Gates pass on Node
- **WHEN** the type-check, test, format, lint, and doc-lint commands run on the pinned Node version
- **THEN** all pass with no Deno toolchain installed

#### Scenario: Undocumented export fails
- **WHEN** an exported symbol lacks a doc comment
- **THEN** the doc-lint gate fails

#### Scenario: Divergence resolved
- **WHEN** a behavioral divergence from another implementation is found
- **THEN** it is resolved by a fix or an ADR rather than left in place

### Requirement: Published package carries the port
The published npm package SHALL be built directly from the TypeScript source and SHALL ship the unification, fact-store, and planner layers with type declarations under the same package name, ESM only, usable from Node-compatible tooling with no Deno toolchain, with an entry point keeping the three-namespace shape, a README taking a user from install to a first plan on a small worked domain, and an exported API that the public-surface check pins.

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

### Requirement: Divergence from other implementations is resolved
Any behavioral divergence from the .NET or Rust implementation SHALL be resolved by fixing the deviating side or by a new or amended ADR, never left as silent drift.

#### Scenario: Corpus disagreement fails the test run
- **WHEN** the TypeScript corpus runner disagrees with a corpus expectation
- **THEN** the test run fails naming the case, so the divergence cannot land silently

### Requirement: Published package has no runtime dependencies and type-checks for consumers
The package build SHALL fail if the published manifest declares any runtime dependency, and a consumer type-check against the built package SHALL pass.

#### Scenario: Published manifest is dependency-free
- **WHEN** the manifest of a built package is inspected
- **THEN** it declares no runtime dependencies
