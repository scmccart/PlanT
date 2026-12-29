// Encodes search events as `fixtures/search-trace/README.md` specifies, and runs one fixture.
// Shared by the fixture test and the tests of its failure reporting.

import { isDeepStrictEqual } from "node:util";
import { type CandidateOrdering, State } from "../../src/fact_store/mod.ts";
import {
  Goal,
  PlannerOptions,
  type RejectionReason,
  SchemaSet,
  type SearchEvent,
} from "../../src/planner/mod.ts";
import {
  compareCanonical,
  type Fact,
  type GroundFact,
  isVariable,
  type Term,
} from "../../src/unification/mod.ts";
import type { Scenario } from "../corpus/model.ts";
import { backwardInit, planBackward as plan } from "../helpers.ts";

/** An event in the fixture's JSON encoding. */
export type EncodedEvent = Readonly<Record<string, unknown>>;

export interface TraceOptions {
  readonly maxIterations?: number;
  readonly maxNodesCreated?: number;
  readonly timeoutMs?: number;
  readonly maxPlanLength?: number;
  readonly maxSelectionRevisits?: number;
  readonly branchOverTiedConditions?: boolean;
}

export interface TraceCase {
  readonly scenario: string;
  readonly description: string;
  readonly options: TraceOptions;
  readonly events: ReadonlyArray<EncodedEvent>;
}

const CASE_KEYS = ["scenario", "description", "options", "events"];
const OPTION_KEYS = [
  "maxIterations",
  "maxNodesCreated",
  "timeoutMs",
  "maxPlanLength",
  "maxSelectionRevisits",
  "branchOverTiedConditions",
];

function isObject(value: unknown): value is Record<string, unknown> {
  return typeof value === "object" && value !== null && !Array.isArray(value);
}

function exactKeys(where: string, value: Record<string, unknown>, allowed: string[]): void {
  for (const key of Object.keys(value)) {
    if (!allowed.includes(key)) throw new Error(`${where}: unknown property '${key}'`);
  }
}

/** Parses a fixture, rejecting unknown and missing fields. */
export function parseTraceCase(where: string, json: string): TraceCase {
  const raw: unknown = JSON.parse(json);
  if (!isObject(raw)) throw new Error(`${where}: expected an object`);
  exactKeys(where, raw, CASE_KEYS);
  const { scenario, description, options = {}, events } = raw;
  if (typeof scenario !== "string" || typeof description !== "string") {
    throw new Error(`${where}: 'scenario' and 'description' are required strings`);
  }
  if (!isObject(options)) throw new Error(`${where}: 'options' must be an object`);
  exactKeys(`${where}: options`, options, OPTION_KEYS);
  if (!Array.isArray(events) || !events.every(isObject)) {
    throw new Error(`${where}: 'events' must be an array of objects`);
  }
  return { scenario, description, options, events };
}

/** Encodes a trace, renumbering variables by first appearance. */
export function encodeTrace(events: ReadonlyArray<SearchEvent>): EncodedEvent[] {
  const numbering = new Map<string, Map<number, number>>();
  const term = (t: Term): string => {
    if (!isVariable(t)) return String(t);
    const seen = numbering.get(t.name) ?? new Map<number, number>();
    numbering.set(t.name, seen);
    const index = seen.get(t.generation) ?? seen.size;
    seen.set(t.generation, index);
    return index === 0 ? `?${t.name}` : `?${t.name}'${index}`;
  };
  const applied = (name: string, args: ReadonlyArray<Term>): string =>
    args.length === 0 ? name : `${name}(${args.map(term).join(", ")})`;
  const fact = (f: Fact | GroundFact): string => applied(f.functor, f.args);

  const reasonFields = (reason: RejectionReason): EncodedEvent => {
    switch (reason.kind) {
      case "deletesNeeded":
      case "violatesConstraint":
        return { reason: reason.kind, collision: fact(reason.fact) };
      // A limit's variables are its own, so it is written as the model states it.
      case "breaksLimit":
        return {
          reason: reason.kind,
          limit: String(reason.limit),
          conditions: reason.conditions.map(fact),
        };
      case "planLengthLimit":
        return { reason: reason.kind };
    }
  };

  // Property order below is the README's field order, which the renumbering depends on.
  const encode = (event: SearchEvent): EncodedEvent => {
    switch (event.kind) {
      case "passStarted":
        return { pass: event.maxRevisits ?? null, iterations: event.iterations ?? null };
      case "nodeCreated": {
        const { move } = event;
        return {
          created: event.node,
          ...(event.parent === undefined ? {} : { parent: event.parent }),
          ...(move === undefined ? {} : { condition: fact(move.condition) }),
          ...(move?.kind === "resolved" ? { fact: fact(move.fact) } : {}),
          ...(move?.kind === "regressed"
            ? {
                operator: applied(move.operatorName, move.operatorArguments),
                supplied: move.supplied.map(fact),
              }
            : {}),
          open: event.open.map(fact),
          g: event.g,
          h: event.h,
          planLength: event.planLength,
        };
      }
      case "nodeExpanded":
        return { expanded: event.node };
      case "conditionSelected":
        return {
          selected: event.node,
          condition: fact(event.condition),
          ...(event.alternative ? { alternative: true } : {}),
        };
      case "candidateRejected":
        return {
          rejected: event.node,
          condition: fact(event.condition),
          ...(event.candidate.kind === "fact"
            ? { fact: fact(event.candidate.fact) }
            : { operator: event.candidate.operatorName }),
          ...reasonFields(event.reason),
        };
      case "solutionAccepted":
        return { accepted: event.node };
      case "solutionSkipped":
        return {
          skipped: event.node,
          operator: event.ungrounded.schemaName,
          symbol: event.ungrounded.offendingSymbol,
        };
    }
  };
  return events.map(encode);
}

