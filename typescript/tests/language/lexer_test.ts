// The lexical rules of `docs/designs/language.md`, "Lexical Rules", executed against the lexer:
// the TypeScript mirror of the Rust spike (task 2.2 of the `domain-language` change). The period
// versus decimal rule, exponents, a number running into a name, `?-` versus `?name`, `:-`, `//`,
// the leading U+FEFF, and code-point columns.

import { test } from "node:test";
import assert from "node:assert/strict";
import { LoadError } from "../../src/language/error.ts";
import { BLANK_CODE_POINTS, Lexer, type Token } from "../../src/language/lexer.ts";

/** A token as a short string: `f`, `kw:cost`, `?tree`, `int:4`, `dbl:4.5`, `str:"x"`, `(`, ... */
function show(token: Token): string {
  switch (token.kind) {
    case "identifier":
      return token.name;
    case "keyword":
      return `kw:${token.word}`;
    case "variable":
      return `?${token.name}`;
    case "integer":
      return `int:${token.value}`;
    case "double":
      return `dbl:${token.value}`;
    case "string":
      return `str:${JSON.stringify(token.value.value)}`;
    case "sign":
      return `sign:${token.sign}`;
    case "relation":
      return token.relation;
    case "query":
      return "?-";
    case "leftParen":
      return "(";
    case "rightParen":
      return ")";
    case "comma":
      return ",";
    case "period":
      return ".";
    case "end":
      return "end";
  }
}

/** Every token of `text` up to and including the end, with positions, or the first error. */
function lex(text: string): Array<[string, number, number]> | LoadError {
  const lexer = new Lexer(text);
  const tokens: Array<[string, number, number]> = [];
  for (;;) {
    const token = lexer.next();
    if (token instanceof LoadError) return token;
    tokens.push([show(token), token.line, token.column]);
    if (token.kind === "end") return tokens;
  }
}

function kinds(text: string): string[] {
  const tokens = lex(text);
  if (tokens instanceof LoadError) assert.fail(`${JSON.stringify(text)} failed to lex: ${tokens}`);
  return tokens.map(([kind]) => kind);
}

function error(text: string): [string, number, number] {
  const tokens = lex(text);
  if (!(tokens instanceof LoadError)) {
    assert.fail(`${JSON.stringify(text)} lexed without error: ${JSON.stringify(tokens)}`);
  }
  return [tokens.kind, tokens.line, tokens.column];
}

// --- The period-versus-decimal rule -------------------------------------------------------

test("lexer/a period after an integer cost ends the clause", () => {
  assert.deepEqual(kinds("cost 4."), ["kw:cost", "int:4", ".", "end"]);
});

test("lexer/a period after a decimal cost ends the clause", () => {
  assert.deepEqual(kinds("cost 4.5."), ["kw:cost", "dbl:4.5", ".", "end"]);
});

test("lexer/two clauses need no whitespace after a period", () => {
  assert.deepEqual(kinds("f(1).g(2)."), [
    "f",
    "(",
    "int:1",
    ")",
    ".",
    "g",
    "(",
    "int:2",
    ")",
    ".",
    "end",
  ]);
});

test("lexer/a period not followed by a digit ends the number even before an exponent", () => {
  assert.deepEqual(kinds("1.e5"), ["int:1", ".", "e5", "end"]);
});

test("lexer/a period never starts a number, and only one fraction is taken", () => {
  assert.deepEqual(kinds(".5"), [".", "int:5", "end"]);
  assert.deepEqual(kinds("4.5.6"), ["dbl:4.5", ".", "int:6", "end"]);
});

// --- Exponents ----------------------------------------------------------------------------

test("lexer/a complete exponent in either case and with either sign makes a double", () => {
  assert.deepEqual(kinds("1E5"), ["dbl:100000", "end"]);
  assert.deepEqual(kinds("1e5"), ["dbl:100000", "end"]);
  assert.deepEqual(kinds("1E+17"), ["dbl:100000000000000000", "end"]);
  assert.deepEqual(kinds("2.5e-3"), ["dbl:0.0025", "end"]);
  assert.deepEqual(kinds("-1E-5"), ["dbl:-0.00001", "end"]);
});

