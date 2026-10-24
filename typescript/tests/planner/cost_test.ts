import { test } from "node:test";
import assert from "node:assert/strict";
import { Cost, CostError } from "../../src/planner/cost.ts";

function cost(value: number): Cost {
  const result = Cost.create(value);
  assert.ok(result.ok);
  return result.value;
}

test("Cost.create rejects negative values with a descriptive CostError", () => {
  const result = Cost.create(-1);
  assert.ok(!result.ok);
  assert.ok(result.error instanceof CostError);
  assert.equal(result.error.kind, "invalid");
  assert.equal(result.error.value, -1);
  assert.match(result.error.message, /finite/);
  assert.match(result.error.message, /non-negative/);
  assert.match(result.error.message, /-1/);
});

test("Cost.create rejects small negatives, infinities and NaN", () => {
  for (const value of [-0.0001, -Infinity, Infinity, NaN]) {
    assert.ok(!Cost.create(value).ok, `expected ${value} to be rejected`);
  }
});

test("Cost.create accepts zero and positive values and round-trips them", () => {
  for (const value of [0, 1, 4.5, 1000]) {
    assert.equal(cost(value).value, value);
  }
});

test("Cost.ZERO is zero-valued and equals Cost.create(0)", () => {
  assert.equal(Cost.ZERO.value, 0);
  assert.ok(Cost.ZERO.equals(cost(0)));
});

test("Cost.create normalizes -0 to 0", () => {
  const negativeZero = cost(-0);
  assert.ok(Object.is(negativeZero.value, 0));
  assert.ok(negativeZero.equals(Cost.ZERO));
  assert.equal(negativeZero.compare(Cost.ZERO), 0);
  assert.equal(negativeZero.toString(), "0");
});

test("Cost.compare follows numeric order", () => {
  assert.ok(cost(1).compare(cost(4.5)) < 0);
  assert.ok(cost(4.5).compare(cost(1)) > 0);
  assert.equal(cost(4.5).compare(cost(4.5)), 0);
});

test("Cost.compare sorts a list totally", () => {
  const sorted = [cost(4.5), cost(0), cost(1000), cost(1)].sort((a, b) => a.compare(b));
  assert.deepEqual(
    sorted.map((c) => c.value),
    [0, 1, 4.5, 1000],
  );
});

test("Cost.equals is by value", () => {
  assert.ok(cost(4.5).equals(cost(4.5)));
  assert.ok(!cost(4.5).equals(cost(4)));
});

test("Cost.add sums two costs and zero is the identity", () => {
  assert.ok(cost(4).add(cost(3)).equals(cost(7)));
  assert.ok(cost(4).add(Cost.ZERO).equals(cost(4)));
});

test("Cost.add overflow to infinity is a Planner bug throw", () => {
  const huge = cost(Number.MAX_VALUE);
  assert.throws(() => huge.add(huge), /Planner bug:.*overflow/);
});

test("Cost renders in the design's .NET form", () => {
  assert.equal(cost(4.5).toString(), "4.5");
  assert.equal(cost(7).toString(), "7");
  assert.equal(cost(1e17).toString(), "1E+17");
});

test("CostError message renders the rejected value in .NET form", () => {
  for (const [value, expected] of [
    [-1, "-1"],
    [NaN, "NaN"],
    [Infinity, "Infinity"],
  ] as const) {
    const result = Cost.create(value);
    assert.ok(!result.ok);
    assert.equal(
      result.error.message,
      `cost value must be finite and non-negative; got '${expected}'`,
    );
    assert.equal(result.error.toString(), result.error.message);
  }
});

test("Cost and CostError are frozen", () => {
  assert.ok(Object.isFrozen(cost(1)));
  const result = Cost.create(-1);
  assert.ok(!result.ok);
  assert.ok(Object.isFrozen(result.error));
});
