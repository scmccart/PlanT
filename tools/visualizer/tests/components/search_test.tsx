import { render, screen, waitFor, within } from "@testing-library/react";
import userEvent, { type UserEvent } from "@testing-library/user-event";
import { expect, test } from "vitest";
import { App } from "../../src/app.tsx";
import { instantClient } from "../support/fake_worker.ts";

async function plan(goal: string, limit?: string): Promise<UserEvent> {
  const user = userEvent.setup();
  render(<App createClient={instantClient} />);
  if (limit !== undefined) {
    const field = screen.getByRole("textbox", { name: "Iteration limit" });
    await user.clear(field);
    await user.type(field, limit);
  }
  await replan(user, goal);
  await screen.findByRole("region", { name: "Search" });
  return user;
}

async function replan(user: UserEvent, goal: string): Promise<void> {
  const field = screen.getByRole("textbox", { name: "Goal" });
  await user.clear(field);
  await user.click(field);
  await user.paste(goal);
  await user.keyboard("{Enter}");
}

const tree = (): HTMLElement => screen.getByRole("tree", { name: "Search tree" });
const nodes = (): HTMLElement[] => within(tree()).getAllByRole("treeitem");
const node = (id: number): HTMLElement =>
  nodes().find((each) => each.dataset.node === String(id)) as HTMLElement;
const selected = (): string | undefined =>
  within(tree()).getByRole("treeitem", { selected: true }).dataset.node;
const details = (): HTMLElement => screen.getByRole("region", { name: "Selected node" });
const scale = (): number =>
  Number(
    /scale\((.*)\)/.exec(
      document.querySelector("[data-drawing=search]")?.getAttribute("transform") ?? "",
    )?.[1],
  );

test("search/the view names its strategy and says that a default call searches forward", async () => {
  await plan("firewood(?t)");
  const search = screen.getByRole("region", { name: "Search" });
  expect(search).toHaveTextContent("This is the backward strategy.");
  expect(search).toHaveTextContent(/default call searches forward/);
});

test("search/the tree starts at the goal and marks the path to the plan", async () => {
  await plan("firewood(?t)");
  expect(nodes()).toHaveLength(9);
  expect(selected()).toBe("0");
  const onPath = nodes().filter((each) => each.dataset.onPath === "true");
  expect(onPath.map((each) => each.dataset.node)).toEqual(["0", "1", "2", "3", "5", "6"]);
  expect(node(1)).toHaveAccessibleName(
    "Split(?t2); still to supply: log(?t2), hasAxe; cost 2, estimate 2; expanded number 2; on the way to the plan",
  );
  expect(node(1)).toHaveTextContent("Split(?t2)2log(?t2), hasAxecost 2, estimate 2");
  expect(node(7)).toHaveAccessibleName(/never expanded/);
});

test("search/selecting a node explains it and names the condition worked on", async () => {
  const user = await plan("firewood(?t)");
  await user.click(node(1));
  expect(selected()).toBe("1");
  expect(within(details()).getByRole("heading", { name: "Split(?t2)" })).toBeVisible();
  const worked = within(details()).getByRole("list", { name: "Conditions worked on" });
  expect(worked).toHaveTextContent(/^log\(\?t2\)$/);
  expect(details()).toHaveTextContent("This is step 3 of the plan.");
  expect(details()).toHaveTextContent("It led to 1 node.");
});

test("search/the keyboard moves through the tree", async () => {
  const user = await plan("firewood(?t)");
  tree().focus();
  const visited: (string | undefined)[] = [];
  for (const key of ["ArrowDown", "ArrowDown", "ArrowDown", "ArrowRight", "ArrowUp", "Home"]) {
    await user.keyboard(`{${key}}`);
    visited.push(selected());
    expect(tree()).toHaveAttribute("aria-activedescendant", node(Number(selected())).id);
  }
  expect(visited).toEqual(["1", "2", "3", "4", "2", "0"]);
});

test("search/the buttons follow the order of expansion", async () => {
  const user = await plan("firewood(?t)");
  const next = screen.getByRole("button", { name: "Next expanded" });
  const previous = screen.getByRole("button", { name: "Previous expanded" });
  expect(previous).toBeDisabled();
  const visited: (string | undefined)[] = [];
  while (!(next as HTMLButtonElement).disabled) {
    await user.click(next);
    visited.push(selected());
  }
  expect(visited).toEqual(["1", "2", "3", "5", "6"]);
  await user.click(previous);
  expect(selected()).toBe("5");
});

test("search/a button goes round the dead ends", async () => {
  const user = await plan("fed, cabinRepaired, firewood(?t)");
  const dead = nodes().filter((each) => each.dataset.deadEnd === "true");
  expect(dead.length).toBeGreaterThan(1);
  const visited = new Set<string | undefined>();
  for (const _ of dead) {
    await user.click(screen.getByRole("button", { name: "Next dead end" }));
    visited.add(selected());
    expect(details()).toHaveTextContent("Dead end.");
  }
  expect(visited.size).toBe(dead.length);
});