test("lexer/an incomplete exponent is not taken and then runs into a name", () => {
  assert.deepEqual(error("2E"), ["malformedNumber", 1, 1]);
  assert.deepEqual(error("2E+"), ["malformedNumber", 1, 1]);
  assert.deepEqual(error("2e-x"), ["malformedNumber", 1, 1]);
});

// --- A number may not run into a name -----------------------------------------------------

test("lexer/a number running into a letter or underscore is malformed at its first code point", () => {
  assert.deepEqual(error("count(logs, 3rd)"), ["malformedNumber", 1, 13]);
  assert.deepEqual(error("x -3rd"), ["malformedNumber", 1, 3]);
  assert.deepEqual(error("3_"), ["malformedNumber", 1, 1]);
  assert.deepEqual(error("4.5x"), ["malformedNumber", 1, 1]);
  assert.deepEqual(error("1E5e"), ["malformedNumber", 1, 1]);
});

test("lexer/a number may be followed directly by punctuation", () => {
  assert.deepEqual(kinds("3)"), ["int:3", ")", "end"]);
  assert.deepEqual(kinds("3,"), ["int:3", ",", "end"]);
});

// --- Number typing ------------------------------------------------------------------------

test("lexer/integers are 64-bit bigints, with leading zeros and a sign", () => {
  assert.deepEqual(kinds("007"), ["int:7", "end"]);
  assert.deepEqual(kinds("-0"), ["int:0", "end"]);
  assert.deepEqual(kinds("-007"), ["int:-7", "end"]);
  assert.deepEqual(kinds("-9223372036854775808 9223372036854775807"), [
    "int:-9223372036854775808",
    "int:9223372036854775807",
    "end",
  ]);
  assert.deepEqual(kinds("000000000000000000000000001"), ["int:1", "end"]);
  const token = new Lexer("9007199254740993").next();
  assert.ok(!(token instanceof LoadError) && token.kind === "integer");
  assert.equal(token.value, 9007199254740993n, "an integer beyond 2^53 keeps every digit");
});

test("lexer/an integer outside 64 signed bits is out of range at its first code point", () => {
  assert.deepEqual(error("9223372036854775808"), ["integerOutOfRange", 1, 1]);
  assert.deepEqual(error("x -9223372036854775809"), ["integerOutOfRange", 1, 3]);
  assert.deepEqual(error(`x ${"9".repeat(10_000)}`), ["integerOutOfRange", 1, 3]);
});

test("lexer/a double converting to an infinity is out of range", () => {
  assert.deepEqual(error("1E309"), ["numberOutOfRange", 1, 1]);
  assert.deepEqual(error("x -1E309"), ["numberOutOfRange", 1, 3]);
});

test("lexer/a double underflowing to zero is not an error", () => {
  assert.deepEqual(kinds("1E-400"), ["dbl:0", "end"]);
  assert.deepEqual(kinds("-0.0"), ["dbl:0", "end"]);
  assert.deepEqual(kinds("-1E-400"), ["dbl:0", "end"]);
});

test("lexer/doubles round to nearest", () => {
  assert.deepEqual(kinds("0.1"), ["dbl:0.1", "end"]);
  assert.deepEqual(kinds("1.7976931348623157E+308"), [`dbl:${Number.MAX_VALUE}`, "end"]);
  assert.deepEqual(kinds("5E-324"), ["dbl:5e-324", "end"]);
});

// --- `-`, `?`, `:`, `/` -------------------------------------------------------------------

test("lexer/a minus must start a number", () => {
  assert.deepEqual(error("-x"), ["unexpectedCharacter", 1, 1]);
  assert.deepEqual(error("- 1"), ["unexpectedCharacter", 1, 1]);
  assert.deepEqual(error("-"), ["unexpectedCharacter", 1, 1]);
});

