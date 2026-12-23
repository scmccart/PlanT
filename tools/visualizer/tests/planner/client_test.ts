// @vitest-environment node
import { expect, test } from "vitest";
import { answer } from "../../src/planner/protocol.ts";
import type { RunInput } from "../../src/planner/views.ts";
import { WORLDS } from "../../src/worlds/lumberjack/presets.ts";
import { fakeClient } from "../support/fake_worker.ts";
import { OPTIONS } from "../support/runs.ts";

function input(goal: string): RunInput {
  return { world: WORLDS.lumberjack.text, goal, options: OPTIONS };
}

test("client/a finished run settles with the worker's result", async () => {
  const { client, workers } = fakeClient();
  const settled = client.plan(input("fed"));
  workers[0].answer();
  expect(await settled).toMatchObject({
    kind: "finished",
    result: { kind: "success", totalCost: 9 },
  });
  // The idle worker is kept for the next request.
  const next = client.plan(input("fireLit"));
  workers[0].answer(1);
  expect(await next).toMatchObject({ result: { totalCost: 8 } });
  expect(workers).toHaveLength(1);
});

test("client/cancelling terminates the worker, and planning again works", async () => {
  const { client, workers } = fakeClient();
  const first = client.plan(input("fed"));
  client.cancel();
  expect(await first).toEqual({ kind: "cancelled" });
  expect(workers[0].terminated).toBe(true);
  const second = client.plan(input("fireLit"));
  workers[1].answer();
  expect(await second).toMatchObject({ kind: "finished", result: { totalCost: 8 } });
});

test("client/a late reply does not settle the request after it", async () => {
  const { client, workers } = fakeClient();
  void client.plan(input("fed"));
  const second = client.plan(input("fireLit"));
  expect(workers[0].terminated).toBe(true);
  workers[0].answer();
  workers[1].answer();
  expect(await second).toMatchObject({ kind: "finished", result: { totalCost: 8 } });
});

test("client/a worker fault settles the request and the next one gets a new worker", async () => {
  const { client, workers } = fakeClient();
  const first = client.plan(input("fed"));
  workers[0].onerror?.({ message: "boom" } as ErrorEvent);
  expect(await first).toEqual({ kind: "crashed", message: "boom" });
  const second = client.plan(input("fed"));
  workers[1].reply({ id: 2, ok: false, message: "a bug" });
  expect(await second).toEqual({ kind: "crashed", message: "a bug" });
});

test("client/disposing cancels, and cancelling with nothing running is harmless", async () => {
  const { client, workers } = fakeClient();
  client.cancel();
  const running = client.plan(input("fed"));
  client.dispose();
  expect(await running).toEqual({ kind: "cancelled" });
  expect(workers[0].terminated).toBe(true);
});

test("protocol/a throw while planning becomes a reply", () => {
  const broken = { id: 7, input: null as unknown as RunInput };
  expect(answer(broken)).toMatchObject({ id: 7, ok: false });
});
