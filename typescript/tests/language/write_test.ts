// Writing documents: the `domain-language` spec's "Writing produces canonical text that loads back
// equal", "Unwritable documents fail as values", and "Existing rendering is unchanged".

import { test } from "node:test";
import assert from "node:assert/strict";
import { State } from "../../src/fact_store/mod.ts";
import {
  Document,
  load,
  NamedGoal,
  write,
  WriteError,
  type WriteErrorKind,
} from "../../src/language/mod.ts";
import {
  ActionCost,
  Comparison,
  Cost,
  Effect,
  Expression,
  Goal,
  OperatorSchema,
  SchemaSet,
} from "../../src/planner/mod.ts";
import {
  type Constant,
  Constant as C,
  GroundFact,
  Renaming,
  Variable,
} from "../../src/unification/mod.ts";
import { c, fact, unwrap, v } from "../helpers.ts";

const str = (value: string): Constant => unwrap(C.string(value));
const double = (value: number): Constant => unwrap(C.double(value));
const ground = (functor: string, ...args: Constant[]): GroundFact =>
  unwrap(GroundFact.create(functor, args));
const withCost = (value: number): ActionCost => ActionCost.static(unwrap(Cost.create(value)));
const HOST: ActionCost = ActionCost.computed((): Cost => Cost.ZERO);
const named = (name: string, goal: Goal): NamedGoal => unwrap(NamedGoal.named(name, goal));

function document(
  facts: ReadonlyArray<GroundFact>,
  schemas: ReadonlyArray<OperatorSchema> = [],
  goals: ReadonlyArray<NamedGoal> = [],
): Document {
  return unwrap(Document.create(State.fromFacts(facts), unwrap(SchemaSet.create(schemas)), goals));
}

function written(doc: Document): string {
  const result = write(doc);
  if (!result.ok) assert.fail(`writing failed: ${result.error}`);
  return result.value;
}

/**
 * Writes `doc`, checks the text loads back equal (with equal costs) and writes again to the same
 * text, and returns the text.
 */
function roundTrip(doc: Document): string {
  const text = written(doc);
  const reloaded = load(text);
  if (!reloaded.ok) assert.fail(`${JSON.stringify(text)} failed to load: ${reloaded.error}`);
  assert.ok(reloaded.value.equals(doc), JSON.stringify(text));
  assert.equal(written(reloaded.value), text);
  return text;
}

function writeError(doc: Document): WriteErrorKind {
  const result = write(doc);
  if (result.ok) assert.fail(`writing succeeded: ${JSON.stringify(result.value)}`);
  assert.ok(result.error instanceof WriteError);
  return result.error.kind;
}

function chop(cost?: ActionCost): OperatorSchema {
  return unwrap(
    OperatorSchema.create({
      name: "Chop",
      parameters: [v("tree")],
      preconditions: [fact("mature", v("tree"))],
      addList: [fact("log", v("tree"))],
      cost,
    }),
  );
}

// --- Writing produces canonical text that loads back equal --------------------------------

test("write/the firewood text is canonical and round-trips", () => {
  const text =
    "axeAvailable.\nmature(birch7).\nmature(oak3).\n\noperator GetAxe cost 2\n    needs axeAvailable\n    adds hasAxe.\n\noperator ChopLog(?tree) cost 4\n    needs mature(?tree), hasAxe\n    adds log(?tree), felled(?tree)\n    drops mature(?tree).\n\noperator MakeFirewood(?log)\n    needs log(?log)\n    adds hasFirewood.\n\n?- hasFirewood.\n";
  const result = load(text);
  assert.ok(result.ok);
  assert.equal(roundTrip(result.value), text);
});

test("write/strings are quoted only when needed", () => {
  const text = roundTrip(
    document([ground("s", str("lobby"), str("Old Tom"), str("0042"), str("true"))]),
  );
  assert.equal(text, 's(lobby, "Old Tom", "0042", "true").\n');
});

test("write/quotes escape the quote, the backslash, and the line feed", () => {
  const text = roundTrip(
    document([
      ground(
        "s",
        str('say "hi" \\ bye'),
        str("line\nbreak\ttab"),
        str("café 🌲"),
        str("_hidden"),
        str("x_1"),
        str("cost"),
      ),
    ]),
  );
  assert.equal(
    text,
    's("say \\"hi\\" \\\\ bye", "line\\nbreak\ttab", "café 🌲", "_hidden", x_1, "cost").\n',
  );
});

