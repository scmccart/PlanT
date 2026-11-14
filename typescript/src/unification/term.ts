import { err, ok, type Result } from "./result.ts";
import { renderDouble } from "./render.ts";

/**
 * True when `text` is empty or consists only of Unicode `White_Space` characters. This is the
 * rule Rust's `str::trim` and .NET's `char.IsWhiteSpace` apply; ECMAScript's `trim` differs on
 * U+0085 and U+FEFF, so it is not used.
 *
 * @internal Not re-exported from the package barrel; shared by every symbol check in the library.
 */
export function isBlank(text: string): boolean {
  return /^\p{White_Space}*$/u.test(text);
}

/** The kinds of construction-contract violation in the term model. */
export type TermErrorKind = "emptySymbol" | "leadingVariableMarker" | "nonFiniteDouble";

/**
 * A construction-contract violation, returned as the `error` of a failed {@link Result}. It is a
 * value to inspect, not an exception, so it deliberately does not extend `Error`.
 */
export class TermError {
  /** Which rule was violated. */
  readonly kind: TermErrorKind;
  /** A human-readable message naming the offending value and the rule. */
  readonly message: string;

  /** Builds an error of `kind` with `message`. */
  constructor(kind: TermErrorKind, message: string) {
    this.kind = kind;
    this.message = message;
    Object.freeze(this);
  }

  /** A symbol (functor, string constant, or variable name) was empty or all whitespace. */
  static emptySymbol(value: string): TermError {
    return new TermError(
      "emptySymbol",
      `symbol must be non-empty and not all whitespace, got ${JSON.stringify(value)}`,
    );
  }

  /** A variable name began with `?`, the marker rendering adds; it is not part of a name. */
  static leadingVariableMarker(value: string): TermError {
    return new TermError(
      "leadingVariableMarker",
      `variable name must not begin with '?' (rendering adds it), got ${JSON.stringify(value)}`,
    );
  }

  /** A double constant was `NaN` or infinite. */
  static nonFiniteDouble(value: number): TermError {
    return new TermError(
      "nonFiniteDouble",
      `double constant must be finite, got ${renderDouble(value)}`,
    );
  }

  /** The message. */
  toString(): string {
    return this.message;
  }
}

// Each value caches its canonical key under a module-private symbol, defined non-enumerable, so
// the key is readable inside this layer through `keyOf` but is on no public surface. The `let`
// factories below are bound in static blocks, the only code allowed to call the private
// constructors.
const KEY = Symbol("canonicalKey");
let makeVariable: (name: string, generation: number) => Variable;
let stringConstant: (value: string) => StringConstant;
let longConstant: (value: bigint) => LongConstant;
let doubleConstant: (value: number) => DoubleConstant;
let boolConstant: (value: boolean) => BoolConstant;

function setKey(target: object, key: string): void {
  Object.defineProperty(target, KEY, { value: key });
}

/**
 * Returns the canonical key of a term: an injective string used for `Map`/`Set` membership.
 *
 * @internal Not re-exported from the package barrel; for use inside the library only.
 */
export function keyOf(value: Term): string {
  return value[KEY];
}

/**
 * Mints a variable with an explicit generation. Only standardize-apart renaming may call this;
 * public callers get generation 0 through {@link Variable.create}.
 *
 * @internal Not re-exported from the package barrel; for use inside the library only.
 */
export function mintVariable(name: string, generation: number): Variable {
  return makeVariable(name, generation);
}

/** A logic variable identified by `(name, generation)`. */
export class Variable {
  /** The name, independent of generation. */
  readonly name: string;
  /** `0` for every variable built by {@link Variable.create}; positive only after renaming. */
  readonly generation: number;
  /** @internal Cached canonical key; readable only through `keyOf`. */
  declare readonly [KEY]: string;

  /** Not callable outside this module; use the static or `Constant` factories. */
  private constructor(name: string, generation: number) {
    this.name = name;
    this.generation = generation;
    setKey(this, JSON.stringify(["v", name, generation]));
    Object.freeze(this);
  }

  static {
    makeVariable = (name: string, generation: number): Variable => new Variable(name, generation);
  }

  /**
   * Builds a generation-0 variable; rejects an empty or whitespace-only name, and a name whose
   * first code point is `?` (a `?` later in the name is allowed).
   */
  static create(name: string): Result<Variable, TermError> {
    if (isBlank(name)) return err(TermError.emptySymbol(name));
    if (name.startsWith("?")) return err(TermError.leadingVariableMarker(name));
    return ok(new Variable(name, 0));
  }

  /** Structural equality: same name and generation. */
  equals(other: Variable): boolean {
    return this[KEY] === other[KEY];
  }

