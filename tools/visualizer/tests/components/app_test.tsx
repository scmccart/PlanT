import { act, render, screen, waitFor, within } from "@testing-library/react";
import userEvent, { type UserEvent } from "@testing-library/user-event";
import { expect, test } from "vitest";
import { App } from "../../src/app.tsx";
import type { PlannerClient } from "../../src/planner/client.ts";
import { WORLDS } from "../../src/worlds/lumberjack/presets.ts";
import { fakeClient, instantClient } from "../support/fake_worker.ts";
import { setMedia } from "../support/media.ts";

function show(createClient: () => PlannerClient = instantClient): UserEvent {
  render(<App createClient={createClient} />);
  return userEvent.setup();
}

async function typeGoal(user: UserEvent, goal: string): Promise<void> {
  await user.clear(goalField());
  await user.click(goalField());
  await user.paste(goal);
}

async function addToWorld(user: UserEvent, text: string): Promise<void> {
  await user.click(worldField());
  await user.keyboard("{Control>}{End}{/Control}");
  worldField().setSelectionRange(worldField().value.length, worldField().value.length);
  await user.paste(text);
}

async function choose(user: UserEvent, name: string): Promise<void> {
  await user.click(screen.getByRole("combobox", { name: "Try a goal" }));
  await user.click(await screen.findByRole("option", { name }));
}

const goalField = (): HTMLInputElement => screen.getByRole("textbox", { name: "Goal" });
const worldField = (): HTMLTextAreaElement => screen.getByRole("textbox", { name: "World text" });
const revisitsField = (): HTMLElement =>
  screen.getByRole("textbox", { name: "Alternative conditions" });
const planButton = (): HTMLElement => screen.getByRole("button", { name: "Plan" });
const outcome = (): HTMLElement => screen.getByRole("region", { name: "Outcome" });
const planSteps = (): string[] =>
  within(screen.getByRole("list", { name: "Plan steps" }))
    .getAllByRole("button")
    .map((step) => step.textContent ?? "");

test("app/planning shows the steps, their costs, and the total", async () => {
  const user = show();
  await typeGoal(user, "firewood(?t)");
  await user.click(planButton());
  expect(await within(outcome()).findByText("3 steps, total cost 7")).toBeVisible();
  expect(planSteps()).toEqual(["1TakeAxecost 1", "2Chop(oak1)cost 4", "3Split(oak1)cost 2"]);
});

test("app/pressing Enter in the goal field plans", async () => {
  const user = show();
  await typeGoal(user, "fed");
  await user.keyboard("{Enter}");
  expect(await screen.findByText("5 steps, total cost 9")).toBeVisible();
});

test("app/a satisfied goal needs no steps", async () => {
  const user = show();
  await typeGoal(user, "tree(oak1)");
  await user.click(planButton());
  expect(await screen.findByText("No steps are needed")).toBeVisible();
  expect(screen.queryByRole("list", { name: "Plan steps" })).toBeNull();
});

test("app/a world that does not load shows each error and blocks planning", async () => {
  const user = show();
  await typeGoal(user, "fed");
  expect(planButton()).toBeEnabled();
  await user.clear(worldField());
  await user.paste("operator A needs b adds c(?x).\noperator B needs b adds d(?y).");
  const alert = screen.getByRole("alert");
  expect(within(alert).getAllByRole("listitem")).toHaveLength(2);
  expect(alert).toHaveTextContent("unboundEffectVariable");
  const second = within(alert).getByRole("button", { name: /^Line 2, column \d+$/ });
  expect(planButton()).toBeDisabled();
  expect(screen.getByText("Fix the world before planning.")).toBeVisible();
  // Choosing an error takes the cursor to it.
  await user.click(second);
  expect(worldField()).toHaveFocus();
  expect(worldField().selectionStart).toBeGreaterThan(worldField().value.indexOf("\n"));

  await user.click(screen.getByRole("button", { name: "Undo edits" }));
  expect(worldField()).toHaveValue(WORLDS.lumberjack.text);
  expect(planButton()).toBeEnabled();
});

test("app/an added fact joins the initial state and the scene", async () => {
  const user = show();
  await addToWorld(user, "\ntree(birch1).");
  const facts = screen.getByRole("list", { name: "Initial facts" });
  expect(within(facts).getByText("tree(birch1)")).toBeVisible();
  expect(document.querySelector('[data-object="tree(birch1)"]')).not.toBeNull();
});

test("app/a malformed goal is reported in the goal field and nothing is planned", async () => {
  const { client, workers } = fakeClient();
  const user = show(() => client);
  await typeGoal(user, "firewood(");
  await user.click(planButton());
  expect(screen.getByRole("button", { name: "Line 1, column 10" })).toBeVisible();
  expect(goalField()).toBeInvalid();
  await typeGoal(user, "fed. tree(birch1)");
  await user.click(planButton());
  expect(screen.getByRole("alert")).toHaveTextContent("enter exactly one goal");
  expect(worldField()).toHaveValue(WORLDS.lumberjack.text);
  expect(workers).toHaveLength(0);
});

