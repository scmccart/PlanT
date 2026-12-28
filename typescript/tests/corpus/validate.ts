// Scenario validation: turns the raw DTOs from `model.ts` into a validated `Scenario`, or a
// `ScenarioLoadError` naming the file and the violated rule. Every "Malformed files always fail"
// rule in `corpus/FORMAT.md` is enforced here, none silently skipped.
//
// Failures inside this module travel as `Result` values; the private `Step` helper threads them.

import { readFileSync } from "node:fs";
import { parse } from "node:path";
import { Cost } from "../../src/planner/cost.ts";
import { ActionCost, OperatorSchema } from "../../src/planner/schema.ts";
import {
  err,
  type Fact,
  type GroundFact,
  isVariable,
  ok,
  type Result,
  type Variable,
} from "../../src/unification/mod.ts";
import { ScenarioLoadError } from "./error.ts";
import {
  type CostDto,
  type CostFunctionDto,
  decodeScenario,
  type Expectation,
  type ExpectDto,
  type ExpectedFailureKind,
  type ExpectedSchemaErrorKind,
  type OptionsDto,
  type Scenario,
  type ScenarioDto,
  type ScenarioOptions,
  type SchemaDto,
} from "./model.ts";
import { parseFact, parseGroundFact } from "./terms.ts";

/** The fixed cost-function registry: exactly one function. */
const COST_FUNCTION_GOAL_VARIABLE_BOUND = "goalVariableBound";

const FAILURE_KINDS: ReadonlyArray<ExpectedFailureKind> = [
  "searchExhausted",
  "iterationLimitReached",
  "nodeLimitReached",
  "timeoutReached",
  "ungroundPlanStep",
];

