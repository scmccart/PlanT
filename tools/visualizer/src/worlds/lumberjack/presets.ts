import walking from "./walking.plant?raw";
import world from "./world.plant?raw";

/** The worlds that come with the tool. */
export type WorldId = "lumberjack" | "walking" | "limits";

/** A world that comes with the tool. */
export interface BuiltInWorld {
  readonly id: WorldId;
  readonly name: string;
  readonly text: string;
}

/** What is already true of the walking world, stated as limits. */
const LIMITS = `
// What is already true of this world. Jack is
// in one place, a thing is in a hand or in one
// place, and Jack holds one thing.
limit 1 per ?who at(?who, ?place).
limit 1 per ?item holding(?who, ?item), on(?item, ?place).
limit 1 per ?who holding(?who, ?item), handsFree(?who).
`;

/** The built-in worlds. */
export const WORLDS: Readonly<Record<WorldId, BuiltInWorld>> = {
  lumberjack: { id: "lumberjack", name: "Lumberjack", text: world },
  walking: { id: "walking", name: "Lumberjack with walking", text: walking },
  limits: { id: "limits", name: "Lumberjack with walking and limits", text: walking + LIMITS },
};

/** What the planner returns for a preset. The tests pin each one. */
export type Expected =
  | { readonly kind: "success"; readonly cost: number }
  | { readonly kind: "failure"; readonly failureKind: string };

/** A goal worth trying in a built-in world. */
export interface Preset {
  readonly id: string;
  readonly name: string;
  readonly world: WorldId;
  readonly goal: string;
  readonly expected: Expected;
  /** The option Alternative conditions this preset sets; absent for the default, no limit. */
  readonly maxSelectionRevisits?: number;
  /** Whether it shows one of the planner's limits. */
  readonly showsLimit?: boolean;
  /** What to look for in the outcome. */
  readonly lookFor?: {
    readonly note: string;
    /** A valid plan the planner did not return. The tests check it by simulation. */
    readonly validPlan?: { readonly cost: number; readonly steps: readonly string[] };
  };
}

/** A valid plan for toast, a repaired cabin, and firewood. */
const THREE_JOBS = {
  cost: 25,
  steps: [
    "TakeAxe",
    "Chop(oak1)",
    "Split(oak1)",
    "LightFireWithWood(oak1)",
    "Toast(loaf1)",
    "Chop(oak2)",
    "SawPlanks(oak2)",
    "RepairCabin(oak2)",
    "Chop(pine1)",
    "Split(pine1)",
  ],
};

/** The presets, in the order the interface lists them. */
export const PRESETS: readonly Preset[] = [
  {
    id: "firewood",
    name: "Split some firewood",
    world: "lumberjack",
    goal: "firewood(?t)",
    expected: { kind: "success", cost: 7 },
  },
  {
    id: "fire",
    name: "Light the fire",
    world: "lumberjack",
    goal: "fireLit",
    expected: { kind: "success", cost: 8 },
  },
  {
    id: "cabin",
    name: "Repair the cabin",
    world: "lumberjack",
    goal: "cabinRepaired",
    expected: { kind: "success", cost: 11 },
  },
  {
    id: "fed",
    name: "Make toast",
    world: "lumberjack",
    goal: "fed",
    expected: { kind: "success", cost: 9 },
  },
  {
    id: "costlier",
    name: "Toast and a repaired cabin",
    world: "lumberjack",
    goal: "fed, cabinRepaired",
    expected: { kind: "success", cost: 22 },
    showsLimit: true,
    lookFor: {
      note:
        "The plan works, but it is not the cheapest. Jack gathers sticks for the fire, which " +
        "costs 9, although he could fell a second tree and burn that instead.",
      validPlan: {
        cost: 19,
        steps: [
          "TakeAxe",
          "Chop(oak1)",
          "Split(oak1)",
          "LightFireWithWood(oak1)",
          "Toast(loaf1)",
          "Chop(oak2)",
          "SawPlanks(oak2)",
          "RepairCabin(oak2)",
        ],
      },
    },
  },
  {
    id: "exhausts",
    name: "Toast, a repaired cabin, and firewood: first pass only",
    world: "lumberjack",
    goal: "fed, cabinRepaired, firewood(?t)",
    maxSelectionRevisits: 0,
    expected: { kind: "failure", failureKind: "searchExhausted" },
    showsLimit: true,
    lookFor: {
      note:
        "The search ends without a plan, although one exists. There are three trees, which is " +
        "enough for all three jobs. In its first pass the planner works only on the condition it " +
        "prefers. That fixes one step as the last, and every plan it can still reach from there " +
        "fails. The option Alternative conditions is 0 here, so there is no other pass.",
      validPlan: THREE_JOBS,
    },
  },
  {
    id: "revisits",
    name: "Toast, a repaired cabin, and firewood",
    world: "lumberjack",
    goal: "fed, cabinRepaired, firewood(?t)",
    expected: { kind: "success", cost: 28 },
    showsLimit: true,
    lookFor: {
      note:
        "The first pass runs out of nodes without a plan. The planner then starts again from the " +
        "goal and may leave the condition it prefers once on the way, and that pass finds a plan. " +
        "Under How the planner searched, look for the box marked alternative on the way to the " +
        "plan. The plan is not the cheapest one.",
      validPlan: THREE_JOBS,
    },
  },
  {
    id: "walking",
    name: "Firewood, with walking in the world",
    world: "walking",
    goal: "firewood(oak1)",
    expected: { kind: "failure", failureKind: "iterationLimitReached" },
    showsLimit: true,
    lookFor: {
      note:
        "This world has places, paths, and a Walk operator. Each way of walking somewhere opens " +
        "more ways to have got there, and the search hits its iteration limit. The lumberjack " +
        "world leaves walking out: the plan says what to do, and the scene moves Jack to where " +
        "he does it.",
    },
  },
  {
    id: "two-places",
    name: "Jack in two places, in a world with limits",
    world: "limits",
    goal: "at(jack, forest), at(jack, river)",
    expected: { kind: "failure", failureKind: "searchExhausted" },
    lookFor: {
      note:
        "This is the walking world with three limits at the end of its text. The first says that " +
        "Jack is in one place, so the planner turns this goal down without a search. In the " +
        "walking world, which does not say so, the same goal runs into the iteration limit.",
    },
  },
];