test("app/an exhausted search is not called impossible and explains the limits", async () => {
  const user = show();
  await typeGoal(user, "fish(jack)");
  await user.click(planButton());
  expect(await screen.findByText("This search found no plan")).toBeVisible();
  expect(outcome()).toHaveTextContent("searchExhausted");
  expect(outcome().textContent).not.toMatch(/impossible|unreachable|cannot be reached/i);
  expect(outcome()).not.toHaveTextContent(/Another strategy/);
  await user.click(screen.getByRole("button", { name: /Why the planner can miss one/ }));
  expect(screen.getByText(/works backward from the goal/)).toBeVisible();
});

test("app/a goal a limit rules out names the limit, and does not say a plan may exist", async () => {
  const user = show();
  await choose(user, "Jack in two places, in a world with limits");
  await user.click(planButton());
  expect(await screen.findByText("A limit rules this goal out")).toBeVisible();
  expect(outcome()).toHaveTextContent("limit 1 per ?who at(?who, ?place)");
  expect(outcome()).not.toHaveTextContent(/A plan may still exist/);
  const search = screen.getByRole("region", { name: "Search" });
  expect(search).toHaveTextContent("No search was needed");
  expect(search).not.toHaveTextContent("already true");
});

test("app/a world with numbers is refused, and the default strategy is named", async () => {
  const user = show();
  await addToWorld(user, "\nhunger(3).\noperator Snack needs hunger(?n), ?n > 0 adds full.");
  await typeGoal(user, "full");
  await user.click(planButton());
  expect(await screen.findByText("This tool cannot plan with numbers")).toBeVisible();
  expect(outcome()).toHaveTextContent("The operator Snack compares or computes numbers.");
  expect(outcome()).toHaveTextContent(/default strategy, forward, plans with comparisons and sums/);
  expect(outcome()).not.toHaveTextContent(/found no plan/);
  const search = screen.getByRole("region", { name: "Search" });
  expect(search).toHaveTextContent("No search was needed");
});

test("app/a false limit is blamed on the world, with the facts that break it", async () => {
  const user = show();
  await addToWorld(user, "\nlimit 1 tree(?t).");
  await typeGoal(user, "fed");
  await user.click(planButton());
  expect(await screen.findByText("A limit in the world is false")).toBeVisible();
  expect(outcome()).toHaveTextContent("its own facts break it");
  const facts = screen.getByRole("list", { name: "Facts that break the limit" });
  expect(within(facts).getAllByRole("listitem")).toHaveLength(2);
});

test("app/a search stopped by the created-node limit names the limit and shows nodes created", async () => {
  const user = show();
  await addToWorld(user, "\noperator Fill adds done, p(a), p(b).");
  // 3^12 = 531,441 children from one expansion: the library default stops it at 200,000 nodes.
  const goal = ["done", ...Array.from({ length: 12 }, (_, i) => `p(?v${i + 1})`)].join(", ");
  await typeGoal(user, goal);
  await user.click(planButton());
  expect(
    await screen.findByText("This search found no plan", {}, { timeout: 30_000 }),
  ).toBeVisible();
  expect(outcome()).toHaveTextContent("nodeLimitReached");
  expect(outcome()).toHaveTextContent(/limit on the nodes a search may create/);
  expect(outcome()).toHaveTextContent(/expanded 1 node and created 200,000 in/);
  expect(outcome()).toHaveTextContent(/Another strategy.* may find a plan for this goal/);
  expect(outcome().textContent).not.toMatch(/impossible|unreachable|cannot be reached/i);
}, 60_000);

test("app/a plan shows how many nodes the search created", async () => {
  const user = show();
  await typeGoal(user, "firewood(?t)");
  await user.click(planButton());
  expect(await within(outcome()).findByText("3 steps, total cost 7")).toBeVisible();
  expect(outcome()).toHaveTextContent(/The search expanded \d+ nodes and created \d+ in /);
});

test("app/changing the world, goal, or options marks the plan out of date", async () => {
  const user = show();
  await typeGoal(user, "fed");
  await user.click(planButton());
  await screen.findByText("5 steps, total cost 9");
  const stale = (): boolean => within(outcome()).queryByText("Out of date") !== null;
  expect(stale()).toBe(false);

  await addToWorld(user, "\ntree(birch1).");
  expect(stale()).toBe(true);
  await user.click(screen.getByRole("button", { name: "Undo edits" }));
  expect(stale()).toBe(false);

  await typeGoal(user, "fireLit");
  expect(stale()).toBe(true);
  await typeGoal(user, "fed");
  expect(stale()).toBe(false);

  await user.click(screen.getByRole("switch", { name: /every tied condition/ }));
  expect(stale()).toBe(true);
  await user.click(planButton());
  await waitFor(() => expect(stale()).toBe(false));
});

