// Property tests for the language (`docs/designs/language.md`; the `domain-language` spec's
// "Arbitrary input never throws" and "Round trip"):
//
// - Loading any string, including one with unpaired UTF-16 surrogates, returns a document or a
//   failure value and never throws, and the errors obey their policy: a syntax failure holds one
//   error, a semantic failure is sorted and de-duplicated. Every loaded document writes, and its
//   text loads back to an equal document.
// - Over generated writable documents, write-then-load is the identity (costs included), and
//   writing the loaded document again gives the same text.
// - Writing any constructible document, writable or not, returns text or a failure value and
//   never throws.

import { test } from "node:test";
import assert from "node:assert/strict";
import fc from "fast-check";
import { State } from "../../src/fact_store/mod.ts";
import {
  Document,
  load,
  NamedGoal,
  RESERVED_WORDS,
  write,
  WriteError,
} from "../../src/language/mod.ts";
import {
  ActionCost,
  Comparison,
  Cost,
  Effect,
  Expression,
  Goal,
  Limit,
  type NumberConstant,
  OperatorSchema,
  type Relation,
  SchemaSet,
  type Sign,
} from "../../src/planner/mod.ts";
import {
  Constant,
  Fact,
  GroundFact,
  Renaming,
  type Term,
  Variable,
} from "../../src/unification/mod.ts";
import { unwrap } from "../helpers.ts";

// --- Arbitrary text -----------------------------------------------------------------------

/** Fragments that reach deep into the lexer and parser, including every lexical edge named. */
const FRAGMENTS: ReadonlyArray<string> = [
  ...RESERVED_WORDS,
  "limit 1 per ?x a(?x)",
  "limit 2 a(?x), B_1(?x)",
  "?-",
  "?x",
  "?cost",
  "?",
  "-",
  ":-",
  ":",
  "//",
  "/",
  "(",
  ")",
  ",",
  ".",
  '"',
  "\\",
  '\\"',
  '"a b"',
  '""',
  "a",
  "B_1",
  "mature",
  "Chop",
  "0",
  "4",
  "4.",
  "4.5",
  "1E5",
  "1e",
  "2E+",
  "-3",
  "-0",
  "007",
  "3rd",
  "9223372036854775808",
  "-9223372036854775808",
  "1E309",
  "1E-400",
  "+",
  "<",
  "<=",
  ">",
  ">=",
  "=",
  "?x-1",
  "operator S needs a(?x), ?x>=1 adds a(?x -1+2.5)",
  "?- a(?x), ?x < 4",
  " ",
  "\n",
  "\r",
  "\t",
  "﻿",
  "é",
  "🌲",
  " ",
  "\uD800",
  "\uDC00",
  ";",
  "_",
];

const fragmentText: fc.Arbitrary<string> = fc
  .array(fc.constantFrom(...FRAGMENTS), { maxLength: 48 })
  .map((parts) => parts.join(""));

/** Any UTF-16 code unit, so unpaired surrogates come up. */
const codeUnitText: fc.Arbitrary<string> = fc.string({
  unit: fc.integer({ min: 0, max: 0xffff }).map((unit) => String.fromCharCode(unit)),
});

function ordinal(a: string, b: string): number {
  return a < b ? -1 : a > b ? 1 : 0;
}

/** Loads `text` and checks the outcome obeys the contract; never lets a throw escape unseen. */
function checkLoad(text: string): void {
  const result = load(text);
  if (result.ok) {
    const written = write(result.value);
    assert.ok(written.ok, `a loaded document failed to write: ${!written.ok && written.error}`);
    const reloaded = load(written.value);
    assert.ok(reloaded.ok, `${JSON.stringify(written.value)} failed to load`);
    assert.ok(reloaded.value.equals(result.value), JSON.stringify(written.value));
    return;
  }
  const { phase, errors } = result.error;
  assert.ok(errors.length > 0);
  for (const error of errors) {
    assert.ok(Number.isInteger(error.line) && error.line >= 1);
    assert.ok(Number.isInteger(error.column) && error.column >= 1);
    assert.equal(error.phase, phase);
  }
  if (phase === "syntax") assert.equal(errors.length, 1);
  for (let i = 1; i < errors.length; i++) {
    const [a, b] = [errors[i - 1], errors[i]];
    const order = a.line - b.line || a.column - b.column || ordinal(a.kind, b.kind);
    assert.ok(order < 0, `errors not sorted and de-duplicated: ${result.error}`);
  }
}

