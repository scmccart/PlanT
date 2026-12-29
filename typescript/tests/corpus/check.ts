// The expectation checker and the corpus walk, shared by `runner_test.ts` and the hardening
// tests. A check returns `undefined` on success or a failure message; every load failure is a
// failure message too, never a skip. Mirrors the Rust `corpus_runner.rs`.

import { readdirSync, realpathSync, statSync } from "node:fs";
import { relative } from "node:path";
import { State } from "../../src/fact_store/mod.ts";
import {
  ComputedFact,
  type Goal,
  plan as runPlanner,
  type OperatorSchema,
  PlannerOptions,
  type PlanningOutcome,
  PlanningStrategy,
  SchemaSet,
  type SchemaValidationErrors,
} from "../../src/planner/mod.ts";
import type { Plan } from "../../src/planner/mod.ts";
import { type GroundFact, isVariable, type Result } from "../../src/unification/mod.ts";
import type { ScenarioLoadError } from "./error.ts";
import type { ExpectedSchemaErrorKind, Scenario } from "./model.ts";
import { checkAllOrderings, orderingCases } from "./ordering.ts";
import { loadScenarioStr } from "./validate.ts";

/** The areas the corpus coverage plan requires to be populated. */
export const REQUIRED_AREAS: ReadonlyArray<string> = [
  "Bindings",
  "Domains",
  "Failures",
  "Forward",
  "Limits",
  "Numbers",
  "Soundness",
  "Validation",
];

/**
 * The created-node limit a scenario runs under when it sets none: `corpus/FORMAT.md` states it, so
 * it is written out here rather than read back from the library under test.
 */
const DEFAULT_NODE_LIMIT = 200_000;

/** The same for the ground-step limit. */
const DEFAULT_GROUND_STEP_LIMIT = 500_000;

/** One scenario file: its path relative to the corpus root (`/`-separated) and absolute path. */
export interface ScenarioFile {
  readonly relative: string;
  readonly path: string;
}

/**
 * Walks `root` for `**\/*.json`, sorted ordinally by relative path. No file is filtered by
 * content: a malformed file is enumerated like any other, so it always gets its own test.
 */
export function collectScenarioFiles(root: string): ScenarioFile[] {
  const files: ScenarioFile[] = [];
  const visited = new Set<string>();
  const walk = (dir: string): void => {
    const real = realpathSync(dir);
    if (visited.has(real)) return; // a symlink cycle: this directory was already walked
    visited.add(real);
    for (const entry of readdirSync(dir, { withFileTypes: true })) {
      const path = `${dir}/${entry.name}`;
      switch (
        classifyEntry(
          { name: entry.name, isDirectory: entry.isDirectory(), isSymlink: entry.isSymbolicLink() },
          (p) => ({ isDirectory: statSync(p).isDirectory() }),
          path,
        )
      ) {
        case "directory":
          walk(path);
          break;
        case "scenario":
          files.push({ relative: relative(root, path).replaceAll("\\", "/"), path });
          break;
        case "ignore":
          break;
      }
    }
  };
  walk(root);
  return files.sort((a, b) => (a.relative < b.relative ? -1 : a.relative > b.relative ? 1 : 0));
}

/** What the corpus walk does with a directory entry. */
export type EntryClass = "directory" | "scenario" | "ignore";

/**
 * Classifies a directory entry, following symlinks as Rust's `Path::is_dir` does so a symlinked
 * subtree is not silently skipped. A `.json` entry is always a scenario (a broken `.json` symlink
 * therefore fails loudly when loaded); a broken symlink that is not named `.json` throws, since
 * it might have been a directory.
 */
export function classifyEntry(
  entry: { readonly name: string; readonly isDirectory: boolean; readonly isSymlink: boolean },
  stat: (path: string) => { readonly isDirectory: boolean },
  path: string,
): EntryClass {
  if (entry.isDirectory) return "directory";
  if (entry.isSymlink) {
    try {
      if (stat(path).isDirectory) return "directory";
    } catch (e) {
      if (entry.name.endsWith(".json")) return "scenario";
      throw new Error(`corpus walk: cannot resolve symlink '${path}': ${String(e)}`);
    }
  }
  return entry.name.endsWith(".json") ? "scenario" : "ignore";
}

