import type { Fact } from "./fact.ts";
import { bind, type Substitution } from "./substitution.ts";
import { isVariable, keyOf, type Term } from "./term.ts";

/**
 * Unifies two terms under `theta`, returning the extended substitution or `undefined` on a
 * definite mismatch. Both sides are walked first, so bindings already in `theta` constrain the
 * result. Facts are flat, so no occurs check is needed; the identical-after-walk test comes first
 * so a variable is never bound to itself.
 */
export function unifyTerms(a: Term, b: Term, theta: Substitution): Substitution | undefined {
  const left = theta.walk(a);
  const right = theta.walk(b);
  if (keyOf(left) === keyOf(right)) return theta;
  if (isVariable(left)) return bind(theta, left, right);
  if (isVariable(right)) return bind(theta, right, left);
  return undefined;
}

/**
 * Unifies two facts under `theta`: functor and arity must match, then arguments are unified left
 * to right, each pair under the substitution accumulated so far. Returns `undefined` on mismatch.
 */
export function unifyFacts(a: Fact, b: Fact, theta: Substitution): Substitution | undefined {
  if (a.functor !== b.functor || a.arity !== b.arity) return undefined;
  let current = theta;
  for (let i = 0; i < a.args.length; i++) {
    const next = unifyTerms(a.args[i], b.args[i], current);
    if (next === undefined) return undefined;
    current = next;
  }
  return current;
}
