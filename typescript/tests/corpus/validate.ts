// Scenario validation: turns the raw DTOs from `model.ts` into a validated `Scenario`, or a
// `ScenarioLoadError` naming the file and the violated rule. Every "Malformed files always fail"
// rule in `corpus/FORMAT.md` is enforced here, none silently skipped.
//
// Failures inside this module travel as `Result` values; the private `Step` helper threads them.

import { readFileSync } from "node:fs";
import { parse } from "node:path";
import { Cost } from "../../src/planner/cost.ts";
import { Goal } from "../../src/planner/goal.ts";
import { Limit } from "../../src/planner/limit.ts";
import { Comparison, type Effect } from "../../src/planner/numbers.ts";
import { ActionCost, OperatorSchema } from "../../src/planner/schema.ts";
import type { PlanningStrategyName } from "../../src/planner/strategy.ts";
import {
  err,
  type Fact,
  type GroundFact,
  isVariable,
  ok,
  type Result,
  type Variable,
} from "../../src/unification/mod.ts";
import { buildCostFunction } from "./costs.ts";
import { ScenarioLoadError } from "./error.ts";
import {
  type CostDto,
  decodeScenario,
  type Expectation,
  type ExpectDto,
  type ExpectedFailureKind,
  type ExpectedSchemaErrorKind,
  type LimitDto,
  type OptionsDto,
  type Refusal,
  type Scenario,
  type ScenarioDto,
  type ScenarioOptions,
  type SchemaDto,
} from "./model.ts";
import { parseCondition, parseEffect, parseFact, parseGroundFact } from "./terms.ts";

const STRATEGIES: ReadonlyArray<PlanningStrategyName> = ["forward", "forwardFast", "backward"];

const FAILURE_KINDS: ReadonlyArray<ExpectedFailureKind> = [
  "searchExhausted",
  "limitBroken",
  "iterationLimitReached",
  "nodeLimitReached",
  "timeoutReached",
  "ungroundPlanStep",
  "strategyCannotHandleModel",
  "groundStepLimitReached",
];

const SCHEMA_ERROR_KINDS: ReadonlyArray<ExpectedSchemaErrorKind> = [
  "unboundEffectVariable",
  "duplicateSchemaSignature",
  "unusedParameter",
  "unbindableParameter",
  "unboundNumericVariable",
  "limitCountOutOfRange",
  "limitWithoutPattern",
  "limitKeyNotInPattern",
  "limitVariableShared",
];

/**
 * Reads and validates the scenario at `path`; its declared `name` must equal the file name
 * without the `.json` extension.
 */
export function loadScenarioFile(path: string): Result<Scenario, ScenarioLoadError> {
  let json: string;
  try {
    json = readFileSync(path, "utf8");
  } catch (e) {
    return err(new ScenarioLoadError(path, `the file could not be read: ${String(e)}`));
  }
  return loadScenarioStr(path, parse(path).name, json);
}

/**
 * Parses and validates `json` as a scenario whose declared `name` must equal `expectedName`.
 * `path` is carried only for error messages.
 */
export function loadScenarioStr(
  path: string,
  expectedName: string,
  json: string,
): Result<Scenario, ScenarioLoadError> {
  const dto = decodeScenario(json);
  if (!dto.ok) return err(new ScenarioLoadError(path, dto.error));
  const built = build(expectedName, dto.value);
  return built.ok ? built : err(new ScenarioLoadError(path, built.error));
}

type Step<T> = Result<T, string>;

function all<T, U>(items: ReadonlyArray<T>, f: (item: T) => Step<U>): Step<U[]> {
  const out: U[] = [];
  for (const item of items) {
    const r = f(item);
    if (!r.ok) return r;
    out.push(r.value);
  }
  return ok(out);
}