/** One way a case is planned. `candidateOrdering` is the call's ordering, or `undefined` for none. */
export interface TraceRun {
  readonly label: string;
  readonly candidateOrdering: CandidateOrdering | undefined;
}

/**
 * The runs the README requires of every case (step 3 of "Running a case"). With no ordering the
 * planner tries matching facts in the canonical condition order, ascending, so both runs must give
 * the case's `events`.
 */
export const TRACE_RUNS: ReadonlyArray<TraceRun> = Object.freeze([
  Object.freeze({ label: "canonical order, ascending", candidateOrdering: compareCanonical }),
  Object.freeze({ label: "no candidate ordering", candidateOrdering: undefined }),
]);

/** What one planned run of a case produced. */
export interface TraceResult {
  /** The encoded events. */
  readonly events: EncodedEvent[];
  /** How many of them are node-creation events. */
  readonly creationEvents: number;
  /** The outcome's nodes-created diagnostic, however the call ended. */
  readonly nodesCreated: number;
}

/**
 * Plans `scenario` and returns its encoded trace, with the two numbers the README's step 5
 * compares. `candidateOrdering` is the ordering for the call; when it is `undefined` none is
 * supplied, and the state has no default ordering either.
 */
export function runTrace(
  scenario: Scenario,
  overrides: TraceOptions,
  candidateOrdering: CandidateOrdering | undefined,
): TraceResult {
  const schemas = SchemaSet.create(scenario.schemas, scenario.limits);
  if (!schemas.ok) throw new Error(`${scenario.name}: schema registration failed`);
  const events: SearchEvent[] = [];
  if (scenario.options.strategy !== "backward") {
    throw new Error(`${scenario.name}: only the backward strategy is observed`);
  }
  const options = PlannerOptions.create(
    backwardInit({
      ...scenario.options,
      ...overrides,
      ...(candidateOrdering === undefined ? {} : { candidateOrdering }),
      observer: (event: SearchEvent) => events.push(event),
    }),
  );
  if (!options.ok) throw new Error(`${scenario.name}: ${options.error}`);
  const outcome = plan(
    State.fromFacts(scenario.initialFacts),
    schemas.value,
    Goal.of(scenario.goal),
    options.value,
  );
  return {
    events: encodeTrace(events),
    creationEvents: events.filter((event) => event.kind === "nodeCreated").length,
    nodesCreated: outcome.diagnostics.nodesCreated,
  };
}

/**
 * `undefined` when the node-creation events number what the outcome says it created, or a message
 * naming the case, the run, and both numbers (README, "Running a case", step 5).
 */
export function countMismatch(
  where: string,
  creationEvents: number,
  nodesCreated: number,
): string | undefined {
  return creationEvents === nodesCreated
    ? undefined
    : `${where}: ${creationEvents} node-creation events but nodesCreated is ${nodesCreated}`;
}

/** `undefined` when the traces match, or a message naming the first event that differs. */
export function traceMismatch(
  where: string,
  expected: ReadonlyArray<EncodedEvent>,
  actual: ReadonlyArray<EncodedEvent>,
): string | undefined {
  for (let i = 0; i < Math.max(expected.length, actual.length); i++) {
    if (isDeepStrictEqual(expected[i], actual[i])) continue;
    const show = (event: EncodedEvent | undefined): string =>
      event === undefined ? "no event" : JSON.stringify(event);
    return `${where}: event ${i} differs: expected ${show(expected[i])}, got ${show(actual[i])}`;
  }
  return undefined;
}

/**
 * Plans the case `name` under `run`. `undefined` when the events match the case's, or a message
 * naming the case, the run, and the first event that differs; or, when the node-creation events
 * and the outcome's nodes created disagree, a message naming the case, the run, and both numbers.
 */
export function runMismatch(
  name: string,
  trace: TraceCase,
  scenario: Scenario,
  run: TraceRun,
): string | undefined {
  const where = `${name} (${run.label})`;
  const actual = runTrace(scenario, trace.options, run.candidateOrdering);
  return (
    countMismatch(where, actual.creationEvents, actual.nodesCreated) ??
    traceMismatch(where, trace.events, actual.events)
  );
}
