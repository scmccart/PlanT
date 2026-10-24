import { Fact } from "./fact.ts";
import { isVariable, keyOf, mintVariable, type Term, type Variable } from "./term.ts";

// Process-wide source of fresh generations: the accepted identity exception to the library's
// no-ambient-state rule. It starts at 1 because generation 0 belongs to variables built by
// `Variable.create`, so a minted generation can never collide with one written by hand.
let nextGeneration = 1;

/**
 * One standardize-apart pass: mints a process-wide-fresh generation for each distinct variable it
 * is asked to rename and remembers the mapping, so every occurrence of one original variable seen
 * through this instance renames to the same fresh variable. Two instances share no cache, so they
 * mint disjoint variables even for the same original. The instance is transient working state for
 * one pass, not a reusable value.
 */
export class Renaming {
  readonly #minted = new Map<string, Variable>();

  private constructor() {
    Object.freeze(this);
  }

  /** Starts a new, empty renaming pass. */
  static fresh(): Renaming {
    return new Renaming();
  }

  /**
   * Renames `variable` to the fresh variable this instance associates with it, minting one on
   * first sight. Re-renaming an already-generated variable replaces its generation rather than
   * stacking: `?tree#5` becomes `?tree#<fresh>`. The cache key is the full `(name, generation)`
   * identity, so `?tree` and `?tree#5` rename independently.
   */
  rename(variable: Variable): Variable {
    const key = keyOf(variable);
    const existing = this.#minted.get(key);
    if (existing !== undefined) return existing;
    const fresh = mintVariable(variable.name, nextGeneration++);
    this.#minted.set(key, fresh);
    return fresh;
  }

  /** Renames a variable through {@link Renaming.rename}; a constant passes through unchanged. */
  applyTerm(term: Term): Term {
    return isVariable(term) ? this.rename(term) : term;
  }

  /**
   * Renames every argument of `fact`, leaving constants untouched. Returns `fact` itself when it
   * is ground, since there is nothing to rename.
   */
  applyFact(fact: Fact): Fact {
    if (fact.isGround) return fact;
    const result = Fact.create(
      fact.functor,
      fact.args.map((arg) => this.applyTerm(arg)),
    );
    if (!result.ok) {
      throw new Error("Planner bug: applyFact rebuilt a fact with an invalid functor");
    }
    return result.value;
  }
}