function build(expectedName: string, dto: ScenarioDto): Step<Scenario> {
  const name = dto.name;
  if (name === undefined || name.trim() === "") return err("'name' is required");
  if (name !== expectedName) {
    return err(`declared name '${name}' does not match the file name '${expectedName}'`);
  }

  const facts = all(dto.facts, (text) => groundFact("fact", text));
  if (!facts.ok) return facts;
  const goal = buildGoal(dto.goal);
  if (!goal.ok) return goal;
  const schemas = all(dto.schemas, buildSchema);
  if (!schemas.ok) return schemas;
  const limits = all(dto.limits, buildLimit);
  if (!limits.ok) return limits;
  const options = buildOptions(dto.options);
  if (!options.ok) return options;
  const expectation = buildExpectation(dto.expect);
  if (!expectation.ok) return expectation;
  const named = expectation.value.kind === "failure" ? expectation.value.brokenLimit : undefined;
  if (named !== undefined && named >= limits.value.length) {
    return err(
      `expect.brokenLimit: ${named} is not the position of a limit; the scenario states ${limits.value.length}`,
    );
  }
  if (dto.options?.strategy === undefined && expectation.value.kind !== "schemaRejection") {
    return err("'options.strategy' is required: 'forward', 'forwardFast' or 'backward'");
  }

  return ok(
    Object.freeze({
      name,
      description: dto.description,
      initialFacts: Object.freeze(facts.value),
      schemas: Object.freeze(schemas.value),
      limits: Object.freeze(limits.value),
      goal: goal.value,
      options: options.value,
      expectation: expectation.value,
    }),
  );
}

function groundFact(context: string, text: string | null): Step<GroundFact> {
  if (text === null) return err(`a ${context} entry is null; expected a term string`);
  const parsed = parseGroundFact(text);
  return parsed.ok ? parsed : err(`${context} '${text}': ${parsed.error}`);
}

function fact(context: string, text: string | null): Step<Fact> {
  if (text === null) return err(`a ${context} entry is null; expected a term string`);
  const parsed = parseFact(text);
  return parsed.ok ? parsed : err(`${context} '${text}': ${parsed.error}`);
}

/** The terms of `raw`, and its comparisons, each in the order written. */
function conditions(
  context: string,
  raw: ReadonlyArray<string | null>,
): Step<{ facts: Fact[]; comparisons: Comparison[] }> {
  const parsed = all(raw, (text): Step<Fact | Comparison> => {
    if (text === null) return err(`a ${context} entry is null; expected a term string`);
    const item = parseCondition(text);
    return item.ok ? item : err(`${context} '${text}': ${item.error}`);
  });
  if (!parsed.ok) return parsed;
  return ok({
    facts: parsed.value.filter((item): item is Fact => !(item instanceof Comparison)),
    comparisons: parsed.value.filter((item) => item instanceof Comparison),
  });
}

function buildGoal(raw: ReadonlyArray<string | null>): Step<Goal> {
  const read = conditions("goal condition", raw);
  if (!read.ok) return read;
  const goal = Goal.withComparisons(read.value.facts, read.value.comparisons);
  return goal.ok ? goal : err(`goal: ${goal.error}`);
}

function effect(context: string, text: string | null): Step<Effect> {
  if (text === null) return err(`a ${context} entry is null; expected a term string`);
  const parsed = parseEffect(text);
  return parsed.ok ? parsed : err(`${context} '${text}': ${parsed.error}`);
}

function buildSchema(dto: SchemaDto | null): Step<OperatorSchema> {
  if (dto === null) return err("a schema entry is null");
  const name = dto.name;
  if (name === undefined || name.trim() === "") return err("a schema is missing its 'name'");

  const parameters = all(dto.parameters, (token) => parameter(`schema '${name}'`, token));
  if (!parameters.ok) return parameters;
  const read = conditions(`schema '${name}' precondition`, dto.preconditions);
  if (!read.ok) return read;
  const addList = all(dto.add, (t) => effect(`schema '${name}' add`, t));
  if (!addList.ok) return addList;
  const deleteList = all(dto.delete, (t) => fact(`schema '${name}' delete`, t));
  if (!deleteList.ok) return deleteList;
  const cost = schemaCost(name, dto.cost, parameters.value);
  if (!cost.ok) return cost;

  const schema = OperatorSchema.create({
    name,
    parameters: parameters.value,
    preconditions: read.value.facts,
    comparisons: read.value.comparisons,
    addList: addList.value,
    deleteList: deleteList.value,
    ...(cost.value === undefined ? {} : { cost: cost.value }),
  });
  return schema.ok ? schema : err(`schema '${name}': ${schema.error}`);
}