const SCHEMA_ERROR_KINDS: ReadonlyArray<ExpectedSchemaErrorKind> = [
  "unboundEffectVariable",
  "duplicateSchemaSignature",
  "unusedParameter",
  "unbindableParameter",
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
  // The goal is built before the schemas: a `goalVariableBound` cost must name a goal variable.
  const goal = all(dto.goal, (text) => fact("goal condition", text));
  if (!goal.ok) return goal;
  const schemas = all(dto.schemas, (s) => buildSchema(s, goal.value));
  if (!schemas.ok) return schemas;
  const options = buildOptions(dto.options);
  if (!options.ok) return options;
  const expectation = buildExpectation(dto.expect);
  if (!expectation.ok) return expectation;

  return ok(
    Object.freeze({
      name,
      description: dto.description,
      initialFacts: Object.freeze(facts.value),
      schemas: Object.freeze(schemas.value),
      goal: Object.freeze(goal.value),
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

function buildSchema(dto: SchemaDto | null, goal: ReadonlyArray<Fact>): Step<OperatorSchema> {
  if (dto === null) return err("a schema entry is null");
  const name = dto.name;
  if (name === undefined || name.trim() === "") return err("a schema is missing its 'name'");

  const parameters = all(dto.parameters, (token) => parameter(name, token));
  if (!parameters.ok) return parameters;
  const preconditions = all(dto.preconditions, (t) => fact(`schema '${name}' precondition`, t));
  if (!preconditions.ok) return preconditions;
  const addList = all(dto.add, (t) => fact(`schema '${name}' add`, t));
  if (!addList.ok) return addList;
  const deleteList = all(dto.delete, (t) => fact(`schema '${name}' delete`, t));
  if (!deleteList.ok) return deleteList;
  const cost = schemaCost(name, dto.cost, goal);
  if (!cost.ok) return cost;

  const schema = OperatorSchema.create({
    name,
    parameters: parameters.value,
    preconditions: preconditions.value,
    addList: addList.value,
    deleteList: deleteList.value,
    ...(cost.value === undefined ? {} : { cost: cost.value }),
  });
  return schema.ok ? schema : err(`schema '${name}': ${schema.error}`);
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

function parameter(schemaName: string, token: string | null): Step<Variable> {
  const context = `schema '${schemaName}'`;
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
  goal: ReadonlyArray<Fact>,
): Step<ActionCost | undefined> {
  if (dto === undefined) return ok(undefined);
  if (dto.kind === "number") {
    const c = cost(`schema '${schemaName}'`, dto.value);
    return c.ok ? ok(ActionCost.static(c.value)) : c;
  }
  return costFunction(schemaName, dto.function, goal);
}

/**
 * Resolves a `cost` object against the fixed registry (`corpus/FORMAT.md`, "The cost function
 * registry"). `goalVariableBound` resolves `variable` through the substitution the planner
 * supplies and returns `bound` when that walks to a constant, `unbound` otherwise.
 */
function costFunction(
  schemaName: string,
  dto: CostFunctionDto,
  goal: ReadonlyArray<Fact>,
): Step<ActionCost> {
  const context = `schema '${schemaName}' cost`;
  if (dto.fn === undefined || dto.fn.trim() === "") return err(`${context}: 'fn' is required`);
  if (dto.fn !== COST_FUNCTION_GOAL_VARIABLE_BOUND) {
    return err(
      `${context}: unknown cost function '${dto.fn}'; the registry contains only '${COST_FUNCTION_GOAL_VARIABLE_BOUND}'`,
    );
  }
  if (dto.variable === undefined || dto.variable.trim() === "") {
    return err(`${context}: 'variable' is required for '${COST_FUNCTION_GOAL_VARIABLE_BOUND}'`);
  }
  const token = dto.variable;
  const variable = variableToken(context, token, "variable");
  if (!variable.ok) return variable;

  // Only goal variables survive standardize-apart unrenamed (FORMAT.md, "Why `variable` must
  // name a goal variable"); a token absent from the goal would silently stay unbound.
  const watched = variable.value;
  const occursInGoal = goal.some((condition) =>
    condition.args.some((term) => isVariable(term) && term.equals(watched)),
  );
  if (!occursInGoal) {
    return err(
      `${context}: variable '${token}' does not occur in any goal condition; '${COST_FUNCTION_GOAL_VARIABLE_BOUND}' must name a goal variable`,
    );
  }

  if (dto.unbound === undefined) {
    return err(`${context}: 'unbound' is required for '${COST_FUNCTION_GOAL_VARIABLE_BOUND}'`);
  }
  const unbound = Cost.create(dto.unbound);
  if (!unbound.ok) {
    return err(`${context}: unbound cost ${dto.unbound} is invalid (${unbound.error})`);
  }
  if (dto.bound === undefined) {
    return err(`${context}: 'bound' is required for '${COST_FUNCTION_GOAL_VARIABLE_BOUND}'`);
  }
  const bound = Cost.create(dto.bound);
  if (!bound.ok) return err(`${context}: bound cost ${dto.bound} is invalid (${bound.error})`);

  const [unboundCost, boundCost] = [unbound.value, bound.value];
  return ok(
    ActionCost.computed((bindings) =>
      isVariable(bindings.walk(watched)) ? unboundCost : boundCost,
    ),
  );
}

/** Rejects a negative integer loudly rather than clamping it (which would rewrite its meaning). */
function nonNegative(field: string, value: number | undefined): Step<number | undefined> {
  if (value !== undefined && value < 0) return err(`${field}: ${value} must be non-negative`);
  return ok(value);
}

function buildOptions(dto: OptionsDto | undefined): Step<ScenarioOptions> {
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
  const nodesExpanded = nonNegative("expect.nodesExpanded", dto.nodesExpanded);
  if (!nodesExpanded.ok) return nodesExpanded;
  return ok(
    Object.freeze({
      kind: "failure",
      failureKind,
      ungroundedSchema: dto.ungroundedSchema,
      ungroundedSymbol: dto.ungroundedSymbol,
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
