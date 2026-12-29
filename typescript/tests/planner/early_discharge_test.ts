// Abandoning a discharge branch early (openspec change `early-discharge-pruning`; planner design
// "Step Reuse" and "Push order"). A partial branch is given up when a delete is identical to a kept
// condition, or to one still to visit that no add effect can supply, or when a parent constraint is
// violated. It is one candidate, with one rejection, in walk order.

import { test } from "node:test";
import assert from "node:assert/strict";
import fc from "fast-check";
import { State } from "../../src/fact_store/state.ts";
import { Goal } from "../../src/planner/goal.ts";
import { PlannerOptions } from "../../src/planner/options.ts";
import {
  backwardOptions,
  enumerateDischarges,
  newSearch,
  type Nogood,
  regressMove,
  type Search,
  type SearchNode,
} from "../../src/planner/planner.ts";
import type { PlanningFailureKind, SearchEvent } from "../../src/planner/mod.ts";
import { OperatorSchema } from "../../src/planner/schema.ts";
import { SchemaSet } from "../../src/planner/schema_set.ts";
import { compareCanonical, type Fact, GroundFact } from "../../src/unification/fact.ts";
import { Substitution } from "../../src/unification/substitution.ts";
import type { Term, Variable } from "../../src/unification/term.ts";
import { unifyFacts } from "../../src/unification/unify.ts";
import { c, fact, unwrap, v, planBackward as plan, backwardInit } from "../helpers.ts";

const schema = (spec: {
  name?: string;
  parameters?: Variable[];
  add?: Fact[];
  del?: Fact[];
}): OperatorSchema =>
  unwrap(
    OperatorSchema.create({
      name: spec.name ?? "Act",
      parameters: spec.parameters,
      addList: spec.add,
      deleteList: spec.del,
    }),
  );

/** One event, as a short line: the facts it names, and nothing that depends on fresh numbers. */
function line(event: SearchEvent): string {
  if (event.kind === "candidateRejected") {
    const reason = event.reason;
    const named = "fact" in reason ? ` ${reason.fact}` : "";
    return `rejected ${reason.kind}${named}`;
  }
  if (event.kind === "nodeCreated" && event.move?.kind === "regressed") {
    return `created ${event.node} supplied ${event.move.supplied.join(" ")}`.trimEnd();
  }
  return event.kind;
}

interface Regress {
  readonly spec: Parameters<typeof schema>[0];
  /** The node's open conditions, the selected one first. */
  readonly open: Fact[];
  readonly protectedConditions?: Fact[];
  readonly nogoods?: Nogood[];
}

/** Regresses the first open condition of a hand-built node, recording the events. */
function regress(
  input: Regress,
  onEvent?: (event: SearchEvent, signal: Signal) => void,
): { events: string[]; search: Search; tripped: PlanningFailureKind | undefined } {
  const node: SearchNode = {
    open: input.open,
    protected: input.protectedConditions ?? [],
    theta: Substitution.EMPTY,
    plan: undefined,
    g: 0,
    nogoods: input.nogoods ?? [],
    revisits: 0,
    f: 0,
    sequence: 0,
  };
  const signal: Signal = { aborted: false };
  const events: SearchEvent[] = [];
  const options = unwrap(
    PlannerOptions.create(
      backwardInit({
        signal,
        observer: (event: SearchEvent) => {
          events.push(event);
          onEvent?.(event, signal);
        },
      }),
    ),
  );
  const [condition, ...openWithout] = node.open;
  const search = newSearch(Goal.of(input.open));
  const tripped = regressMove(
    node,
    condition,
    openWithout,
    State.empty(),
    unwrap(SchemaSet.create([schema(input.spec)])),
    backwardOptions(options),
    search,
    options.clock(),
  );
  return { events: events.map(line), search, tripped };
}

interface Signal {
  aborted: boolean;
}

const g = fact("g");

// --- each reason, alone ---

test("early discharge/a delete identical to a condition kept before a binding abandons the branch", () => {
  // `d(a)` is visited first, cannot be supplied, and is not identical to `d(?y)` until the later
  // discharge of `e(a)` binds `?y`. Only the kept-condition check can see that. Binding `?y`
  // abandons that branch; keeping `e(a)` leaves the delete merely unifiable, so it survives.
  const y = v("y");
  const { events } = regress({
    spec: { parameters: [y], add: [g, fact("e", y)], del: [fact("d", y)] },
    open: [g, fact("d", c("a")), fact("e", c("a"))],
  });
  assert.deepEqual(events, ["rejected deletesNeeded d(a)", "created 0 supplied"]);
});