/**
 * Builds a limit without judging it: what registration rejects must load as data
 * (`corpus/FORMAT.md`, "Limit shape").
 */
function buildLimit(dto: LimitDto | null): Step<Limit> {
  if (dto === null) return err("a limit entry is null");
  const count = dto.count;
  if (count === undefined) return err("a limit is missing its 'count'");
  if (count < 0 || count > Limit.MAX_COUNT) {
    return err(`a limit's count must be 0 to ${Limit.MAX_COUNT}, not ${count}`);
  }
  const key = all(dto.key, (token) => parameter("a limit", token));
  if (!key.ok) return key;
  const patterns = all(dto.patterns, (t) => fact("limit pattern", t));
  if (!patterns.ok) return patterns;
  return ok(Limit.of(count, key.value, patterns.value));
}

/** Parses a bare `?variable` token by wrapping it in a synthetic one-argument fact. */
function variableToken(context: string, token: string, label: string): Step<Variable> {
  // "p" (not "_") because a functor must start with a letter.
  const wrapped = parseFact(`p(${token})`);
  if (!wrapped.ok) {
    return err(`${context}: ${label} '${token}' is not a valid variable (${wrapped.error})`);
  }
  const args = wrapped.value.args;
  if (args.length === 1 && isVariable(args[0])) return ok(args[0]);
  return err(`${context}: ${label} '${token}' must be a '?variable', not a constant`);
}

/** `context` names what the token belongs to in an error, such as `schema 'Move'`. */
function parameter(context: string, token: string | null): Step<Variable> {
  if (token === null) return err(`${context}: a parameter entry is null; expected a '?variable'`);
  return variableToken(context, token, "parameter");
}

function cost(context: string, value: number): Step<Cost> {
  const made = Cost.create(value);
  return made.ok ? made : err(`${context}: cost ${value} is invalid (${made.error})`);
}

function schemaCost(
  schemaName: string,
  dto: CostDto | undefined,
  parameters: ReadonlyArray<Variable>,
): Step<ActionCost | undefined> {
  if (dto === undefined) return ok(undefined);
  if (dto.kind === "number") {
    const c = cost(`schema '${schemaName}'`, dto.value);
    return c.ok ? ok(ActionCost.static(c.value)) : c;
  }
  return buildCostFunction(schemaName, dto.function, parameters);
}

/** Fails when the options set one that the named strategy does not read. */
function rejectUnread(strategy: PlanningStrategyName, dto: OptionsDto | undefined): Step<void> {
  const backward = strategy === "backward";
  const unread = (
    [
      ["maxGroundSteps", dto?.maxGroundSteps !== undefined && backward],
      ["maxSelectionRevisits", dto?.maxSelectionRevisits !== undefined && !backward],
      ["branchOverTiedConditions", dto?.branchOverTiedConditions !== undefined && !backward],
    ] as const
  ).find(([, set]) => set);
  return unread === undefined
    ? ok(undefined)
    : err(`options.${unread[0]}: the strategy '${strategy}' does not read this option`);
}

/** Rejects a negative integer loudly rather than clamping it (which would rewrite its meaning). */
function nonNegative(field: string, value: number | undefined): Step<number | undefined> {
  if (value !== undefined && value < 0) return err(`${field}: ${value} must be non-negative`);
  return ok(value);
}

