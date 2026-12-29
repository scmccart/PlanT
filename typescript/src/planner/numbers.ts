// Numbers that operators and goals can compare and that operators can change
// (`docs/designs/planner.md`, "Numbers"): expressions, comparisons and computed facts, with the
// one arithmetic that they share.
//
// Evaluation is total. It gives a number or nothing, and never an error: an operand that is not a
// number, an integer result outside 64 signed bits and a double result that is not finite all give
// nothing.

import { Fact } from "../unification/fact.ts";
import type { Renaming } from "../unification/rename.ts";
import { assertNever, err, ok, type Result } from "../unification/result.ts";
import type { Substitution } from "../unification/substitution.ts";
import {
  Constant,
  type DoubleConstant,
  isBlank,
  isConstant,
  isVariable,
  keyOf,
  type LongConstant,
  type Term,
  TermError,
  type Variable,
} from "../unification/term.ts";

/** A number: an integer or a double constant. */
export type NumberConstant = LongConstant | DoubleConstant;

/** One operand of an {@link Expression}: a variable that a fact has to bind, or a number. */
export type Operand = Variable | NumberConstant;

/** `+` or `-`, between two operands of an {@link Expression}. */
export type Sign = "+" | "-";

/** An operand after the first, with the sign before it. */
export interface SignedOperand {
  /** The sign before the operand. */
  readonly sign: Sign;
  /** The operand. */
  readonly operand: Operand;
}

/** The values of an expression's variables; `undefined` for a variable without one. */
export type ValueOf = (variable: Variable) => Constant | undefined;

const MIN_INTEGER = -(2n ** 63n);
const MAX_INTEGER = 2n ** 63n - 1n;

// A bigint operand is shorthand for that integer constant.
function operandOf(value: Operand | bigint): Operand {
  return typeof value === "bigint" ? Constant.long(value) : value;
}

function operandValue(operand: Operand, values: ValueOf): NumberConstant | undefined {
  if (!isVariable(operand)) return operand;
  const value = values(operand);
  return value?.kind === "long" || value?.kind === "double" ? value : undefined;
}

// Two integers give an integer, anything else a double. `Number` of a bigint is the nearest
// double, ties to even, and the double factory rejects what is not finite and turns -0 into 0.
function combine(a: NumberConstant, sign: Sign, b: NumberConstant): NumberConstant | undefined {
  if (a.kind === "long" && b.kind === "long") {
    const exact = sign === "+" ? a.value + b.value : a.value - b.value;
    return exact < MIN_INTEGER || exact > MAX_INTEGER ? undefined : Constant.long(exact);
  }
  const left = Number(a.value);
  const right = Number(b.value);
  const result = Constant.double(sign === "+" ? left + right : left - right);
  return result.ok ? result.value : undefined;
}

/**
 * One operand, or several joined by `+` and `-` and read from left to right. An expression of two
 * or more operands is a sum.
 *
 * Two expressions are equal when they are written alike. Nothing is worked out, so `?h - 2 - 1` is
 * not equal to `?h - 3`.
 *
 * @example
 * ```ts
 * Expression.of(h).minus(3n).toString(); // "?h - 3"
 * ```
 */
export class Expression {
  /** The first operand. */
  readonly first: Operand;
  /** The operands after the first, each with the sign before it. */
  readonly rest: ReadonlyArray<SignedOperand>;

  private constructor(first: Operand, rest: ReadonlyArray<SignedOperand>) {
    this.first = first;
    this.rest = Object.freeze(rest);
    Object.freeze(this);
  }

  /** The expression of one operand. A `bigint` stands for that integer constant. */
  static of(operand: Operand | bigint): Expression {
    return new Expression(operandOf(operand), []);
  }

  /** This expression, `+ operand`. */
  plus(operand: Operand | bigint): Expression {
    return this.append("+", operand);
  }

  /** This expression, `- operand`. */
  minus(operand: Operand | bigint): Expression {
    return this.append("-", operand);
  }

  /** This expression, then `sign` and `operand`. */
  append(sign: Sign, operand: Operand | bigint): Expression {
    const last = Object.freeze({ sign, operand: operandOf(operand) });
    return new Expression(this.first, [...this.rest, last]);
  }

  /** Whether this is a sum: two operands or more. */
  get isSum(): boolean {
    return this.rest.length > 0;
  }

