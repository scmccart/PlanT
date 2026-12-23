import { act, fireEvent, render, screen, within } from "@testing-library/react";
import { afterEach, beforeEach, expect, test, vi } from "vitest";
import { TooltipProvider } from "../../src/components/ui/tooltip.tsx";
import { PlayArea } from "../../src/components/play_area.tsx";
import { buildStage } from "../../src/playback/scene_state.ts";
import { LUMBERJACK_SCENE } from "../../src/worlds/lumberjack/scene.ts";
import { setMedia } from "../support/media.ts";
import { planGoal } from "../support/runs.ts";

beforeEach(() => {
  vi.useFakeTimers({
    toFake: ["requestAnimationFrame", "cancelAnimationFrame", "performance", "setTimeout"],
  });
});
afterEach(() => {
  vi.useRealTimers();
});

function show(goal: string, world?: string): void {
  const { states, steps } = planGoal(goal, world);
  render(
    <TooltipProvider>
      <PlayArea
        stage={buildStage(LUMBERJACK_SCENE, states, steps)}
        stale={false}
        initialSpeed={1}
        onSpeedChange={(): void => {}}
        onStepSelect={(): void => {}}
        onShowInSearch={(): void => {}}
        outcome={null}
      />
    </TooltipProvider>,
  );
}

function pass(ms: number): void {
  act(() => {
    vi.advanceTimersByTime(ms);
  });
}

/** Focuses a control and presses it as the keyboard does: a key event, then the click it makes. */
function press(name: string, role: "button" | "radio" = "button"): void {
  const control = screen.getByRole(role, { name });
  act(() => control.focus());
  expect(control).toHaveFocus();
  fireEvent.keyDown(control, { key: "Enter" });
  fireEvent.click(control);
}

const status = (): string =>
  screen.getByRole("group", { name: "Playback" }).querySelector("p")?.textContent ?? "";
const lumberjack = (): Element => document.querySelector('[data-draw="lumberjack"]') as Element;
const drawn = (): string[] =>
  [...document.querySelectorAll("[data-object]")]
    .map((each) => each.getAttribute("data-object") ?? "")
    .sort();
const repaired = (): string | null | undefined =>
  document.querySelector('[data-draw="cabin"]')?.getAttribute("data-repaired");
const factsIn = (name: string): string[] =>
  within(screen.getByRole("list", { name }))
    .getAllByRole("listitem")
    .map((item) => item.textContent ?? "");

test("playback/play, pause, step, jump, and speed work", () => {
  show("firewood(oak1)");
  expect(status()).toBe("Before step 1 of 3: TakeAxe");
  press("Play");
  pass(600);
  expect(status()).toBe("Doing step 1 of 3: TakeAxe");
  expect(lumberjack()).toHaveAttribute("data-pose", "walk");
  press("Pause");
  const paused = lumberjack().getAttribute("data-x");
  pass(2000);
  expect(lumberjack()).toHaveAttribute("data-x", paused);

  press("Step forward");
  expect(status()).toBe("Before step 2 of 3: Chop(oak1)");
  press("Step back");
  expect(status()).toBe("Before step 1 of 3: TakeAxe");
  press("Go to the end");
  expect(status()).toBe("Finished");
  press("Back to the start");
  expect(status()).toBe("Before step 1 of 3: TakeAxe");

  press("4 times speed", "radio");
  press("Play");
  pass(2600);
  expect(status()).toBe("Finished");
  expect(screen.getByRole("button", { name: "Play" })).toBeVisible();
});

test("playback/the position slider moves by keyboard", () => {
  show("firewood(oak1)");
  const slider = screen.getByRole("slider", { name: "Position in the plan" });
  fireEvent.keyDown(slider, { key: "End" });
  expect(status()).toBe("Finished");
  expect(slider).toHaveAttribute("aria-valuetext", "Finished");
  fireEvent.keyDown(slider, { key: "ArrowLeft" });
  expect(status()).toBe("Doing step 3 of 3: Split(oak1)");
  fireEvent.keyDown(slider, { key: "Home" });
  expect(status()).toBe("Before step 1 of 3: TakeAxe");
});