test("write/an integral double is written with a point and loads back a double", () => {
  const text = roundTrip(document([ground("weight", double(4))]));
  assert.equal(text, "weight(4.0).\n");
  const reloaded = load(text);
  assert.ok(reloaded.ok);
  assert.ok(reloaded.value.state.contains(ground("weight", double(4))));
  assert.ok(!reloaded.value.state.contains(ground("weight", C.long(4n))));
});

test("write/doubles use the canonical rendering", () => {
  const cases: ReadonlyArray<[number, string]> = [
    [-2, "-2.0"],
    [-0, "0.0"],
    [0, "0.0"],
    [1e16, "10000000000000000.0"],
    [1e17, "1E+17"],
    [1.5e20, "1.5E+20"],
    [1e-5, "1E-05"],
    [-2.5e-7, "-2.5E-07"],
    [0.0001, "0.0001"],
    [0.1 + 0.2, "0.30000000000000004"],
    [Number.MAX_VALUE, "1.7976931348623157E+308"],
    [5e-324, "5E-324"],
  ];
  for (const [value, expected] of cases) {
    assert.equal(
      roundTrip(document([ground("d", double(value))])),
      `d(${expected}).\n`,
      `${value}`,
    );
  }
});

test("write/integers and booleans", () => {
  const text = roundTrip(
    document([
      ground(
        "n",
        C.long(-5n),
        C.long(-(2n ** 63n)),
        C.long(2n ** 63n - 1n),
        C.bool(false),
        C.bool(true),
      ),
    ]),
  );
  assert.equal(text, "n(-5, -9223372036854775808, 9223372036854775807, false, true).\n");
});

test("write/facts are written in canonical condition order", () => {
  const text = roundTrip(
    document([
      ground("k", C.bool(true)),
      ground("k", double(0.5)),
      ground("k", C.long(20n)),
      ground("hasAxe", str("guard")),
      ground("k", str("zzz")),
      ground("k", C.long(3n)),
      ground("hasAxe"),
      ground("k", str("Apple")),
      ground("Zed"),
      ground("s", str("🌲")),
      ground("s", str("ｚ")),
    ]),
  );
  assert.equal(
    text,
    'Zed.\nhasAxe.\nhasAxe(guard).\nk(Apple).\nk(zzz).\nk(3).\nk(20).\nk(0.5).\nk(true).\ns("ｚ").\ns("🌲").\n',
  );
});

test("write/writing is stable", () => {
  const source =
    "?-hasFirewood .\noperator ChopLog(?tree) drops mature(?tree) adds log(?tree) needs mature(?tree) cost 4.\nat(agent,camp).";
  const first = load(source);
  assert.ok(first.ok);
  const text = written(first.value);
  const second = load(text);
  assert.ok(second.ok);
  assert.equal(written(second.value), text);
});

test("write/the default cost is omitted and other costs are written", () => {
  const rest = (cost?: ActionCost): OperatorSchema =>
    unwrap(OperatorSchema.create({ name: "Rest", addList: [fact("rested")], cost }));
  const nap = unwrap(
    OperatorSchema.create({ name: "Nap", addList: [fact("rested")], cost: withCost(0) }),
  );
  assert.equal(
    roundTrip(document([], [rest(), nap])),
    "operator Rest\n    adds rested.\n\noperator Nap cost 0\n    adds rested.\n",
  );
  for (const [cost, expected] of [
    [2.5, " cost 2.5"],
    [1e17, " cost 1E+17"],
    [4, " cost 4"],
    [1, ""],
  ] as const) {
    assert.equal(
      roundTrip(document([], [rest(withCost(cost))])),
      `operator Rest${expected}\n    adds rested.\n`,
    );
  }
});