  /** The variables, in the order they are written. One that is written twice comes twice. */
  variables(): ReadonlyArray<Variable> {
    return [this.first, ...this.rest.map((next) => next.operand)].filter(isVariable);
  }

  /**
   * The number this expression gives when `values` holds the values of its variables, or
   * `undefined` when it gives nothing.
   */
  evaluate(values: ValueOf): NumberConstant | undefined {
    let total = operandValue(this.first, values);
    for (const { sign, operand } of this.rest) {
      const next = operandValue(operand, values);
      if (total === undefined || next === undefined) return undefined;
      total = combine(total, sign, next);
    }
    return total;
  }

  /** Whether `other` is written alike. */
  equals(other: Expression): boolean {
    return (
      keyOf(this.first) === keyOf(other.first) &&
      this.rest.length === other.rest.length &&
      this.rest.every(
        (next, i) =>
          next.sign === other.rest[i].sign && keyOf(next.operand) === keyOf(other.rest[i].operand),
      )
    );
  }

  /** `?h - 3`. */
  toString(): string {
    const rest = this.rest.map(({ sign, operand }) => ` ${sign} ${operand}`);
    return `${this.first}${rest.join("")}`;
  }
}

/** How the two sides of a {@link Comparison} must stand to each other. */
export type Relation = "<" | "<=" | ">" | ">=";

// JavaScript compares a bigint with a number by their exact values.
function relationHolds(left: bigint | number, relation: Relation, right: bigint | number): boolean {
  switch (relation) {
    case "<":
      return left < right;
    case "<=":
      return left <= right;
    case ">":
      return left > right;
    case ">=":
      return left >= right;
    default:
      return assertNever(relation);
  }
}

/** A condition on numbers, such as `?ammo >= 1`. It is not a fact, and it binds no variable. */
export class Comparison {
  /** The left side. */
  readonly left: Expression;
  /** The relation the sides must have. */
  readonly relation: Relation;
  /** The right side. */
  readonly right: Expression;

  private constructor(left: Expression, relation: Relation, right: Expression) {
    this.left = left;
    this.relation = relation;
    this.right = right;
    Object.freeze(this);
  }

  /** The comparison `left relation right`. */
  static of(left: Expression, relation: Relation, right: Expression): Comparison {
    return new Comparison(left, relation, right);
  }

  /** The variables of both sides, in the order they are written. */
  variables(): ReadonlyArray<Variable> {
    return [...this.left.variables(), ...this.right.variables()];
  }

  /**
   * Whether the comparison is true when `values` holds the values of its variables. It is false
   * when either side gives nothing. The two exact values are compared, so the integer 4 and the
   * double 4.0 are neither greater nor less than each other.
   */
  holds(values: ValueOf): boolean {
    const left = this.left.evaluate(values);
    const right = this.right.evaluate(values);
    if (left === undefined || right === undefined) return false;
    return relationHolds(left.value, this.relation, right.value);
  }

  /** Whether `other` has the same relation between sides written alike. */
  equals(other: Comparison): boolean {
    return (
      this.relation === other.relation &&
      this.left.equals(other.left) &&
      this.right.equals(other.right)
    );
  }

  /** `?h <= 0`. */
  toString(): string {
    return `${this.left} ${this.relation} ${this.right}`;
  }
}

/**
 * Whether `comparison` is true under `bindings`.
 *
 * @internal Not re-exported from the package barrel; for use inside the library only.
 */
export function comparisonHoldsUnder(comparison: Comparison, bindings: Substitution): boolean {
  return comparison.holds((variable) => {
    const value = bindings.walk(variable);
    return isConstant(value) ? value : undefined;
  });
}

/**
 * One argument of a fact that an operator adds: a constant, a variable, or a sum. An
 * {@link Expression} of one operand is that operand, and {@link Effect.create} takes it as such.
 */
export type EffectArgument = Term | Expression;

let makeComputedFact: (functor: string, args: ReadonlyArray<EffectArgument>) => ComputedFact;

/**
 * A fact with at least one sum among its arguments, which becomes a fact when the step is made.
 * Built with {@link Effect.create}.
 */
export class ComputedFact {
  /** The functor name; never empty or whitespace-only. */
  readonly functor: string;
  /** The arguments, in order. An {@link Expression} among them is always a sum. */
  readonly args: ReadonlyArray<EffectArgument>;

