# Planter for TypeScript (0.4.0)

The package is `@scmccart/planter`. It is **ESM only**, carries its own type declarations, and has no runtime dependencies. It runs on Node.

## Install

The package is on the GitHub Packages npm feed. The feed requires authentication even though the repository is public. Point the `@scmccart` scope at the feed and give it a GitHub personal access token with the `read:packages` scope, in the project's `.npmrc`:

```text
@scmccart:registry=https://npm.pkg.github.com
//npm.pkg.github.com/:_authToken=${GITHUB_TOKEN}
```

```bash
npm install @scmccart/planter@0.4.0
```

npm expands `${GITHUB_TOKEN}` from the environment, which keeps the token out of the committed file.

The entry point is declared through an `exports` map, so a TypeScript consumer needs `"moduleResolution"` set to `node16`, `nodenext`, or `bundler`. The legacy `node` resolution can't find the package's types. `"module": "nodenext"` with `"moduleResolution": "nodenext"` is the combination the release checks.

## Imports

```ts
import { language, planner, unification } from "@scmccart/planter";
```

The package exports four namespaces: `unification`, `factStore`, `planner`, and `language`. Fallible calls return a `Result`: `{ ok: true, value }` or `{ ok: false, error }`. Planning returns an outcome with a `kind` of `"success"` or `"failure"`. Nothing throws for an expected failure. Every value is frozen. String-literal unions (`failureKind`, `validity.kind`, `error.kind`) narrow in a `switch`, and `tsc` checks that the cases are exhaustive.

## Load, and handle load errors

`language.load(text)` returns `Result<Document, LoadErrors>`.

```ts
const text = `axeAvailable.
mature(oak).

operator GetAxe cost 2
    needs axeAvailable
    adds hasAxe.

operator ChopLog(?tree) cost 4
    needs mature(?tree), hasAxe
    adds log(?tree)
    drops mature(?tree).

operator MakeFirewood(?log)
    needs log(?log)
    adds hasFirewood.

firewood ?- hasFirewood.
`;

const loaded = language.load(text);
if (!loaded.ok) {
  // LoadErrors: a phase ("syntax" or "semantic") and one or more LoadError values.
  for (const error of loaded.error) {
    console.error(`${error.kind} at ${error.line}:${error.column}: ${error.message}`);
  }
  process.exit(1);
}
const document = loaded.value;
```

`LoadErrors` has `phase` (`"syntax"` or `"semantic"`) and `errors` (never empty), and it is iterable. Each `LoadError` has `kind` (a `LoadErrorKind` string such as `"nonGroundFact"`), `phase`, `line`, `column`, and `message`. `String(error)` gives the whole error on one line:

```ts
const broken = language.load("mature(?tree).");
if (!broken.ok) {
  const first = broken.error.errors[0];
  console.log(`${broken.error.phase}: ${first.kind} at ${first.line}:${first.column}`);
  console.log(String(first)); // the kind, position, and message as one line
}
```

prints

```text
syntax: nonGroundFact at 1:8
nonGroundFact at 1:8: a fact must be ground, but it holds the variable '?tree'
```

## Plan for a named goal

A `Document` has `state`, `schemas`, and `goals` (each a `NamedGoal` with `name: string | undefined` and `goal`). `planner.plan(state, schemas, goal, options?)` returns a `PlanningOutcome`.

```ts
const named = document.goals.find((g) => g.name === "firewood");
if (named === undefined) throw new Error("no goal named firewood");

const options = planner.PlannerOptions.create({ timeoutMs: 1000 });
if (!options.ok) throw new Error(String(options.error));

const outcome = planner.plan(document.state, document.schemas, named.goal, options.value);
```

`PlannerOptions.create` takes `maxIterations` (default 20,000 nodes expanded; `null` for none), `maxNodesCreated` (default 200,000 nodes created; `null` for none), `maxGroundSteps` (default 500,000 steps a forward search may list; `null` for none), `timeoutMs`, `maxPlanLength`, `strategy`, `clock`, `signal` (an `AbortSignal`, or anything with an `aborted` flag), and `observer`. `strategy` is `planner.PlanningStrategy.forward()` (the default), `.forwardFast()`, or `.backward()`. The last takes settings of its own: `maxSelectionRevisits`, `branchOverTiedConditions`, `heuristic`, and `candidateOrdering`. `create` returns a `Result` because it rejects a negative or non-integer bound. The search is synchronous and only polls `signal.aborted`, so `timeoutMs` is the way to bound its time on one thread.

## Read the plan or the failure

```ts
if (outcome.kind === "failure") {
  switch (outcome.failureKind) {
    case "searchExhausted":
      console.error("This search found no plan.");
      break;
    case "iterationLimitReached":
    case "nodeLimitReached":
    case "groundStepLimitReached":
    case "timeoutReached":
    case "cancelled":
      console.error(`Stopped early: ${outcome.failureKind}`);
      break;
    case "strategyCannotHandleModel":
      console.error(`Wrong strategy: ${outcome.refusal}`);
      break;
    case "limitBroken":
      console.error(`False limit: ${outcome.breach}`);
      break;
    case "ungroundPlanStep":
      console.error(`Unground step: ${outcome.ungrounded}`);
      break;
  }
  const d = outcome.diagnostics;
  console.error(
    `nodes ${d.nodesExpanded}, elapsed ${d.elapsedMs} ms, closest goal set [${d.closestGoalSet.join(", ")}]`,
  );
  process.exit(1);
}
const plan = outcome.plan;
console.log(
  `Plan: ${plan} (cost ${plan.totalCost}, nodes ${outcome.diagnostics.nodesExpanded})`,
);
for (const step of plan.steps) {
  // schemaName and arguments are what a host maps to its own actions.
  console.log(`  ${step.schemaName}(${step.arguments.join(", ")}) cost ${step.cost}`);
}
```

