// Recursive-descent parser for the corpus's compact term syntax (`corpus/FORMAT.md`):
//
//   term     := functor [ "(" arg { "," arg } ")" ]     // zero-arity: bare functor
//   arg      := variable | constant
//   variable := "?" identifier
//   constant := identifier (string) | integer (long) | decimal (double) | "true" | "false" (bool)
//
// Terms are flat, so `f(g(x))` is a parse error, never a smaller term tree. Positions are
// 0-based code-point indices, matching the Rust port.
//
// Integer literals: the library's `Constant.long` accepts any bigint, but the Rust and .NET
// corpus parsers are 64-bit. To accept exactly the corpus files the other ports accept, an
// integer literal outside the signed 64-bit range is a lexical error here. Integers are parsed
// from the source text with BigInt, never through Number, so no precision is lost.

import {
  Constant,
  err,
  Fact,
  type GroundFact,
  isVariable,
  ok,
  type Result,
} from "../../src/unification/mod.ts";
import { type Term, Variable } from "../../src/unification/mod.ts";
import { TermParseError } from "./error.ts";

const MIN_LONG = -(2n ** 63n);
const MAX_LONG = 2n ** 63n - 1n;

const ALPHABETIC = /^\p{Alphabetic}$/u;
const ALPHANUMERIC = /^[\p{Alphabetic}\p{N}]$/u;
const WHITESPACE = /^\p{White_Space}$/u;

/** Parses `input` into a {@link Fact}, variables allowed. */
export function parseFact(input: string): Result<Fact, TermParseError> {
  const parsed = parseWhole(input);
  return parsed.ok ? ok(parsed.value.fact) : parsed;
}

/**
 * Parses `input` into a {@link GroundFact}. Fails with the position of the offending `?variable`
 * when the parsed fact is not ground.
 */
export function parseGroundFact(input: string): Result<GroundFact, TermParseError> {
  const parsed = parseWhole(input);
  if (!parsed.ok) return parsed;
  const { fact, argumentPositions } = parsed.value;
  for (let i = 0; i < fact.args.length; i++) {
    const argument = fact.args[i];
    if (isVariable(argument)) {
      return err(
        new TermParseError(
          input,
          argumentPositions[i],
          `a ground argument, found variable '?${argument.name}'`,
        ),
      );
    }
  }
  const ground = fact.toGround();
  if (ground === undefined) throw new Error("Planner bug: a fact with no variables is not ground");
  return ok(ground);
}

interface Parsed {
  readonly fact: Fact;
  readonly argumentPositions: ReadonlyArray<number>;
}

function parseWhole(input: string): Result<Parsed, TermParseError> {
  const parser = new Parser(input);
  const result = parser.term();
  if (!result.ok) return result;
  parser.skipWhitespace();
  if (!parser.atEnd()) return err(new TermParseError(input, parser.position, "end of input"));
  return result;
}

class Parser {
  readonly #input: string;
  readonly #chars: string[];
  position = 0;

  constructor(input: string) {
    this.#input = input;
    this.#chars = Array.from(input);
  }

  atEnd(): boolean {
    return this.position >= this.#chars.length;
  }

  skipWhitespace(): void {
    while (!this.atEnd() && WHITESPACE.test(this.#chars[this.position])) this.position++;
  }

  #fail(position: number, expected: string): Result<never, TermParseError> {
    return err(new TermParseError(this.#input, position, expected));
  }

  #peek(): string | undefined {
    return this.#chars[this.position];
  }

  term(): Result<Parsed, TermParseError> {
    this.skipWhitespace();
    const functor = this.#identifier("a functor name");
    if (!functor.ok) return functor;

    if (this.#peek() !== "(") {
      return ok({ fact: makeFact(functor.value, []), argumentPositions: [] });
    }

    this.position++; // consume '('
    const args: Term[] = [];
    const argumentPositions: number[] = [];
    for (;;) {
      this.skipWhitespace();
      argumentPositions.push(this.position);
      const argument = this.#argument();
      if (!argument.ok) return argument;
      args.push(argument.value);
      this.skipWhitespace();

      const next = this.#peek();
      if (next === ",") {
        this.position++;
        continue;
      }
      if (next === ")") {
        this.position++;
        break;
      }
      return this.#fail(this.position, "',' or ')'");
    }
    return ok({ fact: makeFact(functor.value, args), argumentPositions });
  }

  #argument(): Result<Term, TermParseError> {
    const current = this.#peek();
    if (current === undefined) return this.#fail(this.position, "a variable or constant");

    if (current === "?") {
      this.position++;
      const name = this.#identifier("a variable name");
      if (!name.ok) return name;
      const variable = Variable.create(name.value);
      if (!variable.ok) throw new Error("Planner bug: identifier was blank");
      return ok(variable.value);
    }

    if (current === "-" || (current >= "0" && current <= "9")) return this.#number();

    if (ALPHABETIC.test(current)) {
      const identifier = this.#identifier("a constant");
      if (!identifier.ok) return identifier;
      if (this.#peek() === "(") {
        return this.#fail(
          this.position,
          "a flat argument (nested compound terms are not supported)",
        );
      }
      if (identifier.value === "true") return ok(Constant.bool(true));
      if (identifier.value === "false") return ok(Constant.bool(false));
      const constant = Constant.string(identifier.value);
      if (!constant.ok) throw new Error("Planner bug: identifier was blank");
      return ok(constant.value);
    }

    return this.#fail(this.position, "a variable or constant");
  }

  #isDigit(index: number): boolean {
    const c = this.#chars[index];
    return c !== undefined && c >= "0" && c <= "9";
  }

  #number(): Result<Term, TermParseError> {
    const start = this.position;
    if (this.#chars[this.position] === "-") this.position++;
    if (!this.#isDigit(this.position)) return this.#fail(this.position, "a digit");
    while (this.#isDigit(this.position)) this.position++;

    let isDecimal = false;
    if (this.#peek() === ".") {
      isDecimal = true;
      this.position++;
      if (!this.#isDigit(this.position)) {
        return this.#fail(this.position, "a digit after the decimal point");
      }
      while (this.#isDigit(this.position)) this.position++;
    }

    const text = this.#chars.slice(start, this.position).join("");
    if (isDecimal) {
      const constant = Constant.double(Number(text));
      if (!constant.ok) return this.#fail(start, `a finite decimal number, found '${text}'`);
      return ok(constant.value);
    }
    const value = BigInt(text);
    if (value < MIN_LONG || value > MAX_LONG) {
      return this.#fail(start, `an integer in the signed 64-bit range, found '${text}'`);
    }
    return ok(Constant.long(value));
  }

  #identifier(expected: string): Result<string, TermParseError> {
    const first = this.#peek();
    if (first === undefined || !ALPHABETIC.test(first)) return this.#fail(this.position, expected);
    const start = this.position;
    this.position++;
    while (!this.atEnd() && ALPHANUMERIC.test(this.#chars[this.position])) this.position++;
    return ok(this.#chars.slice(start, this.position).join(""));
  }
}

function makeFact(functor: string, args: ReadonlyArray<Term>): Fact {
  const fact = Fact.create(functor, args);
  if (!fact.ok) throw new Error("Planner bug: functor already validated non-empty");
  return fact.value;
}
