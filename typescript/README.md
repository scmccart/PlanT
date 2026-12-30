# Planter (TypeScript)

This is the TypeScript implementation of Planter: an A* planner over a Prolog-style fact store. It
searches forward from the state, which is the default, or backward from the goal. It mirrors the
layering contract of the .NET implementation (`dotnet/`) and the Rust port (`rust/`): the
unification engine has no dependencies, the fact store depends only on it, and the planner depends
on both. It also implements the Planter language
([`docs/designs/language.md`](../docs/designs/language.md)), a fourth layer on top of the other
three that loads a domain and problem from text and writes one back, and passes the shared language
conformance suite ([`fixtures/language/`](../fixtures/language/README.md)). It has **zero runtime
dependencies** and passes the shared scenario corpus. See the
repository root [CLAUDE.md](../CLAUDE.md) and [docs/designs/planner.md](../docs/designs/planner.md)
for the authoritative design, and
[TypeScript Idioms for Immutable-Value Libraries](../docs/reference/typescript-immutable-value-libraries.md)
for how the design is expressed in TypeScript.

## Install

The package is `@scmccart/planter`, published to this repository's **GitHub Packages npm feed**
(npmjs.com and JSR are deferred — see
[ADR-0007](../docs/adr/0007-shared-minor-versions-with-per-language-patch-releases.md) §7). GitHub
Packages requires authentication even for a public repository, so point the `@scmccart` scope at
the feed and supply a GitHub personal access token with the `read:packages` scope. In your
project's `.npmrc`:

```
@scmccart:registry=https://npm.pkg.github.com
//npm.pkg.github.com/:_authToken=<a-token-with-read:packages>
```

Then:

```bash
npm install @scmccart/planter
```

The package is compiled with `tsc` and carries its own type declarations. It is **ESM only**,
and its entry point is declared through an `exports` map — which means a TypeScript consumer must
use a `moduleResolution` of **`node16`, `nodenext`, or `bundler`**. The legacy `node` resolution
cannot read an `exports` map and will not find the package's types. The release workflow's smoke
test installs the tarball into a bare project and type-checks a consumer with
`--module nodenext --moduleResolution nodenext` on every release, so that combination is the one
known to work.

## Quick start

