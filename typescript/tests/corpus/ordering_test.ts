import { test } from "node:test";
import assert from "node:assert/strict";
import { Constant, GroundFact } from "../../src/unification/mod.ts";
import {
  checkAllOrderings,
  fisherYatesPermutation,
  fnv1a64,
  orderingCases,
  replaceZeroSeed,
  shuffleSeed,
} from "./ordering.ts";

function fact(functor: string, ...args: string[]): GroundFact {
  const made = GroundFact.create(
    functor,
    args.map((a) => {
      const c = Constant.string(a);
      assert.ok(c.ok);
      return c.value;
    }),
  );
  assert.ok(made.ok);
  return made.value;
}

// The shared cross-language vectors, identical to the Rust and .NET tests.
test("ordering/shuffle derivation matches the shared vector for firewood-basic shuffle 0", () => {
  const seed = shuffleSeed("firewood-basic", 0);
  assert.equal(seed, 0x7e715cafe1275e26n);
  assert.deepEqual(fisherYatesPermutation(seed, 3), [2, 0, 1]);
  assert.deepEqual(
    fisherYatesPermutation(seed, 16),
    [4, 9, 8, 7, 15, 11, 14, 6, 13, 3, 1, 5, 0, 2, 12, 10],
  );
});

test("ordering/a raw zero seed is replaced and yields the shared permutation", () => {
  const seed = replaceZeroSeed(0n);
  assert.equal(seed, 0x9e3779b97f4a7c15n);
  assert.deepEqual(
    fisherYatesPermutation(seed, 16),
    [3, 8, 14, 6, 1, 15, 12, 4, 9, 11, 7, 5, 13, 0, 2, 10],
  );
  assert.equal(replaceZeroSeed(5n), 5n);
});

test("ordering/FNV-1a-64 known vectors", () => {
  assert.equal(fnv1a64(new Uint8Array()), 0xcbf29ce484222325n);
  assert.equal(fnv1a64(new TextEncoder().encode("a")), 0xaf63dc4c8601ec8cn);
  assert.equal(fnv1a64(new TextEncoder().encode("foobar")), 0x85944171f73967e8n);
});

test("ordering/the eleven cases: default, ascending, reversed, eight shuffles", () => {
  const facts = [fact("c"), fact("a"), fact("b"), fact("a", "x")];
  const cases = orderingCases(facts, "some-scenario");
  assert.deepEqual(
    cases.map((c) => c.label),
    [
      "default",
      "canonical order ascending",
      "canonical order reversed",
      ...Array.from({ length: 8 }, (_, i) => `shuffle ${i}`),
    ],
  );
  assert.equal(cases[0].ordering, undefined);

  const sorted = (i: number): string[] => [...facts].sort(cases[i].ordering).map(String);
  assert.deepEqual(sorted(1), ["a", "a(x)", "b", "c"]);
  assert.deepEqual(sorted(2), ["c", "b", "a(x)", "a"]);
  for (let i = 3; i < 11; i++) {
    const permutation = cases[i].permutation;
    assert.ok(permutation !== undefined);
    assert.deepEqual(permutation.map(String).sort(), facts.map(String).sort());
    // The comparer orders facts by their position in the printed permutation.
    assert.deepEqual(sorted(i), permutation.map(String));
  }
});

test("ordering/the shuffles depend on the scenario name", () => {
  const facts = Array.from({ length: 8 }, (_, i) => fact(`f${i}`));
  const a = orderingCases(facts, "name-a").map((c) => c.permutation?.map(String).join());
  const b = orderingCases(facts, "name-b").map((c) => c.permutation?.map(String).join());
  assert.notDeepEqual(a, b);
});

test("ordering/a count differing under a fixed ordering names that ordering and both counts", () => {
  const cases = orderingCases([fact("a"), fact("b"), fact("c")], "count-differs");
  const message = checkAllOrderings("my-scenario", 5, cases, (c) =>
    c.label === "canonical order reversed" ? 6 : 5,
  );
  assert.ok(message !== undefined);
  assert.ok(message.includes("canonical order reversed"));
  assert.ok(message.includes("5") && message.includes("6"));
  assert.ok(!message.includes("permutation:"));
});

test("ordering/a count differing under a shuffle names the index and prints the permutation", () => {
  const cases = orderingCases([fact("a"), fact("b"), fact("c")], "count-differs-shuffle");
  const message = checkAllOrderings("my-scenario", 5, cases, (c) =>
    c.label === "shuffle 3" ? 9 : 5,
  );
  assert.ok(message !== undefined);
  assert.ok(message.includes("shuffle 3"));
  assert.ok(message.includes("permutation: ["));
});

test("ordering/all orderings agreeing is a pass", () => {
  assert.equal(
    checkAllOrderings("s", 2, orderingCases([fact("a")], "s"), () => 2),
    undefined,
  );
});