  /** `?tree` for generation 0, `?tree#17` otherwise. */
  toString(): string {
    return this.generation === 0 ? `?${this.name}` : `?${this.name}#${this.generation}`;
  }
}

/** A string constant; never empty or whitespace-only. */
export class StringConstant {
  /** Discriminant. */
  readonly kind = "string";
  /** The text. */
  readonly value: string;
  /** @internal Cached canonical key; readable only through `keyOf`. */
  declare readonly [KEY]: string;

  /** Not callable outside this module; use the static or `Constant` factories. */
  private constructor(value: string) {
    this.value = value;
    setKey(this, JSON.stringify(["s", value]));
    Object.freeze(this);
  }

  static {
    stringConstant = (value: string): StringConstant => new StringConstant(value);
  }

  /** Structural equality: another string constant with the same text. */
  equals(other: Constant): boolean {
    return other instanceof StringConstant && this[KEY] === other[KEY];
  }

  /** The text itself. */
  toString(): string {
    return this.value;
  }
}

/** A 64-bit-capable integer constant, held as a `bigint`. */
export class LongConstant {
  /** Discriminant. */
  readonly kind = "long";
  /** The integer. */
  readonly value: bigint;
  /** @internal Cached canonical key; readable only through `keyOf`. */
  declare readonly [KEY]: string;

  /** Not callable outside this module; use the static or `Constant` factories. */
  private constructor(value: bigint) {
    this.value = value;
    setKey(this, JSON.stringify(["l", value.toString()]));
    Object.freeze(this);
  }

  static {
    longConstant = (value: bigint): LongConstant => new LongConstant(value);
  }

  /** Structural equality: another long constant with the same value. */
  equals(other: Constant): boolean {
    return other instanceof LongConstant && this[KEY] === other[KEY];
  }

  /** Decimal digits. */
  toString(): string {
    return this.value.toString();
  }
}

/** A finite double constant; `-0` is normalised to `0`. */
export class DoubleConstant {
  /** Discriminant. */
  readonly kind = "double";
  /** The finite number. */
  readonly value: number;
  /** @internal Cached canonical key; readable only through `keyOf`. */
  declare readonly [KEY]: string;

  /** Not callable outside this module; use the static or `Constant` factories. */
  private constructor(value: number) {
    this.value = value;
    setKey(this, JSON.stringify(["d", value]));
    Object.freeze(this);
  }

  static {
    doubleConstant = (value: number): DoubleConstant => new DoubleConstant(value);
  }

  /** Structural equality: another double constant with the same value. */
  equals(other: Constant): boolean {
    return other instanceof DoubleConstant && this[KEY] === other[KEY];
  }

  /** Rendered by {@link renderDouble}. */
  toString(): string {
    return renderDouble(this.value);
  }
}

/** A boolean constant. */
export class BoolConstant {
  /** Discriminant. */
  readonly kind = "bool";
  /** The boolean. */
  readonly value: boolean;
  /** @internal Cached canonical key; readable only through `keyOf`. */
  declare readonly [KEY]: string;

  /** Not callable outside this module; use the static or `Constant` factories. */
  private constructor(value: boolean) {
    this.value = value;
    setKey(this, JSON.stringify(["b", value]));
    Object.freeze(this);
  }

  static {
    boolConstant = (value: boolean): BoolConstant => new BoolConstant(value);
  }

  /** Structural equality: another bool constant with the same value. */
  equals(other: Constant): boolean {
    return other instanceof BoolConstant && this[KEY] === other[KEY];
  }

  /** `true` or `false`. */
  toString(): string {
    return String(this.value);
  }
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
export const Constant: ConstantFactories = Object.freeze({
  string(value: string): Result<StringConstant, TermError> {
    if (isBlank(value)) return err(TermError.emptySymbol(value));
    return ok(stringConstant(value));
  },
  long(value: bigint): LongConstant {
    return longConstant(value);
  },
  double(value: number): Result<DoubleConstant, TermError> {
    if (!Number.isFinite(value)) return err(TermError.nonFiniteDouble(value));
    return ok(doubleConstant(value === 0 ? 0 : value));
  },
  bool(value: boolean): BoolConstant {
    return boolConstant(value);
  },
});

/** A flat term: a constant or a variable. */
export type Term = Constant | Variable;

/** Type guard: `term` is a {@link Variable}. */
export function isVariable(term: Term): term is Variable {
  return term instanceof Variable;
}

/** Type guard: `term` is a {@link Constant}. */
export function isConstant(term: Term): term is Constant {
  return !(term instanceof Variable);
}