test("language-properties/loading any string never throws", () => {
  fc.assert(fc.property(fc.string({ unit: "binary" }), checkLoad), { numRuns: 500 });
  fc.assert(fc.property(codeUnitText, checkLoad), { numRuns: 500 });
});

test("language-properties/loading any string of language fragments never throws", () => {
  fc.assert(fc.property(fragmentText, checkLoad), { numRuns: 2000 });
});

// --- Generated writable documents ---------------------------------------------------------

const reserved: ReadonlySet<string> = new Set(RESERVED_WORDS);

const identifier: fc.Arbitrary<string> = fc
  .stringMatching(/^[a-zA-Z][a-zA-Z0-9_]{0,5}$/)
  .filter((word) => !reserved.has(word));

const stringConstant: fc.Arbitrary<Constant> = fc
  .oneof(
    identifier,
    fc.constantFrom(...RESERVED_WORDS),
    fc.string({ unit: "binary", minLength: 1, maxLength: 8 }),
    fc.string({ unit: fc.constantFrom(" ", '"', "\\", "a", "\n", "\r", "\t"), minLength: 1 }),
    // Always holds at least one line feed, which the writer must write as `\n`.
    fc
      .tuple(
        fc.string({ unit: "binary", maxLength: 4 }),
        fc.string({ unit: fc.constantFrom("\n", "\\", "n", "a"), maxLength: 4 }),
        fc.string({ unit: "binary", maxLength: 4 }),
      )
      .map(([head, middle, tail]) => `${head}\n${middle}${tail}`),
  )
  .map((value) => Constant.string(value))
  .filter((result) => result.ok)
  .map((result) => unwrap(result));

const doubleConstant: fc.Arbitrary<NumberConstant> = fc
  .oneof(
    fc.double({ noNaN: true, noDefaultInfinity: true }),
    fc.constantFrom(0, -0, 4, -2, 0.1, 1e16, 1e17, 1e-5, 0.0001, 5e-324, Number.MAX_VALUE),
  )
  .map((value) => unwrap(Constant.double(value)));

const constant: fc.Arbitrary<Constant> = fc.oneof(
  stringConstant,
  fc.bigInt({ min: -(2n ** 63n), max: 2n ** 63n - 1n }).map((value) => Constant.long(value)),
  doubleConstant,
  fc.boolean().map((value) => Constant.bool(value)),
);

/** A term's argument before variables are resolved: an index into the scope, or a constant. */
type RawArg = { readonly variable: number } | { readonly constant: Term };

interface RawTerm {
  readonly functor: string;
  readonly args: ReadonlyArray<RawArg>;
}

const rawTerm: fc.Arbitrary<RawTerm> = fc.record({
  functor: identifier,
  args: fc.array(
    fc.oneof(
      fc.nat({ max: 7 }).map((variable): RawArg => ({ variable })),
      constant.map((c): RawArg => ({ constant: c })),
    ),
    { maxLength: 3 },
  ),
});

const variable = (name: string): Variable => unwrap(Variable.create(name));

/** Resolves a raw term against the variables in scope; with none, an index becomes a long. */
function resolve(term: RawTerm, scope: ReadonlyArray<string>): Fact {
  const args = term.args.map((arg): Term => {
    if ("constant" in arg) return arg.constant;
    if (scope.length === 0) return Constant.long(BigInt(arg.variable));
    return variable(scope[arg.variable % scope.length]);
  });
  return unwrap(Fact.create(term.functor, args));
}

