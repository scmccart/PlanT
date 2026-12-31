# Spec Delta

## MODIFIED Requirements

### Requirement: Configuration changes take effect without a restart
When an `.editorconfig` that applies to an open document changes, the server SHALL re-resolve that document's configuration and republish its diagnostics. When the client supports dynamically registered file watching, the server SHALL watch `**/.editorconfig` and refresh on each reported change. When the client does not support it, or rejects the registration, the server SHALL instead refresh every open document's configuration when a Planter document is saved or opened.

#### Scenario: Editing .editorconfig
- **WHEN** an open document shows `PLANT005`, and the applying `.editorconfig` is saved with `plant_diagnostic.PLANT005.severity = none`, and the client reports the change through its file watcher
- **THEN** the document's diagnostics are republished without `PLANT005`

#### Scenario: Client without file watching
- **WHEN** the client rejects the watcher registration, the applying `.editorconfig` then gains `plant_diagnostic.PLANT005.severity = none`, and the Planter document is saved
- **THEN** the document's diagnostics are republished without `PLANT005`

### Requirement: The server sits above the language layer
The language server SHALL depend on the language layer and SHALL be the only crate with third-party runtime dependencies; no other crate SHALL depend on it, and a machine check SHALL fail if one does. The server SHALL NOT be published to a package registry.

#### Scenario: Layering check
- **WHEN** a library crate's manifest names the server crate, or names a dependency outside the Planter crates
- **THEN** the Rust test run fails

### Requirement: The server reports its version
The server SHALL report its version, the Rust workspace version, both from `--version` on the command line and in the `serverInfo` of its `initialize` response.

#### Scenario: Version flag
- **WHEN** the installed server is run with `--version`
- **THEN** it prints `planter-language-server` and the Rust release version it was built from, and exits with status 0
