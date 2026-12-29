import { compareCodePoints } from "./render.ts";
import { err, ok, type Result } from "./result.ts";
import {
  type Constant,
  isBlank,
  isConstant,
  keyOf,
  type Term,
  TermError,
  Variable,
} from "./term.ts";

// As in term.ts, the canonical key is cached under a module-private, non-enumerable symbol and
// read inside this layer through `factKeyOf`. A Fact and its GroundFact twin share one key.
const KEY = Symbol("canonicalKey");
// The trusted factories rewrap already-validated, already-frozen parts without re-checking,
// re-copying, or re-keying; they back `toFact` and `toGround`.
let makeFact: (functor: string, args: ReadonlyArray<Term>, isGround: boolean, key: string) => Fact;
let makeGroundFact: (functor: string, args: ReadonlyArray<Constant>, key: string) => GroundFact;

function keyFor(functor: string, args: ReadonlyArray<Term>): string {
  return JSON.stringify([functor, ...args.map(keyOf)]);
}

function setKey(target: object, key: string): void {
  Object.defineProperty(target, KEY, { value: key });
}

/**
 * Returns the canonical key of a fact: an injective string, equal for a {@link Fact} and its
 * {@link GroundFact} twin, used for `Map`/`Set` membership.
 *
 * @internal Not re-exported from the package barrel; for use inside the library only.
 */
export function factKeyOf(fact: Fact | GroundFact): string {
  return fact[KEY];
}

function render(functor: string, args: ReadonlyArray<Term>): string {
  return args.length === 0 ? functor : `${functor}(${args.map(String).join(", ")})`;
}

/**
 * A flat fact: a functor applied to zero or more {@link Term} arguments. `Fact` is not a `Term`,
 * so nesting a fact inside a term or another fact is unrepresentable.
 */
export class Fact {
  /** The functor name; never empty or whitespace-only. */
  readonly functor: string;
  /** The arguments, in order. */
  readonly args: ReadonlyArray<Term>;
  /** True when every argument is a constant; computed once at construction. */
  readonly isGround: boolean;
  /** @internal Cached canonical key; readable only through `factKeyOf`. */
  declare readonly [KEY]: string;

  /** Not callable outside this module; takes frozen `args` and their key as given. */
  private constructor(functor: string, args: ReadonlyArray<Term>, isGround: boolean, key: string) {
    this.functor = functor;
    this.args = args;
    this.isGround = isGround;
    setKey(this, key);
    Object.freeze(this);
  }

  static {
    makeFact = (functor: string, args: ReadonlyArray<Term>, isGround: boolean, key: string): Fact =>
      new Fact(functor, args, isGround, key);
  }

  /** Builds a fact; rejects an empty or whitespace-only functor. Copies `args`. */
  static create(functor: string, args: ReadonlyArray<Term>): Result<Fact, TermError> {
    if (isBlank(functor)) return err(TermError.emptySymbol(functor));
    const held = Object.freeze([...args]);
    return ok(new Fact(functor, held, held.every(isConstant), keyFor(functor, held)));
  }

  /** The number of arguments. */
  get arity(): number {
    return this.args.length;
  }

  /** The {@link GroundFact} twin when every argument is a constant, otherwise `undefined`. */
  toGround(): GroundFact | undefined {
    if (!this.isGround) return undefined;
    return makeGroundFact(this.functor, this.args as ReadonlyArray<Constant>, this[KEY]);
  }

  /** Structural equality by functor and arguments, across `Fact` and `GroundFact`. */
  equals(other: Fact | GroundFact): boolean {
    return this[KEY] === other[KEY];
  }

  /** `mature(?tree)`; a zero-arity fact renders as the bare functor. */
  toString(): string {
    return render(this.functor, this.args);
  }
}

/** A variable-free fact: a functor applied to zero or more {@link Constant} arguments. */
export class GroundFact {
  /** The functor name; never empty or whitespace-only. */
  readonly functor: string;
  /** The constant arguments, in order. */
  readonly args: ReadonlyArray<Constant>;
  /** @internal Cached canonical key; readable only through `factKeyOf`. */
  declare readonly [KEY]: string;

  /** Not callable outside this module; takes frozen `args` and their key as given. */
  private constructor(functor: string, args: ReadonlyArray<Constant>, key: string) {
    this.functor = functor;
    this.args = args;
    setKey(this, key);
    Object.freeze(this);
  }

  static {
    makeGroundFact = (functor: string, args: ReadonlyArray<Constant>, key: string): GroundFact =>
      new GroundFact(functor, args, key);
  }

  /** Builds a ground fact; rejects an empty or whitespace-only functor. Copies `args`. */
  static create(functor: string, args: ReadonlyArray<Constant>): Result<GroundFact, TermError> {
    if (isBlank(functor)) return err(TermError.emptySymbol(functor));
    const held = Object.freeze([...args]);
    return ok(new GroundFact(functor, held, keyFor(functor, held)));
  }

  /** The number of arguments. */
  get arity(): number {
    return this.args.length;
  }

  /** The same fact as a {@link Fact}, whose `isGround` is `true`. */
  toFact(): Fact {
    return makeFact(this.functor, this.args, true, this[KEY]);
  }

  /** Structural equality by functor and arguments, across `Fact` and `GroundFact`. */
  equals(other: Fact | GroundFact): boolean {
    return this[KEY] === other[KEY];
  }

  /** `at(oak3, 4)`; a zero-arity fact renders as the bare functor. */
  toString(): string {
    return render(this.functor, this.args);
  }
}

const KIND_RANK = { string: 0, long: 1, double: 2, bool: 3 } as const;

function compareNumbers(a: number | bigint, b: number | bigint): number {
  return a < b ? -1 : a > b ? 1 : 0;
}

/**
 * The canonical order of constants: by kind (string, long, double, bool), then by value, strings by
 * code point.
 *
 * @internal Not re-exported from the package barrel; for use inside the library only.
 */
export function compareConstants(a: Constant, b: Constant): number {
  if (a.kind !== b.kind) return KIND_RANK[a.kind] - KIND_RANK[b.kind];
  switch (a.kind) {
    case "string":
      return compareCodePoints(a.value, (b as typeof a).value);
    case "long":
      return compareNumbers(a.value, (b as typeof a).value);
    case "double":
      // `-0` is normalised to `0` at construction, so numeric comparison already ties them.
      return compareNumbers(a.value, (b as typeof a).value);
    case "bool":
      return compareNumbers(Number(a.value), Number((b as typeof a).value));
  }
}

function compareTerms(a: Term, b: Term): number {
  const aVar = a instanceof Variable;
  const bVar = b instanceof Variable;
  if (aVar && bVar) {
    return compareCodePoints(a.name, b.name) || a.generation - b.generation;
  }
  if (aVar) return 1;
  if (bVar) return -1;
  return compareConstants(a, b);
}

/**
 * The canonical condition order of the planner design: functor by code point, then arity, then
 * arguments left to right with constants before variables, constants by kind (string, long,
 * double, bool) then value, and variables by name then generation. Returns a negative, zero, or
 * positive number; `Fact` and `GroundFact` values interleave freely.
 */
export function compareCanonical(a: Fact | GroundFact, b: Fact | GroundFact): number {
  const byFunctor = compareCodePoints(a.functor, b.functor);
  if (byFunctor !== 0) return byFunctor;
  if (a.arity !== b.arity) return a.arity - b.arity;
  for (let i = 0; i < a.arity; i++) {
    const c = compareTerms(a.args[i], b.args[i]);
    if (c !== 0) return c;
  }
  return 0;
}
