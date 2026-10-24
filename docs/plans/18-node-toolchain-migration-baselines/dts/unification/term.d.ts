import { type Result } from "./result.js";
/**
 * True when `text` is empty or consists only of Unicode `White_Space` characters. This is the
 * rule Rust's `str::trim` and .NET's `char.IsWhiteSpace` apply; ECMAScript's `trim` differs on
 * U+0085 and U+FEFF, so it is not used.
 *
 * @internal Not re-exported from the package barrel; shared by every symbol check in the library.
 */
export declare function isBlank(text: string): boolean;
/** The kinds of construction-contract violation in the term model. */
export type TermErrorKind = "emptySymbol" | "nonFiniteDouble";
/**
 * A construction-contract violation, returned as the `error` of a failed {@link Result}. It is a
 * value to inspect, not an exception, so it deliberately does not extend `Error`.
 */
export declare class TermError {
    /** Which rule was violated. */
    readonly kind: TermErrorKind;
    /** A human-readable message naming the offending value and the rule. */
    readonly message: string;
    /** Builds an error of `kind` with `message`. */
    constructor(kind: TermErrorKind, message: string);
    /** A symbol (functor, string constant, or variable name) was empty or all whitespace. */
    static emptySymbol(value: string): TermError;
    /** A double constant was `NaN` or infinite. */
    static nonFiniteDouble(value: number): TermError;
    /** The message. */
    toString(): string;
}
declare const KEY: unique symbol;
/**
 * Returns the canonical key of a term: an injective string used for `Map`/`Set` membership.
 *
 * @internal Not re-exported from the package barrel; for use inside the library only.
 */
export declare function keyOf(value: Term): string;
/**
 * Mints a variable with an explicit generation. Only standardize-apart renaming may call this;
 * public callers get generation 0 through {@link Variable.create}.
 *
 * @internal Not re-exported from the package barrel; for use inside the library only.
 */
export declare function mintVariable(name: string, generation: number): Variable;
/** A logic variable identified by `(name, generation)`. */
export declare class Variable {
    /** The name, independent of generation. */
    readonly name: string;
    /** `0` for every variable built by {@link Variable.create}; positive only after renaming. */
    readonly generation: number;
    /** @internal Cached canonical key; readable only through `keyOf`. */
    readonly [KEY]: string;
    /** Not callable outside this module; use the static or `Constant` factories. */
    private constructor();
    /** Builds a generation-0 variable; rejects an empty or whitespace-only name. */
    static create(name: string): Result<Variable, TermError>;
    /** Structural equality: same name and generation. */
    equals(other: Variable): boolean;
    /** `?tree` for generation 0, `?tree#17` otherwise. */
    toString(): string;
}
/** A string constant; never empty or whitespace-only. */
export declare class StringConstant {
    /** Discriminant. */
    readonly kind = "string";
    /** The text. */
    readonly value: string;
    /** @internal Cached canonical key; readable only through `keyOf`. */
    readonly [KEY]: string;
    /** Not callable outside this module; use the static or `Constant` factories. */
    private constructor();
    /** Structural equality: another string constant with the same text. */
    equals(other: Constant): boolean;
    /** The text itself. */
    toString(): string;
}
/** A 64-bit-capable integer constant, held as a `bigint`. */
export declare class LongConstant {
    /** Discriminant. */
    readonly kind = "long";
    /** The integer. */
    readonly value: bigint;
    /** @internal Cached canonical key; readable only through `keyOf`. */
    readonly [KEY]: string;
    /** Not callable outside this module; use the static or `Constant` factories. */
    private constructor();
    /** Structural equality: another long constant with the same value. */
    equals(other: Constant): boolean;
    /** Decimal digits. */
    toString(): string;
}
/** A finite double constant; `-0` is normalised to `0`. */
export declare class DoubleConstant {
    /** Discriminant. */
    readonly kind = "double";
    /** The finite number. */
    readonly value: number;
    /** @internal Cached canonical key; readable only through `keyOf`. */
    readonly [KEY]: string;
    /** Not callable outside this module; use the static or `Constant` factories. */
    private constructor();
    /** Structural equality: another double constant with the same value. */
    equals(other: Constant): boolean;
    /** Rendered by {@link renderDouble}. */
    toString(): string;
}
/** A boolean constant. */
export declare class BoolConstant {
    /** Discriminant. */
    readonly kind = "bool";
    /** The boolean. */
    readonly value: boolean;
    /** @internal Cached canonical key; readable only through `keyOf`. */
    readonly [KEY]: string;
    /** Not callable outside this module; use the static or `Constant` factories. */
    private constructor();
    /** Structural equality: another bool constant with the same value. */
    equals(other: Constant): boolean;
    /** `true` or `false`. */
    toString(): string;
}
/** A ground value. Constants of different kinds are never equal and never coerce. */
export type Constant = StringConstant | LongConstant | DoubleConstant | BoolConstant;
/** The validated factories behind the {@link Constant} value. */
export interface ConstantFactories {
    /** A string constant; rejects an empty or whitespace-only string. */
    string(value: string): Result<StringConstant, TermError>;
    /** A long constant. */
    long(value: bigint): LongConstant;
    /** A double constant; rejects `NaN` and infinities, and normalises `-0` to `0`. */
    double(value: number): Result<DoubleConstant, TermError>;
    /** A boolean constant. */
    bool(value: boolean): BoolConstant;
}
/** Validated factories for {@link Constant}. */
export declare const Constant: ConstantFactories;
/** A flat term: a constant or a variable. */
export type Term = Constant | Variable;
/** Type guard: `term` is a {@link Variable}. */
export declare function isVariable(term: Term): term is Variable;
/** Type guard: `term` is a {@link Constant}. */
export declare function isConstant(term: Term): term is Constant;
export {};