/** `corpus/<Area>/<case>` for a relative path such as `Domains/firewood-basic.json`. */
export function testName(relativePath: string): string {
  const parts = relativePath.split("/");
  const area = parts.length > 1 ? parts[0] : "unknown-area";
  const file = parts[parts.length - 1];
  return `corpus/${area}/${file.replace(/\.json$/, "")}`;
}

/** Checks a loaded scenario; a load failure is reported as a failure, never skipped. */
export function checkLoaded(
  label: string,
  loaded: Result<Scenario, ScenarioLoadError>,
): string | undefined {
  return loaded.ok ? checkScenario(label, loaded.value) : `scenario '${label}': ${loaded.error}`;
}

/** Loads `json` as a scenario named `expectedName` and checks it; for hardening tests. */
export function checkSource(label: string, expectedName: string, json: string): string | undefined {
  return checkLoaded(label, loadScenarioStr(label, expectedName, json));
}

function describeErrors(errors: SchemaValidationErrors): string {
  return errors.errors.map((e) => e.message).join("; ");
}

const factList = (facts: Iterable<GroundFact>): string => [...facts].map(String).join(", ");
const stepList = (plan: Plan): string => plan.steps.map(String).join(", ");

const kinded = (functor: string, args: ReadonlyArray<{ kind: string }>): string =>
  args.length === 0 ? functor : `${functor}(${args.map((a) => `${a}:${a.kind}`).join(", ")})`;

/**
 * Both sides, with each argument's constant kind appended when the plain renderings are equal
 * (steps differing only by kind, e.g. `1` long vs `1` double, would otherwise read identically).
 */
export function describeStepsMismatch(expected: ReadonlyArray<GroundFact>, plan: Plan): string {
  const e = factList(expected);
  const a = stepList(plan);
  if (e !== a) return `expected plan [${e}] but planner returned [${a}]`;
  const ek = expected.map((f) => kinded(f.functor, f.args)).join(", ");
  const ak = plan.steps.map((s) => kinded(s.schemaName, s.arguments)).join(", ");
  return `expected plan [${ek}] but planner returned [${ak}] (same rendering; the steps differ in argument kind)`;
}

function plannerOptions(
  scenario: Scenario,
  candidateOrdering?: (a: GroundFact, b: GroundFact) => number,
): Result<PlannerOptions, string> {
  const o = scenario.options;
  const made = PlannerOptions.create({
    strategy:
      o.strategy === "backward"
        ? PlanningStrategy.backward({
            maxSelectionRevisits: o.maxSelectionRevisits,
            branchOverTiedConditions: o.branchOverTiedConditions,
            candidateOrdering,
          })
        : PlanningStrategy[o.strategy],
    maxGroundSteps: o.maxGroundSteps,
    maxIterations: o.maxIterations,
    maxNodesCreated: o.maxNodesCreated,
    timeoutMs: o.timeoutMs,
    maxPlanLength: o.maxPlanLength,
  });
  return made.ok ? made : { ok: false, error: String(made.error) };
}

/**
 * Registers the scenario's schemas and checks its expectation. For `schemaRejection` the
 * registration outcome is the expectation; every other kind requires registration to succeed and
 * then runs the planner.
 */
export function checkScenario(label: string, scenario: Scenario): string | undefined {
  const registered = SchemaSet.create(scenario.schemas, scenario.limits);
  const expectation = scenario.expectation;

  if (expectation.kind === "schemaRejection") {
    return checkSchemaRejection(label, expectation.errorKinds, registered);
  }
  if (!registered.ok) {
    return `scenario '${label}': schema registration failed unexpectedly: ${describeErrors(
      registered.error,
    )}`;
  }
  const schemas = registered.value;
  const options = plannerOptions(scenario);
  if (!options.ok) return `scenario '${label}': invalid planner options: ${options.error}`;

  const initial = State.fromFacts(scenario.initialFacts);
  const { goal } = scenario;
  const outcome = runPlanner(initial, schemas, goal, options.value);

  switch (expectation.kind) {
    case "alreadySatisfied":
      return checkAlreadySatisfied(label, outcome);
    case "failure":
      return (
        checkLimit(label, schemas, expectation, outcome) ??
        checkFailure(label, expectation, outcome, scenario) ??
        checkInvariance(label, scenario, schemas, initial, expectation.nodesExpanded, outcome)
      );
    case "plan":
      return (
        compareWithForward(label, scenario, schemas, initial, goal, outcome) ??
        checkPlan(label, scenario, initial, goal, expectation, outcome) ??
        checkInvariance(label, scenario, schemas, initial, expectation.nodesExpanded, outcome)
      );
  }
}

