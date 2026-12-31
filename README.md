# Planter

An **A\* planner over a Prolog-style fact store**: STRIPS operators, unification-based object
binding, and GOAP-style costs and performance bounds — one engine, not three bolted together.
States are immutable fact sets; goals are conjunctive queries; operators are lifted (parameterized)
actions with preconditions and add/delete effects. The host picks the search for each call: forward
from the state it has, which is the default and finds the cheapest plan, or backward from the goal.
Both match operator schemas by the same unification the fact store resolves its queries with.

Planter is a multi-language library: one design, implemented per language. See
[ADR-0004](docs/adr/0004-multi-language-implementations-in-one-repository.md) for why.

Planter was named PlanT before version 0.4.0. [`docs/guide/upgrading.md`](docs/guide/upgrading.md) lists
the new names, and [ADR-0023](docs/adr/0023-the-project-is-named-planter.md) gives the reason.

## Layout

- [`dotnet/`](dotnet/) — the complete, released implementation (epics 01–09). Zero runtime
  package dependencies — everything it needs ships in the base class library.
- [`rust/`](rust/) — Cargo workspace with the complete Epic 01–06 port (unification, fact store, planner, plan values), passing the full shared scenario corpus.
- [`typescript/`](typescript/) — the TypeScript port on Node: complete for the shared design's current scope, passing the shared scenario corpus.
- [`docs/`](docs/) — the shared design contract (ADRs, the planner design, user guide, theory
  references) every implementation reads and tracks.
- [`openspec/`](openspec/) — the living behavioral specs (`specs/`) and the history of how they
  came to be (`changes/archive/`, including the former epics 01–18).
- [`corpus/`](corpus/) — the shared, data-driven scenario corpus: the single behavioral truth
  every language's test suite runs against.
- [`fixtures/`](fixtures/) — shared test inputs that are not scenarios, including the conformance
  cases for the Planter language ([`fixtures/language/`](fixtures/language/)) and the expected events
  of the search observer ([`fixtures/search-trace/`](fixtures/search-trace/)).
- [`plugins/`](plugins/) — the `planter` agent plugin for Claude Code and Antigravity: canonical
  sources in `plugins/src/`, generated packages in `plugins/dist/`, and the generated Claude Code
  marketplace catalog at `.claude-plugin/marketplace.json`.
- [`tools/`](tools/) — tools that belong to no library: the release tool
  ([`tools/release/`](tools/release/)), the plugin build tool and example checker
  ([`tools/plugins/`](tools/plugins/)), and the planner visualizer
  ([`tools/visualizer/`](tools/visualizer/)).

Each implementation layers the same way: unification, then the fact store, then the planner, and
above them the Planter language, a text format for domains and problems that nothing depends on.

The rest of this README covers the .NET package, the most complete implementation; the Rust and
TypeScript packages have their own install instructions in [`rust/README.md`](rust/README.md) and
[`typescript/README.md`](typescript/README.md).

## Support statement

- **.NET**: `net10.0` only for v1. Planter uses C# 14 and current BCL surface (`TimeProvider`,
  collection-expression-friendly `ImmutableArray`); an older target framework is a non-breaking
  addition we can make later if there's demand, not a redesign.
- **Versioning**: SemVer 2.0, currently pre-1.0. Each language carries its own version and all
  three share MAJOR.MINOR: **`X.Y` is comparable across languages — patch numbers are not.** See
  [`docs/guide/versioning.md`](docs/guide/versioning.md).

## Install

The .NET packages are on **nuget.org**, from version 0.4.0 on, and need no token. The TypeScript
package is on **GitHub Packages**, which requires authentication even for a public repository: a GitHub
personal access token with the `read:packages` scope. The Rust crates are not on a registry and need no
token. (crates.io and npmjs.com are deferred until the library is ready for public adoption.)

| Language | Channel | Instructions |
|----------|---------|--------------|
| .NET | nuget.org, and the GitHub Packages NuGet feed | below |
| Rust | `.crate` files on the Rust GitHub Release, or a git dependency on the release tag | [`rust/README.md`](rust/README.md) |
| TypeScript | GitHub Packages npm feed (`@scmccart/planter`) | [`typescript/README.md`](typescript/README.md) |

### .NET

Add the packages you need — `Planter` is the planner; `Planter.Storage` and `Planter.Storage.Files`
are the persistence port and its file-system adapter, and always ship at the same version:

```bash
dotnet add package Planter
```

Versions before 0.4.0, and the prerelease packages of pull requests, are only on the GitHub Packages
feed. To use it, add the source once, with your GitHub username and token:

```bash
dotnet nuget add source "https://nuget.pkg.github.com/scmccart/index.json" \
  --name "GitHub" \
  --username "<your-github-username>" \
  --password "<a-token-with-read:packages>" \
  --store-password-in-clear-text
```

