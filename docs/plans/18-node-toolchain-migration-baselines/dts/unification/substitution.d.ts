import { Fact } from "./fact.js";
import { type Term, type Variable } from "./term.js";
/** One frame of the binding chain: `variable ↦ term`, the frame it extends, and the chain length. */
interface Node {
    readonly variable: Variable;
    readonly term: Term;
    readonly parent: Node | undefined;
    readonly length: number;
}
/**
 * Extends `theta` with `variable ↦ term`, returning a new substitution; `theta` and every value
 * sharing structure with it are untouched. Only the unifier may call this, and only with an
 * already-walked (unbound) variable, which keeps every chain finite and acyclic.
 *
 * @internal Not re-exported from the package barrel; for use inside the library only.
 */
export declare function bind(theta: Substitution, variable: Variable, term: Term): Substitution;
declare const HEAD: unique symbol;
/**
 * Persistent bindings `Variable ↦ Term`, an immutable cons chain. Extending allocates one frame
 * on top of the existing chain, so older substitutions stay valid and backtracking is free.
 * Bindings may chain (`?log ↦ ?tree ↦ oak3`); {@link Substitution.walk} resolves them lazily.
 */
export declare class Substitution {
    /** The empty substitution: no bindings. */
    static readonly EMPTY: Substitution;
    /** @internal The newest frame, or `undefined` when empty; readable only inside this module. */
    readonly [HEAD]: Node | undefined;
    /** Not callable outside this module; use {@link Substitution.EMPTY} and the unifier. */
    private constructor();
    /**
     * Dereferences `term` through the chain to a constant or an unbound variable. No path
     * compression: the chain is never mutated, so repeated calls re-walk it.
     */
    walk(term: Term): Term;
    /** Full replacement of `term`; terms are flat, so this is exactly {@link Substitution.walk}. */
    apply(term: Term): Term;
    /**
     * Applies this substitution to every argument of `fact`. Returns `fact` itself when no
     * argument changes.
     */
    applyFact(fact: Fact): Fact;
    /**
     * The most recent direct binding of `variable`: exactly one hop, no chain resolution (unlike
     * {@link Substitution.walk}). `undefined` when unbound.
     */
    get(variable: Variable): Term | undefined;
    /** The number of distinct bound variables; a rebound variable counts once. */
    get size(): number;
    /**
     * The bindings, one pair per distinct variable, oldest-bound first; a rebound variable sits
     * where its most recent binding was made.
     */
    entries(): IterableIterator<[Variable, Term]>;
    /**
     * ADR-0006 walked-resolution equality: the same set of bound variables, each walking to the
     * same term on both sides (an unbound terminal must be the same variable). Binding order and
     * chain shape do not matter. Linear in chain length: at or under the threshold it compares by
     * direct walks, above it each side's chain is resolved once with memoization.
     */
    equals(other: Substitution): boolean;
    /** `{?x ↦ oak3, ?y ↦ ?x}` in `entries()` order, or `{}` when empty. */
    toString(): string;
    /** Each distinct variable's newest frame, keyed by canonical key, in newest-first order. */
    private latest;
    /** Short-chain path: same distinct variables and same walk per variable, no maps allocated. */
    private equalsSmall;
    /** The distinct bound variables, newest binding first, found by linear scan for short chains. */
    private distinctSmall;
    /**
     * Every distinct bound variable (by key) mapped to the term it walks to. One pass collects each
     * variable's newest binding; resolution then follows each path once and back-fills every
     * variable on it, so the whole pass is linear. Iterative, because chains can be long.
     */
    private resolved;
}
export {};
