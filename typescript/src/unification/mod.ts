/**
 * The unification layer: flat terms and facts, substitutions, the unifier, and standardize-apart
 * renaming. Per the layering contract (see ADR-0001 and `docs/designs/planner.md`) this layer has
 * no dependencies on the other layers: the fact store depends on it, and the planner on both.
 *
 * @module
 */

export { err, ok } from "./result.ts";
export type { Err, Ok, Result } from "./result.ts";
export { TermError } from "./term.ts";
export type { TermErrorKind } from "./term.ts";
export {
  BoolConstant,
  Constant,
  DoubleConstant,
  isConstant,
  isVariable,
  LongConstant,
  StringConstant,
  Variable,
} from "./term.ts";
export type { ConstantFactories, Term } from "./term.ts";
export { renderDouble } from "./render.ts";
export { compareCodePoints } from "./render.ts";
export { compareCanonical, Fact, GroundFact } from "./fact.ts";
export { Substitution } from "./substitution.ts";
export { unifyFacts, unifyTerms } from "./unify.ts";
export { Renaming } from "./rename.ts";