Every .NET release also attaches its `.nupkg` and `.snupkg` files to its GitHub Release
(`dotnet-vX.Y.Z`).

## Quick start

Define facts, register operator schemas, state a goal, and ask the planner for a plan:

```csharp
using Planter.Goals;
using Planter.Operators;
using Planter.Planning;
using Planter.States;
using Planter.Terms;

var state = State.From([new GroundFact("axeAvailable")]);

var schemas = SchemaSet.Create([
    new OperatorSchema("GetAxe", [], [new Fact("axeAvailable")], [new Fact("hasAxe")], []),
]);

var goal = Goal.Of(new Fact("hasAxe"));

// The default iteration cap counts nodes, not time, so set a timeout as well.
var result = Planner.Plan(
    state,
    schemas.Value,
    goal,
    new PlannerOptions { Timeout = TimeSpan.FromSeconds(1) });

if (result.IsSuccess)
{
    Console.WriteLine(result.Value.Plan);
}
else
{
    Console.WriteLine($"No plan: {result.Error.Kind}");
}
```

The full walkthrough — including costs, candidate ordering, performance controls, and the
simulate/validate execution loop — is in [`docs/guide/quick-start.md`](docs/guide/quick-start.md);
the runnable [`examples/`](dotnet/examples/) projects back every page and are built and executed by CI on
every change.

### Watching the search

Set an observer to see what the search does as it runs:

```csharp
var watched = new PlannerOptions
{
    Observer = searchEvent =>
    {
        switch (searchEvent)
        {
            case ConditionSelected selected:
                Console.WriteLine($"node {selected.Node}: working on {selected.Condition}");
                break;
            case CandidateRejected rejected:
                Console.WriteLine($"node {rejected.Node}: rejected {rejected.Candidate}, {rejected.Reason}");
                break;
            // Later versions may add kinds, so the rest are ignored.
        }
    },
};
Planner.Plan(state, schemas.Value, goal, watched);
```