test("lexer/a question mark is the query token or a variable", () => {
  assert.deepEqual(kinds("?-"), ["?-", "end"]);
  assert.deepEqual(kinds("?-x"), ["?-", "x", "end"]);
  assert.deepEqual(kinds("?tree"), ["?tree", "end"]);
  assert.deepEqual(kinds("?the_log2"), ["?the_log2", "end"]);
  assert.deepEqual(error("? x"), ["unexpectedCharacter", 1, 1]);
  assert.deepEqual(error("?_x"), ["unexpectedCharacter", 1, 1]);
  assert.deepEqual(error("?1"), ["unexpectedCharacter", 1, 1]);
  assert.deepEqual(error("?"), ["unexpectedCharacter", 1, 1]);
});

test("lexer/colon minus is rulesNotSupported at the colon", () => {
  assert.deepEqual(error("canChop(?t) :- mature(?t)"), ["rulesNotSupported", 1, 13]);
  assert.deepEqual(error(":x"), ["unexpectedCharacter", 1, 1]);
  assert.deepEqual(error(":"), ["unexpectedCharacter", 1, 1]);
});

test("lexer/two slashes begin a comment and one is unexpected", () => {
  assert.deepEqual(kinds('a // b ; :- "\nc'), ["a", "c", "end"]);
  assert.deepEqual(kinds("a // last comment, no line feed"), ["a", "end"]);
  assert.deepEqual(error("a / b"), ["unexpectedCharacter", 1, 3]);
});

// --- Identifiers and reserved words -------------------------------------------------------

test("lexer/identifiers are ASCII and end at the first other code point", () => {
  assert.deepEqual(kinds("fire_wood log_1 X9"), ["fire_wood", "log_1", "X9", "end"]);
  // `café`: the identifier is `caf`, and `é` is then an unexpected character.
  const lexer = new Lexer("café");
  const first = lexer.next();
  assert.ok(!(first instanceof LoadError));
  assert.equal(show(first), "caf");
  const second = lexer.next();
  assert.ok(second instanceof LoadError);
  assert.deepEqual([second.kind, second.column], ["unexpectedCharacter", 4]);
});

test("lexer/an underscore or a non-ASCII letter cannot begin a token", () => {
  assert.deepEqual(error("_x"), ["unexpectedCharacter", 1, 1]);
  assert.deepEqual(error("é"), ["unexpectedCharacter", 1, 1]);
  assert.deepEqual(error(";"), ["unexpectedCharacter", 1, 1]);
});

test("lexer/reserved words match exactly and case-sensitively", () => {
  assert.deepEqual(kinds("operator cost needs adds drops true false"), [
    "kw:operator",
    "kw:cost",
    "kw:needs",
    "kw:adds",
    "kw:drops",
    "kw:true",
    "kw:false",
    "end",
  ]);
  assert.deepEqual(kinds("Cost costs TRUE operators"), [
    "Cost",
    "costs",
    "TRUE",
    "operators",
    "end",
  ]);
});

test("lexer/a variable named by a reserved word is reservedWord at the question mark", () => {
  assert.deepEqual(error("f(?cost)"), ["reservedWord", 1, 3]);
  assert.deepEqual(error("?true"), ["reservedWord", 1, 1]);
  assert.deepEqual(kinds("?costs"), ["?costs", "end"]);
});

// --- Whitespace ---------------------------------------------------------------------------

test("lexer/whitespace is space, tab, carriage return, and line feed only", () => {
  assert.deepEqual(kinds(" \t\r\n a"), ["a", "end"]);
  for (const other of ["\u00A0", "\u000C", "\u000B", "\u2003", "\u0085"]) {
    assert.deepEqual(error(`a${other}b`), ["unexpectedCharacter", 1, 2], JSON.stringify(other));
  }
});

// --- Positions ----------------------------------------------------------------------------

