/**
 * The oracle's own comparisons and sums (openspec change `numeric-facts`, design decision 9).
 *
 * The rules are those of `docs/designs/planner.md`, "Numbers", and the code is not the planner's: it
 * takes the operators' expressions as plain values and works them out another way, so that a mistake
 * in the planner's arithmetic cannot also hide here. The tool's import test checks that the oracle
 * calls none of the planner's.
 *
 * @module
 */

import { unification } from "../../../typescript/src/mod.ts";

/** A variable or a number. */
export type Operand = unification.Term;

/** One operand, or several joined by signs and read from left to right. */
export interface Sum {
  /** The first operand. */
  readonly first: Operand;
  /** The operands after it, each with the sign before it. */
  readonly rest: readonly { readonly sign: "+" | "-"; readonly operand: Operand }[];
}

/** A condition that two numbers stand in a relation. */
export interface Comparison {
  readonly left: Sum;
  readonly relation: "<" | "<=" | ">" | ">=";
  readonly right: Sum;
}

type Value = { readonly kind: "long"; readonly value: bigint } | Double;
type Double = { readonly kind: "double"; readonly value: number };

function numberOf(operand: Operand, theta: unification.Substitution): Value | undefined {
  const term = unification.isVariable(operand) ? theta.walk(operand) : operand;
  if (unification.isVariable(term)) return undefined;
  return term.kind === "long" || term.kind === "double" ? term : undefined;
}

/** The double nearest to the number, read back from its decimal digits. */
function nearest(number: Value): number {
  return number.kind === "double" ? number.value : Number.parseFloat(number.value.toString());
}

function add(a: Value, sign: "+" | "-", b: Value): Value | undefined {
  if (a.kind === "long" && b.kind === "long") {
    const value = sign === "+" ? a.value + b.value : a.value - b.value;
    return BigInt.asIntN(64, value) === value ? { kind: "long", value } : undefined;
  }
  const value = nearest(a) + (sign === "+" ? nearest(b) : -nearest(b));
  // Adding zero turns a negative zero into zero.
  return Number.isFinite(value) ? { kind: "double", value: value + 0 } : undefined;
}

function total(sum: Sum, theta: unification.Substitution): Value | undefined {
  let value = numberOf(sum.first, theta);
  for (const { sign, operand } of sum.rest) {
    const next = numberOf(operand, theta);
    if (value === undefined || next === undefined) return undefined;
    value = add(value, sign, next);
  }
  return value;
}

/**
 * The number that `sum` gives under `theta`, or `undefined` when it gives none: an operand is not a
 * number, an integer leaves 64 signed bits, or a double is not finite.
 */
export function sumUnder(sum: Sum, theta: unification.Substitution): unification.Term | undefined {
  const value = total(sum, theta);
  if (value === undefined) return undefined;
  if (value.kind === "long") return unification.Constant.long(value.value);
  const constant = unification.Constant.double(value.value);
  if (!constant.ok) throw new Error(`solve-rate bug: ${value.value} is not a constant`);
  return constant.value;
}

/** The least power of two that makes a whole number of every finite double: 2^1074. */
const SCALE = 1074n;

/** The number times 2^1074, exactly. */
function scaled(number: Value): bigint {
  if (number.kind === "long") return number.value << SCALE;
  const bits = new DataView(new ArrayBuffer(8));
  bits.setFloat64(0, number.value);
  const all = bits.getBigUint64(0);
  const exponent = (all >> 52n) & 0x7ffn;
  const fraction = all & 0xf_ffff_ffff_ffffn;
  // A subnormal is fraction x 2^-1074, and any other (2^52 + fraction) x 2^(exponent - 1075).
  const size = exponent === 0n ? fraction : (fraction | (1n << 52n)) << (exponent - 1n);
  return all >> 63n === 1n ? -size : size;
}

/** Whether both sides give a number under `theta` and their exact values stand in the relation. */
export function holds(comparison: Comparison, theta: unification.Substitution): boolean {
  const left = total(comparison.left, theta);
  const right = total(comparison.right, theta);
  if (left === undefined || right === undefined) return false;
  const difference = scaled(left) - scaled(right);
  switch (comparison.relation) {
    case "<":
      return difference < 0n;
    case "<=":
      return difference <= 0n;
    case ">":
      return difference > 0n;
    case ">=":
      return difference >= 0n;
  }
}
