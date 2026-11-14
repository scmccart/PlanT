// The syntax phase: a recursive-descent parser with one token of lookahead.
//
// The first error ends the parse with that single error; there is no recovery. Each rule is the
// table in `docs/designs/language.md`, "The syntax phase stops at the first error". The parser
// asks the lexer for each token only when it needs it. Every failure is a returned `LoadError`
// value, never a throw: each step returns its result or the error, and the caller passes the
// error straight up.

import { Goal } from "../planner/goal.ts";
import { Cost } from "../planner/cost.ts";
import { ActionCost, OperatorSchema } from "../planner/schema.ts";
import { Fact, GroundFact } from "../unification/fact.ts";
import { Constant, isVariable, type Term, Variable } from "../unification/term.ts";
import { LoadError, loadError } from "./error.ts";
import { describeToken, Lexer, type ReservedWord, type Token } from "./lexer.ts";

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
  readonly goal: Goal;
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
interface Argument {
  readonly term: Term;
  readonly line: number;
  readonly column: number;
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
    const operators: OperatorClause[] = [];
    const goals: GoalClause[] = [];
    for (;;) {
      const token = this.#next();
      if (token instanceof LoadError) return token;
      switch (token.kind) {
        case "end":
          return { facts, operators, goals };
        case "query": {
          const goal = this.#goal(undefined, token);
          if (goal instanceof LoadError) return goal;
          goals.push(goal);
          break;
        }
        case "keyword": {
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
          return unexpected(token, "a fact, an operator, or a goal");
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
      if (isVariable(arg.term)) {
        return loadError(
          "nonGroundFact",
          arg.line,
          arg.column,
          `a fact must be ground, but it holds the variable '${arg.term}'`,
        );
      }
      constants.push(arg.term);
    }
    const fact = GroundFact.create(functor, constants);
    return fact.ok ? fact.value : constructorError(fact.error, at);
  }

  /** One term in a section or a goal: a functor, then its optional argument list. */
  #term(): Fact | LoadError {
    const token = this.#next();
    if (token instanceof LoadError) return token;
    if (token.kind === "keyword") return reservedWord(token.word, token, "be a functor");
    if (token.kind !== "identifier") return unexpected(token, "a term");
    const args = this.#arguments();
    if (args instanceof LoadError) return args;
    const fact = Fact.create(
      token.name,
      args.map((arg) => arg.term),
    );
    return fact.ok ? fact.value : constructorError(fact.error, token);
  }

  /** `term { "," term }`: a section's terms. The token after the last term is left for the caller. */
  #terms(): Fact[] | LoadError {
    const terms: Fact[] = [];
    for (;;) {
      const term = this.#term();
      if (term instanceof LoadError) return term;
      terms.push(term);
      const after = this.#peek();
      if (after instanceof LoadError) return after;
      if (after.kind !== "comma") return terms;
      this.#next();
    }
  }

  /** The parenthesized argument list after a functor, or no arguments when no `(` follows. */
  #arguments(): Argument[] | LoadError {
    const open = this.#peek();
    if (open instanceof LoadError) return open;
    if (open.kind !== "leftParen") return [];
    this.#next();
    const empty = this.#rejectEmptyParentheses(
      "a term with no arguments is written as a bare functor",
    );
    if (empty !== undefined) return empty;
    const args: Argument[] = [];
    for (;;) {
      const token = this.#next();
      if (token instanceof LoadError) return token;
      const term = this.#argument(token);
      if (term instanceof LoadError) return term;
      args.push({ term, line: token.line, column: token.column });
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

  /** One argument: a variable or a constant. */
  #argument(token: Token): Term | LoadError {
    switch (token.kind) {
      case "variable": {
        const variable = Variable.create(token.name);
        return variable.ok ? variable.value : constructorError(variable.error, token);
      }
      case "identifier": {
        const constant = Constant.string(token.name);
        return constant.ok ? constant.value : constructorError(constant.error, token);
      }
      case "integer":
        return Constant.long(token.value);
      case "double": {
        const constant = Constant.double(token.value);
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
    const sections = new Map<SectionWord, Fact[]>();
    for (;;) {
      const token = this.#next();
      if (token instanceof LoadError) return token;
      if (token.kind === "period") break;
      if (token.kind !== "keyword" || !isSectionWord(token.word)) {
        return unexpected(token, "a section word or '.'");
      }
      const word = token.word;
      if (word === "cost" ? cost !== undefined : sections.has(word)) {
        return loadError(
          "duplicateSection",
          token.line,
          token.column,
          `the '${word}' section appears twice in one operator`,
        );
      }
      if (word === "cost") {
        const value = this.#cost();
        if (value instanceof LoadError) return value;
        cost = value;
      } else {
        const terms = this.#terms();
        if (terms instanceof LoadError) return terms;
        sections.set(word, terms);
      }
    }

    const schema = OperatorSchema.create({
      name: nameToken.name,
      parameters,
      preconditions: sections.get("needs"),
      addList: sections.get("adds"),
      deleteList: sections.get("drops"),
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

  /** A goal clause after its `?-`: `.` for the empty goal, or terms and then `.`. */
  #goal(name: string | undefined, at: Token): GoalClause | LoadError {
    const conditions: Fact[] = [];
    const first = this.#peek();
    if (first instanceof LoadError) return first;
    if (first.kind === "period") {
      this.#next();
    } else {
      for (;;) {
        const term = this.#term();
        if (term instanceof LoadError) return term;
        conditions.push(term);
        const token = this.#next();
        if (token instanceof LoadError) return token;
        if (token.kind === "period") break;
        if (token.kind !== "comma") return unexpected(token, "',' or '.'");
      }
    }
    return { name, goal: Goal.of(conditions), line: at.line, column: at.column };
  }
}