test("early discharge/a deleted condition nothing can supply abandons the whole regress once", () => {
  const parts = ["k1", "k2", "k3"].map((name) => fact(name));
  const { events, search } = regress({
    spec: { add: [g, ...parts], del: [fact("site")] },
    open: [g, ...parts],
    protectedConditions: [fact("site")],
  });
  assert.deepEqual(events, ["rejected deletesNeeded site"]);
  assert.equal(search.sequence, 0);
});

test("early discharge/a violated parent constraint abandons every completion at once", () => {
  // Discharging `h(?w)` binds `?w` to `a`, which the parent's constraint forbids. The two later
  // conditions are never chosen for on that branch.
  const w = v("w");
  const { events } = regress({
    spec: { add: [g, fact("h", c("a")), fact("k1"), fact("k2")] },
    open: [g, fact("h", w), fact("k1"), fact("k2")],
    nogoods: [{ deleted: fact("r", w), needed: fact("r", c("a")) }],
  });
  assert.deepEqual(events, [
    "rejected violatesConstraint r(a)",
    "created 0 supplied k1 k2",
    "created 1 supplied k1",
    "created 2 supplied k2",
    "created 3 supplied",
  ]);
});

// --- a condition that can still be supplied ---

test("early discharge/a deleted condition that can be supplied only loses the choice that keeps it", () => {
  const { events } = regress({
    spec: { add: [g, fact("p")], del: [fact("p")] },
    open: [g, fact("p")],
  });
  assert.deepEqual(events, ["created 0 supplied p", "rejected deletesNeeded p"]);
});

// --- walk order ---

test("early discharge/an abandoned branch is rejected where its completions would have been", () => {
  // Canonical order is p, q, and only q is deleted: keeping q is abandoned once under each choice
  // for p, between and after the nodes. Checking when an alternative is listed would move them.
  const { events, search } = regress({
    spec: { add: [g, fact("p"), fact("q")], del: [fact("q")] },
    open: [g, fact("p"), fact("q")],
  });
  assert.deepEqual(events, [
    "created 0 supplied p q",
    "rejected deletesNeeded q",
    "created 1 supplied q",
    "rejected deletesNeeded q",
  ]);
  assert.equal(search.sequence, 2);
});

// --- which reason ---

test("early discharge/a needed delete is reported before a violated constraint", () => {
  const x = v("x");
  const { events } = regress({
    spec: { parameters: [x], add: [fact("s", x)], del: [fact("site")] },
    open: [fact("s", v("w"))],
    protectedConditions: [fact("site")],
    // Already identical, so both reasons hold when the walk starts.
    nogoods: [{ deleted: fact("r"), needed: fact("r") }],
  });
  assert.deepEqual(events, ["rejected deletesNeeded site"]);
});

test("early discharge/the first delete effect that hits gives the reason, not the first condition", () => {
  const { events } = regress({
    spec: { add: [g], del: [fact("q"), fact("p")] },
    open: [g, fact("p"), fact("q")],
  });
  assert.deepEqual(events, ["rejected deletesNeeded q"]);
});

test("early discharge/for one delete effect the node's order gives the fact, open before protected", () => {
  // Under `?u = a` the three conditions are one fact. The abandoned branch carries the condition
  // itself, so which one the walk took shows before it is rendered.
  const u = v("u");
  const theta = unwrapTheta(unifyFacts(fact("p", u), fact("p", c("a")), Substitution.EMPTY));
  const standardized = schema({ add: [g], del: [fact("p", c("a"))] });
  const first = (open: Fact[], protectedConditions: Fact[]): Fact | undefined => {
    const all = [...open, ...protectedConditions];
    // Canonical order is deliberately the reverse of the node's order here.
    const order = all.map((_, i) => all.length - 1 - i);
    const [branch] = enumerateDischarges(order, standardized, theta, open, protectedConditions, []);
    return branch.kind === "abandoned" ? branch.fact : undefined;
  };
  const viaVariable = fact("p", u);
  const ground = fact("p", c("a"));
  assert.equal(first([viaVariable, ground], []), viaVariable);
  assert.equal(first([ground, viaVariable], []), ground);
  assert.equal(first([viaVariable], [ground]), viaVariable);
  assert.equal(first([ground], [viaVariable]), ground);
});