function variablesOf(facts: ReadonlyArray<Fact>): string[] {
  const names: string[] = [];
  for (const fact of facts) {
    for (const arg of fact.args) {
      if (arg instanceof Variable && !names.includes(arg.name)) names.push(arg.name);
    }
  }
  return names;
}

/** An expression before variables are resolved; the first operand's sign is not used. */
type RawExpression = ReadonlyArray<{
  readonly sign: Sign;
  readonly operand: { readonly variable: number } | { readonly constant: NumberConstant };
}>;

const rawExpression: fc.Arbitrary<RawExpression> = fc.array(
  fc.record({
    sign: fc.constantFrom<Sign>("+", "-"),
    operand: fc.oneof(
      fc.nat({ max: 7 }).map((index) => ({ variable: index })),
      fc.bigInt({ min: -9n, max: 9n }).map((n) => ({ constant: Constant.long(n) })),
      fc
        .bigInt({ min: -(2n ** 63n), max: 2n ** 63n - 1n })
        .map((n) => ({ constant: Constant.long(n) })),
      doubleConstant.map((n) => ({ constant: n })),
    ),
  }),
  { minLength: 1, maxLength: 3 },
);

interface RawComparison {
  readonly left: RawExpression;
  readonly relation: Relation;
  readonly right: RawExpression;
}

const rawComparisons: fc.Arbitrary<RawComparison[]> = fc.array(
  fc.record({
    left: rawExpression,
    relation: fc.constantFrom<Relation>("<", "<=", ">", ">="),
    right: rawExpression,
  }),
  { maxLength: 2 },
);

/** Resolves a raw expression as {@link resolve} does a term. */
function resolveExpression(raw: RawExpression, scope: ReadonlyArray<string>): Expression {
  const operands = raw.map(({ sign, operand }) => {
    if ("constant" in operand) return { sign, operand: operand.constant };
    if (scope.length === 0) return { sign, operand: Constant.long(BigInt(operand.variable)) };
    return { sign, operand: variable(scope[operand.variable % scope.length]) };
  });
  return operands
    .slice(1)
    .reduce(
      (sum, { sign, operand }) => sum.append(sign, operand),
      Expression.of(operands[0].operand),
    );
}

function resolveComparisons(
  raw: ReadonlyArray<RawComparison>,
  scope: ReadonlyArray<string>,
): Comparison[] {
  return raw.map(({ left, relation, right }) =>
    Comparison.of(resolveExpression(left, scope), relation, resolveExpression(right, scope)),
  );
}

interface RawOperator {
  readonly comparisons: ReadonlyArray<RawComparison>;
  readonly sums: ReadonlyArray<{ readonly term: RawTerm; readonly sum: RawExpression }>;
  readonly name: string;
  readonly parameters: ReadonlyArray<string>;
  readonly extra: ReadonlyArray<string>;
  readonly needs: ReadonlyArray<RawTerm>;
  readonly adds: ReadonlyArray<RawTerm>;
  readonly drops: ReadonlyArray<RawTerm>;
  readonly cost: number;
}

const costValue: fc.Arbitrary<number> = fc.oneof(
  fc.constant(1),
  fc.constant(0),
  fc.nat({ max: 1000 }),
  fc.double({ min: 0, max: 1e6, noNaN: true }),
  fc.double({ min: 0, noNaN: true, noDefaultInfinity: true }),
);

