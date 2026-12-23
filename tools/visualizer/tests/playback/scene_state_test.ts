// @vitest-environment node
import { expect, test } from "vitest";
import { type Clock, clockReducer, newClock } from "../../src/playback/clock.ts";
import {
  buildStage,
  type SceneState,
  type Stage,
  sceneAt,
  stepDurations,
} from "../../src/playback/scene_state.ts";
import { PRESETS, WORLDS } from "../../src/worlds/lumberjack/presets.ts";
import { LUMBERJACK_SCENE } from "../../src/worlds/lumberjack/scene.ts";
import { planGoal } from "../support/runs.ts";

const WORLD: string = WORLDS.lumberjack.text;

function stageFor(goal: string, world: string = WORLD): Stage {
  const { states, steps } = planGoal(goal, world);
  return buildStage(LUMBERJACK_SCENE, states, steps);
}

function ids(scene: SceneState): string[] {
  return scene.objects.map((object) => object.id);
}

for (const preset of PRESETS.filter((each) => each.expected.kind === "success")) {
  test(`scene/${preset.id} looks the same at a boundary played to or jumped to`, () => {
    const stage = stageFor(preset.goal);
    let clock: Clock = clockReducer(newClock(stepDurations(stage)), { type: "play" });
    const played: SceneState[] = [sceneAt(stage, 0, 0)];
    while (clock.playing) {
      // Play in frames, stopping exactly at each boundary on the way.
      const left = clock.durations[clock.step] * (1 - clock.progress);
      const step = clock.step;
      clock = clockReducer(clock, { type: "tick", elapsedMs: Math.min(16, left) });
      sceneAt(stage, clock.step, clock.progress);
      if (clock.step > step) played.push(sceneAt(stage, clock.step, clock.progress));
    }
    expect(played).toHaveLength(stage.steps.length + 1);
    for (let step = stage.steps.length; step >= 0; step--) {
      const jumped = clockReducer(clock, { type: "seek", position: step });
      expect(sceneAt(stage, jumped.step, jumped.progress)).toEqual(played[step]);
    }
  });

  test(`scene/${preset.id} runs smoothly into each boundary`, () => {
    const stage = stageFor(preset.goal);
    for (let step = 0; step < stage.steps.length; step++) {
      const nearly = sceneAt(stage, step, 1 - 1e-9);
      const next = sceneAt(stage, step + 1, 0);
      expect(nearly.lumberjack.x).toBeCloseTo(next.lumberjack.x, 3);
      expect(nearly.unbound).toEqual(next.unbound);
      const visible = nearly.objects.filter((object) => object.presence > 0.5);
      expect(visible.map((object) => object.id).sort()).toEqual(ids(next).sort());
      for (const object of visible) {
        const settled = next.objects.find((each) => each.id === object.id);
        expect(object.x, object.id).toBeCloseTo(settled?.x ?? Number.NaN, 3);
      }
    }
  });
}

test("scene/the lumberjack walks to the work, though the plan has no walking step", () => {
  const stage = stageFor("firewood(oak1)");
  expect(stage.steps.map((step) => step.operator)).toEqual(["TakeAxe", "Chop", "Split"]);
  const poses = [0, 1, 2].map((step) => {
    const seen: string[] = [];
    for (let progress = 0.01; progress < 1; progress += 0.01) {
      const { pose } = sceneAt(stage, step, progress).lumberjack;
      if (seen[seen.length - 1] !== pose) seen.push(pose);
    }
    return seen;
  });
  // He is already at the tree when he splits it.
  expect(poses).toEqual([["walk", "pickUp"], ["walk", "swing"], ["swing"]]);
  const { places } = LUMBERJACK_SCENE;
  expect(sceneAt(stage, 1, 0).lumberjack.x).toBeCloseTo(places.shed, -2);
  expect(sceneAt(stage, 2, 0).lumberjack.x).toBeCloseTo(stage.spots.get("oak1") ?? 0, -2);
});

test("scene/he collects what a step uses up and carries it to the work", () => {
  const stage = stageFor("fed");
  const toast = stage.steps.length - 1;
  const carried = [0.1, 0.3].map(
    (progress) =>
      sceneAt(stage, toast, progress).objects.find((object) => object.id === "bread(loaf1)")
        ?.carried,
  );
  expect(carried).toEqual([false, true]);
});

test("scene/an unbound operator plays to the end and unbound facts are listed", () => {
  const world = `${WORLD}\nmood(jack, glum).\noperator Whistle(?who) needs mood(?who, glum), hasAxe adds cheerful(?who).`;
  const stage = stageFor("cheerful(jack)", world);
  expect(stage.steps.map((step) => step.text)).toEqual(["TakeAxe", "Whistle(jack)"]);
  const during = sceneAt(stage, 1, 0.5);
  expect(during.lumberjack.pose).toBe("generic");
  expect(during.acting).toEqual({ text: "Whistle(jack)", bound: false });
  expect(during.lumberjack.x).toBe(sceneAt(stage, 1, 0).lumberjack.x);
  expect(sceneAt(stage, 2, 0).unbound.map((fact) => fact.text)).toEqual([
    "cheerful(jack)",
    "mood(jack, glum)",
  ]);
  let clock = clockReducer(newClock(stepDurations(stage)), { type: "play" });
  for (let frame = 0; clock.playing && frame < 10_000; frame++) {
    clock = clockReducer(clock, { type: "tick", elapsedMs: 16 });
  }
  expect(clock.step).toBe(2);
});

test("scene/a bound operator whose arguments have no place plays the generic action", () => {
  const world = "axeInShed.\noperator Chop needs axeInShed adds done.";
  expect(sceneAt(stageFor("done", world), 0, 0.5).lumberjack.pose).toBe("generic");
});

test("scene/names that match built-in object properties are not bindings", () => {
  const world = "constructor.\noperator toString needs constructor adds valueOf.";
  const stage = stageFor("valueOf", world);
  expect(sceneAt(stage, 1, 0).unbound.map((fact) => fact.text)).toEqual(["constructor", "valueOf"]);
});

test("scene/an added tree gets a place of its own", () => {
  const stage = stageFor("firewood(birch1)", `${WORLD}\ntree(birch1).`);
  const trees = sceneAt(stage, 0, 0).objects.filter((object) => object.draw === "tree");
  expect(trees.map((tree) => tree.label).sort()).toEqual(["birch1", "oak1", "oak2", "pine1"]);
  expect(new Set(trees.map((tree) => tree.x)).size).toBe(4);
  const { from, to } = LUMBERJACK_SCENE.spots;
  for (const tree of trees) {
    expect(tree.x).toBeGreaterThan(from);
    expect(tree.x).toBeLessThan(to);
  }
});

test("scene/a fact a step both drops and adds stays", () => {
  const world =
    "axeInShed.\noperator Polish needs axeInShed adds axeInShed, shiny drops axeInShed.";
  const scene = sceneAt(stageFor("shiny", world), 0, 0.99);
  expect(scene.objects).toMatchObject([{ id: "axeInShed", presence: 1 }]);
});
