import { test } from "node:test";
import assert from "node:assert/strict";
import { SearchHeap } from "../../src/planner/heap.ts";

const entry = (f: number, sequence: number): { f: number; sequence: number } => ({ f, sequence });

test("pops by ascending f", () => {
  const heap = new SearchHeap<{ f: number; sequence: number }>();
  for (const [i, f] of [5, 1, 4, 2, 3].entries()) heap.push(entry(f, i));
  const popped: number[] = [];
  while (heap.size > 0) popped.push(heap.pop().f);
  assert.deepEqual(popped, [1, 2, 3, 4, 5]);
});

test("breaks f ties first-in first-out by sequence", () => {
  const heap = new SearchHeap<{ f: number; sequence: number }>();
  for (let i = 0; i < 20; i++) heap.push(entry(i % 2, i));
  const popped: number[] = [];
  while (heap.size > 0) popped.push(heap.pop().sequence);
  const evens = [0, 2, 4, 6, 8, 10, 12, 14, 16, 18];
  const odds = [1, 3, 5, 7, 9, 11, 13, 15, 17, 19];
  assert.deepEqual(popped, [...evens, ...odds]);
});

test("agrees with a sorted reference on pseudo-random input", () => {
  const heap = new SearchHeap<{ f: number; sequence: number }>();
  const all: { f: number; sequence: number }[] = [];
  let seed = 12345;
  for (let i = 0; i < 500; i++) {
    seed = (seed * 1103515245 + 12345) % 2147483648;
    const e = entry(seed % 17, i);
    all.push(e);
    heap.push(e);
  }
  all.sort((a, b) => a.f - b.f || a.sequence - b.sequence);
  for (const expected of all) assert.equal(heap.pop(), expected);
  assert.equal(heap.size, 0);
});

test("popping an empty heap is an internal invariant break", () => {
  const heap = new SearchHeap<{ f: number; sequence: number }>();
  assert.throws(() => heap.pop(), /Planner bug/);
});
