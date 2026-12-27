// The `nodesExpanded` invariance machinery (`corpus/FORMAT.md`, "Optional node-count pin"): the
// eleven candidate orderings a pinned scenario's node count must agree under, and the
// comparison-and-message logic used to check them. The canonical order is the library's own
// `compareCanonical`; the seeded-shuffle derivation is defined only in FORMAT.md prose and is
// ported here constant by constant (identical to the Rust and .NET ports), in `bigint` with
// explicit 64-bit masking.

import type { CandidateOrdering } from "../../src/fact_store/mod.ts";
import { compareCanonical, type GroundFact } from "../../src/unification/mod.ts";

const MASK_64 = (1n << 64n) - 1n;
const FNV_OFFSET_BASIS = 0xcbf29ce484222325n;
const FNV_PRIME = 0x100000001b3n;
const GOLDEN_GAMMA = 0x9e3779b97f4a7c15n;
const XORSHIFT_MULTIPLIER = 0x2545f4914f6cdd1dn;

/** FNV-1a-64 over `bytes`. */
export function fnv1a64(bytes: Uint8Array): bigint {
  let hash = FNV_OFFSET_BASIS;
  for (const byte of bytes) hash = ((hash ^ BigInt(byte)) * FNV_PRIME) & MASK_64;
  return hash;
}

/**
 * xorshift64* has `0` as a fixed point, so a zero seed is replaced by the golden-ratio constant
 * (`corpus/FORMAT.md`). Separate from {@link shuffleSeed} so the rule is testable on a raw `0`.
 */
export function replaceZeroSeed(seed: bigint): bigint {
  return seed === 0n ? GOLDEN_GAMMA : seed;
}

/** The seed for shuffle `shuffleIndex` (0 through 7) of a scenario named `name` (UTF-8 bytes). */
export function shuffleSeed(name: string, shuffleIndex: number): bigint {
  const s0 = fnv1a64(new TextEncoder().encode(name));
  const mixed = s0 ^ ((BigInt(shuffleIndex + 1) * GOLDEN_GAMMA) & MASK_64);
  return replaceZeroSeed(mixed);
}

/** One xorshift64* step: the advanced state and that step's output. */
function xorshift64StarNext(state: bigint): { state: bigint; output: bigint } {
  let x = state;
  x ^= x >> 12n;
  x ^= (x << 25n) & MASK_64;
  x ^= x >> 27n;
  return { state: x, output: (x * XORSHIFT_MULTIPLIER) & MASK_64 };
}

/**
 * A Fisher-Yates walk from the end over `length` elements: `result[j]` is the original index
 * now sitting at position `j`.
 */
export function fisherYatesPermutation(seed: bigint, length: number): number[] {
  const permutation = Array.from({ length }, (_, i) => i);
  let state = seed;
  for (let j = length - 1; j >= 1; j--) {
    const step = xorshift64StarNext(state);
    state = step.state;
    const draw = Number(step.output % BigInt(j + 1));
    [permutation[j], permutation[draw]] = [permutation[draw], permutation[j]];
  }
  return permutation;
}

/** One of the eleven orderings a `nodesExpanded` pin is checked under. */
export interface OrderingCase {
  /** Names the ordering in failure messages, e.g. `default` or `shuffle 3`. */
  readonly label: string;
  /**
   * `undefined` for the default ordering: no candidate ordering is supplied, so the planner tries
   * matching facts in the canonical condition order, ascending.
   */
  readonly ordering: CandidateOrdering | undefined;
  /** The permuted fact list, present only for a shuffle, so a failure can print it. */
  readonly permutation: ReadonlyArray<GroundFact> | undefined;
}

function factKey(fact: GroundFact): string {
  return JSON.stringify([fact.functor, ...fact.args.map((a) => [a.kind, String(a.value)])]);
}

/**
 * The eleven cases for a pin on a scenario named `scenarioName` over `initialFacts`: the default
 * (no ordering supplied, so the planner's own canonical order, the same order as the next case),
 * canonical ascending, canonical reversed, and eight seeded shuffles. Each shuffle permutes the
 * canonically ordered fact list once, and its comparer orders two facts by their positions in
 * that permutation (unknown facts sort last, as in the Rust port).
 */
export function orderingCases(
  initialFacts: Iterable<GroundFact>,
  scenarioName: string,
): OrderingCase[] {
  const canonical = [...initialFacts].sort(compareCanonical);
  const cases: OrderingCase[] = [
    { label: "default", ordering: undefined, permutation: undefined },
    { label: "canonical order ascending", ordering: compareCanonical, permutation: undefined },
    {
      label: "canonical order reversed",
      ordering: (a: GroundFact, b: GroundFact) => compareCanonical(b, a),
      permutation: undefined,
    },
  ];

  for (let shuffleIndex = 0; shuffleIndex < 8; shuffleIndex++) {
    const indices = fisherYatesPermutation(
      shuffleSeed(scenarioName, shuffleIndex),
      canonical.length,
    );
    const shuffled = indices.map((i) => canonical[i]);
    const position = new Map(shuffled.map((fact, i) => [factKey(fact), i]));
    const at = (fact: GroundFact): number => position.get(factKey(fact)) ?? Number.MAX_SAFE_INTEGER;
    cases.push({
      label: `shuffle ${shuffleIndex}`,
      ordering: (a: GroundFact, b: GroundFact) => at(a) - at(b),
      permutation: Object.freeze(shuffled),
    });
  }
  return cases;
}

/** The failure message for a pin that disagreed under `caseLabel`; prints a shuffle's permutation. */
export function nodesExpandedMismatchMessage(
  scenarioLabel: string,
  expected: number,
  caseLabel: string,
  actual: number,
  permutation: ReadonlyArray<GroundFact> | undefined,
): string {
  const base = `scenario '${scenarioLabel}': expected nodesExpanded ${expected} under every ordering, but ordering '${caseLabel}' reported ${actual}.`;
  return permutation === undefined
    ? base
    : `${base} permutation: [${permutation.map(String).join(", ")}]`;
}

/**
 * Checks `expected` against every case, measuring each via `measure`; returns the message for the
 * first disagreement, or `undefined` when all agree. Factored out so the comparison and message
 * logic is testable against fabricated counts.
 */
export function checkAllOrderings(
  scenarioLabel: string,
  expected: number,
  cases: ReadonlyArray<OrderingCase>,
  measure: (ordering: OrderingCase) => number,
): string | undefined {
  for (const c of cases) {
    const actual = measure(c);
    if (actual !== expected) {
      return nodesExpandedMismatchMessage(scenarioLabel, expected, c.label, actual, c.permutation);
    }
  }
  return undefined;
}