test("lexer/a token is positioned at its first code point", () => {
  assert.deepEqual(lex("at( agent ,\n  camp )"), [
    ["at", 1, 1],
    ["(", 1, 3],
    ["agent", 1, 5],
    [",", 1, 11],
    ["camp", 2, 3],
    [")", 2, 8],
    ["end", 2, 9],
  ]);
});

test("lexer/columns count code points, so a non-BMP character is one column", () => {
  // U+1F332 is one code point, two UTF-16 code units, and four UTF-8 bytes.
  assert.deepEqual(error('label(tree, "🌲"; x)'), ["unexpectedCharacter", 1, 16]);
  assert.deepEqual(error('"é" ;'), ["unexpectedCharacter", 1, 5]);
  assert.deepEqual(error("🌲"), ["unexpectedCharacter", 1, 1]);
  assert.deepEqual(error("a 🌲"), ["unexpectedCharacter", 1, 3]);
});

test("lexer/an unpaired surrogate counts as one code point", () => {
  // A UTF-8 file cannot hold one, but a JavaScript string can.
  assert.deepEqual(error("a \uD800;"), ["unexpectedCharacter", 1, 3]);
  assert.deepEqual(error('"\uDC00x" ;'), ["unexpectedCharacter", 1, 6]);
  assert.deepEqual(error('"\uD800\uD800" ;'), ["unexpectedCharacter", 1, 6]);
  assert.deepEqual(kinds('"\uD800x"'), [`str:${JSON.stringify("\uD800x")}`, "end"]);
});

test("lexer/a carriage return is one column and never a line break", () => {
  assert.deepEqual(error("a\r\nb\r\nc\r;"), ["unexpectedCharacter", 3, 3]);
  assert.deepEqual(error("a\r;"), ["unexpectedCharacter", 1, 3]);
});

test("lexer/a tab is one column", () => {
  assert.deepEqual(error("\t\t;"), ["unexpectedCharacter", 1, 3]);
});

test("lexer/a single leading BOM is skipped and occupies no column", () => {
  assert.deepEqual(lex("\uFEFFa"), [
    ["a", 1, 1],
    ["end", 1, 2],
  ]);
  assert.deepEqual(error("\uFEFFat(agent; camp)"), ["unexpectedCharacter", 1, 9]);
  assert.deepEqual(lex("\uFEFF"), [["end", 1, 1]]);
});

test("lexer/a BOM anywhere else is an unexpected character", () => {
  assert.deepEqual(error("\uFEFF\uFEFFa"), ["unexpectedCharacter", 1, 1]);
  assert.deepEqual(error("a \uFEFF"), ["unexpectedCharacter", 1, 3]);
  // Inside a string or a comment it is an ordinary code point.
  assert.deepEqual(kinds('"\uFEFFx"'), [`str:${JSON.stringify("\uFEFFx")}`, "end"]);
  assert.deepEqual(kinds("// \uFEFF\na"), ["a", "end"]);
});

test("lexer/the end of the text is where the next code point would be", () => {
  assert.deepEqual(lex(""), [["end", 1, 1]]);
  assert.deepEqual(lex("a\n"), [
    ["a", 1, 1],
    ["end", 2, 1],
  ]);
  assert.deepEqual(lex("ab"), [
    ["ab", 1, 1],
    ["end", 1, 3],
  ]);
  assert.deepEqual(lex("a\r\n"), [
    ["a", 1, 1],
    ["end", 2, 1],
  ]);
  assert.deepEqual(lex('"🌲🌲"'), [
    [`str:${JSON.stringify("🌲🌲")}`, 1, 1],
    ["end", 1, 5],
  ]);
});

// --- Strings ------------------------------------------------------------------------------

