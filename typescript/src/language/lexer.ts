// The lexer: code points in, one token at a time out, on demand.
//
// Every rule here is pinned by `docs/designs/language.md`, "Lexical Rules". The lexer iterates
// Unicode code points, never UTF-16 code units, so columns and string contents agree across
// implementations; an unpaired surrogate counts as one code point. It runs only when the parser
// asks for the next token, so a lexical error later in the text can never preempt a syntax error
// earlier in it. Each error that comes from a token's own text is returned when that token is
// read, before the parser decides whether the token belongs where it stands.

import type { Relation, Sign } from "../planner/numbers.ts";
import { Constant, type StringConstant } from "../unification/term.ts";
import { LoadError, loadError } from "./error.ts";

/** A reserved word of the language, matched exactly and case-sensitively. */
export type ReservedWord =
  | "operator"
  | "cost"
  | "needs"
  | "adds"
  | "drops"
  | "limit"
  | "per"
  | "true"
  | "false";

/**
 * The reserved words: none may be a functor, a variable name, an operator name, or a goal name,
 * and only `true` and `false` may be an argument (as the boolean constants). Quote one to write it
 * as a string constant: `"cost"`.
 */
export const RESERVED_WORDS: ReadonlyArray<ReservedWord> = Object.freeze([
  "operator",
  "cost",
  "needs",
  "adds",
  "drops",
  "limit",
  "per",
  "true",
  "false",
] as const);

const RESERVED: ReadonlySet<string> = new Set(RESERVED_WORDS);

/**
 * Whether `text` is one of the {@link RESERVED_WORDS}.
 *
 * @internal Not re-exported from the package barrel; for use inside the language layer only.
 */
export function isReservedWord(text: string): text is ReservedWord {
  return RESERVED.has(text);
}

/**
 * The code points a blank string consists of: the 25 with the Unicode `White_Space` property, as
 * `docs/designs/language.md`, "Strings", lists them. Fixed here rather than read from the
 * runtime's Unicode tables, so the rule is the same in every implementation and every version.
 *
 * @internal Not re-exported from the package barrel; for use inside the language layer only.
 */
export const BLANK_CODE_POINTS: ReadonlyArray<number> = Object.freeze([
  0x0009, 0x000a, 0x000b, 0x000c, 0x000d, 0x0020, 0x0085, 0x00a0, 0x1680, 0x2000, 0x2001, 0x2002,
  0x2003, 0x2004, 0x2005, 0x2006, 0x2007, 0x2008, 0x2009, 0x200a, 0x2028, 0x2029, 0x202f, 0x205f,
  0x3000,
]);

const BLANK: ReadonlySet<number> = new Set(BLANK_CODE_POINTS);

/**
 * Whether `text` is blank: empty, or only code points on {@link BLANK_CODE_POINTS}. A quoted
 * string that is blank, judged after its escapes are read, fails to load (`blankString`).
 *
 * @internal Not re-exported from the package barrel; for use inside the language layer only.
 */
export function isBlankString(text: string): boolean {
  for (const c of text) {
    if (!BLANK.has(c.codePointAt(0) ?? -1)) return false;
  }
  return true;
}

/**
 * What a token is, with the value it carries.
 *
 * @internal Not re-exported from the package barrel; for use inside the language layer only.
 */
export type TokenKind =
  /** An identifier that is not a reserved word. */
  | { readonly kind: "identifier"; readonly name: string }
  /** A reserved word. */
  | { readonly kind: "keyword"; readonly word: ReservedWord }
  /** `?name`, holding the name without the `?`. */
  | { readonly kind: "variable"; readonly name: string }
  /** A number with neither a fraction nor an exponent, within 64 signed bits. */
  | { readonly kind: "integer"; readonly value: bigint }
  /** Any other number: finite by construction. */
  | { readonly kind: "double"; readonly value: number }
  /** A quoted string's value, non-blank by construction ({@link isBlankString}). */
  | { readonly kind: "string"; readonly value: StringConstant }
  /** `+` or `-` directly after an operand ({@link Lexer.readOperand}). */
  | { readonly kind: "sign"; readonly sign: Sign }
  /** `<`, `<=`, `>` or `>=`. */
  | { readonly kind: "relation"; readonly relation: Relation }
  /** `?-`, punctuation, or the end of the text. */
  | { readonly kind: "query" | "leftParen" | "rightParen" | "comma" | "period" | "end" };

