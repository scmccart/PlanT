import type { SceneBinding } from "../../playback/binding.ts";

/** How the lumberjack world's facts are drawn and its operators acted out. */
export const LUMBERJACK_SCENE: SceneBinding = {
  facts: {
    "tree/1": { draw: "tree", at: { argument: 0 } },
    "log/1": { draw: "log", at: { argument: 0 } },
    "firewood/1": { draw: "firewood", at: { argument: 0 } },
    "planks/1": { draw: "planks", at: { argument: 0 } },
    "axeInShed/0": { draw: "axe", at: "shed" },
    "hasAxe/0": { draw: "heldAxe", at: "lumberjack" },
    "sticks/0": { draw: "sticks", at: "thicket" },
    "bread/1": { draw: "bread", at: "table" },
    "fireLit/0": { draw: "fire", at: "firepit" },
    "cabinRepaired/0": { draw: "repairs", at: "cabin" },
    "fed/0": { draw: "fed", at: "lumberjack" },
  },
  operators: {
    TakeAxe: { at: "shed", action: "pickUp" },
    Chop: { at: { argument: 0 }, action: "swing" },
    Split: { at: { argument: 0 }, action: "swing" },
    SawPlanks: { at: { argument: 0 }, action: "saw" },
    RepairCabin: { fetch: { argument: 0 }, at: "cabin", action: "repair" },
    GatherSticks: { at: "thicket", action: "gather" },
    LightFireWithWood: { fetch: { argument: 0 }, at: "firepit", action: "light" },
    LightFireWithSticks: { fetch: "thicket", at: "firepit", action: "light" },
    Toast: { fetch: "table", at: "firepit", action: "eat" },
  },
  places: { cabin: 175, table: 235, firepit: 335, shed: 455, thicket: 550 },
  spots: { from: 600, to: 990 },
  home: "cabin",
};