See [Watching a search](docs/guide/concepts.md#watching-a-search) for the events and the rules.

### The Planter language

The `Planter.Language` namespace loads a domain and problem from the Planter language
([`docs/designs/language.md`](docs/designs/language.md)): facts, optional
[limits](docs/guide/concepts.md#limits-what-you-promise-the-planner), operators, and goals as text. It
also writes a document back as canonical text:

```csharp
using Planter.Language;
using Planter.Planning;

var text = """
    axeAvailable.

    operator GetAxe
        needs axeAvailable
        adds hasAxe.

    ?- hasAxe.

    """;

var loaded = DocumentLoader.Load(text);
if (!loaded.IsSuccess)
{
    // Each error has a kind, a 1-based line and column, and a message.
    foreach (var error in loaded.Error)
    {
        Console.WriteLine(error);
    }

    return;
}

var document = loaded.Value;
var result = Planner.Plan(
    document.State,
    document.Schemas,
    document.Goals[0].Goal,
    new PlannerOptions { Timeout = TimeSpan.FromSeconds(1) });

// The text is already canonical, so writing the document gives it back.
Console.WriteLine(DocumentWriter.Write(document).Value == text);
```

- `DocumentLoader.Load(string)` returns a `Document` or `LoadErrors`. A `Document` is a `State`, a
  `SchemaSet`, and a list of `NamedGoal`s. A syntax failure holds only the first error. A semantic
  failure holds every goal-naming and schema-registration error, sorted by position. Each
  `LoadError` has a `LoadErrorKind`, a 1-based line and column (the column counted in Unicode code
  points), and a message.
- `DocumentWriter.Write(Document)` returns the canonical text. It returns a `WriteError` instead
  for a document that has no written form: a name or variable the language cannot spell, or a
  host-computed cost.
- `Document.Create(state, schemas, goals)` builds a document from values.

Operators can count. This one takes health and ammunition, and needs a round to do it:

```text
operator Shoot(?e)
    needs hp(?e, ?h), ammo(?a), ?h > 0, ?a >= 1
    adds hp(?e, ?h - 3), ammo(?a - 1)
    drops hp(?e, ?h), ammo(?a).

goblinDown ?- hp(goblin, ?h), ?h <= 0.
```

The default strategy plans with comparisons and sums, and `PlanningStrategy.Backward` refuses them.
[Tutorial 06](docs/guide/tutorials/06-numbers.md) has the whole example, and
[`Planter.Examples.Skirmish`](dotnet/examples/Planter.Examples.Skirmish/Program.cs) runs it.

Neither `Load` nor `Write` throws on any input. Every Planter implementation passes the same
conformance suite ([`fixtures/language/`](fixtures/language/)).

## Agent plugin

The `planter` plugin teaches a coding agent to write `.plant` files, embed Planter in a .NET, Rust,
or TypeScript host, and set up the language server. In Claude Code, install it from this
repository:

```sh
claude plugin marketplace add scmccart/Planter
claude plugin install planter@planter-plugins
```

With `planter-language-server` on `PATH`, Claude Code also runs the server on `.plant` files and
shows the agent its diagnostics. For Antigravity, install from a clone with
`agy plugin install <clone>/plugins/dist/antigravity/planter`. The full guide, including how to edit
and check the plugin, is [`docs/guide/agent-plugin.md`](docs/guide/agent-plugin.md).

## Planner visualizer

To see how the language and the planner behave, run the visualizer: a page on your own machine where
you edit a lumberjack's world, enter a goal, watch the plan play out, and see how the planner
searched for it.

```sh
cd tools/visualizer
npm ci
npm run dev
```

The guide is [`docs/guide/visualizer.md`](docs/guide/visualizer.md).

## Learning path

Start to finish, from installing the package to a full simulate/validate execution loop:

1. [`docs/guide/quick-start.md`](docs/guide/quick-start.md) — install to first plan, one page.
2. [`docs/guide/concepts.md`](docs/guide/concepts.md) — the modeling mental model: facts, closed
   world, unification, regression.
3. [`docs/guide/tutorials/01-first-plan.md`](docs/guide/tutorials/01-first-plan.md) → [`02-costs.md`](docs/guide/tutorials/02-costs.md)
   → [`03-candidate-ordering.md`](docs/guide/tutorials/03-candidate-ordering.md) →
   [`04-performance-controls.md`](docs/guide/tutorials/04-performance-controls.md) →
   [`05-execution-loop.md`](docs/guide/tutorials/05-execution-loop.md) →
   [`06-numbers.md`](docs/guide/tutorials/06-numbers.md) — a tutorial series, each
   backed by a runnable example project or scenario-corpus case.
4. [`docs/guide/modelling.md`](docs/guide/modelling.md) — how to write your type of problem so that
   the planner solves it: what was measured, what helped, and what it costs you.
5. [`docs/guide/performance.md`](docs/guide/performance.md) — measured scaling curves, a
   frame-budget rule of thumb, and before/after evidence for the levers you control.

## Documentation

- [`docs/guide/`](docs/guide/) — the learning path above: quick start, concepts, and the tutorial
  series from first plan through the execution loop.
- [`docs/reference/`](docs/reference/) — implementation-agnostic theory (GOAP, STRIPS,
  unification) for readers who want the "why," not just the "how."
- [`docs/adr/`](docs/adr/) and [`docs/designs/planner.md`](docs/designs/planner.md) — the
  architecture decisions and the authoritative design behind this implementation.
- [`docs/designs/language.md`](docs/designs/language.md) and
  [ADR-0011](docs/adr/0011-plant-language-is-a-shared-contract.md) — the Planter language: its
  grammar, error kinds, and canonical layout, and the decision to hold it as a shared contract.
- [`docs/guide/language-server.md`](docs/guide/language-server.md) — the Planter language server:
  installing it, setting up your editor, and configuring its lints. Its design is
  [`docs/designs/language-server.md`](docs/designs/language-server.md), and
  [ADR-0012](docs/adr/0012-language-server-is-a-rust-only-tool-shipped-as-binaries.md) records why
  it is a Rust-only tool shipped as binaries.
- [`docs/guide/agent-plugin.md`](docs/guide/agent-plugin.md) — the `planter` agent plugin:
  installing it, its skills, and editing and checking it.
  [ADR-0013](docs/adr/0013-agent-plugins-are-guidance-checked-against-the-loader.md) records why
  it lives here and why its examples are checked against the loader.
- [`docs/guide/visualizer.md`](docs/guide/visualizer.md) — the planner visualizer: planning a goal,
  watching the plan, and seeing the planner's limits.
  [ADR-0015](docs/adr/0015-visualizer-is-an-unpublished-tool-over-the-typescript-port.md) records
  why it is an unpublished tool.
- [`docs/guide/upgrading.md`](docs/guide/upgrading.md) — what a host changes to move from one release
  to the next.
- [`docs/guide/versioning.md`](docs/guide/versioning.md) — the versioning policy: per-language
  versions on a shared MAJOR.MINOR.
- [`docs/guide/releasing.md`](docs/guide/releasing.md) — how a release is cut, and how to recover
  a failed one.

## Contributing

PR titles are checked Conventional Commits, and the title you write decides which languages
release and at what version. Read [`CONTRIBUTING.md`](CONTRIBUTING.md) before opening a pull
request.

## License

[MIT](LICENSE)
