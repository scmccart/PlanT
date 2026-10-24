import { test } from "node:test";
import assert from "node:assert/strict";
import { assertNever, err, ok, type Result } from "../../src/unification/result.ts";

test("ok carries the value on the success branch", () => {
  const r: Result<number, string> = ok(3);
  assert.equal(r.ok, true);
  if (r.ok) assert.equal(r.value, 3);
});

test("err carries the error on the failure branch", () => {
  const r: Result<number, string> = err("bad");
  assert.equal(r.ok, false);
  if (!r.ok) assert.equal(r.error, "bad");
});

test("results are frozen", () => {
  assert.ok(Object.isFrozen(ok(1)));
  assert.ok(Object.isFrozen(err("x")));
});

test("assertNever throws a Planner bug error naming the value", () => {
  assert.throws(() => assertNever("boom" as never), /Planner bug: .*boom/);
});