test("lexer/a string takes its text as it stands except three escapes", () => {
  assert.deepEqual(kinds('"Old Tom"'), ['str:"Old Tom"', "end"]);
  assert.deepEqual(kinds('"say \\"hi\\" \\\\ bye"'), [
    `str:${JSON.stringify('say "hi" \\ bye')}`,
    "end",
  ]);
  assert.deepEqual(kinds('"C:\\\\plant\\\\"'), [`str:${JSON.stringify("C:\\plant\\")}`, "end"]);
  assert.deepEqual(kinds('"// not a comment, ?x :- f(g)."'), [
    'str:"// not a comment, ?x :- f(g)."',
    "end",
  ]);
  assert.deepEqual(kinds('"0042"'), ['str:"0042"', "end"]);
});

test("lexer/\\n is an escape for a line feed", () => {
  assert.deepEqual(kinds('"Keep out.\\nNo chopping."'), [
    `str:${JSON.stringify("Keep out.\nNo chopping.")}`,
    "end",
  ]);
  // An escaped backslash before an n is a backslash and an n, not a line feed.
  assert.deepEqual(kinds('"a\\\\nb"'), [`str:${JSON.stringify("a\\nb")}`, "end"]);
  assert.deepEqual(kinds('"\\n\\nx"'), [`str:${JSON.stringify("\n\nx")}`, "end"]);
});

test("lexer/a raw tab or carriage return stays in a string's value", () => {
  assert.deepEqual(kinds('"a\tb\rc"'), [`str:${JSON.stringify("a\tb\rc")}`, "end"]);
  assert.deepEqual(kinds('"a\r"'), [`str:${JSON.stringify("a\r")}`, "end"]);
});

test("lexer/an unknown escape is invalid at the backslash", () => {
  assert.deepEqual(error('note(sign, "Keep out\\tNo chopping")'), ["invalidEscape", 1, 21]);
  assert.deepEqual(error('"\\t"'), ["invalidEscape", 1, 2]);
  assert.deepEqual(error('"\\r"'), ["invalidEscape", 1, 2]);
  assert.deepEqual(error('"\\N"'), ["invalidEscape", 1, 2]);
  // The first invalid escape is reported.
  assert.deepEqual(error('"ok \\\\ \\a \\b"'), ["invalidEscape", 1, 8]);
  // A backslash before a non-BMP character is one escape at the backslash.
  assert.deepEqual(error('"🌲\\🌲"'), ["invalidEscape", 1, 3]);
});

test("lexer/an unterminated string is positioned at its opening quote", () => {
  assert.deepEqual(error('x "Old Tom).'), ["unterminatedString", 1, 3]);
  // An escaped quote never closes the string.
  assert.deepEqual(error('"abc\\"'), ["unterminatedString", 1, 1]);
  // A backslash at the very end has no code point to pair with.
  assert.deepEqual(error('"abc\\'), ["unterminatedString", 1, 1]);
  // The extent is checked before the escapes.
  assert.deepEqual(error('"bad \\t escape'), ["unterminatedString", 1, 1]);
});

test("lexer/a line feed ends a string's extent, even right after a backslash", () => {
  assert.deepEqual(error('x "Old\nTom"'), ["unterminatedString", 1, 3]);
  assert.deepEqual(error('name(guard, "Keep out.\nNo chopping.").'), ["unterminatedString", 1, 13]);
  // A carriage return line feed pair is caught at the line feed.
  assert.deepEqual(error('"Keep out.\r\nNo."'), ["unterminatedString", 1, 1]);
  // A backslash before the line feed does not escape it.
  assert.deepEqual(error('"abc\\\ndef"'), ["unterminatedString", 1, 1]);
  assert.deepEqual(error('y\n  "abc\\\n"'), ["unterminatedString", 2, 3]);
  // The extent is decided before the escapes: a bad escape earlier on the line does not win.
  assert.deepEqual(error('"a\\t\nb"'), ["unterminatedString", 1, 1]);
});

