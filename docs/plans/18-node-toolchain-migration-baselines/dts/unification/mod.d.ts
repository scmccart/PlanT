/**
 * The unification layer: flat terms and facts, substitutions, the unifier, and standardize-apart
 * renaming. Per the layering contract (see ADR-0001 and `docs/designs/planner.md`) this layer has
 * no dependencies on the other layers: the fact store depends on it, and the planner on both.
 *
 * @module
 */
export { err, ok } from "./result.js";
export type { Err, Ok, Result } from "./result.js";
export { TermError } from "./term.js";
export type { TermErrorKind } from "./term.js";
export { BoolConstant, Constant, DoubleConstant, isConstant, isVariable, LongConstant, StringConstant, Variable, } from "./term.js";
export type { ConstantFactories, Term } from "./term.js";
export { renderDouble } from "./render.js";
export { compareCodePoints } from "./render.js";
export { compareCanonical, Fact, GroundFact } from "./fact.js";
export { Substitution } from "./substitution.js";
export { unifyFacts, unifyTerms } from "./unify.js";
export { Renaming } from "./rename.js";