const rawOperator: fc.Arbitrary<RawOperator> = fc.record({
  comparisons: rawComparisons,
  sums: fc.array(fc.record({ term: rawTerm, sum: rawExpression }), { maxLength: 2 }),
  name: identifier,
  // Distinct prefixes keep parameters and extra variables apart. The underscore keeps a prefixed
  // name from being a reserved word: `p` and `er` would make `per`.
  parameters: fc.uniqueArray(identifier, { maxLength: 2 }).map((ps) => ps.map((p) => `p_${p}`)),
  extra: fc.uniqueArray(identifier, { maxLength: 2 }).map((xs) => xs.map((x) => `x_${x}`)),
  needs: fc.array(rawTerm, { maxLength: 2 }),
  adds: fc.array(rawTerm, { maxLength: 2 }),
  drops: fc.array(rawTerm, { maxLength: 2 }),
  cost: costValue,
});

/**
 * Builds a schema that registers by construction: every parameter appears in a precondition, and
 * every effect variable is a parameter or appears in a precondition. `index` keeps every name,
 * and so every signature, distinct.
 */
function operator(raw: RawOperator, index: number): OperatorSchema {
  const needs = raw.needs.map((term) => resolve(term, [...raw.parameters, ...raw.extra]));
  const covered = variablesOf(needs);
  if (raw.parameters.some((p) => !covered.includes(p))) {
    needs.push(unwrap(Fact.create("bind", raw.parameters.map(variable))));
  }
  const effectScope = [...raw.parameters];
  for (const name of variablesOf(needs)) if (!effectScope.includes(name)) effectScope.push(name);
  const sums = raw.sums.map(({ term, sum }) => {
    const { functor, args } = resolve(term, effectScope);
    return unwrap(Effect.create(functor, [resolveExpression(sum, effectScope), ...args]));
  });
  return unwrap(
    OperatorSchema.create({
      name: `Op${index}_${raw.name}`,
      parameters: raw.parameters.map(variable),
      preconditions: needs,
      // Every variable in scope is in a precondition, so comparisons and sums may use all of them.
      comparisons: resolveComparisons(raw.comparisons, effectScope),
      addList: [...raw.adds.map((term) => resolve(term, effectScope)), ...sums],
      deleteList: raw.drops.map((term) => resolve(term, effectScope)),
      cost: ActionCost.static(unwrap(Cost.create(raw.cost))),
    }),
  );
}

interface RawLimit {
  readonly count: number;
  readonly key: ReadonlyArray<string>;
  readonly patterns: ReadonlyArray<RawTerm>;
}

const rawLimit: fc.Arbitrary<RawLimit> = fc.record({
  count: fc.oneof(fc.integer({ min: 1, max: 3 }), fc.constant(Limit.MAX_COUNT)),
  key: fc.uniqueArray(identifier, { maxLength: 2 }).map((ks) => ks.map((k) => `k_${k}`)),
  patterns: fc.array(rawTerm, { minLength: 1, maxLength: 3 }),
});

/**
 * Builds a limit that registers by construction: every pattern holds the whole key, and any other
 * variable is one pattern's own.
 */
function limit(raw: RawLimit): Limit {
  const patterns = raw.patterns.map((term, index) => {
    const resolved = resolve(
      term,
      [0, 1, 2].map((n) => `v${index}_${n}`),
    );
    const key: Term[] = raw.key.map(variable);
    // The key written in either order, so that the written order is the pattern's.
    if (raw.count % 2 === 0) key.reverse();
    return unwrap(Fact.create(resolved.functor, [...key, ...resolved.args]));
  });
  return Limit.of(raw.count, raw.key.map(variable), patterns);
}

interface RawGoal {
  readonly name: string;
  readonly variables: ReadonlyArray<string>;
  readonly conditions: ReadonlyArray<RawTerm>;
  readonly comparisons: ReadonlyArray<RawComparison>;
}

const rawGoal: fc.Arbitrary<RawGoal> = fc.record({
  name: identifier,
  variables: fc.array(identifier, { maxLength: 2 }),
  conditions: fc.array(rawTerm, { maxLength: 2 }),
  comparisons: rawComparisons,
});

interface RawDocument {
  readonly facts: ReadonlyArray<{ readonly functor: string; readonly args: Constant[] }>;
  readonly limits: ReadonlyArray<RawLimit>;
  readonly operators: ReadonlyArray<RawOperator>;
  readonly goals: ReadonlyArray<RawGoal>;
  readonly singleGoalAnonymous: boolean;
}

