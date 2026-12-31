# agent-plugin Specification

## Purpose

Guidance for coding agents, shipped from this repository as the `planter` plugin for Claude Code and Antigravity: writing and fixing Planter language (`.plant`) files, embedding the planner in a .NET, Rust, or TypeScript host, and installing and wiring up the language server. Both packages are built from one source, and every `.plant` example in them is loaded by a real loader in CI.

## Requirements

### Requirement: The repository ships the planter plugin
The repository SHALL ship one agent plugin, `planter`, installable straight from the repository. For Claude Code, a marketplace catalog at the repository root SHALL list it, so adding the repository as a marketplace and installing `planter` from it needs no other step. For Antigravity, the repository SHALL hold a native plugin package that an Antigravity client can install from a clone.

#### Scenario: Install in Claude Code
- **WHEN** a user adds the repository as a Claude Code marketplace and installs `planter` from it
- **THEN** the three skills `planter-language`, `planter-embedding`, and `planter-lsp` are available

#### Scenario: Install in Antigravity
- **WHEN** a user installs the Antigravity package of `planter` from a clone of the repository
- **THEN** the same three skills are available

### Requirement: Both packages are built from one source
Both plugin packages and the marketplace catalog SHALL be generated from one set of canonical sources. Target-specific wording and target-only files SHALL come from the sources, never from hand edits to the generated output. The committed output SHALL match a fresh build, and CI SHALL fail when it does not.

#### Scenario: Stale output
- **WHEN** a skill source changes and the generated output is not rebuilt
- **THEN** the plugin validation fails, naming the out-of-date files

#### Scenario: Target-specific wording
- **WHEN** a skill names the agent's instructions file
- **THEN** the Claude Code package says `CLAUDE.md` and the Antigravity package says `AGENTS.md`

### Requirement: The language skill teaches writing .plant files
The `planter-language` skill SHALL teach an agent to write a `.plant` file that loads. It SHALL cover the clause forms (facts, limits, operators with their parameters and sections, and named and anonymous goals), the lexical rules, the constraints that most often trip a writer, and the canonical layout. Its rules SHALL agree with the shared language design.

#### Scenario: Prolog habits
- **WHEN** an agent reaches for a Prolog rule (`:-`) or a nested term
- **THEN** the skill states that the language has neither and shows the Planter way to model it

#### Scenario: A limit is a promise
- **WHEN** an agent adds a limit to a file
- **THEN** the skill states that the planner trusts it, shows how to check it against the operators, and says to leave it out when in doubt

#### Scenario: Unbound effect variable
- **WHEN** an agent writes an operator whose `adds` uses a variable that neither its parameters nor its `needs` bind
- **THEN** the skill states the rule the operator breaks and how to bind the variable

### Requirement: The language skill teaches fixing .plant files
The `planter-language` skill SHALL give every load error kind of the shared language design with a likely cause and a fix, and every lint `PLANT001`–`PLANT006` with what it reports and how to resolve or silence it.

#### Scenario: Fixing a load error
- **WHEN** an agent has a load error of kind `nonGroundFact` at a line and column
- **THEN** the skill tells it what that kind means and how to fix the clause

#### Scenario: Resolving a lint
- **WHEN** an agent sees `PLANT002` on an `adds` term
- **THEN** the skill explains that nothing reads the effect and gives the usual fixes

### Requirement: The embedding skill covers every port
The `planter-embedding` skill SHALL teach an agent to embed Planter in a .NET, Rust, or TypeScript host. For each port it SHALL cover installing the package, loading a `.plant` text and handling a load failure, running the planner and reading the plan or the failure value, simulating and validating a plan against a state, and writing a document back to text. It SHALL use each port's public API names as they are in the current release.

#### Scenario: Rust host
- **WHEN** an agent embeds Planter in a Rust program
- **THEN** the skill shows the tag dependency, loading a document, planning for one of its goals, and matching on the plan or the failure

#### Scenario: Load failure in a host
- **WHEN** a host's `.plant` text fails to load
- **THEN** the skill shows how that port reports the error kind and position, as a value and not an exception

### Requirement: The language-server skill covers installing and wiring the server
The `planter-lsp` skill SHALL teach an agent to install `planter-language-server` on Linux and Windows, including pinning a version and choosing the install directory, to confirm the install with `--version`, to wire the server into an editor or agent client as a stdio server for `.plant` files, and to configure the lints with `.editorconfig`.

#### Scenario: Installing on Linux
- **WHEN** an agent installs the server on Linux
- **THEN** the skill gives the install command, where the binary lands, and how to put it on `PATH`

#### Scenario: Silencing a lint
- **WHEN** an agent wants `PLANT005` off for one folder
- **THEN** the skill shows the `.editorconfig` section and property that do it

### Requirement: Claude Code runs the language server on .plant files
The Claude Code package SHALL declare `planter-language-server` as the language server for the `.plant` extension, so Claude Code starts it over stdio for `.plant` files when the binary is on `PATH`.

#### Scenario: Diagnostics after an edit
- **WHEN** the plugin is installed, the server is on `PATH`, and an agent edits a `.plant` file into a document with an unsupplied precondition
- **THEN** Claude Code receives the server's `PLANT001` diagnostic for that file

#### Scenario: Antigravity package
- **WHEN** the Antigravity package is built
- **THEN** it carries no Claude Code language-server declaration

### Requirement: Skills stand alone
Each skill SHALL be usable from an installed plugin, with no checkout of the repository. A skill SHALL NOT point at a repository path for something an agent needs. It MAY link to the repository's published documentation for more depth.

#### Scenario: Installed without a checkout
- **WHEN** an agent reads an installed skill in a project that is not the Planter repository
- **THEN** everything the skill relies on is in the skill's own files, and any link to more depth is a full URL

### Requirement: Every .plant example loads as it says
Every `.plant` example in the plugin's skills and references SHALL be a complete document. An unmarked example SHALL load. An example marked as failing SHALL state an error kind, a line, and a column, and SHALL fail to load with exactly that first error. CI SHALL load every example with a real Planter loader and fail when any example does otherwise.

#### Scenario: A broken example
- **WHEN** a skill's unmarked example contains a syntax error
- **THEN** the plugin validation fails, naming the file, the example, and the loader's error

#### Scenario: A failing example that fails differently
- **WHEN** an example is marked as failing with `nonGroundFact` at line 1, column 8, and the loader reports another kind or position
- **THEN** the plugin validation fails, showing the stated and the actual error

#### Scenario: A change to the loader
- **WHEN** a change to the language makes a skill's example wrong
- **THEN** the plugin validation runs for that change and fails

### Requirement: The skills teach comparing and changing numbers
The `planter-language` skill SHALL show where comparisons and sums may stand, that a changed number needs both a `drops` of the old fact and an `adds` of the new one, and what to write instead of the forms the language lacks. The `planter-embedding` skill SHALL say that `backward` refuses such a model.

#### Scenario: Forgetting to drop the old value
- **WHEN** an agent writes an operator that adds `hp(?e, ?h - 3)`
- **THEN** the skill tells it to drop `hp(?e, ?h)` as well, and offers `limit 1 per ?e hp(?e, ?h)` to catch the mistake

#### Scenario: A sum in the wrong place
- **WHEN** an agent has the load error `expressionNotAllowed`
- **THEN** the skill gives the rewrite with a variable and a comparison