/**
 * Plans a `backward` scenario that found a plan once more with `forward`, whose plan must cost no
 * more (`corpus/FORMAT.md`, "Every backward plan is planned forward too").
 */
function compareWithForward(
  label: string,
  scenario: Scenario,
  schemas: SchemaSet,
  initial: State,
  goal: Goal,
  backward: PlanningOutcome,
): string | undefined {
  if (scenario.options.strategy !== "backward" || backward.kind === "failure") return undefined;
  const options = plannerOptions({
    ...scenario,
    options: {
      ...scenario.options,
      strategy: "forward",
      maxSelectionRevisits: undefined,
      branchOverTiedConditions: undefined,
    },
  });
  if (!options.ok) return `scenario '${label}': invalid planner options: ${options.error}`;
  const forward = runPlanner(initial, schemas, goal, options.value);
  if (forward.kind === "success") {
    const [cost, limit] = [forward.plan.totalCost.value, backward.plan.totalCost.value];
    return cost <= limit
      ? undefined
      : `scenario '${label}': the plan of 'forward' costs ${cost}, and that of 'backward' costs ${limit}: [${stepList(
          forward.plan,
        )}].`;
  }
  if (
    forward.failureKind === "strategyCannotHandleModel" &&
    scenario.schemas.some(hasUnboundParameter)
  ) {
    return undefined;
  }
  return `scenario '${label}': 'backward' returned a plan and 'forward' failed with '${forward.failureKind}'.`;
}

function hasUnboundParameter(schema: OperatorSchema): boolean {
  return schema.parameters.some(
    (parameter) =>
      !schema.preconditions.some((p) =>
        p.args.some((term) => isVariable(term) && term.equals(parameter)),
      ),
  );
}

/**
 * Checks a `nodesExpanded` pin. A forward scenario is planned from the facts as written
 * (`defaultOutcome`) and from the same facts in reverse order. A backward one is checked under all
 * eleven orderings: the default one is `defaultOutcome`, and the other ten re-plan with a
 * `candidateOrdering`.
 */
function checkInvariance(
  label: string,
  scenario: Scenario,
  schemas: SchemaSet,
  initial: State,
  expected: number | undefined,
  defaultOutcome: PlanningOutcome,
): string | undefined {
  if (expected === undefined) return undefined;
  const { goal } = scenario;
  if (scenario.options.strategy !== "backward") {
    const options = plannerOptions(scenario);
    if (!options.ok) return `scenario '${label}': invalid planner options: ${options.error}`;
    const reversed = State.fromFacts([...scenario.initialFacts].reverse());
    const runs = [
      ["the facts as written", defaultOutcome],
      ["the facts reversed", runPlanner(reversed, schemas, goal, options.value)],
    ] as const;
    for (const [run, outcome] of runs) {
      const actual = outcome.diagnostics.nodesExpanded;
      if (actual !== expected) {
        return `scenario '${label}': expected nodesExpanded ${expected} but got ${actual} from ${run}.`;
      }
    }
    return undefined;
  }
  const cases = orderingCases(initial.facts(), scenario.name);
  return checkAllOrderings(label, expected, cases, (c) => {
    if (c.ordering === undefined) return defaultOutcome.diagnostics.nodesExpanded;
    const options = plannerOptions(scenario, c.ordering);
    if (!options.ok) {
      throw new Error(`Planner bug: options valid once, invalid again: ${options.error}`);
    }
    return runPlanner(initial, schemas, goal, options.value).diagnostics.nodesExpanded;
  });
}

function checkSchemaRejection(
  label: string,
  expected: ReadonlyArray<ExpectedSchemaErrorKind>,
  registered: Result<SchemaSet, SchemaValidationErrors>,
): string | undefined {
  if (registered.ok) {
    return `scenario '${label}': expected schema registration to fail with [${expected.join(
      ", ",
    )}] but it succeeded.`;
  }
  const actual = new Set<string>(registered.error.errors.map((e) => e.kind));
  const missing = expected.filter((k) => !actual.has(k));
  return missing.length === 0
    ? undefined
    : `scenario '${label}': expected schema rejection to include [${missing.join(
        ", ",
      )}] but the errors were ${describeErrors(registered.error)}.`;
}