test("write/the canonical layout", () => {
  const walk = unwrap(
    OperatorSchema.create({
      name: "Walk",
      parameters: [v("from"), v("to")],
      preconditions: [fact("at", v("from")), fact("path", v("from"), v("to"))],
      addList: [fact("at", v("to"))],
      deleteList: [fact("at", v("from"))],
      cost: withCost(3),
    }),
  );
  const wait = unwrap(OperatorSchema.create({ name: "Wait" }));
  const text = roundTrip(
    document(
      [ground("at", str("camp")), ground("path", str("camp"), str("lobby"))],
      [walk, wait],
      [
        named("home", Goal.of([fact("at", c("lobby")), fact("log", v("any"))])),
        named("idle", Goal.of([])),
      ],
    ),
  );
  assert.equal(
    text,
    "at(camp).\npath(camp, lobby).\n\noperator Walk(?from, ?to) cost 3\n    needs at(?from), path(?from, ?to)\n    adds at(?to)\n    drops at(?from).\n\noperator Wait.\n\nhome ?- at(lobby), log(?any).\nidle ?- .\n",
  );
});

test("write/an anonymous and an empty goal", () => {
  assert.equal(roundTrip(document([], [], [NamedGoal.anonymous(Goal.of([]))])), "?- .\n");
  assert.equal(
    roundTrip(document([], [], [NamedGoal.anonymous(Goal.of([fact("hasFirewood")]))])),
    "?- hasFirewood.\n",
  );
});

test("write/an empty document writes the empty text", () => {
  assert.equal(roundTrip(document([])), "");
});

test("write/an empty group is omitted with its separator", () => {
  const goal = (): NamedGoal => NamedGoal.anonymous(Goal.of([fact("ready")]));
  assert.equal(roundTrip(document([ground("ready")], [], [goal()])), "ready.\n\n?- ready.\n");
  assert.equal(
    roundTrip(document([], [unwrap(OperatorSchema.create({ name: "Wait" }))], [goal()])),
    "operator Wait.\n\n?- ready.\n",
  );
});

test("write/write returns frozen values", () => {
  const result = write(document([ground("ready")]));
  assert.ok(Object.isFrozen(result));
  const failure = write(document([ground("has axe")]));
  assert.ok(!failure.ok);
  assert.ok(Object.isFrozen(failure) && Object.isFrozen(failure.error));
});

// --- Unwritable documents fail as values --------------------------------------------------

test("write/a functor with a space is unwritable", () => {
  const result = write(document([ground("has axe")]));
  assert.ok(!result.ok);
  assert.equal(result.error.kind, "unwritableName");
  assert.match(result.error.message, /has axe/);
  assert.match(String(result.error), /^unwritableName: /);
});

test("write/a reserved, non-ASCII, or underscore-led functor is unwritable", () => {
  assert.equal(writeError(document([ground("cost", str("axe"))])), "unwritableName");
  assert.equal(writeError(document([ground("café")])), "unwritableName");
  assert.equal(writeError(document([ground("_x")])), "unwritableName");
  assert.equal(writeError(document([ground("a\n")])), "unwritableName");
});

test("write/an unwritable operator name or goal name", () => {
  const schema = unwrap(OperatorSchema.create({ name: "Chop Log", addList: [fact("log")] }));
  assert.equal(writeError(document([], [schema])), "unwritableName");
  assert.equal(writeError(document([], [], [named("go home", Goal.of([]))])), "unwritableName");
  assert.equal(writeError(document([], [], [named("needs", Goal.of([]))])), "unwritableName");
});

test("write/comparisons follow the terms and nothing is simplified", () => {
  const health = fact("hp", v("e"), v("h"));
  const variable = (name: string): Expression => Expression.of(v(name));
  const left = variable("h")
    .minus(2n)
    .minus(unwrap(C.double(1)));
  const shoot = unwrap(
    OperatorSchema.create({
      name: "Shoot",
      parameters: [v("e")],
      preconditions: [health, fact("ammo", v("a"))],
      comparisons: [
        Comparison.of(variable("a"), ">=", Expression.of(1n)),
        Comparison.of(Expression.of(-3n), "<", variable("h").plus(-1n)),
      ],
      addList: [fact("noisy"), unwrap(Effect.create("hp", [v("e"), left]))],
      deleteList: [health],
    }),
  );
  const goal = unwrap(
    Goal.withComparisons([health], [Comparison.of(variable("h"), "<=", Expression.of(0n))]),
  );

  assert.equal(
    written(document([], [shoot], [NamedGoal.anonymous(goal)])),
    "operator Shoot(?e)\n" +
      "    needs hp(?e, ?h), ammo(?a), ?a >= 1, -3 < ?h + -1\n" +
      "    adds noisy, hp(?e, ?h - 2 - 1.0)\n" +
      "    drops hp(?e, ?h).\n\n" +
      "?- hp(?e, ?h), ?h <= 0.\n",
  );
});

