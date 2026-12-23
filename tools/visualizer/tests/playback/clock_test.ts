// @vitest-environment node
import { expect, test } from "vitest";
import {
  type Clock,
  type ClockAction,
  clockReducer,
  newClock,
  positionOf,
} from "../../src/playback/clock.ts";

function after(clock: Clock, ...actions: readonly ClockAction[]): Clock {
  return actions.reduce(clockReducer, clock);
}

const clock: Clock = newClock([100, 200, 400]);

test("clock/time passes only while playing, and scales with speed", () => {
  expect(after(clock, { type: "tick", elapsedMs: 50 })).toEqual(clock);
  const playing = after(clock, { type: "play" });
  expect(positionOf(after(playing, { type: "tick", elapsedMs: 50 }))).toBe(0.5);
  expect(
    positionOf(after(playing, { type: "speed", speed: 2 }, { type: "tick", elapsedMs: 25 })),
  ).toBe(0.5);
});

test("clock/a long tick carries into later steps and stops at the end", () => {
  const playing = after(clock, { type: "play" });
  expect(positionOf(after(playing, { type: "tick", elapsedMs: 200 }))).toBe(1.5);
  expect(after(playing, { type: "tick", elapsedMs: 9999 })).toMatchObject({
    step: 3,
    progress: 0,
    playing: false,
  });
});

test("clock/stepping lands on boundaries and pauses", () => {
  const middle = after(clock, { type: "play" }, { type: "tick", elapsedMs: 200 });
  expect(after(middle, { type: "next" })).toMatchObject({ step: 2, progress: 0, playing: false });
  expect(after(middle, { type: "previous" })).toMatchObject({ step: 1, progress: 0 });
  expect(after(middle, { type: "previous" }, { type: "previous" }).step).toBe(0);
  expect(after(clock, { type: "previous" }).step).toBe(0);
  expect(after(clock, { type: "seek", position: 3 }, { type: "next" }).step).toBe(3);
});

test("clock/seeking is held within the plan", () => {
  expect(positionOf(after(clock, { type: "seek", position: 1.25 }))).toBe(1.25);
  expect(positionOf(after(clock, { type: "seek", position: -4 }))).toBe(0);
  expect(positionOf(after(clock, { type: "seek", position: 40 }))).toBe(3);
});

test("clock/playing from the end starts over, and an empty plan does not play", () => {
  const ended = after(clock, { type: "seek", position: 3 });
  expect(after(ended, { type: "play" })).toMatchObject({ step: 0, progress: 0, playing: true });
  expect(after(newClock([]), { type: "play" }).playing).toBe(false);
});
