// The fixed registry of named cost functions (`corpus/FORMAT.md`, "The cost function registry").

import { Cost } from "../../src/planner/cost.ts";
import { ActionCost, type StepArgument } from "../../src/planner/schema.ts";
import {
  type Constant,
  err,
  isVariable,
  ok,
  type Result,
  type Term,
} from "../../src/unification/mod.ts";
import type { CostFunctionDto } from "./model.ts";
import { parseFact } from "./terms.ts";

type Step<T> = Result<T, string>;

const FIELDS = ["parameter", "unknown", "known", "prices", "otherwise"] as const;

type Field = (typeof FIELDS)[number];

const FUNCTIONS: Readonly<Record<string, ReadonlyArray<Field>>> = {
  argumentKnown: ["parameter", "unknown", "known"],
  argumentPrice: ["parameter", "prices", "otherwise"],
};

/** The one term of `token`, read by the term parser inside a fact of its own. */
function term(context: string, token: string): Step<Term> {
  // "p" (not "_") because a functor must start with a letter.
  const wrapped = parseFact(`p(${token})`);
  if (!wrapped.ok) return err(`${context}: '${token}' is not a valid term (${wrapped.error})`);
  const args = wrapped.value.args;
  return args.length === 1 ? ok(args[0]) : err(`${context}: '${token}' must be one term`);
}

function cost(context: string, field: Field, value: number): Step<Cost> {
  const made = Cost.create(value);
  return made.ok
    ? made
    : err(`${context}: '${field}' cost ${value} is invalid (${String(made.error)})`);
}

/** The position of the parameter that `token` names among `parameters`. */
function parameterPosition(
  context: string,
  token: string,
  parameters: ReadonlyArray<Term>,
): Step<number> {
  const parsed = term(context, token);
  if (!parsed.ok) return parsed;
  if (!isVariable(parsed.value)) {
    return err(`${context}: '${token}' must be a '?variable', not a constant`);
  }
  const variable = parsed.value;
  const position = parameters.findIndex((p) => isVariable(p) && p.equals(variable));
  return position < 0
    ? err(`${context}: '${token}' is not one of the schema's parameters`)
    : ok(position);
}

function priceList(
  context: string,
  entries: ReadonlyArray<readonly [string, number]>,
): Step<(argument: StepArgument) => Cost | undefined> {
  const prices: Array<readonly [Constant, Cost]> = [];
  for (const [token, value] of entries) {
    const parsed = term(context, token);
    if (!parsed.ok) return parsed;
    const constant = parsed.value;
    if (isVariable(constant)) {
      return err(`${context}: '${token}' must be a constant, not a variable`);
    }
    const price = cost(context, "prices", value);
    if (!price.ok) return price;
    if (prices.some(([listed]) => listed.equals(constant))) {
      return err(`${context}: 'prices' lists '${token}' twice`);
    }
    prices.push([constant, price.value]);
  }
  return ok((argument) =>
    argument.kind === "known"
      ? prices.find(([listed]) => listed.equals(argument.value))?.[1]
      : undefined,
  );
}

/** Builds the function that `dto` names, for the schema that declares `parameters`. */
export function buildCostFunction(
  schemaName: string,
  dto: CostFunctionDto,
  parameters: ReadonlyArray<Term>,
): Step<ActionCost> {
  const context = `schema '${schemaName}' cost`;
  const fn = dto.fn;
  if (fn === undefined || fn.trim() === "") return err(`${context}: 'fn' is required`);
  if (!Object.hasOwn(FUNCTIONS, fn)) {
    return err(
      `${context}: unknown cost function '${fn}'; the registry contains only 'argumentKnown' and 'argumentPrice'`,
    );
  }
  const own = FUNCTIONS[fn];
  const foreign = FIELDS.find((field) => !own.includes(field) && dto[field] !== undefined);
  if (foreign !== undefined) return err(`${context}: '${foreign}' is not a field of '${fn}'`);
  const required = (field: Field): string => `${context}: '${field}' is required for '${fn}'`;

  if (dto.parameter === undefined) return err(required("parameter"));
  const position = parameterPosition(context, dto.parameter, parameters);
  if (!position.ok) return position;
  const at = position.value;

  if (fn === "argumentKnown") {
    if (dto.unknown === undefined) return err(required("unknown"));
    const unknown = cost(context, "unknown", dto.unknown);
    if (!unknown.ok) return unknown;
    if (dto.known === undefined) return err(required("known"));
    const known = cost(context, "known", dto.known);
    if (!known.ok) return known;
    const [unknownCost, knownCost] = [unknown.value, known.value];
    return ok(
      ActionCost.computed((args) => (args.at(at).kind === "known" ? knownCost : unknownCost)),
    );
  }

  if (dto.otherwise === undefined) return err(required("otherwise"));
  const otherwise = cost(context, "otherwise", dto.otherwise);
  if (!otherwise.ok) return otherwise;
  if (dto.prices === undefined) return err(required("prices"));
  const prices = priceList(context, dto.prices);
  if (!prices.ok) return prices;
  const [priceOf, otherwiseCost] = [prices.value, otherwise.value];
  return ok(ActionCost.computed((args) => priceOf(args.at(at)) ?? otherwiseCost));
}
