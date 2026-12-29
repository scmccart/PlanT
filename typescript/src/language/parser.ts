// The syntax phase: a recursive-descent parser with one token of lookahead.
//
// The first error ends the parse with that single error; there is no recovery. Each rule is the
// table in `docs/designs/language.md`, "The syntax phase stops at the first error". The parser
// asks the lexer for each token only when it needs it. Every failure is a returned `LoadError`
// value, never a throw: each step returns its result or the error, and the caller passes the
// error straight up.

import { Goal, type GoalShapeError } from "../planner/goal.ts";
import { Cost } from "../planner/cost.ts";
import { Limit } from "../planner/limit.ts";
import {
  Comparison,
  Effect,
  type EffectArgument,
  Expression,
  type Operand,
} from "../planner/numbers.ts";
import { ActionCost, OperatorSchema } from "../planner/schema.ts";
import { Fact, GroundFact } from "../unification/fact.ts";
import type { Result } from "../unification/result.ts";
import { Constant, isVariable, type Term, Variable } from "../unification/term.ts";
import { LoadError, loadError } from "./error.ts";
import { describeToken, Lexer, type ReservedWord, type Token } from "./lexer.ts";

/**
 * A limit clause's limit and the position of its word `limit`, where registration errors point.
 *
 * @internal Not re-exported from the package barrel; for use inside the language layer only.
 */
export interface LimitClause {
  readonly limit: Limit;
  readonly line: number;
  readonly column: number;
}

/**
 * An operator clause's schema and the position of its name, where registration errors point.
 *
 * @internal Not re-exported from the package barrel; for use inside the language layer only.
 */
export interface OperatorClause {
  readonly schema: OperatorSchema;
  readonly line: number;
  readonly column: number;
}

/**
 * A goal clause and the position of its name, or of its `?-` when it is anonymous.
 *
 * @internal Not re-exported from the package barrel; for use inside the language layer only.
 */
export interface GoalClause {
  readonly name: string | undefined;
  /** The goal, or the semantic error that a comparison holds a variable no condition binds. */
  readonly goal: Result<Goal, GoalShapeError>;
  readonly line: number;
  readonly column: number;
}

/**
 * Everything a syntactically valid text holds, in clause order.
 *
 * @internal Not re-exported from the package barrel; for use inside the language layer only.
 */
export interface ParsedText {
  readonly facts: ReadonlyArray<GroundFact>;
  readonly limits: ReadonlyArray<LimitClause>;
  readonly operators: ReadonlyArray<OperatorClause>;
  readonly goals: ReadonlyArray<GoalClause>;
}

/**
 * Parses `text`, or returns the first syntax error in it.
 *
 * @internal Not re-exported from the package barrel; for use inside the language layer only.
 */
export function parse(text: string): ParsedText | LoadError {
  return new Parser(text).text();
}

/** An argument and where it was written, so a fact can point at its first variable. */
interface Argument<T> {
  readonly value: T;
  readonly line: number;
  readonly column: number;
}

/** The items of `needs` or of a goal: the terms, and the comparisons. */
interface Conditions {
  readonly facts: Fact[];
  readonly comparisons: Comparison[];
}

/** Whether a token can be an operand: a variable or a number. */
function isOperand(token: Token): boolean {
  return token.kind === "variable" || token.kind === "integer" || token.kind === "double";
}

type SectionWord = "cost" | "needs" | "adds" | "drops";

function isSectionWord(word: ReservedWord): word is SectionWord {
  return word === "cost" || word === "needs" || word === "adds" || word === "drops";
}

/** The error for a token not accepted here: `unexpectedEndOfText` at the end, else `unexpectedToken`. */
function unexpected(token: Token, expected: string): LoadError {
  if (token.kind === "end") {
    return loadError(
      "unexpectedEndOfText",
      token.line,
      token.column,
      `the text ends where ${expected} is required`,
    );
  }
  return loadError(
    "unexpectedToken",
    token.line,
    token.column,
    `expected ${expected}, found ${describeToken(token)}`,
  );
}

function reservedWord(word: ReservedWord, token: Token, role: string): LoadError {
  return loadError(
    "reservedWord",
    token.line,
    token.column,
    `'${word}' is a reserved word and cannot ${role}`,
  );
}