function buildOptions(dto: OptionsDto | undefined): Step<ScenarioOptions> {
  const named = dto?.strategy;
  const strategy = named === undefined ? "backward" : STRATEGIES.find((s) => s === named);
  if (strategy === undefined) {
    return err(
      `options.strategy: unknown strategy '${named}'; expected 'forward', 'forwardFast' or 'backward'`,
    );
  }
  const unread = rejectUnread(strategy, dto);
  if (!unread.ok) return unread;
  const maxGroundSteps = nonNegative("options.maxGroundSteps", dto?.maxGroundSteps);
  if (!maxGroundSteps.ok) return maxGroundSteps;
  const maxIterations = nonNegative("options.maxIterations", dto?.maxIterations);
  if (!maxIterations.ok) return maxIterations;
  const maxNodesCreated = nonNegative("options.maxNodesCreated", dto?.maxNodesCreated);
  if (!maxNodesCreated.ok) return maxNodesCreated;
  const timeoutMs = nonNegative("options.timeoutMs", dto?.timeoutMs);
  if (!timeoutMs.ok) return timeoutMs;
  const maxPlanLength = nonNegative("options.maxPlanLength", dto?.maxPlanLength);
  if (!maxPlanLength.ok) return maxPlanLength;
  const maxSelectionRevisits = nonNegative(
    "options.maxSelectionRevisits",
    dto?.maxSelectionRevisits,
  );
  if (!maxSelectionRevisits.ok) return maxSelectionRevisits;
  return ok(
    Object.freeze({
      strategy,
      maxGroundSteps: maxGroundSteps.value,
      maxIterations: maxIterations.value,
      maxNodesCreated: maxNodesCreated.value,
      timeoutMs: timeoutMs.value,
      maxPlanLength: maxPlanLength.value,
      maxSelectionRevisits: maxSelectionRevisits.value,
      branchOverTiedConditions: dto?.branchOverTiedConditions,
    }),
  );
}

function buildExpectation(dto: ExpectDto | undefined): Step<Expectation> {
  if (dto === undefined || dto.kind === undefined || dto.kind.trim() === "") {
    return err("'expect' is required and must declare a 'kind'");
  }
  switch (dto.kind) {
    case "plan":
      return expectPlan(dto);
    case "alreadySatisfied": {
      const rejected = rejectNodesExpanded("alreadySatisfied", dto);
      return rejected.ok ? ok(Object.freeze({ kind: "alreadySatisfied" })) : rejected;
    }
    case "failure":
      return expectFailure(dto);
    case "schemaRejection": {
      const rejected = rejectNodesExpanded("schemaRejection", dto);
      return rejected.ok ? expectSchemaRejection(dto) : rejected;
    }
    default:
      return err(`unknown expectation kind '${dto.kind}'`);
  }
}

/**
 * `nodesExpanded` is malformed on `alreadySatisfied` (which already asserts zero nodes) and on
 * `schemaRejection` (which never calls the planner).
 */
function rejectNodesExpanded(kind: string, dto: ExpectDto): Step<void> {
  if (dto.nodesExpanded !== undefined) {
    return err(`'nodesExpanded' is not meaningful alongside expect.kind '${kind}'`);
  }
  return ok(undefined);
}

function expectPlan(dto: ExpectDto): Step<Expectation> {
  let steps: GroundFact[] | undefined;
  if (dto.steps !== undefined) {
    const parsed = all(dto.steps, (t) => groundFact("expect.steps", t));
    if (!parsed.ok) return parsed;
    steps = parsed.value;
  }
  const totalCost = optionalCost("expect.totalCost", dto.totalCost);
  if (!totalCost.ok) return totalCost;
  const maxTotalCost = optionalCost("expect.maxTotalCost", dto.maxTotalCost);
  if (!maxTotalCost.ok) return maxTotalCost;
  const length = nonNegative("expect.length", dto.length);
  if (!length.ok) return length;
  const nodesExpanded = nonNegative("expect.nodesExpanded", dto.nodesExpanded);
  if (!nodesExpanded.ok) return nodesExpanded;

  if (
    steps === undefined &&
    length.value === undefined &&
    totalCost.value === undefined &&
    maxTotalCost.value === undefined
  ) {
    return err(
      "expect.kind 'plan' requires at least one of 'steps', 'length', 'totalCost', or 'maxTotalCost'",
    );
  }
  return ok(
    Object.freeze({
      kind: "plan",
      steps: steps === undefined ? undefined : Object.freeze(steps),
      length: length.value,
      totalCost: totalCost.value,
      maxTotalCost: maxTotalCost.value,
      nodesExpanded: nodesExpanded.value,
    }),
  );
}