const rawDocument: fc.Arbitrary<RawDocument> = fc.record({
  facts: fc.array(fc.record({ functor: identifier, args: fc.array(constant, { maxLength: 3 }) }), {
    maxLength: 5,
  }),
  limits: fc.array(rawLimit, { maxLength: 2 }),
  operators: fc.array(rawOperator, { maxLength: 3 }),
  goals: fc.array(rawGoal, { maxLength: 3 }),
  singleGoalAnonymous: fc.boolean(),
});

function document(raw: RawDocument): Document {
  const facts = raw.facts.map((f) => unwrap(GroundFact.create(f.functor, f.args)));
  const schemas = unwrap(SchemaSet.create(raw.operators.map(operator), raw.limits.map(limit)));
  const anonymous = raw.goals.length === 1 && raw.singleGoalAnonymous;
  const goals = raw.goals.map((goal, index) => {
    const terms = goal.conditions.map((term) => resolve(term, goal.variables));
    const comparisons = resolveComparisons(goal.comparisons, variablesOf(terms));
    const conditions = unwrap(Goal.withComparisons(terms, comparisons));
    return anonymous
      ? NamedGoal.anonymous(conditions)
      : unwrap(NamedGoal.named(`g${index}_${goal.name}`, conditions));
  });
  return unwrap(Document.create(State.fromFacts(facts), schemas, goals));
}

test("language-properties/write-then-load is the identity over writable documents", () => {
  fc.assert(
    fc.property(rawDocument, (raw) => {
      const original = document(raw);
      const text = write(original);
      assert.ok(text.ok, `a writable document failed to write: ${!text.ok && text.error}`);
      const reloaded = load(text.value);
      assert.ok(reloaded.ok, `${JSON.stringify(text.value)} failed to load`);
      assert.ok(reloaded.value.equals(original), `text: ${JSON.stringify(text.value)}`);
      const again = write(reloaded.value);
      assert.ok(again.ok);
      assert.equal(again.value, text.value);
    }),
    { numRuns: 300 },
  );
});

// --- Writing never throws -----------------------------------------------------------------

/** Any non-blank symbol, writable or not. */
const anySymbol: fc.Arbitrary<string> = fc
  .oneof(
    identifier,
    fc.constantFrom(...RESERVED_WORDS),
    fc.string({ unit: "binary", minLength: 1 }),
  )
  .filter((s) => /\P{White_Space}/u.test(s));

test("language-properties/writing any constructible document never throws", () => {
  fc.assert(
    fc.property(
      fc.record({
        functor: anySymbol,
        operatorName: anySymbol,
        variableName: anySymbol,
        goalName: anySymbol,
        renamed: fc.boolean(),
        host: fc.boolean(),
      }),
      ({ functor, operatorName, variableName, goalName, renamed, host }) => {
        const plain = variable(variableName);
        const v = renamed ? Renaming.fresh().rename(plain) : plain;
        const schema = unwrap(
          OperatorSchema.create({
            name: operatorName,
            parameters: [v],
            preconditions: [unwrap(Fact.create(functor, [v]))],
            cost: host ? ActionCost.computed((): Cost => Cost.ZERO) : undefined,
          }),
        );
        const doc = unwrap(
          Document.create(
            State.fromFacts([unwrap(GroundFact.create(functor, []))]),
            unwrap(
              SchemaSet.create([schema], [Limit.of(1, [v], [unwrap(Fact.create(functor, [v]))])]),
            ),
            [unwrap(NamedGoal.named(goalName, Goal.of([unwrap(Fact.create(functor, [v]))])))],
          ),
        );
        const result = write(doc);
        if (!result.ok) assert.ok(result.error instanceof WriteError);
      },
    ),
    { numRuns: 300 },
  );
});