function checkAlreadySatisfied(label: string, outcome: PlanningOutcome): string | undefined {
  if (outcome.kind === "failure") {
    return `scenario '${label}': expected the goal already satisfied (empty plan) but planning failed with '${outcome.failureKind}'.`;
  }
  if (!outcome.plan.isEmpty) {
    return `scenario '${label}': expected the empty plan (goal already satisfied) but planner returned [${stepList(
      outcome.plan,
    )}] (cost ${outcome.plan.totalCost.value}).`;
  }
  const nodes = outcome.diagnostics.nodesExpanded;
  return nodes === 0
    ? undefined
    : `scenario '${label}': expected zero nodes expanded (goal already satisfied) but planner reported ${nodes}.`;
}

/**
 * Checks what a failure says about a limit (`corpus/FORMAT.md`, "Limit shape"): which one, where
 * it broke, and that nothing was searched when no search was needed. A failure that should name no
 * limit must name none.
 */
function checkLimit(
  label: string,
  schemas: SchemaSet,
  expected: Extract<Scenario["expectation"], { kind: "failure" }>,
  outcome: PlanningOutcome,
): string | undefined {
  if (outcome.kind === "success") return undefined; // the check of the kind reports the plan
  const named = outcome.breach?.limit ?? outcome.impossibleBy;
  const wanted =
    expected.brokenLimit === undefined ? undefined : schemas.limits[expected.brokenLimit];
  const same = named === undefined ? wanted === undefined : wanted?.equals(named) === true;
  if (!same) {
    return `scenario '${label}': expected the failure to name the limit '${String(
      wanted,
    )}' but it names '${String(named)}'.`;
  }
  const step = outcome.breach?.stepIndex;
  if (step !== expected.brokenAtStep) {
    return `scenario '${label}': expected the limit to break at step ${String(
      expected.brokenAtStep,
    )} but got ${String(step)}.`;
  }
  const created = outcome.diagnostics.nodesCreated;
  if (named !== undefined && step === undefined && created !== 0) {
    return `scenario '${label}': expected no search but ${created} nodes were created.`;
  }
  return undefined;
}

function checkFailure(
  label: string,
  expected: Extract<Scenario["expectation"], { kind: "failure" }>,
  outcome: PlanningOutcome,
  scenario: Scenario,
): string | undefined {
  const { options } = scenario;
  if (outcome.kind === "success") {
    return `scenario '${label}': expected planning failure '${expected.failureKind}' but planner returned a plan: [${stepList(
      outcome.plan,
    )}].`;
  }
  if (outcome.failureKind !== expected.failureKind) {
    return `scenario '${label}': expected planning failure '${expected.failureKind}' but got '${outcome.failureKind}'.`;
  }
  // `corpus/FORMAT.md`, "Expectation kinds": a `nodeLimitReached` failure must have created exactly
  // as many nodes as the limit the scenario ran under, its own or the library default.
  if (expected.failureKind === "nodeLimitReached") {
    const limit = options.maxNodesCreated ?? DEFAULT_NODE_LIMIT;
    const created = outcome.diagnostics.nodesCreated;
    if (created !== limit) {
      return `scenario '${label}': expected nodesCreated to equal the created-node limit in force (${String(
        limit,
      )}) but got ${created}.`;
    }
  }
  // The same for the ground-step limit. No refusal comes after a node, and neither does this
  // limit when setup makes every step.
  if (expected.failureKind === "groundStepLimitReached") {
    const held = outcome.diagnostics.groundSteps;
    const limit = options.maxGroundSteps ?? DEFAULT_GROUND_STEP_LIMIT;
    if (held !== limit) {
      return `scenario '${label}': expected groundSteps to equal the limit in force (${String(
        limit,
      )}) but got ${held}.`;
    }
  }
  const { nodesExpanded, nodesCreated } = outcome.diagnostics;
  const makesStepsInSearch = scenario.schemas.some((schema) =>
    schema.addList.some((effect) => effect instanceof ComputedFact),
  );
  const beforeAnyNode =
    expected.failureKind === "strategyCannotHandleModel" ||
    (expected.failureKind === "groundStepLimitReached" && !makesStepsInSearch);
  if (beforeAnyNode && (nodesExpanded !== 0 || nodesCreated !== 0)) {
    return `scenario '${label}': expected no node before '${expected.failureKind}' but ${nodesExpanded} were expanded and ${nodesCreated} created.`;
  }
  if (expected.refusal !== undefined) {
    const refusal = outcome.refusal;
    const named = (operator: string | undefined, what: string): string =>
      `'${operator ?? "the goal"}' for '${what}'`;
    const actual =
      refusal === undefined
        ? undefined
        : named(
            refusal.operator,
            refusal.reason.kind === "unboundParameter"
              ? String(refusal.reason.parameter)
              : refusal.reason.kind,
          );
    const wanted = named(expected.refusal.operator, expected.refusal.parameter ?? "numbers");
    if (actual !== wanted) {
      return `scenario '${label}': expected a refusal of ${wanted} but got ${String(actual)}.`;
    }
  }
  if (
    expected.ungroundedSchema !== undefined &&
    outcome.ungrounded?.schemaName !== expected.ungroundedSchema
  ) {
    return `scenario '${label}': expected ungroundedSchema '${expected.ungroundedSchema}' but got ${String(
      outcome.ungrounded?.schemaName,
    )}.`;
  }
  if (
    expected.ungroundedSymbol !== undefined &&
    outcome.ungrounded?.offendingSymbol !== expected.ungroundedSymbol
  ) {
    return `scenario '${label}': expected ungroundedSymbol '${expected.ungroundedSymbol}' but got ${String(
      outcome.ungrounded?.offendingSymbol,
    )}.`;
  }
  return undefined;
}

