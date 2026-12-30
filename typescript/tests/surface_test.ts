// Public-surface audit for epic 17 (openspec/changes/archive/2026-10-24-typescript-port/design.md, "Key Types and
// Interfaces"): the three namespaces export exactly the design's runtime values, and every public
// class freezes its instances. Types and interfaces have no runtime presence, so only values are
// listed; the type-only exports (Result, Term, CandidateOrdering, ...) are checked by `tsc` (`npm run check`).
//
// Parity with the Rust crates' lib.rs exports, with every allowed divergence cited:
//
//   Rust export                        TypeScript                         Design citation
//   ---------------------------------  ---------------------------------  -------------------------
//   planter-unification
//   Constant, Term, Variable           same (Constant: union + factories) Key Types, unification
//   FiniteDouble, Symbol               not exported: the validation     "Constant" row (Rust's
//                                      lives in Constant.double/string    FiniteDouble) and the
//                                                                         Fact/Variable rows
//   TermError, Fact, GroundFact,       same
//   Substitution, Renaming
//   fmt_double                         renderDouble                      "renderDouble" row
//   unify_terms, unify_facts           unifyTerms, unifyFacts            "unifyTerms" row
//   (none)                             Result, ok, err                   "Result" row: defined here
//                                                                         because Rust has std's
//   (none)                             compareCodePoints,                "compareCodePoints" row:
//                                      compareCanonical                   exported for the corpus
//                                                                         runner
//   unsatisfied_condition_count        unsatisfiedConditionCount         "PlanningHeuristic" row:
//   (heuristics.rs, a pub mod fn)                                        the default heuristic
//   (none)                             isConstant, isVariable            "Term" row: type guards
//   planter-fact-store
//   State, QueryMatch,                 same
//   CandidateOrdering
//   planter-planner
//   Cost, CostError, ActionCost,       same
//   OperatorSchema, SchemaShapeError,
//   SchemaSet, SchemaValidationError,
//   SchemaValidationErrors,
//   SchemaValidationErrorKind, Goal,
//   PlanningHeuristic, Plan,
//   PlanStep, PlanValidity,
//   SimulationTrace,
//   SimulationFailure,
//   PlanningDiagnostics,
//   PlanningFailureKind,
//   UngroundedStep, PlanningSuccess,
//   PlanningFailure, plan,
//   PlannerOptions, Limit, LimitBreach
//   SchemaSet::create_with_limits      SchemaSet.create's second          declared-limits change,
//                                      argument                           design decision D1
//   PlanningStrategy,                  same (a tagged union, with a     "Planning Strategies" row
//   BackwardSettings                   value of factories)
//   StepArguments, StepArgument,       same
//   StrategyRefusal, RefusalReason
//   Clock, SystemClock                 Clock only (type alias; default   "Clock" row
//                                      is performance.now)
//   CancellationToken                  CancellationSignal (structural    "cancellation" row and
//                                      interface; pass an AbortSignal)   its 2026-10-23 amendment
//   SearchEvent, SearchMove,           same (unions discriminated on     search-observation change,
//   SearchCandidate, RejectionReason,  `kind`)                           design decisions 1 and 2
//   SearchObserver
//   (none: rejected by u64/usize)      PlannerOptionsError               "PlannerOptionsError" row
//   Comparison, ComputedFact,          same (Effect: the union Fact |    numeric-facts change
//   Effect, Expression, Relation,      ComputedFact, with a value of
//   Sign, Operand, EffectArgument      create and equals; Relation and
//                                      Sign: string-literal types)
//   Number                             NumberConstant: the long and       "Constant" row
//                                      double constants
//   UnboundNumericVariable             GoalShapeError                     the SchemaShapeError idiom
//   (none)                             SignedOperand, ValueOf             supporting types
//   (none: Rust returns the enum)      PlanningOutcome                   "PlanningSuccess /
//                                                                         PlanningFailure" row
//   (none)                             BoundOption, ConstantFactories,   supporting types of the
//                                      OperatorSchemaOptions,             rows above
//                                      PlanStepOptions,
//                                      PlannerOptionsInit, TermErrorKind,
//                                      Ok, Err
//   planter-language (the domain-language change, design decisions 3 to 7)
//   load, write, Document,             same
//   DocumentError, NamedGoal,
//   LoadError, LoadErrors,
//   WriteError, RESERVED_WORDS
//   LoadErrorKind, LoadPhase,          string-literal union types        "Tagged unions" idiom:
//   WriteErrorKind (enums with         (the names are the values)         no enums, so no
//   name/from_name/ALL)                                                   name/from_name/ALL
//   Position                           LoadError.line and .column        the position's two
//                                                                         fields, flattened
//   (none)                             DocumentErrorKind, ReservedWord   supporting types

