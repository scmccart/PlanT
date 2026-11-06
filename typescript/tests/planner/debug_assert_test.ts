import assert from "node:assert/strict";
import { test } from "node:test";
import { DEBUG_ASSERTIONS_ENV, debugAssert } from "../../src/planner/debug_assert.ts";

test("debugAssert/throws on a false condition when forced on", () => {
  assert.throws(() => debugAssert(false, () => "boom", true), /boom/);
});

test("debugAssert/is silent on a true condition when forced on", () => {
  assert.doesNotThrow(() => debugAssert(true, () => "never", true));
});

test("debugAssert/is a no-op on a false condition when forced off", () => {
  let evaluated = false;
  assert.doesNotThrow(() =>
    debugAssert(
      false,
      () => {
        evaluated = true;
        return "never";
      },
      false,
    ),
  );
  assert.equal(evaluated, false);
});

test("debugAssert/the test script enables assertions through the environment", () => {
  assert.equal(process.env[DEBUG_ASSERTIONS_ENV], "1");
  assert.throws(() => debugAssert(false, () => "env default"), /env default/);
});
