# Spec Delta

## ADDED Requirements

### Requirement: Rust release ships the language server as binaries
A Rust release SHALL attach to its GitHub Release the language-server binary for Linux x86-64, Linux ARM64, and Windows x86-64, a `SHA256SUMS` file covering them, and the Linux and Windows install scripts. Each binary SHALL report the release version. The binaries SHALL NOT be built until the Rust build, test, lint, and formatting gates pass, and the server crate SHALL NOT be packaged as a crate file.

#### Scenario: Assets of a Rust release
- **WHEN** the release pull request that bumps Rust to `0.3.0` merges
- **THEN** the `rust-v0.3.0` GitHub Release holds the library crate files, the three server binaries, `SHA256SUMS`, `install.sh`, and `install.ps1`, and holds no crate file for the server

#### Scenario: A failed binary build blocks the release
- **WHEN** the server fails to build for one of the three targets
- **THEN** no tag or GitHub Release is created for that Rust version

#### Scenario: Re-uploading after a failed publish
- **WHEN** the release workflow is re-run by hand for an existing Rust release
- **THEN** the binaries, checksums, and install scripts are rebuilt from the release commit and replace the existing assets