test("app/edits made while planning leave the arriving plan out of date", async () => {
  const { client, workers } = fakeClient();
  const user = show(() => client);
  await typeGoal(user, "fed");
  await user.click(planButton());
  await typeGoal(user, "fireLit");
  await act(async () => workers[0].answer());
  expect(within(outcome()).getByText("Out of date")).toBeVisible();
});

test("app/a run can be cancelled and planned again", async () => {
  const { client, workers } = fakeClient();
  const user = show(() => client);
  await typeGoal(user, "fed");
  await user.click(planButton());
  expect(screen.getByText(/You can keep editing, or cancel/)).toBeVisible();
  await user.click(screen.getByRole("button", { name: "Cancel" }));
  expect(await screen.findByText(/^Cancelled/)).toBeVisible();
  expect(workers[0].terminated).toBe(true);
  await user.click(planButton());
  await act(async () => workers[1].answer());
  expect(screen.getByText("5 steps, total cost 9")).toBeVisible();
});

test("app/the limits must be whole numbers, and the iteration limit is required", async () => {
  const user = show();
  await typeGoal(user, "fed");
  const limit = screen.getByRole("textbox", { name: "Iteration limit" });
  await user.clear(limit);
  expect(limit).toBeInvalid();
  expect(planButton()).toBeDisabled();
  await user.type(limit, "2");
  await user.click(planButton());
  expect(await screen.findByText(/reached the iteration limit/)).toBeVisible();
});

test("app/choosing a preset fills in the goal, plans it, and says what to look for", async () => {
  const user = show();
  await choose(user, "Toast and a repaired cabin");
  expect(goalField()).toHaveValue("fed, cabinRepaired");
  expect(await screen.findByText("7 steps, total cost 22")).toBeVisible();
  expect(screen.getByText("What to look for")).toBeVisible();
  expect(screen.getByText("A valid plan costing 19:")).toBeVisible();
  expect(
    within(screen.getByRole("list", { name: "A valid plan" })).getAllByRole("listitem"),
  ).toHaveLength(8);
  // The note's claims are about this world alone.
  await addToWorld(user, "\ntree(birch1).");
  expect(screen.queryByText("What to look for")).toBeNull();
});

test("app/the exhausting preset shows a valid plan beside the failure", async () => {
  const user = show();
  await choose(user, "Toast, a repaired cabin, and firewood: first pass only");
  expect(await screen.findByText("This search found no plan")).toBeVisible();
  expect(screen.getByText("A valid plan costing 25:")).toBeVisible();
  expect(revisitsField()).toHaveValue("0");
});

test("app/a preset sets how many alternatives a plan may need, and the next one resets it", async () => {
  const user = show();
  await choose(user, "Toast, a repaired cabin, and firewood: first pass only");
  await choose(user, "Toast, a repaired cabin, and firewood");
  expect(revisitsField()).toHaveValue("");
  expect(await screen.findByText("9 steps, total cost 28")).toBeVisible();
  expect(screen.getByText(/The first pass runs out of nodes without a plan/)).toBeVisible();
  // With the field at 0 the inputs are the other preset's, and so is the note.
  await user.type(revisitsField(), "0");
  expect(screen.getByText(/The search ends without a plan/)).toBeVisible();
  await user.type(revisitsField(), "x");
  expect(revisitsField()).toBeInvalid();
  expect(planButton()).toBeDisabled();
});

test("app/the walking preset switches world, and edits to the first world survive", async () => {
  const { client } = fakeClient();
  const user = show(() => client);
  await addToWorld(user, "\ntree(birch1).");
  await choose(user, "Firewood, with walking in the world");
  expect(worldField()).toHaveValue(WORLDS.walking.text);
  expect(screen.getByText(/the scene moves Jack/)).toBeVisible();
  await user.click(screen.getByRole("combobox", { name: "Choose a world" }));
  await user.click(await screen.findByRole("option", { name: "Lumberjack" }));
  expect(worldField().value).toContain("tree(birch1).");
});

test("app/goals named in the world text are offered beside the presets", async () => {
  const user = show();
  await addToWorld(user, "\n?- fireLit, cabinRepaired.");
  await choose(user, "fireLit, cabinRepaired");
  expect(goalField()).toHaveValue("fireLit, cabinRepaired");
});

test("app/both themes render, starting from the system's", async () => {
  setMedia({ "(prefers-color-scheme: dark)": true });
  const user = show();
  expect(document.documentElement).toHaveClass("dark");
  await user.click(screen.getByRole("button", { name: "Use light theme" }));
  expect(document.documentElement).not.toHaveClass("dark");
  expect(screen.getByRole("button", { name: "Use dark theme" })).toBeVisible();
});

test("app/every control has an accessible name", async () => {
  const user = show();
  await typeGoal(user, "fed");
  await user.click(planButton());
  await screen.findByRole("group", { name: "Playback" });
  const roles = ["button", "textbox", "combobox", "switch", "slider", "radio"] as const;
  const controls = roles.flatMap((role) => screen.getAllByRole(role));
  expect(controls.length).toBeGreaterThan(15);
  for (const control of controls) expect(control).toHaveAccessibleName();
});