test("write/a goal of comparisons alone, and an unwritable computed fact", () => {
  const literal = Comparison.of(Expression.of(1n), "<", Expression.of(2n));
  const onlyComparison = unwrap(Goal.withComparisons([], [literal]));
  assert.equal(written(document([], [], [NamedGoal.anonymous(onlyComparison)])), "?- 1 < 2.\n");

  const misnamed = unwrap(Effect.create("h p", [Expression.of(1n).plus(1n)]));
  const adds = unwrap(OperatorSchema.create({ name: "Bad", addList: [misnamed] }));
  assert.equal(writeError(document([], [adds])), "unwritableName");
});

test("write/a host cost function is unwritable", () => {
  const result = write(document([], [chop(HOST)]));
  assert.ok(!result.ok);
  assert.equal(result.error.kind, "unwritableCost");
  assert.match(result.error.message, /Chop/);
});

test("write/no document can hold a blank string, and every string constant is writable", () => {
  // `Constant.string` rejects every value the language calls blank, so the writer has no error
  // kind for one.
  for (const value of ["", " ", String.fromCodePoint(0x00a0), String.fromCodePoint(0x3000, 0x09)]) {
    assert.ok(!C.string(value).ok, JSON.stringify(value));
  }
  // A string that only looks blank is not: it is written quoted and loads back.
  const zeroWidth = String.fromCodePoint(0x200b);
  assert.equal(roundTrip(document([ground("label", str(zeroWidth))])), `label("${zeroWidth}").\n`);
});

test("write/a line feed is written as \\n; a tab and a carriage return as themselves", () => {
  const text = 'Keep out.\nNo "chopping" \\ here.\tTab\rCR';
  assert.equal(
    roundTrip(document([ground("sign", str(text))])),
    'sign("Keep out.\\nNo \\"chopping\\" \\\\ here.\tTab\rCR").\n',
  );
  // A string that is nothing but a line feed beside other text is still written on one line.
  assert.equal(roundTrip(document([ground("sign", str("\na"))])), 'sign("\\na").\n');
  assert.equal(roundTrip(document([ground("sign", str("a\n\nb"))])), 'sign("a\\n\\nb").\n');
});

test("write/a renamed variable is unwritable", () => {
  const renamed = Renaming.fresh().rename(v("any"));
  const goal = NamedGoal.anonymous(Goal.of([fact("log", renamed)]));
  assert.equal(writeError(document([], [], [goal])), "unwritableVariable");
});

test("write/a variable named by a reserved word or a non-identifier is unwritable", () => {
  for (const name of ["cost", "true", "two words", "1st", "x?"]) {
    const variable = unwrap(Variable.create(name));
    const goal = NamedGoal.anonymous(Goal.of([fact("log", variable)]));
    assert.equal(writeError(document([], [], [goal])), "unwritableVariable", name);
  }
});

test("write/the first failure in writing order is reported", () => {
  // Facts come before operators.
  assert.equal(writeError(document([ground("has axe")], [chop(HOST)])), "unwritableName");
  // An operator's parameters come before its cost.
  assert.equal(writeError(document([], [chop(HOST).standardizeApart()])), "unwritableVariable");
  // Its cost comes before its sections.
  const badSection = unwrap(
    OperatorSchema.create({ name: "Chop", preconditions: [fact("bad name")], cost: HOST }),
  );
  assert.equal(writeError(document([], [badSection])), "unwritableCost");
  // Operators come before goals.
  assert.equal(
    writeError(document([], [chop(HOST)], [named("go home", Goal.of([]))])),
    "unwritableCost",
  );
  // A goal's name comes before its conditions.
  const goal = named("go home", Goal.of([fact("log", unwrap(Variable.create("cost")))]));
  assert.equal(writeError(document([], [], [goal])), "unwritableName");
});

// --- Existing rendering is unchanged ------------------------------------------------------

test("write/the display form never quotes while the writer does", () => {
  const step = ground("Unlock", str("vault"), str("0042"));
  assert.equal(String(step), "Unlock(vault, 0042)");
  assert.equal(written(document([step])), 'Unlock(vault, "0042").\n');
});