import { test } from "node:test";
import assert from "node:assert/strict";
import * as root from "../src/mod.ts";
import type { Result } from "../src/unification/result.ts";

const { unification, factStore, planner, language }: typeof root = root;

function sorted(names: string[]): string[] {
  return [...names].sort();
}

test("the package root exports exactly the four layer namespaces", () => {
  assert.deepEqual(sorted(Object.keys(root)), ["factStore", "language", "planner", "unification"]);
});

test("unification exports exactly the design's runtime values", () => {
  assert.deepEqual(
    sorted(Object.keys(unification)),
    sorted([
      "BoolConstant",
      "Constant",
      "DoubleConstant",
      "Fact",
      "GroundFact",
      "LongConstant",
      "Renaming",
      "StringConstant",
      "Substitution",
      "TermError",
      "Variable",
      "compareCanonical",
      "compareCodePoints",
      "err",
      "isConstant",
      "isVariable",
      "ok",
      "renderDouble",
      "unifyFacts",
      "unifyTerms",
    ]),
  );
});

test("factStore exports exactly the design's runtime values", () => {
  assert.deepEqual(sorted(Object.keys(factStore)), ["QueryMatch", "State"]);
});

test("planner exports exactly the design's runtime values", () => {
  assert.deepEqual(
    sorted(Object.keys(planner)),
    sorted([
      "ActionCost",
      "Comparison",
      "ComputedFact",
      "Cost",
      "CostError",
      "Effect",
      "Expression",
      "Goal",
      "GoalShapeError",
      "Limit",
      "LimitBreach",
      "OperatorSchema",
      "Plan",
      "PlanStep",
      "PlannerOptions",
      "PlannerOptionsError",
      "PlanningStrategy",
      "StepArguments",
      "StrategyRefusal",
      "PlanningDiagnostics",
      "PlanningFailure",
      "PlanningSuccess",
      "SchemaSet",
      "SchemaShapeError",
      "SchemaValidationError",
      "SchemaValidationErrors",
      "SimulationFailure",
      "SimulationTrace",
      "UngroundedStep",
      "plan",
      "unsatisfiedConditionCount",
    ]),
  );
});

test("language exports exactly the design's runtime values", () => {
  assert.deepEqual(
    sorted(Object.keys(language)),
    sorted([
      "Document",
      "DocumentError",
      "LoadError",
      "LoadErrors",
      "NamedGoal",
      "RESERVED_WORDS",
      "WriteError",
      "load",
      "write",
    ]),
  );
});

test("every public language class freezes its instances (and the arrays they hold)", () => {
  const { Document, NamedGoal, load, write } = language;
  const document = must(load("ready.\noperator Go needs ready adds done.\n?- done."));
  const syntax = load("ready");
  assert.ok(!syntax.ok);
  const semantic = load("?- a.\n?- b.");
  assert.ok(!semantic.ok);
  const goal = planner.Goal.of([]);
  const documentError = Document.create(
    factStore.State.empty(),
    must(planner.SchemaSet.create([])),
    [NamedGoal.anonymous(goal), NamedGoal.anonymous(goal)],
  );
  assert.ok(!documentError.ok);
  const writeError = write(
    must(
      Document.create(factStore.State.empty(), must(planner.SchemaSet.create([])), [
        must(NamedGoal.named("go home", goal)),
      ]),
    ),
  );
  assert.ok(!writeError.ok);

  const instances: Array<[string, object]> = [
    ["Document", document],
    ["NamedGoal", document.goals[0]],
    ["DocumentError", documentError.error],
    ["LoadErrors", syntax.error],
    ["LoadError", syntax.error.errors[0]],
    ["LoadErrors (semantic)", semantic.error],
    ["WriteError", writeError.error],
  ];
  for (const [label, instance] of instances) {
    assert.ok(Object.isFrozen(instance), `${label} instance is not frozen`);
  }
  const arrays: Array<[string, ReadonlyArray<unknown>]> = [
    ["Document.goals", document.goals],
    ["LoadErrors.errors", semantic.error.errors],
    ["RESERVED_WORDS", language.RESERVED_WORDS],
  ];
  for (const [label, array] of arrays) {
    assert.ok(Object.isFrozen(array), `${label} is not frozen`);
  }
});

