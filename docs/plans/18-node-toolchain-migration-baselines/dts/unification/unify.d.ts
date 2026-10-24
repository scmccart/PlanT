import type { Fact } from "./fact.js";
import { type Substitution } from "./substitution.js";
import { type Term } from "./term.js";
/**
 * Unifies two terms under `theta`, returning the extended substitution or `undefined` on a
 * definite mismatch. Both sides are walked first, so bindings already in `theta` constrain the
 * result. Facts are flat, so no occurs check is needed; the identical-after-walk test comes first
 * so a variable is never bound to itself.
 */
export declare function unifyTerms(a: Term, b: Term, theta: Substitution): Substitution | undefined;
/**
 * Unifies two facts under `theta`: functor and arity must match, then arguments are unified left
 * to right, each pair under the substitution accumulated so far. Returns `undefined` on mismatch.
 */
export declare function unifyFacts(a: Fact, b: Fact, theta: Substitution): Substitution | undefined;