function optionalCost(context: string, value: number | undefined): Step<Cost | undefined> {
  if (value === undefined) return ok(undefined);
  return cost(context, value);
}

function buildRefusal(dto: ExpectDto): Step<Refusal | undefined> {
  const { refusedOperator: operator, refusedParameter: parameter, refusedGoal } = dto;
  if (operator === undefined && parameter === undefined && refusedGoal === undefined) {
    return ok(undefined);
  }
  const ofOperator = operator !== undefined && refusedGoal === undefined;
  const ofGoal = operator === undefined && parameter === undefined && refusedGoal === true;
  if (!ofOperator && !ofGoal) {
    return err(
      "a refusal is 'refusedOperator', alone or with 'refusedParameter', or 'refusedGoal': true",
    );
  }
  return ok(Object.freeze({ operator, parameter }));
}

function expectFailure(dto: ExpectDto): Step<Expectation> {
  if (dto.failureKind === undefined || dto.failureKind.trim() === "") {
    return err("expect.kind 'failure' requires 'failureKind'");
  }
  const failureKind = FAILURE_KINDS.find((k) => k === dto.failureKind);
  if (failureKind === undefined) return err(`unknown failureKind '${dto.failureKind}'`);

  // Only meaningful alongside `ungroundPlanStep`: every other kind never populates the payload.
  if (
    failureKind !== "ungroundPlanStep" &&
    (dto.ungroundedSchema !== undefined || dto.ungroundedSymbol !== undefined)
  ) {
    return err(
      "'ungroundedSchema'/'ungroundedSymbol' are only meaningful alongside failureKind 'ungroundPlanStep'",
    );
  }
  const built = buildRefusal(dto);
  if (!built.ok) return built;
  const refusal = built.value;
  if ((refusal !== undefined) !== (failureKind === "strategyCannotHandleModel")) {
    return err(
      "'refusedOperator' or 'refusedGoal' is required alongside failureKind 'strategyCannotHandleModel', and meaningful only there",
    );
  }
  const brokenLimit = nonNegative("expect.brokenLimit", dto.brokenLimit);
  if (!brokenLimit.ok) return brokenLimit;
  const brokenAtStep = nonNegative("expect.brokenAtStep", dto.brokenAtStep);
  if (!brokenAtStep.ok) return brokenAtStep;
  const limitBroken = failureKind === "limitBroken";
  if (limitBroken && brokenLimit.value === undefined) {
    return err("'brokenLimit' is required alongside failureKind 'limitBroken'");
  }
  if (brokenLimit.value !== undefined && !limitBroken && failureKind !== "searchExhausted") {
    return err(
      "'brokenLimit' is only meaningful alongside failureKind 'limitBroken' or 'searchExhausted'",
    );
  }
  if (brokenAtStep.value !== undefined && !limitBroken) {
    return err("'brokenAtStep' is only meaningful alongside failureKind 'limitBroken'");
  }
  const nodesExpanded = nonNegative("expect.nodesExpanded", dto.nodesExpanded);
  if (!nodesExpanded.ok) return nodesExpanded;
  return ok(
    Object.freeze({
      kind: "failure",
      failureKind,
      ungroundedSchema: dto.ungroundedSchema,
      ungroundedSymbol: dto.ungroundedSymbol,
      refusal,
      brokenLimit: brokenLimit.value,
      brokenAtStep: brokenAtStep.value,
      nodesExpanded: nodesExpanded.value,
    }),
  );
}

function expectSchemaRejection(dto: ExpectDto): Step<Expectation> {
  if (dto.errorKinds === undefined || dto.errorKinds.length === 0) {
    return err("expect.kind 'schemaRejection' requires a non-empty 'errorKinds'");
  }
  const kinds = all(dto.errorKinds, (raw): Step<ExpectedSchemaErrorKind> => {
    const kind = SCHEMA_ERROR_KINDS.find((k) => k === raw);
    return kind === undefined ? err(`unknown errorKind '${raw ?? "null"}'`) : ok(kind);
  });
  if (!kinds.ok) return kinds;
  return ok(Object.freeze({ kind: "schemaRejection", errorKinds: Object.freeze(kinds.value) }));
}
