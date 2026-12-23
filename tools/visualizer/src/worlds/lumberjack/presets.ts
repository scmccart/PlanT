import walking from "./walking.plant?raw";
import world from "./world.plant?raw";

/** The worlds that come with the tool. */
export type WorldId = "lumberjack" | "walking";

/** A world that comes with the tool. */
export interface BuiltInWorld {
  readonly id: WorldId;
  readonly name: string;
  readonly text: string;
}

/** The built-in worlds. */
export const WORLDS: Readonly<Record<WorldId, BuiltInWorld>> = {
  lumberjack: { id: "lumberjack", name: "Lumberjack", text: world },
  walking: { id: "walking", name: "Lumberjack with walking", text: walking },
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
  /** For a preset that shows one of the planner's limits: what to look for. */
  readonly limit?: {
    readonly note: string;
    /** A valid plan the planner did not return. The tests check it by simulation. */
    readonly validPlan?: { readonly cost: number; readonly steps: readonly string[] };
  };
}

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
    limit: {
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
    name: "Toast, a repaired cabin, and firewood",
    world: "lumberjack",
    goal: "fed, cabinRepaired, firewood(?t)",
    expected: { kind: "failure", failureKind: "searchExhausted" },
    limit: {
      note:
        "The search ends without a plan, although one exists. There are three trees, which is " +
        "enough for all three jobs. The planner fixes one step as the last before it has looked " +
        "at the other orders, and every plan it can still reach from there fails.",
      validPlan: {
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
      },
    },
  },
  {
    id: "walking",
    name: "Firewood, with walking in the world",
    world: "walking",
    goal: "firewood(oak1)",
    expected: { kind: "failure", failureKind: "iterationLimitReached" },
    limit: {
      note:
        "This world has places, paths, and a Walk operator. Each way of walking somewhere opens " +
        "more ways to have got there, and the search hits its iteration limit. The lumberjack " +
        "world leaves walking out: the plan says what to do, and the scene moves Jack to where " +
        "he does it.",
    },
  },
];