function must<T, E>(result: Result<T, E>): T {
  if (!result.ok) throw new Error(`unexpected error: ${String(result.error)}`);
  return result.value;
}

test("every public class freezes its instances (and the arrays they hold)", () => {
  const { Constant, Fact, GroundFact, Renaming, Variable, unifyTerms } = unification;
  const { Cost, Goal, OperatorSchema, SchemaSet } = planner;

  const x = must(Variable.create("x"));
  const one = must(Constant.string("one"));
  const fact = must(Fact.create("p", [x, one]));
  const groundFact = must(GroundFact.create("p", [one]));
  const theta = unifyTerms(x, one, unification.Substitution.EMPTY);
  assert.ok(theta !== undefined);
  const state = factStore.State.fromFacts([groundFact]);
  const [queryMatch] = state.matches(must(Fact.create("p", [x])), unification.Substitution.EMPTY);
  assert.ok(queryMatch !== undefined);

  const cost = must(Cost.create(1));
  const goal = Goal.of([must(Fact.create("q", []))]);
  const schema = must(
    OperatorSchema.create({
      name: "Make",
      parameters: [x],
      preconditions: [must(Fact.create("p", [x]))],
      deleteList: [must(Fact.create("p", [x]))],
      addList: [must(Fact.create("q", []))],
      cost: planner.ActionCost.static(cost),
    }),
  );
  const schemas = must(SchemaSet.create([schema]));
  const badSchemas = SchemaSet.create([
    must(OperatorSchema.create({ name: "Bad", parameters: [x] })),
  ]);
  assert.ok(!badSchemas.ok);

  const backward = must(
    planner.PlannerOptions.create({ strategy: planner.PlanningStrategy.backward() }),
  );
  const outcome = planner.plan(state, schemas, goal, backward);
  assert.equal(outcome.kind, "success");
  if (outcome.kind !== "success") return;
  const trace = must(outcome.plan.simulate(state));
  const failingPlan = planner.Plan.create(
    [
      must(
        planner.PlanStep.create({
          schemaName: "Needs",
          preconditions: [groundFact],
          cost,
        }),
      ),
    ],
    goal,
    cost,
  );
  const failure = failingPlan.simulate(factStore.State.empty());
  assert.ok(!failure.ok);
  const validity = failingPlan.validate(factStore.State.empty());
  assert.equal(validity.kind, "preconditionsNotMet");
  if (validity.kind !== "preconditionsNotMet") return;

  const badOptions = planner.PlannerOptions.create({ maxIterations: -1 });
  assert.ok(!badOptions.ok);

  const termError = Constant.string("");
  assert.ok(!termError.ok);
  const markerError = Variable.create("?tree");
  assert.ok(!markerError.ok);
  assert.equal(markerError.error.kind, "leadingVariableMarker");
  const costError = Cost.create(-1);
  assert.ok(!costError.ok);
  const shapeError = OperatorSchema.create({ name: "" });
  assert.ok(!shapeError.ok);

  const { Comparison, Effect, Expression } = planner;
  const sum = Expression.of(x).plus(1n);
  const comparison = Comparison.of(sum, ">=", Expression.of(0n));
  const computed = must(Effect.create("q", [sum]));
  const computing = must(
    OperatorSchema.create({ name: "Count", comparisons: [comparison], addList: [computed] }),
  );
  const compared = must(Goal.withComparisons([must(Fact.create("p", [x]))], [comparison]));
  const unbound = Goal.withComparisons([], [comparison]);
  assert.ok(!unbound.ok);
  assert.ok(computed instanceof planner.ComputedFact);

  const limit = planner.Limit.of(1, [], [must(Fact.create("p", [x]))]);
  const breach = new planner.LimitBreach(limit, [groundFact]);

  const instances: Array<[string, object]> = [
    ["Limit", limit],
    ["LimitBreach", breach],
    ["Expression", sum],
    ["Expression.rest[0]", sum.rest[0]],
    ["Comparison", comparison],
    ["ComputedFact", computed],
    ["Effect", Effect],
    ["GoalShapeError", unbound.error],
    ["Variable", x],
    ["StringConstant", one],
    ["LongConstant", Constant.long(1n)],
    ["DoubleConstant", must(Constant.double(1.5))],
    ["BoolConstant", Constant.bool(true)],
    ["Fact", fact],
    ["GroundFact", groundFact],
    ["Substitution", theta],
    ["Renaming", Renaming.fresh()],
    ["TermError", termError.error],
    ["TermError (leading marker)", markerError.error],
    ["State", state],
    ["QueryMatch", queryMatch],
    ["Cost", cost],
    ["CostError", costError.error],
    ["OperatorSchema", schema],
    ["SchemaShapeError", shapeError.error],
    ["SchemaSet", schemas],
    ["SchemaValidationErrors", badSchemas.error],
    ["SchemaValidationError", badSchemas.error.errors[0]],
    ["Goal", goal],
    ["PlannerOptions", planner.PlannerOptions.DEFAULT],
    ["PlannerOptionsError", badOptions.error],
    ["PlanStep", outcome.plan.steps[0]],
    ["Plan", outcome.plan],
    ["SimulationTrace", trace],
    ["SimulationFailure", failure.error],
    ["PlanningDiagnostics", outcome.diagnostics],
    ["PlanningSuccess", outcome],
    ["PlanningFailure", new planner.PlanningFailure("searchExhausted", outcome.diagnostics)],
    ["UngroundedStep", new planner.UngroundedStep("Explore", "?to")],
    ["PlanningStrategy.backward", backward.strategy],
    ["PlanningStrategy.forward", planner.PlanningStrategy.forward],
    ["StepArguments", planner.StepArguments.of([[x, one]])],
    [
      "StrategyRefusal",
      new planner.StrategyRefusal("forward", "Send", { kind: "unboundParameter", parameter: x }),
    ],
  ];
  for (const [label, instance] of instances) {
    assert.ok(Object.isFrozen(instance), `${label} instance is not frozen`);
  }

  const arrays: Array<[string, ReadonlyArray<unknown>]> = [
    ["Fact.args", fact.args],
    ["GroundFact.args", groundFact.args],
    ["OperatorSchema.parameters", schema.parameters],
    ["OperatorSchema.preconditions", schema.preconditions],
    ["OperatorSchema.addList", schema.addList],
    ["OperatorSchema.deleteList", schema.deleteList],
    ["PlanStep.arguments", outcome.plan.steps[0].arguments],
    ["PlanStep.preconditions", outcome.plan.steps[0].preconditions],
    ["PlanStep.addList", outcome.plan.steps[0].addList],
    ["PlanStep.deleteList", outcome.plan.steps[0].deleteList],
    ["PlanValidity.missing", validity.missing],
    ["SimulationFailure.missingPreconditions", failure.error.missingPreconditions],
    ["SimulationFailure.statesBeforeFailure", failure.error.statesBeforeFailure],
    ["SchemaSet.schemas", schemas.schemas],
    ["SchemaSet.limits", schemas.limits],
    ["Limit.key", limit.key],
    ["Limit.patterns", limit.patterns],
    ["LimitBreach.facts", breach.facts],
    ["SchemaValidationErrors.errors", badSchemas.error.errors],
    ["Goal.conditions", goal.conditions],
    ["Goal.comparisons", compared.comparisons],
    ["OperatorSchema.comparisons", computing.comparisons],
    ["Expression.rest", sum.rest],
    ["ComputedFact.args", computed.args],
    ["Plan.steps", outcome.plan.steps],
    ["SimulationTrace.states", trace.states],
    ["PlanningDiagnostics.closestGoalSet", outcome.diagnostics.closestGoalSet],
  ];
  for (const [label, array] of arrays) {
    assert.ok(Object.isFrozen(array), `${label} is not frozen`);
  }
});