function checkPlan(
  label: string,
  scenario: Scenario,
  initial: State,
  goal: Goal,
  expected: Extract<Scenario["expectation"], { kind: "plan" }>,
  outcome: PlanningOutcome,
): string | undefined {
  if (outcome.kind === "failure") {
    return `scenario '${label}': expected a plan but planning failed with '${outcome.failureKind}'.`;
  }
  const plan = outcome.plan;

  if (expected.steps !== undefined) {
    const steps = expected.steps;
    const matches =
      plan.steps.length === steps.length &&
      plan.steps.every(
        (step, i) =>
          step.schemaName === steps[i].functor &&
          step.arguments.length === steps[i].args.length &&
          step.arguments.every((a, j) => a.equals(steps[i].args[j])),
      );
    if (!matches) {
      return `scenario '${label}': ${describeStepsMismatch(steps, plan)}.`;
    }
  }
  if (expected.length !== undefined && plan.steps.length !== expected.length) {
    return `scenario '${label}': expected a plan of length ${expected.length} but planner returned ${plan.steps.length} steps: [${stepList(
      plan,
    )}].`;
  }
  if (expected.totalCost !== undefined && !plan.totalCost.equals(expected.totalCost)) {
    return `scenario '${label}': expected total cost ${expected.totalCost.value} but planner returned ${plan.totalCost.value} for plan [${stepList(
      plan,
    )}].`;
  }
  if (expected.maxTotalCost !== undefined && plan.totalCost.compare(expected.maxTotalCost) > 0) {
    return `scenario '${label}': expected total cost <= ${expected.maxTotalCost.value} but planner returned ${plan.totalCost.value} for plan [${stepList(
      plan,
    )}].`;
  }
  return checkSoundness(label, scenario, initial, goal, plan);
}

/**
 * Every `plan` expectation is checked for soundness whichever fields it specified: a
 * property-based expectation must not pass with an unsound plan (`corpus/FORMAT.md`).
 */
function checkSoundness(
  label: string,
  scenario: Scenario,
  initial: State,
  goal: Goal,
  plan: Plan,
): string | undefined {
  const simulation = plan.simulate(initial);
  if (!simulation.ok) {
    const f = simulation.error;
    return `scenario '${label}': plan [${stepList(
      plan,
    )}] failed to simulate at step ${f.failedStepIndex} ('${f.failedStep}'); missing [${factList(
      f.missingPreconditions,
    )}].`;
  }
  if (goal.isSatisfiedBy(simulation.value.finalState) === undefined) {
    return `scenario '${label}': plan [${stepList(
      plan,
    )}] simulated successfully but did not satisfy the goal [${scenario.goal.conditions
      .map(String)
      .join(", ")}] in the final state.`;
  }
  return undefined;
}