/**
 * A token and the 1-based position of its first code point.
 *
 * @internal Not re-exported from the package barrel; for use inside the language layer only.
 */
export type Token = TokenKind & { readonly line: number; readonly column: number };

/**
 * How a token reads in an error message.
 *
 * @internal Not re-exported from the package barrel; for use inside the language layer only.
 */
export function describeToken(token: TokenKind): string {
  switch (token.kind) {
    case "identifier":
      return `identifier '${token.name}'`;
    case "keyword":
      return `reserved word '${token.word}'`;
    case "variable":
      return `variable '?${token.name}'`;
    case "integer":
      return `number '${token.value}'`;
    case "double":
      return `number '${token.value}'`;
    case "string":
      return `string ${JSON.stringify(token.value.value)}`;
    case "sign":
      return `'${token.sign}'`;
    case "relation":
      return `'${token.relation}'`;
    case "query":
      return "'?-'";
    case "leftParen":
      return "'('";
    case "rightParen":
      return "')'";
    case "comma":
      return "','";
    case "period":
      return "'.'";
    case "end":
      return "the end of the text";
  }
}

function isAsciiLetter(c: string | undefined): boolean {
  if (c === undefined || c.length !== 1) return false;
  const code = c.charCodeAt(0);
  return (code >= 0x61 && code <= 0x7a) || (code >= 0x41 && code <= 0x5a);
}

function isAsciiDigit(c: string | undefined): boolean {
  if (c === undefined || c.length !== 1) return false;
  const code = c.charCodeAt(0);
  return code >= 0x30 && code <= 0x39;
}

function isWordPart(c: string | undefined): boolean {
  return isAsciiLetter(c) || isAsciiDigit(c) || c === "_";
}

const PUNCTUATION: ReadonlyMap<string, TokenKind> = new Map<string, TokenKind>([
  ["(", { kind: "leftParen" }],
  [")", { kind: "rightParen" }],
  [",", { kind: "comma" }],
  [".", { kind: "period" }],
]);

const I64_MIN = -(2n ** 63n);
const I64_MAX = 2n ** 63n - 1n;

/** `U+00E9`-style notation for an error message. */
function codePointName(c: string): string {
  const code = c.codePointAt(0) ?? 0;
  return `U+${code.toString(16).toUpperCase().padStart(4, "0")}`;
}

function unexpectedCharacter(c: string, line: number, column: number): LoadError {
  return loadError(
    "unexpectedCharacter",
    line,
    column,
    `unexpected character ${JSON.stringify(c)} (${codePointName(c)})`,
  );
}

/**
 * The on-demand lexer over one text.
 *
 * @internal Not re-exported from the package barrel; for use inside the language layer only.
 */
export class Lexer {
  // One element per code point: a string's iterator yields a surrogate pair as one element and
  // an unpaired surrogate as one element of its own.
  readonly #chars: ReadonlyArray<string>;
  #index: number;
  #line = 1;
  #column = 1;
  #afterOperand = false;

  /** Starts lexing `text`. A single leading U+FEFF is skipped and occupies no column. */
  constructor(text: string) {
    this.#chars = Array.from(text);
    this.#index = this.#chars[0] === "﻿" ? 1 : 0;
  }

