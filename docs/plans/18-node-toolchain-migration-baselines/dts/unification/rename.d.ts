import { Fact } from "./fact.js";
import { type Term, type Variable } from "./term.js";
/**
 * One standardize-apart pass: mints a process-wide-fresh generation for each distinct variable it
 * is asked to rename and remembers the mapping, so every occurrence of one original variable seen
 * through this instance renames to the same fresh variable. Two instances share no cache, so they
 * mint disjoint variables even for the same original. The instance is transient working state for
 * one pass, not a reusable value.
 */
export declare class Renaming {
    #private;
    private constructor();
    /** Starts a new, empty renaming pass. */
    static fresh(): Renaming;
    /**
     * Renames `variable` to the fresh variable this instance associates with it, minting one on
     * first sight. Re-renaming an already-generated variable replaces its generation rather than
     * stacking: `?tree#5` becomes `?tree#<fresh>`. The cache key is the full `(name, generation)`
     * identity, so `?tree` and `?tree#5` rename independently.
     */
    rename(variable: Variable): Variable;
    /** Renames a variable through {@link Renaming.rename}; a constant passes through unchanged. */
    applyTerm(term: Term): Term;
    /**
     * Renames every argument of `fact`, leaving constants untouched. Returns `fact` itself when it
     * is ground, since there is nothing to rename.
     */
    applyFact(fact: Fact): Fact;
}