// The lexer only produces non-blank identifiers and finite numbers, so the term constructors
// below always accept them. Their errors are still mapped to values, never thrown, so loading
// cannot throw.
function constructorError(error: { readonly message: string }, token: Token): LoadError {
  return loadError("unexpectedToken", token.line, token.column, error.message);
}

class Parser {
  readonly #lexer: Lexer;
  #lookahead: Token | undefined;

  constructor(text: string) {
    this.#lexer = new Lexer(text);
  }

  /** The next token, lexing it only if it has not been looked at yet. */
  #peek(): Token | LoadError {
    if (this.#lookahead !== undefined) return this.#lookahead;
    const token = this.#lexer.next();
    if (token instanceof LoadError) return token;
    this.#lookahead = token;
    return token;
  }

  /** Takes the next token. */
  #next(): Token | LoadError {
    const token = this.#lookahead;
    if (token === undefined) return this.#lexer.next();
    this.#lookahead = undefined;
    return token;
  }

  text(): ParsedText | LoadError {
    const facts: GroundFact[] = [];
    const limits: LimitClause[] = [];
    const operators: OperatorClause[] = [];
    const goals: GoalClause[] = [];
    for (;;) {
      const token = this.#next();
      if (token instanceof LoadError) return token;
      switch (token.kind) {
        case "end":
          return { facts, limits, operators, goals };
        case "query": {
          const goal = this.#goal(undefined, token);
          if (goal instanceof LoadError) return goal;
          goals.push(goal);
          break;
        }
        case "keyword": {
          if (token.word === "limit") {
            const limit = this.#limit(token);
            if (limit instanceof LoadError) return limit;
            limits.push(limit);
            break;
          }
          if (token.word !== "operator") return reservedWord(token.word, token, "start a clause");
          const operator = this.#operator();
          if (operator instanceof LoadError) return operator;
          operators.push(operator);
          break;
        }
        case "identifier": {
          const after = this.#peek();
          if (after instanceof LoadError) return after;
          if (after.kind === "query") {
            this.#next();
            const goal = this.#goal(token.name, token);
            if (goal instanceof LoadError) return goal;
            goals.push(goal);
          } else {
            const fact = this.#fact(token.name, token);
            if (fact instanceof LoadError) return fact;
            facts.push(fact);
          }
          break;
        }
        default:
          return unexpected(token, "a fact, a limit, an operator, or a goal");
      }
    }
  }

  // --- Facts and terms ---------------------------------------------------------------------

  /**
   * A fact clause after its functor: the arguments, then the period. A clause is known to be a
   * fact only once its period is read, so groundness is checked last.
   */
  #fact(functor: string, at: Token): GroundFact | LoadError {
    const args = this.#arguments();
    if (args instanceof LoadError) return args;
    const period = this.#next();
    if (period instanceof LoadError) return period;
    if (period.kind !== "period") return unexpected(period, "'.' to end the fact");
    const constants: Constant[] = [];
    for (const arg of args) {
      if (isVariable(arg.value)) {
        return loadError(
          "nonGroundFact",
          arg.line,
          arg.column,
          `a fact must be ground, but it holds the variable '${arg.value}'`,
        );
      }
      constants.push(arg.value);
    }
    const fact = GroundFact.create(functor, constants);
    return fact.ok ? fact.value : constructorError(fact.error, at);
  }

  /** One term in a section, a goal or a limit: a functor, then its optional argument list. */
  #term(): Fact | LoadError {
    return this.#termOf(() => this.#arguments(), Fact.create);
  }

  /** One term in `adds`, whose arguments may be sums. */
  #effect(): Effect | LoadError {
    return this.#termOf(() => this.#computedArguments(), Effect.create);
  }

  #termOf<A, T>(
    readArguments: () => Argument<A>[] | LoadError,
    create: (functor: string, args: A[]) => Result<T, { readonly message: string }>,
  ): T | LoadError {
    const token = this.#next();
    if (token instanceof LoadError) return token;
    if (token.kind === "keyword") return reservedWord(token.word, token, "be a functor");
    if (token.kind !== "identifier") return unexpected(token, "a term");
    const args = readArguments();
    if (args instanceof LoadError) return args;
    const term = create(
      token.name,
      args.map((arg) => arg.value),
    );
    return term.ok ? term.value : constructorError(term.error, token);
  }

  /** `item { "," item }`. The token after the last item is left for the caller. */
  #list<T>(item: () => T | LoadError): T[] | LoadError {
    const items: T[] = [];
    for (;;) {
      const next = item();
      if (next instanceof LoadError) return next;
      items.push(next);
      const after = this.#peek();
      if (after instanceof LoadError) return after;
      if (after.kind !== "comma") return items;
      this.#next();
    }
  }

  /** `term { "," term }`, without sums. */
  #terms(): Fact[] | LoadError {
    return this.#list(() => this.#term());
  }

  /**
   * The items of `needs` or of a goal. One that starts with a variable or a number is a comparison,
   * and any other a term.
   */
  #conditions(): Conditions | LoadError {
    const items = this.#list((): Fact | Comparison | LoadError => {
      const first = this.#peek();
      if (first instanceof LoadError) return first;
      return isOperand(first) ? this.#comparison() : this.#term();
    });
    if (items instanceof LoadError) return items;
    return {
      facts: items.filter((item) => item instanceof Fact),
      comparisons: items.filter((item) => item instanceof Comparison),
    };
  }

  #comparison(): Comparison | LoadError {
    const left = this.#expression();
    if (left instanceof LoadError) return left;
    const token = this.#next();
    if (token instanceof LoadError) return token;
    if (token.kind !== "relation") {
      return unexpected(token, "a sign: '+', '-', '<', '<=', '>' or '>='");
    }
    const right = this.#expression();
    if (right instanceof LoadError) return right;
    return Comparison.of(left, token.relation, right);
  }

  /** `operand { sign operand }`. The token after it is left for the caller. */
  #expression(): Expression | LoadError {
    const first = this.#operand();
    if (first instanceof LoadError) return first;
    return this.#signs(Expression.of(first));
  }

  /** The signs and operands after `expression`, whose last operand the lexer knows of. */
  #signs(expression: Expression): Expression | LoadError {
    let sum = expression;
    for (;;) {
      const token = this.#peek();
      if (token instanceof LoadError) return token;
      if (token.kind !== "sign") return sum;
      this.#next();
      const operand = this.#operand();
      if (operand instanceof LoadError) return operand;
      sum = sum.append(token.sign, operand);
    }
  }

  /** Takes an operand, and tells the lexer that a sign may follow it. */
  #operand(): Operand | LoadError {
    const token = this.#next();
    if (token instanceof LoadError) return token;
    const operand = this.#asOperand(token);
    if (operand === undefined) return unexpected(token, "a variable or a number");
    if (!(operand instanceof LoadError)) this.#lexer.readOperand();
    return operand;
  }

  /** The operand that `token` is, or `undefined` when it is neither a variable nor a number. */
  #asOperand(token: Token): Operand | LoadError | undefined {
    switch (token.kind) {
      case "variable": {
        const variable = Variable.create(token.name);
        return variable.ok ? variable.value : constructorError(variable.error, token);
      }
      case "integer":
        return Constant.long(token.value);
      case "double": {
        const constant = Constant.double(token.value);
        return constant.ok ? constant.value : constructorError(constant.error, token);
      }
      default:
        return undefined;
    }
  }

  /** An argument list in which a sum is an `expressionNotAllowed` at its first sign. */
  #arguments(): Argument<Term>[] | LoadError {
    return this.#argumentList((token) => {
      const term = this.#argument(token);
      if (term instanceof LoadError || !isOperand(token)) return term;
      const after = this.#peek();
      if (after instanceof LoadError) return after;
      if (after.kind !== "sign") return term;
      return loadError(
        "expressionNotAllowed",
        after.line,
        after.column,
        "a sum may stand only in 'adds' and in a comparison",
      );
    });
  }

  /** An argument list in `adds`. */
  #computedArguments(): Argument<EffectArgument>[] | LoadError {
    return this.#argumentList((token) => {
      const term = this.#argument(token);
      if (term instanceof LoadError || !isOperand(token)) return term;
      return this.#signs(Expression.of(term as Operand));
    });
  }

  /** The parenthesized argument list after a functor, or no arguments when no `(` follows. */
  #argumentList<A>(argument: (token: Token) => A | LoadError): Argument<A>[] | LoadError {
    const open = this.#peek();
    if (open instanceof LoadError) return open;
    if (open.kind !== "leftParen") return [];
    this.#next();
    const empty = this.#rejectEmptyParentheses(
      "a term with no arguments is written as a bare functor",
    );
    if (empty !== undefined) return empty;
    const args: Argument<A>[] = [];
    for (;;) {
      const token = this.#next();
      if (token instanceof LoadError) return token;
      const value = argument(token);
      if (value instanceof LoadError) return value;
      args.push({ value, line: token.line, column: token.column });
      const after = this.#next();
      if (after instanceof LoadError) return after;
      if (after.kind === "rightParen") return args;
      if (after.kind === "leftParen") {
        return loadError(
          "nestedTerm",
          after.line,
          after.column,
          "terms are flat: an argument is a variable or a constant, never a term",
        );
      }
      if (after.kind !== "comma") return unexpected(after, "',' or ')'");
    }
  }

  /** One argument that `token`, just taken, is: a variable or a constant. */
  #argument(token: Token): Term | LoadError {
    const operand = this.#asOperand(token);
    if (operand !== undefined) {
      this.#lexer.readOperand();
      return operand;
    }
    switch (token.kind) {
      case "identifier": {
        const constant = Constant.string(token.name);
        return constant.ok ? constant.value : constructorError(constant.error, token);
      }
      case "string":
        return token.value;
      case "keyword":
        if (token.word === "true") return Constant.bool(true);
        if (token.word === "false") return Constant.bool(false);
        return reservedWord(token.word, token, "be an argument (quote it to make it a string)");
      default:
        return unexpected(token, "an argument");
    }
  }

  /** After a `(`: a `)` straight away is `emptyArguments` at the `)`. */
  #rejectEmptyParentheses(advice: string): LoadError | undefined {
    const token = this.#peek();
    if (token instanceof LoadError) return token;
    if (token.kind !== "rightParen") return undefined;
    this.#next();
    return loadError("emptyArguments", token.line, token.column, `'()' is not allowed: ${advice}`);
  }

  // --- Limits ------------------------------------------------------------------------------

  /**
   * A limit clause after the word `limit`: the count, `per` and the key variables if there is a
   * key, then the patterns and the period.
   */
  #limit(keyword: Token): LimitClause | LoadError {
    const count = this.#count();
    if (count instanceof LoadError) return count;

    const key: Variable[] = [];
    const per = this.#peek();
    if (per instanceof LoadError) return per;
    if (per.kind === "keyword" && per.word === "per") {
      this.#next();
      for (;;) {
        const token = this.#next();
        if (token instanceof LoadError) return token;
        if (token.kind !== "variable") return unexpected(token, "a key variable");
        const variable = Variable.create(token.name);
        if (!variable.ok) return constructorError(variable.error, token);
        key.push(variable.value);
        const after = this.#peek();
        if (after instanceof LoadError) return after;
        if (after.kind !== "comma") break;
        this.#next();
      }
    }

    const patterns = this.#terms();
    if (patterns instanceof LoadError) return patterns;
    const period = this.#next();
    if (period instanceof LoadError) return period;
    if (period.kind !== "period") return unexpected(period, "',' or '.'");
    return { limit: Limit.of(count, key, patterns), line: keyword.line, column: keyword.column };
  }

  /** The number after `limit`: an integer literal from 1 to {@link Limit.MAX_COUNT}. */
  #count(): number | LoadError {
    const token = this.#next();
    if (token instanceof LoadError) return token;
    if (token.kind !== "integer" && token.kind !== "double") {
      return unexpected(token, "a limit's count");
    }
    if (token.kind === "integer" && token.value >= 1n && token.value <= BigInt(Limit.MAX_COUNT)) {
      return Number(token.value);
    }
    return loadError(
      "invalidLimit",
      token.line,
      token.column,
      `a limit's count is a whole number from 1 to ${Limit.MAX_COUNT}`,
    );
  }

  // --- Operators ---------------------------------------------------------------------------

  /** An operator clause after the word `operator`. */
  #operator(): OperatorClause | LoadError {
    const nameToken = this.#next();
    if (nameToken instanceof LoadError) return nameToken;
    if (nameToken.kind === "keyword") {
      return reservedWord(nameToken.word, nameToken, "name an operator");
    }
    if (nameToken.kind !== "identifier") return unexpected(nameToken, "an operator name");

    let parameters: Variable[] = [];
    const open = this.#peek();
    if (open instanceof LoadError) return open;
    if (open.kind === "leftParen") {
      this.#next();
      const list = this.#parameters();
      if (list instanceof LoadError) return list;
      parameters = list;
    }

    let cost: Cost | undefined;
    let needs: Conditions | undefined;
    let adds: Effect[] | undefined;
    let drops: Fact[] | undefined;
    const used = new Set<SectionWord>();
    for (;;) {
      const token = this.#next();
      if (token instanceof LoadError) return token;
      if (token.kind === "period") break;
      if (token.kind !== "keyword" || !isSectionWord(token.word)) {
        return unexpected(token, "a section word or '.'");
      }
      const word = token.word;
      if (used.has(word)) {
        return loadError(
          "duplicateSection",
          token.line,
          token.column,
          `the '${word}' section appears twice in one operator`,
        );
      }
      used.add(word);
      switch (word) {
        case "cost": {
          const value = this.#cost();
          if (value instanceof LoadError) return value;
          cost = value;
          break;
        }
        case "needs": {
          const conditions = this.#conditions();
          if (conditions instanceof LoadError) return conditions;
          needs = conditions;
          break;
        }
        case "adds": {
          const effects = this.#list(() => this.#effect());
          if (effects instanceof LoadError) return effects;
          adds = effects;
          break;
        }
        case "drops": {
          const terms = this.#terms();
          if (terms instanceof LoadError) return terms;
          drops = terms;
          break;
        }
      }
    }

    const schema = OperatorSchema.create({
      name: nameToken.name,
      parameters,
      preconditions: needs?.facts,
      comparisons: needs?.comparisons,
      addList: adds,
      deleteList: drops,
      cost: cost === undefined ? undefined : ActionCost.static(cost),
    });
    if (!schema.ok) return constructorError(schema.error, nameToken);
    return { schema: schema.value, line: nameToken.line, column: nameToken.column };
  }

  /** An operator's parameter list after its `(`, through its `)`. */
  #parameters(): Variable[] | LoadError {
    const empty = this.#rejectEmptyParentheses(
      "an operator with no parameters has no parameter list",
    );
    if (empty !== undefined) return empty;
    const parameters: Variable[] = [];
    for (;;) {
      const token = this.#next();
      if (token instanceof LoadError) return token;
      switch (token.kind) {
        case "variable": {
          const variable = Variable.create(token.name);
          if (!variable.ok) return constructorError(variable.error, token);
          parameters.push(variable.value);
          break;
        }
        case "identifier":
        case "keyword":
        case "integer":
        case "double":
        case "string":
          return loadError(
            "parameterNotVariable",
            token.line,
            token.column,
            `an operator's parameters are variables, but this is ${describeToken(token)}`,
          );
        default:
          return unexpected(token, "a parameter variable");
      }
      const after = this.#next();
      if (after instanceof LoadError) return after;
      if (after.kind === "rightParen") return parameters;
      if (after.kind !== "comma") return unexpected(after, "',' or ')'");
    }
  }

  /**
   * The number after `cost`, judged by value: a negative value is `invalidCost`, and `-0`,
   * `-0.0`, and a negative literal that underflows to zero are all a cost of 0. An integer cost
   * becomes the nearest double of the same value.
   */
  #cost(): Cost | LoadError {
    const token = this.#next();
    if (token instanceof LoadError) return token;
    let value: number;
    if (token.kind === "integer") value = Number(token.value);
    else if (token.kind === "double") value = token.value;
    else return unexpected(token, "a cost");
    const cost = Cost.create(value);
    if (!cost.ok) {
      return loadError("invalidCost", token.line, token.column, "a cost must not be negative");
    }
    return cost.value;
  }

  // --- Goals -------------------------------------------------------------------------------

  /** A goal clause after its `?-`: `.` for the empty goal, or conditions and then `.`. */
  #goal(name: string | undefined, at: Token): GoalClause | LoadError {
    const first = this.#peek();
    if (first instanceof LoadError) return first;
    const conditions =
      first.kind === "period" ? { facts: [], comparisons: [] } : this.#conditions();
    if (conditions instanceof LoadError) return conditions;
    const period = this.#next();
    if (period instanceof LoadError) return period;
    if (period.kind !== "period") return unexpected(period, "',' or '.'");
    const goal = Goal.withComparisons(conditions.facts, conditions.comparisons);
    return { name, goal, line: at.line, column: at.column };
  }
}