  #peek(offset: number): string | undefined {
    return this.#chars[this.#index + offset];
  }

  #bump(): string | undefined {
    const c = this.#chars[this.#index];
    if (c === undefined) return undefined;
    this.#index++;
    if (c === "\n") {
      this.#line++;
      this.#column = 1;
    } else {
      this.#column++;
    }
    return c;
  }

  /**
   * Says that the token just read is an operand: a variable or a number that stands as an argument
   * or in a comparison. A `+` or `-` that begins the next token is then a sign. Only the parser
   * knows this, because a parameter or a cost is written the same way.
   */
  readOperand(): void {
    this.#afterOperand = true;
  }

  /** Lexes the next token, or returns the first lexical error at or after the current point. */
  next(): Token | LoadError {
    this.#skipWhitespaceAndComments();
    const afterOperand = this.#afterOperand;
    this.#afterOperand = false;
    const line = this.#line;
    const column = this.#column;
    const c = this.#peek(0);
    if (c === undefined) return { kind: "end", line, column };

    let kind: TokenKind | LoadError;
    if (afterOperand && (c === "+" || c === "-")) {
      this.#bump();
      kind = { kind: "sign", sign: c };
    } else if (c === "<" || c === ">") {
      this.#bump();
      const orEqual = this.#peek(0) === "=";
      if (orEqual) this.#bump();
      kind = { kind: "relation", relation: orEqual ? `${c}=` : c };
    } else if (isAsciiLetter(c)) {
      const word = this.#word();
      kind = isReservedWord(word) ? { kind: "keyword", word } : { kind: "identifier", name: word };
    } else if (isAsciiDigit(c) || (c === "-" && isAsciiDigit(this.#peek(1)))) {
      kind = this.#number(line, column);
    } else if (c === "?") {
      kind = this.#queryOrVariable(line, column);
    } else if (c === '"') {
      kind = this.#string(line, column);
    } else if (c === ":" && this.#peek(1) === "-") {
      return loadError(
        "rulesNotSupported",
        line,
        column,
        "':-' is reserved for a future rule form; rules are not supported",
      );
    } else {
      const punctuation = PUNCTUATION.get(c);
      if (punctuation === undefined) return unexpectedCharacter(c, line, column);
      this.#bump();
      kind = punctuation;
    }
    if (kind instanceof LoadError) return kind;
    return { ...kind, line, column };
  }

  #skipWhitespaceAndComments(): void {
    for (;;) {
      const c = this.#peek(0);
      if (c === " " || c === "\t" || c === "\r" || c === "\n") {
        this.#bump();
      } else if (c === "/" && this.#peek(1) === "/") {
        while (this.#peek(0) !== undefined && this.#peek(0) !== "\n") this.#bump();
      } else {
        return;
      }
    }
  }

  /** The longest run of ASCII letters, ASCII digits, and `_` from here. */
  #word(): string {
    const start = this.#index;
    while (isWordPart(this.#peek(0))) this.#bump();
    return this.#chars.slice(start, this.#index).join("");
  }

  #queryOrVariable(line: number, column: number): TokenKind | LoadError {
    const next = this.#peek(1);
    if (next === "-") {
      this.#bump();
      this.#bump();
      return { kind: "query" };
    }
    if (!isAsciiLetter(next)) return unexpectedCharacter("?", line, column);
    this.#bump();
    const name = this.#word();
    if (isReservedWord(name)) {
      return loadError(
        "reservedWord",
        line,
        column,
        `'${name}' is a reserved word and cannot name a variable`,
      );
    }
    return { kind: "variable", name };
  }

  #digits(): void {
    while (isAsciiDigit(this.#peek(0))) this.#bump();
  }

  /** A number, from its first code point (a digit, or a `-` the caller saw a digit after). */
  #number(line: number, column: number): TokenKind | LoadError {
    const start = this.#index;
    if (this.#peek(0) === "-") this.#bump();
    this.#digits();

    let isDouble = false;
    // A fraction only when a digit follows the `.`; otherwise the `.` ends the clause.
    if (this.#peek(0) === "." && isAsciiDigit(this.#peek(1))) {
      isDouble = true;
      this.#bump();
      this.#digits();
    }
    // An exponent only when complete: `E` or `e`, an optional sign, at least one digit.
    const e = this.#peek(0);
    if (e === "E" || e === "e") {
      const sign = this.#peek(1) === "+" || this.#peek(1) === "-" ? 1 : 0;
      if (isAsciiDigit(this.#peek(1 + sign))) {
        isDouble = true;
        for (let i = 0; i <= sign; i++) this.#bump();
        this.#digits();
      }
    }
    const text = this.#chars.slice(start, this.#index).join("");
    // No run-on into a name, checked before the value.
    const after = this.#peek(0);
    if (isAsciiLetter(after) || after === "_") {
      return loadError(
        "malformedNumber",
        line,
        column,
        `the number '${text}' runs directly into a name`,
      );
    }

    if (isDouble) {
      // ECMAScript's string-to-number conversion rounds to the nearest double, ties to even; an
      // overflow converts to an infinity and an underflow to zero.
      const value = Number(text);
      if (!Number.isFinite(value)) {
        return loadError(
          "numberOutOfRange",
          line,
          column,
          `the number '${text}' is too large for a double`,
        );
      }
      return { kind: "double", value };
    }
    // At most 19 significant digits fit in 64 signed bits; a longer run is out of range without
    // converting it.
    const significant = text.replace(/^-?0*/, "");
    const value = significant.length > 19 ? undefined : BigInt(text);
    if (value === undefined || value < I64_MIN || value > I64_MAX) {
      return loadError(
        "integerOutOfRange",
        line,
        column,
        `the integer '${text}' does not fit in 64 signed bits`,
      );
    }
    return { kind: "integer", value };
  }

  /** A quoted string: its extent, then its escapes, then its value. */
  #string(line: number, column: number): TokenKind | LoadError {
    this.#bump();
    const parts: string[] = [];
    let invalidEscape: { line: number; column: number; escaped: string } | undefined;
    for (;;) {
      const at = { line: this.#line, column: this.#column };
      const c = this.#bump();
      if (c === undefined) {
        return loadError("unterminatedString", line, column, "the text ends inside this string");
      }
      // A string closes on the line it opens on, so a line feed ends the extent, even right
      // after a backslash. The extent is decided before any escape is read.
      if (c === "\n") {
        return loadError(
          "unterminatedString",
          line,
          column,
          "the line ends inside this string (write a line feed as '\\n')",
        );
      }
      if (c === '"') break;
      if (c === "\\") {
        // A backslash takes the code point after it. If the text ends right after the
        // backslash, the next turn of the loop reports the unterminated string; a line feed
        // after it is left for the next turn too, which reports the same.
        if (this.#peek(0) === "\n") continue;
        const escaped = this.#bump();
        if (escaped === '"' || escaped === "\\") parts.push(escaped);
        else if (escaped === "n") parts.push("\n");
        else if (escaped !== undefined) invalidEscape ??= { ...at, escaped };
        continue;
      }
      parts.push(c);
    }
    if (invalidEscape !== undefined) {
      return loadError(
        "invalidEscape",
        invalidEscape.line,
        invalidEscape.column,
        `'\\${invalidEscape.escaped}' is not an escape; only '\\"', '\\\\', and '\\n' are`,
      );
    }
    const text = parts.join("");
    // `Constant.string` rejects exactly the blank list (Unicode `White_Space`), so a string the
    // language's own check passes always builds; were a runtime's tables ever to differ, the
    // string would still fail as a value, never a throw.
    const value = isBlankString(text) ? undefined : Constant.string(text);
    if (value === undefined || !value.ok) {
      return loadError(
        "blankString",
        line,
        column,
        "a string must not be empty or whitespace only",
      );
    }
    return { kind: "string", value: value.value };
  }
}
