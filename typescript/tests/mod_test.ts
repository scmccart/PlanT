// Placeholder test proving the Deno test runner is wired up for the typescript/ skeleton.
// The layer modules under src/ have no behavior yet, so this test only checks arithmetic.

Deno.test("placeholder skeleton test passes", () => {
  const actual = 1 + 1;
  const expected = 2;
  if (actual !== expected) {
    throw new Error(`expected ${expected}, got ${actual}`);
  }
});