function unwrapTheta(theta: Substitution | undefined): Substitution {
  assert.ok(theta !== undefined);
  return theta;
}

// --- through `plan` ---

test("early discharge/the two-part Build world gives exactly one rejection", () => {
  const parts = [fact("part", c("p01")), fact("part", c("p02"))];
  const events: SearchEvent[] = [];
  const outcome = plan(
    State.fromFacts([unwrap(GroundFact.create("site", []))]),
    unwrap(SchemaSet.create([schema({ name: "Build", add: parts, del: [fact("site")] })])),
    Goal.of([fact("site"), ...parts]),
    unwrap(
      PlannerOptions.create(
        backwardInit({
          maxSelectionRevisits: 0,
          observer: (event: SearchEvent) => events.push(event),
        }),
      ),
    ),
  );
  assert.ok(outcome.kind === "failure" && outcome.failureKind === "searchExhausted");
  assert.equal(outcome.diagnostics.nodesExpanded, 2);
  assert.equal(outcome.diagnostics.nodesCreated, 2);
  const rejections = events.filter((event) => event.kind === "candidateRejected");
  assert.equal(rejections.length, 1);
  const [rejection] = rejections;
  assert.deepEqual(rejection.candidate, { kind: "operator", operatorName: "Build" });
  assert.equal(line(rejection), "rejected deletesNeeded site");
  assert.equal(events.at(-1), rejection);
});

test("early discharge/cancelling on an abandoned branch's rejection stops the walk there", () => {
  const { events, search, tripped } = regress(
    {
      spec: { add: [g, fact("p"), fact("q")], del: [fact("q")] },
      open: [g, fact("p"), fact("q")],
    },
    (event, signal) => {
      if (event.kind === "candidateRejected") signal.aborted = true;
    },
  );
  assert.equal(tripped, "cancelled");
  assert.deepEqual(events, ["created 0 supplied p q", "rejected deletesNeeded q"]);
  assert.equal(search.sequence, 1);
});

// --- property: the walk against a plain one ---

interface Branch {
  readonly theta: Substitution;
  readonly discharged: ReadonlyArray<number>;
  readonly free: boolean;
  readonly binding: boolean;
}

/** Completes every branch, in push order, checking nothing on the way. */
function plainWalk(
  order: ReadonlyArray<number>,
  conditions: ReadonlyArray<Fact>,
  adds: ReadonlyArray<Fact>,
  from: Branch,
): Branch[] {
  if (order.length === 0) return [from];
  const [index, ...rest] = order;
  let free = false;
  const binding: Substitution[] = [];
  for (const add of adds) {
    const theta = unifyFacts(conditions[index], add, from.theta);
    if (theta === undefined) continue;
    if (theta.equals(from.theta)) free = true;
    else if (!binding.some((seen) => seen.equals(theta))) binding.push(theta);
  }
  const discharged = [...from.discharged, index];
  const choices: Branch[] = [
    ...(free ? [{ ...from, discharged, free: true }] : []),
    ...binding.map((theta) => ({ ...from, theta, discharged, binding: true })),
    from,
  ];
  return choices.flatMap((choice) => plainWalk(rest, conditions, adds, choice));
}

/** Whether two facts denote one fact under `theta`, worked out apart from the planner's test. */
const sameUnder = (theta: Substitution, a: Fact, b: Fact): boolean =>
  theta.applyFact(a).equals(theta.applyFact(b));

// Small alphabets, so free matches, bindings and identical deletes are all common.
const constants: Term[] = [c("a"), c("b")];
const nodeTerm: fc.Arbitrary<Term> = fc.constantFrom(...constants, v("u"), v("w"));
const schemaTerm: fc.Arbitrary<Term> = fc.constantFrom(...constants, v("x"), v("y"));

const factOver = (term: fc.Arbitrary<Term>): fc.Arbitrary<Fact> =>
  fc.oneof(
    { weight: 1, arbitrary: fc.constantFrom(fact("s"), fact("t")) },
    { weight: 4, arbitrary: term.map((t) => fact("p", t)) },
    { weight: 2, arbitrary: fc.tuple(term, term).map(([s, t]) => fact("q", s, t)) },
  );