prints

```text
Plan: GetAxe → ChopLog(oak) → MakeFirewood(oak) (cost 7, nodes 3)
  GetAxe() cost 2
  ChopLog(oak) cost 4
  MakeFirewood(oak) cost 1
```

A goal no operator can reach (`?- hasGold.`) takes the failure branch instead and prints `This search found no plan.` with `nodes 0`. `PlanningDiagnostics` also has `nodesCreated`, `groundSteps`, `closestPartialPlanLength`, and `planLengthBoundPruned`. `outcome.ungrounded` (with `schemaName` and `offendingSymbol`), `outcome.refusal`, and `outcome.breach` are each set only for their own kind. A `Plan` has `steps`, `goal`, `totalCost`, and `isEmpty`. Each `PlanStep` has `schemaName`, `arguments`, `preconditions`, `addList`, `deleteList`, and `cost`.

## Watch the search

`observer` is a function that gets each `SearchEvent` as a backward search runs. A forward search reports none. Events are a union on `kind`. The skill's main page says what each one means and what an observer must not do.

```ts
const watched = planner.PlannerOptions.create({
  timeoutMs: 1000,
  strategy: planner.PlanningStrategy.backward(),
  observer: (event) => {
    if (event.kind === "conditionSelected") {
      console.log(`node ${event.node}: ${event.condition}`);
    } else if (event.kind === "candidateRejected") {
      console.log(`node ${event.node}: rejected, ${event.reason.kind}`);
    }
  },
});
if (!watched.ok) throw new Error(String(watched.error));
planner.plan(document.state, document.schemas, named.goal, watched.value);
```

prints

```text
node 0: hasFirewood
node 1: log(?log#2)
node 2: hasAxe
node 3: axeAvailable
node 4: mature(?tree#3)
```

A number after `#` marks a fresh copy of an operator's variable.

The types are `planner.SearchEvent`, `SearchMove`, `SearchCandidate`, `RejectionReason`, and `SearchObserver`.

## Simulate and validate

`plan.simulate(state)` returns `Result<SimulationTrace, SimulationFailure>`. `plan.validate(state)` returns a `PlanValidity` union, which is always an answer.

```ts
const simulation = plan.simulate(document.state);
if (!simulation.ok) {
  const s = simulation.error;
  console.error(
    `Step ${s.failedStepIndex} (${s.failedStep}) is missing [${s.missingPreconditions.join(", ")}]`,
  );
  process.exit(1);
}
const finalState = simulation.value.finalState; // states holds the start, then one per step

const axe = unification.GroundFact.create("axeAvailable", []);
if (!axe.ok) throw new Error(String(axe.error));
const validity = plan.validate(document.state.remove(axe.value));
switch (validity.kind) {
  case "valid":
    console.log("Still valid.");
    break;
  case "preconditionsNotMet":
    console.log(`Replan: step ${validity.firstFailingStep} is missing [${validity.missing.join(", ")}]`);
    break;
  case "goalNotSatisfied":
    console.log(`Replan: the goal no longer holds, missing [${validity.missing.join(", ")}]`);
    break;
}
```

prints `Replan: step 0 is missing [axeAvailable]`.

`SimulationFailure` also has `statesBeforeFailure`. A `State` has `add`, `remove`, and `contains`, and `add` and `remove` return a new state. Build a fact with arguments from `unification.Constant.string("oak")`, which returns a `Result`, then `unification.GroundFact.create("log", [constant])`. Integer constants loaded from text are `bigint`.

## Write a document back

`language.Document.create(state, schemas, goals)` returns `Result<Document, DocumentError>`. It fails only when the goals break the goal-naming rule. `language.write(document)` returns `Result<string, WriteError>`.

```ts
const updated = language.Document.create(finalState, document.schemas, document.goals);
if (!updated.ok) throw new Error(updated.error.message);

const written = language.write(updated.value);
if (!written.ok) {
  console.error(`${written.error.kind}: ${written.error.message}`);
  process.exit(1);
}
process.stdout.write(written.value);
```

The output starts with the facts in canonical order (`axeAvailable.`, `hasAxe.`, `hasFirewood.`, `log(oak).`), then the operators and the goal unchanged. Writing the loaded `document` itself gives back `text` exactly, because `text` is canonical. Build goals in code with `language.NamedGoal.named(name, goal)` (a `Result`) or `language.NamedGoal.anonymous(goal)`. `document.equals(other)` compares two documents structurally.

## More depth

- The TypeScript README: https://github.com/scmccart/Planter/blob/main/typescript/README.md
- The execution loop: https://github.com/scmccart/Planter/blob/main/docs/guide/tutorials/05-execution-loop.md