test("search/each pass is its own tree, and the plan is in the pass that found it", async () => {
  const user = await plan("fed, cabinRepaired, firewood(?t)");
  const pass = (name: RegExp): HTMLElement => screen.getByRole("radio", { name });
  expect(pass(/^1: No alternatives$/)).toBeChecked();
  expect(nodes()).toHaveLength(14);
  expect(nodes().some((each) => each.dataset.onPath === "true")).toBe(false);
  await user.click(screen.getByRole("button", { name: "Zoom in" }));

  await user.click(pass(/^2: 1 alternative, found the plan$/));
  expect(selected()).toBe("14");
  expect(node(14)).toHaveAccessibleName(/^Goal; /);
  // The zoom asked of the first pass is not repeated for the second.
  expect(scale()).toBe(1);
  const path = nodes().filter((each) => each.dataset.onPath === "true");
  expect(path.length).toBeGreaterThan(9);
  const alternative = path.filter((each) => each.dataset.alternative === "true");
  expect(alternative).toHaveLength(1);
  expect(alternative[0]).toHaveAccessibleName(/; an alternative; /);

  // The order of expansion runs on from one pass to the next.
  await user.click(screen.getByRole("button", { name: "Previous expanded" }));
  expect(pass(/^1: /)).toBeChecked();
  await user.click(screen.getByRole("button", { name: "Next expanded" }));
  expect(pass(/^2: /)).toBeChecked();
  expect(within(details()).getByRole("list", { name: "Alternative conditions" })).toBeVisible();
});

test("search/zooming by button and by key, and moving by dragging", async () => {
  const user = await plan("firewood(?t)");
  const start = scale();
  await user.click(screen.getByRole("button", { name: "Zoom in" }));
  expect(scale()).toBeCloseTo(start * 1.3);
  await user.click(screen.getByRole("button", { name: "Zoom out" }));
  expect(scale()).toBeCloseTo(start);
  tree().focus();
  await user.keyboard("-");
  expect(scale()).toBeCloseTo(start / 1.3);
  await user.keyboard("0");
  const drawing = document.querySelector("[data-drawing=search]") as Element;
  const before = drawing.getAttribute("transform");
  await user.pointer([
    { keys: "[MouseLeft>]", target: node(1), coords: { clientX: 100, clientY: 100 } },
    { target: node(1), coords: { clientX: 160, clientY: 130 } },
    { keys: "[/MouseLeft]", target: node(1), coords: { clientX: 160, clientY: 130 } },
  ]);
  expect(drawing.getAttribute("transform")).not.toBe(before);
  // Dragging is not choosing.
  expect(selected()).toBe("0");
});

test("search/a dead end says that nothing supplies the condition", async () => {
  await plan("fish(jack)");
  expect(node(0).dataset.deadEnd).toBe("true");
  expect(node(0)).toHaveTextContent("dead end");
  expect(details()).toHaveTextContent("No fact or operator supplies fish(jack).");
});

test("search/a dead end names the operator and the fact it would remove", async () => {
  await plan("log(oak1), firewood(oak1)");
  const rejected = within(details()).getByRole("list", { name: "Rejected for firewood(oak1)" });
  expect(rejected).toHaveTextContent("Split would remove log(oak1), which is still needed.");
});

test("search/a satisfied goal needed no search", async () => {
  await plan("tree(oak1)");
  expect(screen.getByText(/No search was needed/)).toBeVisible();
  expect(screen.queryByRole("tree")).toBeNull();
});

test("search/choosing a plan step selects the node that introduced it", async () => {
  const user = await plan("firewood(?t)");
  await user.click(screen.getByRole("button", { name: /Chop\(oak1\)/ }));
  expect(selected()).toBe("2");
  await user.click(screen.getByRole("button", { name: /TakeAxe/ }));
  expect(selected()).toBe("3");
  await user.click(node(0));
  await user.click(screen.getByRole("button", { name: /where the search found this step/ }));
  expect(selected()).toBe("3");
});

test("search/a new run starts at its goal, and edits mark the search out of date", async () => {
  const user = await plan("firewood(?t)");
  await user.click(node(3));
  await replan(user, "fed");
  await waitFor(() => expect(nodes()).toHaveLength(14));
  expect(selected()).toBe("0");
  const panel = screen.getByRole("region", { name: "Search" });
  expect(within(panel).queryByText("Out of date")).toBeNull();
  await user.type(screen.getByRole("textbox", { name: "Goal" }), ", fireLit");
  expect(within(panel).getByText("Out of date")).toBeVisible();
});

test("search/a search too large to show says how much is left out", async () => {
  const user = userEvent.setup();
  render(<App createClient={instantClient} />);
  const field = screen.getByRole("textbox", { name: "Iteration limit" });
  await user.clear(field);
  await user.type(field, "1500");
  await user.click(screen.getByRole("combobox", { name: "Try a goal" }));
  await user.click(
    await screen.findByRole("option", { name: "Firewood, with walking in the world" }),
  );
  const notice = await screen.findByText(/^Showing 2,000 of [\d,]+ nodes$/, {}, { timeout: 9000 });
  expect(notice).toBeVisible();
  // Only the part in view is drawn.
  expect(nodes().length).toBeLessThan(200);
  expect(selected()).toBe("0");
}, 20_000);