test("lexer/a blank string is positioned at its opening quote", () => {
  assert.deepEqual(error('x ""'), ["blankString", 1, 3]);
  assert.deepEqual(error('" \t "'), ["blankString", 1, 1]);
  assert.deepEqual(error('"\r"'), ["blankString", 1, 1]);
  // The blank check runs after the escapes are read.
  assert.deepEqual(error('"\\n"'), ["blankString", 1, 1]);
  assert.deepEqual(error('x " \\n\\n "'), ["blankString", 1, 3]);
  assert.deepEqual(kinds('" \\n a"'), [`str:${JSON.stringify(" \n a")}`, "end"]);
});

test("lexer/every code point on the blank list makes a blank string", () => {
  // `docs/designs/language.md`, Strings: a fixed list, not the runtime's Unicode tables.
  assert.equal(BLANK_CODE_POINTS.length, 25);
  for (const codePoint of BLANK_CODE_POINTS) {
    // A raw line feed ends the string's extent instead; `\n` is how a blank string holds one.
    if (codePoint === 0x000a) continue;
    assert.deepEqual(
      error(`"${String.fromCodePoint(codePoint)}"`),
      ["blankString", 1, 1],
      `U+${codePoint.toString(16)}`,
    );
  }
  const mixed = String.fromCodePoint(0x00a0, 0x0020, 0x3000, 0x0009);
  assert.deepEqual(error(`"${mixed}"`), ["blankString", 1, 1]);
});

test("lexer/code points off the blank list are not blank", () => {
  // Zero width space, the Mongolian vowel separator (White_Space before Unicode 6.3), and the
  // byte order mark look blank but are not on the list.
  for (const codePoint of [0x200b, 0x180e, 0xfeff]) {
    const text = String.fromCodePoint(codePoint);
    assert.deepEqual(kinds(`"${text}"`), [`str:${JSON.stringify(text)}`, "end"]);
  }
});

test("lexer/the blank list is exactly the runtime's White_Space", () => {
  // The list is fixed in the design; this shows `Constant.string`, which tests
  // `\p{White_Space}`, agrees with it on this runtime, so the lexer's own check is the only one
  // that ever rejects a string.
  const listed = new Set(BLANK_CODE_POINTS);
  for (let codePoint = 0; codePoint <= 0x10ffff; codePoint++) {
    if (codePoint >= 0xd800 && codePoint <= 0xdfff) continue;
    const whiteSpace = /^\p{White_Space}$/u.test(String.fromCodePoint(codePoint));
    if (whiteSpace !== listed.has(codePoint)) {
      assert.fail(`U+${codePoint.toString(16)}: White_Space ${whiteSpace}, listed ${!whiteSpace}`);
    }
  }
});

test("lexer/relations are the longest match, wherever they stand", () => {
  assert.deepEqual(kinds("< <= > >= ?x<=-1 >?y"), [
    "<",
    "<=",
    ">",
    ">=",
    "?x",
    "<=",
    "int:-1",
    ">",
    "?y",
    "end",
  ]);
  assert.deepEqual(error("="), ["unexpectedCharacter", 1, 1]);
  assert.deepEqual(error("< ="), ["unexpectedCharacter", 1, 3]);
});

test("lexer/plus and minus are signs only in the token after an operand", () => {
  assert.deepEqual(kinds("?x -1"), ["?x", "int:-1", "end"]);
  assert.deepEqual(error("?x + 1"), ["unexpectedCharacter", 1, 4]);

  const lexer = new Lexer("?x // why\n -1 -2");
  const next = (): string => {
    const token = lexer.next();
    return token instanceof LoadError ? token.kind : show(token);
  };
  assert.equal(next(), "?x");
  lexer.readOperand();
  assert.equal(next(), "sign:-");
  assert.equal(next(), "int:1");
  assert.equal(next(), "int:-2");
  assert.equal(next(), "end");
});

test("lexer/non-ASCII text in a string is taken as it stands", () => {
  assert.deepEqual(kinds('"café 🌲"'), [`str:${JSON.stringify("café 🌲")}`, "end"]);
});