The package exports four namespaces — `unification`, `factStore`, `planner`, and `language` (see
[The Planter language](#the-planter-language) below). Values are built
through validated factories that return a `Result` (`{ ok: true, value }` or `{ ok: false, error }`)
instead of throwing; the `must` helper below unwraps one for a script whose inputs are known good.
Planning itself never throws: `plan` returns an outcome you `switch` over.

```ts
import { factStore, planner, unification } from "@scmccart/planter";

const { Constant, Fact, GroundFact, Variable } = unification;
const { State } = factStore;
const { ActionCost, Cost, Goal, OperatorSchema, PlannerOptions, PlanningStrategy, SchemaSet, plan } =
  planner;

// Unwrap a Result, failing loudly; fine for a script, handle `error` in a real host.
function must<T, E>(result: unification.Result<T, E>): T {
  if (!result.ok) throw new Error(String(result.error));
  return result.value;
}

const name = (text: string) => must(Constant.string(text));
const variable = (text: string) => must(Variable.create(text));
const fact = (functor: string, ...args: unification.Term[]) => must(Fact.create(functor, args));
const ground = (functor: string, ...args: string[]) =>
  must(GroundFact.create(functor, args.map(name)));
const cost = (value: number) => ActionCost.static(must(Cost.create(value)));

// The initial state: two mature trees and an axe lying around.
const initial = State.fromFacts([
  ground("mature", "oak3"),
  ground("mature", "birch7"),
  ground("axeAvailable"),
]);

// Three operator schemas; `?tree` and `?log` are parameters bound by the preconditions.
const tree = variable("tree"); // renders as `?tree`; the `?` is notation, not part of the name
const log = variable("log");
const schemas = must(SchemaSet.create([
  must(OperatorSchema.create({
    name: "GetAxe",
    preconditions: [fact("axeAvailable")],
    addList: [fact("hasAxe")],
    cost: cost(2),
  })),
  must(OperatorSchema.create({
    name: "ChopLog",
    parameters: [tree],
    preconditions: [fact("mature", tree), fact("hasAxe")],
    addList: [fact("log", tree), fact("felled", tree)],
    deleteList: [fact("mature", tree)],
    cost: cost(4),
  })),
  must(OperatorSchema.create({
    name: "MakeFirewood",
    parameters: [log],
    preconditions: [fact("log", log)],
    addList: [fact("hasFirewood")],
    cost: cost(1),
  })),
]));

// The default caps count nodes, not time, so set a timeout as well.
const options = must(PlannerOptions.create({ timeoutMs: 1000 }));
const outcome = plan(initial, schemas, Goal.of([fact("hasFirewood")]), options);

switch (outcome.kind) {
  case "success": {
    console.log(`Plan (cost ${outcome.plan.totalCost}):`);
    for (const step of outcome.plan.steps) console.log(`  ${step}`);
    console.log(`Nodes expanded: ${outcome.diagnostics.nodesExpanded}`);
    break;
  }
  case "failure": {
    switch (outcome.failureKind) {
      case "searchExhausted":
        console.log("No plan exists for this goal.");
        break;
      case "iterationLimitReached":
      case "nodeLimitReached":
      case "timeoutReached":
      case "cancelled":
        console.log(`Search stopped early: ${outcome.failureKind}`);
        break;
      case "ungroundPlanStep":
        console.log(`A plan step could not be grounded: ${outcome.ungrounded}`);
        break;
      // Only a forward strategy ends in these two.
      case "strategyCannotHandleModel":
        console.log(String(outcome.refusal));
        break;
      case "groundStepLimitReached":
        console.log("The model and the state give too many ground steps.");
        break;
      // Only a model that states limits ends in this one.
      case "limitBroken":
        console.log(String(outcome.breach));
        break;
    }
    break;
  }
}
```

This prints a three-step, cost-7 plan. Chopping either tree costs the same, and nothing else tells the
two apart, so the search tries only one of them. It is the same one on every run:

```
Plan (cost 7):
  GetAxe
  ChopLog(birch7)
  MakeFirewood(birch7)
Nodes expanded: 3
```

### Choosing a search

The `strategy` option names the search that a call runs:

- `PlanningStrategy.forward`, the default, searches from the start state and returns the cheapest
  plan.
- `PlanningStrategy.forwardFast` also searches from the start state. It is often faster, and its
  plan need not be the cheapest.
- `PlanningStrategy.backward(settings)` searches from the goal. The `heuristic`,
  `candidateOrdering`, `branchOverTiedConditions` and `maxSelectionRevisits` settings belong to it.

Both forward searches first list the ground steps that could ever apply, at most `maxGroundSteps`
of them (default 500 000, `null` for no limit). They refuse a model with an operator parameter that
no precondition mentions, with `"strategyCannotHandleModel"`, and they report nothing to an
observer. See "Planning Strategies" and "Forward Progression" in the
[planner design](../docs/designs/planner.md).

A cost function is given the step's arguments and the start state:

```ts
const price = ActionCost.computed((args) => {
  const tree = args.get("tree"); // the parameter's name, without the `?`
  return must(Cost.create(tree.kind === "known" && String(tree.value) === "oak3" ? 2 : 4));
});
```

A forward search asks once for each step that could be useful, with every argument known. The
backward search also asks while an argument is `"notYetKnown"`, when the function should return the
least the step could cost.

### Bounds

Bounds, a deadline, and cooperative cancellation are options: `PlannerOptions.create({ maxIterations,
maxNodesCreated, timeoutMs, maxPlanLength, signal })` returns a `Result`, and tripping a bound is a
`PlanningFailure` value carrying diagnostics, never an exception.

`"searchExhausted"` means that no plan exists within `maxPlanLength`. Under `backward` that needs
`maxSelectionRevisits` to have no limit, which is its default
([ADR-0020](../docs/adr/0020-condition-selection-is-a-preference-the-search-can-revisit.md)). Finding
it out can take that search several passes, and a goal with no plan may trip a bound first. For a
faster "no" from it, set `maxSelectionRevisits: 0`; `"searchExhausted"` then means only that this
search found no plan.

A model may state [limits](../docs/guide/concepts.md#limits-what-you-promise-the-planner), which the
planner trusts. A goal that breaks one fails with `"searchExhausted"` at once, and `impossibleBy` names
the limit. `"limitBroken"` means that a limit is false, and `breach` says where.

Two of the bounds count nodes. `maxIterations` (default 20 000) caps the nodes the search pops and
expands. `maxNodesCreated` (default 200 000) caps the nodes it creates, which is the nodes it
pushes onto the open list, the root included. One expansion can create any number of nodes, so the
second is the bound on how much a call holds in memory. It bounds a count, not bytes: a node grows
with its open conditions and its plan. When a node that passed every other check cannot be pushed
because the limit is reached, the call fails with `"nodeLimitReached"`, and
`diagnostics.nodesCreated` equals the limit. The search stops there, inside the expansion, and does
not look through the nodes already created for a plan. To allow a larger search, pass a bigger
number, or `maxNodesCreated: null` to remove the limit for the call, as `maxIterations: null` does
for the iteration cap. A limit of `0` fails any call whose goal does not already hold.

`diagnostics.nodesCreated` is reported in every outcome, plan or failure. It is at least
`nodesExpanded`, it equals the number of `nodeCreated` events an observer receives, and it is `0`
when the goal already held, because no search ran. Neither node count bounds time: set `timeoutMs`
for that. The timeout and `signal` are checked before each node is expanded and, inside an
expansion, before each condition is selected and before each candidate is examined, so a call stops
within the work of one candidate.

When the planner misses plans you expect, look at the strategy first and then at the way the problem
is written. The [modelling guide](../docs/guide/modelling.md) has both for each type of problem.

### Watching the search

Pass an `observer` to see what the search does as it runs. Each `SearchEvent` is a frozen value
discriminated on `kind`. Only the backward search reports events, so name it.

```ts
const watched = must(PlannerOptions.create({
  strategy: PlanningStrategy.backward(),
  observer: (event) => {
    switch (event.kind) {
      case "conditionSelected":
        console.log(`node ${event.node}: working on ${event.condition}`);
        break;
      case "candidateRejected":
        console.log(`node ${event.node}: rejected a candidate, ${event.reason.kind}`);
        break;
      default: // Later versions may add kinds, so ignore the rest.
    }
  },
}));
plan(initial, schemas, Goal.of([fact("hasFirewood")]), watched);
```

See [Watching a search](../docs/guide/concepts.md#watching-a-search) for the events and the rules.

## The Planter language

The `language` namespace loads a domain and problem from text and writes a document back as
canonical text. Both functions are pure, return a `Result`, and never throw on any input.

```ts
import { language, planner } from "@scmccart/planter";

const text = "axeAvailable.\n\noperator GetAxe\n    needs axeAvailable\n    adds hasAxe.\n\n?- hasAxe.\n";

const loaded = language.load(text);
if (!loaded.ok) throw new Error(String(loaded.error));
const document = loaded.value;

const outcome = planner.plan(document.state, document.schemas, document.goals[0].goal);
if (outcome.kind === "success") console.log(String(outcome.plan.steps[0])); // GetAxe

// The text is already canonical, so writing the document gives it back.
const written = language.write(document);
console.log(written.ok && written.value === text); // true

const failed = language.load("mature(?tree).");
if (!failed.ok) {
  // nonGroundFact at 1:8: a fact must be ground, but it holds the variable '?tree'
  for (const error of failed.error) console.log(String(error));
}
```

The public surface is small:

- `load(text)` returns a `Result<Document, LoadErrors>`. A text may state limits, such as
  `limit 1 per ?item in(?item, ?room), holding(?item).`, which load into `document.schemas`.
  `LoadErrors` has a `phase`: a `"syntax"` failure holds the single first error, and a
  `"semantic"` failure holds every goal-naming and registration error, sorted by position. Each `LoadError` has a `kind` from the design's
  fixed list (`LoadErrorKind`) and a 1-based `line` and `column`, the column counted in Unicode
  code points. Integer literals load as `bigint` constants.
- `write(document)` returns a `Result<string, WriteError>`. A `WriteError`'s `kind` is
  `unwritableName`, `unwritableVariable`, or `unwritableCost`; every string constant has a
  written form. A quoted string closes on the line it opens on and has three escapes: `\"`, `\\`,
  and `\n` for a line feed. The writer writes each line feed as `\n`.
- `Document.create(state, schemas, goals)` builds a document from values. It rejects a list of
  goals that breaks the goal-naming rule with a `DocumentError`. Each goal is a `NamedGoal`
  (`NamedGoal.anonymous(goal)` or `NamedGoal.named(name, goal)`). `Document.equals` compares the
  state, the limits, the operators with their costs, and the goals in order.
- `RESERVED_WORDS` lists the nine words a name may not be.

Operators can count. This one takes health and ammunition, and needs a round to do it:

```text
operator Shoot(?e)
    needs hp(?e, ?h), ammo(?a), ?h > 0, ?a >= 1
    adds hp(?e, ?h - 3), ammo(?a - 1)
    drops hp(?e, ?h), ammo(?a).

goblinDown ?- hp(goblin, ?h), ?h <= 0.
```

The forward strategies plan with comparisons and sums. `PlanningStrategy.backward()` refuses them with
`"strategyCannotHandleModel"`. [Tutorial 06](../docs/guide/tutorials/06-numbers.md) has the whole
example, and `tests/language/loaded_document_plans_test.ts` plans it.

## Versioning

The TypeScript package carries its own version, and it shares MAJOR.MINOR with the .NET and Rust
implementations: **`X.Y` is comparable across languages, patch numbers are not.** See
[`docs/guide/versioning.md`](../docs/guide/versioning.md), and `CHANGELOG.md` in this folder for
what each TypeScript release contains.

## Toolchain

Node is pinned in [`.nvmrc`](.nvmrc) (`npm ci` installs the exact devDependencies from
`package-lock.json`).

## Layout

- `src/mod.ts` — the package entry point; re-exports the four layers as namespaces.
- `src/unification/mod.ts` — unification engine layer (no dependencies).
- `src/fact_store/mod.ts` — fact store layer (depends on unification).
- `src/planner/mod.ts` — planner layer (depends on both).
- `src/language/mod.ts` — language layer (depends on all three; nothing depends on it).
- `tests/` — `node:test` tests.
- `scripts/` — build helpers (`npm run build` compiles `src/` into `dist/`, git-ignored).

## Gates

Run from this directory (`typescript/`):

```bash
npm run check
npm run test
npm run fmt:check
npm run lint
npm run build
```