test("playback/jumping back from the end shows the state before that step", () => {
  show("firewood(oak1)");
  press("Go to the end");
  expect(drawn()).toEqual(["bread(loaf1)", "firewood(oak1)", "tree(oak2)", "tree(pine1)"]);
  fireEvent.click(screen.getByRole("button", { name: /Chop\(oak1\)/ }));
  expect(status()).toBe("Before step 2 of 3: Chop(oak1)");
  expect(drawn()).toEqual(["bread(loaf1)", "tree(oak1)", "tree(oak2)", "tree(pine1)"]);
  expect(factsIn("Facts before")).toContain("hasAxe");
});

test("playback/a step's details name what it needed, added, and dropped", () => {
  show("firewood(oak1)");
  fireEvent.click(screen.getByRole("button", { name: /Chop\(oak1\)/ }));
  expect(screen.getByRole("region", { name: "Details of Chop(oak1)" })).toHaveTextContent(
    "Operator Chop with oak1, cost 4",
  );
  expect(factsIn("Needed")).toEqual(["tree(oak1)", "hasAxe"]);
  expect(factsIn("Added")).toEqual(["log(oak1), added"]);
  expect(factsIn("Dropped")).toEqual(["tree(oak1), dropped"]);
  expect(factsIn("Facts before")).toEqual([
    "bread(loaf1)",
    "hasAxe",
    "tree(oak1), dropped",
    "tree(oak2)",
    "tree(pine1)",
  ]);
  expect(factsIn("Facts after")).toEqual([
    "bread(loaf1)",
    "hasAxe",
    "log(oak1), added",
    "tree(oak2)",
    "tree(pine1)",
  ]);
});

test("scene/repairing the cabin draws each state's objects", () => {
  show("cabinRepaired");
  const others = ["bread(loaf1)", "tree(oak2)", "tree(pine1)"];
  const expected: readonly (readonly string[])[] = [
    ["axeInShed", "tree(oak1)", ...others],
    ["tree(oak1)", ...others],
    ["log(oak1)", ...others],
    ["planks(oak1)", ...others],
    others,
  ];
  expected.forEach((objects, step) => {
    expect(drawn(), `before step ${step + 1}`).toEqual([...objects].sort());
    expect(repaired()).toBe(String(step === 4));
    if (step < 4) press("Step forward");
  });
});

test("scene/making toast draws each state's objects", () => {
  show("fed");
  const others = ["tree(oak2)", "tree(pine1)"];
  const expected: readonly (readonly string[])[] = [
    ["axeInShed", "bread(loaf1)", "tree(oak1)", ...others],
    ["bread(loaf1)", "tree(oak1)", ...others],
    ["bread(loaf1)", "log(oak1)", ...others],
    ["bread(loaf1)", "firewood(oak1)", ...others],
    ["bread(loaf1)", "fireLit", ...others],
    ["fireLit", ...others],
  ];
  expected.forEach((objects, step) => {
    expect(drawn(), `before step ${step + 1}`).toEqual([...objects].sort());
    expect(document.querySelector('[data-draw="fed"]') !== null).toBe(step === 5);
    if (step < 5) press("Step forward");
  });
});

test("scene/an operator with no picture is named in the scene", () => {
  show("happy", "bored.\noperator Whistle needs bored adds happy.");
  expect(screen.getByRole("list", { name: "Facts with no picture" })).toHaveTextContent("bored");
  press("Play");
  pass(500);
  expect(lumberjack()).toHaveAttribute("data-pose", "generic");
  expect(document.querySelector('[data-draw="sign"]')).toHaveTextContent("Whistle");
  pass(2000);
  expect(status()).toBe("Finished");
});

test("scene/with reduced motion each state appears in order and nothing travels", () => {
  setMedia({ "(prefers-reduced-motion: reduce)": true });
  show("cabinRepaired");
  const pictures: string[] = [];
  press("Play");
  for (let waited = 0; waited < 20_000 && status() !== "Finished"; waited += 100) {
    expect(lumberjack()).toHaveAttribute("data-pose", "idle");
    const picture = drawn().join();
    if (pictures[pictures.length - 1] !== picture) pictures.push(picture);
    pass(100);
  }
  pictures.push(drawn().join());
  expect(status()).toBe("Finished");
  expect(pictures).toHaveLength(5);
  expect(repaired()).toBe("true");
});
