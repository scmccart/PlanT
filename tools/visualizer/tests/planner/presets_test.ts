// @vitest-environment node
import { type factStore, planner, unification } from "planter";
import { expect, test } from "vitest";
import { readGoal, readWorld } from "../../src/planner/load.ts";
import { PRESETS, type Preset, WORLDS } from "../../src/worlds/lumberjack/presets.ts";
import { nodesOf, optionsOf, planGoal, runGoal } from "../support/runs.ts";

for (const preset of PRESETS) {
  test(`presets/${preset.id} gives the outcome it claims`, () => {
    const result = runGoal(preset.goal, WORLDS[preset.world].text, optionsOf(preset));
    if (preset.expected.kind === "success") {
      expect(result).toMatchObject({ kind: "success", totalCost: preset.expected.cost });
    } else {
      expect(result).toMatchObject(preset.expected);
    }
  }, 60_000);
}

for (const preset of PRESETS.filter((each) => each.lookFor?.validPlan !== undefined)) {
  test(`presets/${preset.id} shows a plan that really is valid`, () => {
    const { plan, state } = claimedPlan(preset);
    expect(plan.validate(state)).toEqual({ kind: "valid" });
    expect(plan.simulate(state).ok).toBe(true);
    expect(plan.totalCost.value).toBe(preset.lookFor?.validPlan?.cost);
  });
}

test("presets/the validity check rejects a plan with a step missing", () => {
  const preset = PRESETS.find((each) => each.id === "costlier") as Preset;
  const { plan, state } = claimedPlan(preset);
  const broken = planner.Plan.create(plan.steps.slice(1), plan.goal, plan.totalCost);
  expect(broken.validate(state).kind).toBe("preconditionsNotMet");
});

test("presets/the walking preset stops at the default iteration limit", () => {
  const preset = PRESETS.find((each) => each.id === "walking") as Preset;
  const result = runGoal(preset.goal, WORLDS.walking.text);
  expect(result).toMatchObject({ diagnostics: { nodesExpanded: 20_000 } });
}, 60_000);

test("presets/the two-places goal needs no search with limits, and a bounded one without", () => {
  const preset = PRESETS.find((each) => each.id === "two-places") as Preset;
  expect(runGoal(preset.goal, WORLDS.limits.text)).toMatchObject({
    impossibleBy: "limit 1 per ?who at(?who, ?place)",
    diagnostics: { nodesExpanded: 0, nodesCreated: 0 },
    search: { passes: [] },
  });
  expect(runGoal(preset.goal, WORLDS.walking.text)).toMatchObject({
    failureKind: "iterationLimitReached",
    impossibleBy: null,
  });
}, 60_000);

test("presets/the 19-cost plan is cheaper than the one the planner returns", () => {
  const preset = PRESETS.find((each) => each.id === "costlier") as Preset;
  expect(preset.expected).toEqual({ kind: "success", cost: 22 });
  expect(preset.lookFor?.validPlan?.cost).toBe(19);
});

test("presets/the revisits preset is solved in the second pass, by one alternative", () => {
  const preset = PRESETS.find((each) => each.id === "revisits") as Preset;
  const result = planGoal(preset.goal);
  const { passes, solutionPath } = result.search;
  expect(passes.map((pass) => pass.maxRevisits)).toEqual([0, 1]);
  const first = passes[0].nodes.map((node) => node.id);
  expect(solutionPath.some((id) => first.includes(id))).toBe(false);
  // Its first pass is the whole search of the preset limited to that pass.
  expect(first).toHaveLength(14);
  const onPath = nodesOf(result).filter((node) => solutionPath.includes(node.id));
  expect(onPath.filter((node) => node.alternative)).toHaveLength(1);
  expect(preset.lookFor?.validPlan?.cost).toBeLessThan(result.totalCost);
});

/** Builds a preset's claimed plan from the world's own operators. */
function claimedPlan(preset: Preset): {
  readonly plan: planner.Plan;
  readonly state: factStore.State;
} {
  const world = readWorld(WORLDS[preset.world].text);
  const goal = readGoal(preset.goal);
  if (!world.ok || !goal.ok) throw new Error("the preset does not load");
  const { state, schemas } = world.document;
  let cost = 0;
  const steps = (preset.lookFor?.validPlan?.steps ?? []).map((text) => {
    const [name, args = ""] = text.replace(")", "").split("(");
    const schema = schemas.schemas.find((each) => each.name === name);
    if (schema?.cost.kind !== "static") throw new Error(`no operator ${name}`);
    // The step's arguments come from matching the operator's own parameters.
    let bindings = unification.Substitution.EMPTY;
    args
      .split(", ")
      .filter((arg) => arg !== "")
      .forEach((arg, index) => {
        const bound = unification.unifyTerms(
          schema.parameters[index],
          must(unification.Constant.string(arg)),
          bindings,
        );
        if (bound === undefined) throw new Error(`${text} does not match ${name}`);
        bindings = bound;
      });
    const ground = (facts: readonly planner.Effect[]): unification.GroundFact[] =>
      facts.map((fact) => {
        if (!(fact instanceof unification.Fact)) throw new Error(`${text} adds a sum`);
        const applied = bindings.applyFact(fact).toGround();
        if (applied === undefined) throw new Error(`${text} is not ground`);
        return applied;
      });
    cost += schema.cost.cost.value;
    return must(
      planner.PlanStep.create({
        schemaName: name,
        preconditions: ground(schema.preconditions),
        addList: ground(schema.addList),
        deleteList: ground(schema.deleteList),
        cost: schema.cost.cost,
      }),
    );
  });
  return { plan: planner.Plan.create(steps, goal.goal, must(planner.Cost.create(cost))), state };
}

function must<T, E>(result: unification.Result<T, E>): T {
  if (!result.ok) throw new Error(String(result.error));
  return result.value;
}
