import { type Result } from "./result.js";
import { type Constant, type Term, TermError } from "./term.js";
declare const KEY: unique symbol;
/**
 * Returns the canonical key of a fact: an injective string, equal for a {@link Fact} and its
 * {@link GroundFact} twin, used for `Map`/`Set` membership.
 *
 * @internal Not re-exported from the package barrel; for use inside the library only.
 */
export declare function factKeyOf(fact: Fact | GroundFact): string;
/**
 * A flat fact: a functor applied to zero or more {@link Term} arguments. `Fact` is not a `Term`,
 * so nesting a fact inside a term or another fact is unrepresentable.
 */
export declare class Fact {
    /** The functor name; never empty or whitespace-only. */
    readonly functor: string;
    /** The arguments, in order. */
    readonly args: ReadonlyArray<Term>;
    /** True when every argument is a constant; computed once at construction. */
    readonly isGround: boolean;
    /** @internal Cached canonical key; readable only through `factKeyOf`. */
    readonly [KEY]: string;
    /** Not callable outside this module; takes frozen `args` and their key as given. */
    private constructor();
    /** Builds a fact; rejects an empty or whitespace-only functor. Copies `args`. */
    static create(functor: string, args: ReadonlyArray<Term>): Result<Fact, TermError>;
    /** The number of arguments. */
    get arity(): number;
    /** The {@link GroundFact} twin when every argument is a constant, otherwise `undefined`. */
    toGround(): GroundFact | undefined;
    /** Structural equality by functor and arguments, across `Fact` and `GroundFact`. */
    equals(other: Fact | GroundFact): boolean;
    /** `mature(?tree)`; a zero-arity fact renders as the bare functor. */
    toString(): string;
}
/** A variable-free fact: a functor applied to zero or more {@link Constant} arguments. */
export declare class GroundFact {
    /** The functor name; never empty or whitespace-only. */
    readonly functor: string;
    /** The constant arguments, in order. */
    readonly args: ReadonlyArray<Constant>;
    /** @internal Cached canonical key; readable only through `factKeyOf`. */
    readonly [KEY]: string;
    /** Not callable outside this module; takes frozen `args` and their key as given. */
    private constructor();
    /** Builds a ground fact; rejects an empty or whitespace-only functor. Copies `args`. */
    static create(functor: string, args: ReadonlyArray<Constant>): Result<GroundFact, TermError>;
    /** The number of arguments. */
    get arity(): number;
    /** The same fact as a {@link Fact}, whose `isGround` is `true`. */
    toFact(): Fact;
    /** Structural equality by functor and arguments, across `Fact` and `GroundFact`. */
    equals(other: Fact | GroundFact): boolean;
    /** `at(oak3, 4)`; a zero-arity fact renders as the bare functor. */
    toString(): string;
}
/**
 * The canonical condition order of the planner design: functor by code point, then arity, then
 * arguments left to right with constants before variables, constants by kind (string, long,
 * double, bool) then value, and variables by name then generation. Returns a negative, zero, or
 * positive number; `Fact` and `GroundFact` values interleave freely.
 */
export declare function compareCanonical(a: Fact | GroundFact, b: Fact | GroundFact): number;
export {};