const regressCase = fc.record({
  selected: factOver(nodeTerm),
  open: fc.array(factOver(nodeTerm), { maxLength: 4 }),
  protectedConditions: fc.array(factOver(nodeTerm), { maxLength: 3 }),
  adds: fc.array(factOver(schemaTerm), { minLength: 1, maxLength: 3 }),
  deletes: fc.array(factOver(schemaTerm), { maxLength: 2 }),
  nogoods: fc.array(fc.record({ deleted: factOver(nodeTerm), needed: factOver(nodeTerm) }), {
    maxLength: 2,
  }),
});

test("early discharge/the complete branches are those of a plain walk that survive the checks", () => {
  const seen = {
    free: 0,
    binding: 0,
    doomed: 0,
    survivors: 0,
    deletesNeeded: 0,
    violatesConstraint: 0,
    fewerThanRejected: 0,
  };
  fc.assert(
    fc.property(regressCase, (input) => {
      const { open, protectedConditions, adds, deletes } = input;
      // A node never holds a constraint that its own substitution already violates.
      const nogoods = input.nogoods.filter(
        ({ deleted, needed }) => !sameUnder(Substitution.EMPTY, deleted, needed),
      );
      const theta =
        adds
          .map((add) => unifyFacts(input.selected, add, Substitution.EMPTY))
          .find((unified) => unified !== undefined) ?? Substitution.EMPTY;
      const conditions = [...open, ...protectedConditions];
      const canonical = (facts: Fact[], offset: number): number[] =>
        facts
          .map((_, i) => i)
          .sort((i, j) => compareCanonical(facts[i], facts[j]))
          .map((i) => offset + i);
      const order = [...canonical(open, 0), ...canonical(protectedConditions, open.length)];

      const every = plainWalk(order, conditions, adds, {
        theta,
        discharged: [],
        free: false,
        binding: false,
      });
      const survivors = every.filter(
        (branch) =>
          !deletes.some((deleted) =>
            conditions.some(
              (needed, i) =>
                !branch.discharged.includes(i) && sameUnder(branch.theta, deleted, needed),
            ),
          ) && !nogoods.some(({ deleted, needed }) => sameUnder(branch.theta, deleted, needed)),
      );

      const walked = [
        ...enumerateDischarges(
          order,
          schema({ add: adds, del: deletes }),
          theta,
          open,
          protectedConditions,
          nogoods,
        ),
      ];
      const complete = walked.filter((branch) => branch.kind === "complete");
      const abandoned = walked.filter((branch) => branch.kind === "abandoned");

      assert.deepEqual(
        complete.map((branch) => branch.discharged),
        survivors.map((branch) => branch.discharged),
      );
      for (const [i, branch] of complete.entries()) {
        assert.ok(branch.theta.equals(survivors[i].theta), `substitution of branch ${i}`);
      }
      // Each abandoned branch stands for one rejected completion or more.
      const rejected = every.length - survivors.length;
      assert.ok(abandoned.length <= rejected);
      assert.equal(abandoned.length > 0, rejected > 0);
      // And the reason it names holds under its own substitution.
      for (const branch of abandoned) {
        const hits =
          branch.reason === "deletesNeeded"
            ? deletes.some((deleted) => sameUnder(branch.theta, deleted, branch.fact))
            : nogoods.some(
                ({ deleted, needed }) =>
                  needed === branch.fact && sameUnder(branch.theta, deleted, needed),
              );
        assert.ok(hits, `${branch.reason} ${branch.fact}`);
        seen[branch.reason]++;
      }

      if (every.some((branch) => branch.free)) seen.free++;
      if (every.some((branch) => branch.binding)) seen.binding++;
      if (rejected > 0) seen.doomed++;
      if (survivors.length > 0) seen.survivors++;
      if (abandoned.length < rejected) seen.fewerThanRejected++;
    }),
    { seed: 20261227, numRuns: 3000 },
  );
  // The generator must keep reaching every shape the property is about.
  for (const [shape, count] of Object.entries(seen)) {
    assert.ok(count >= 150, `${shape}: only ${count}`);
  }
});