  private constructor(functor: string, args: ReadonlyArray<EffectArgument>) {
    this.functor = functor;
    this.args = args;
    Object.freeze(this);
  }

  static {
    makeComputedFact = (functor: string, args: ReadonlyArray<EffectArgument>): ComputedFact =>
      new ComputedFact(functor, args);
  }

  /** The number of arguments. */
  get arity(): number {
    return this.args.length;
  }

  /** Whether `other` is a computed fact written alike. A {@link Fact} never is one. */
  equals(other: Effect): boolean {
    return (
      other instanceof ComputedFact &&
      this.functor === other.functor &&
      this.args.length === other.args.length &&
      this.args.every((arg, i) => sameArgument(arg, other.args[i]))
    );
  }

  /** `hp(?e, ?h - 3)`. */
  toString(): string {
    return `${this.functor}(${this.args.map(String).join(", ")})`;
  }
}

function sameArgument(a: EffectArgument, b: EffectArgument): boolean {
  if (a instanceof Expression) return b instanceof Expression && a.equals(b);
  return !(b instanceof Expression) && keyOf(a) === keyOf(b);
}

/** What an operator adds: a fact as it is written, or one with a computed number. */
export type Effect = Fact | ComputedFact;

/** The factory and the equality behind the {@link Effect} value. */
export const Effect: {
  /**
   * The effect `functor(args…)`: a {@link Fact} when no argument is a sum, else a
   * {@link ComputedFact}. Rejects an empty or whitespace-only functor. Copies `args`.
   */
  create(functor: string, args: ReadonlyArray<EffectArgument>): Result<Effect, TermError>;
  /** Structural equality, over both kinds of effect. */
  equals(a: Effect, b: Effect): boolean;
} = Object.freeze({
  create(functor: string, args: ReadonlyArray<EffectArgument>): Result<Effect, TermError> {
    const held = Object.freeze(
      args.map((arg) => (arg instanceof Expression && !arg.isSum ? arg.first : arg)),
    );
    const terms = held.filter((arg): arg is Term => !(arg instanceof Expression));
    if (terms.length === held.length) return Fact.create(functor, terms);
    if (isBlank(functor)) return err(TermError.emptySymbol(functor));
    return ok(makeComputedFact(functor, held));
  },
  equals(a: Effect, b: Effect): boolean {
    if (a instanceof ComputedFact) return a.equals(b);
    return b instanceof Fact && a.equals(b);
  },
});

/**
 * The variables that stand as arguments of their own, outside any sum, in order.
 *
 * @internal Not re-exported from the package barrel; for use inside the library only.
 */
export function plainVariables(effect: Effect): ReadonlyArray<Variable> {
  const args: ReadonlyArray<EffectArgument> = effect.args;
  return args.filter((arg): arg is Variable => !(arg instanceof Expression) && isVariable(arg));
}

/**
 * The variables of the effect's sums, in order.
 *
 * @internal Not re-exported from the package barrel; for use inside the library only.
 */
export function sumVariables(effect: Effect): ReadonlyArray<Variable> {
  if (effect instanceof Fact) return [];
  return effect.args.flatMap((arg) => (arg instanceof Expression ? arg.variables() : []));
}

function renameExpression(expression: Expression, renaming: Renaming): Expression {
  const operand = (held: Operand): Operand => (isVariable(held) ? renaming.rename(held) : held);
  return expression.rest.reduce(
    (renamed, next) => renamed.append(next.sign, operand(next.operand)),
    Expression.of(operand(expression.first)),
  );
}

/**
 * A copy of `comparison` with its variables renamed by `renaming`.
 *
 * @internal Not re-exported from the package barrel; for use inside the library only.
 */
export function renameComparison(comparison: Comparison, renaming: Renaming): Comparison {
  return Comparison.of(
    renameExpression(comparison.left, renaming),
    comparison.relation,
    renameExpression(comparison.right, renaming),
  );
}

/**
 * A copy of `effect` with its variables renamed by `renaming`.
 *
 * @internal Not re-exported from the package barrel; for use inside the library only.
 */
export function renameEffect(effect: Effect, renaming: Renaming): Effect {
  if (effect instanceof Fact) return renaming.applyFact(effect);
  const args = effect.args.map((arg) =>
    arg instanceof Expression ? renameExpression(arg, renaming) : renaming.applyTerm(arg),
  );
  return makeComputedFact(effect.functor, Object.freeze(args));
}
