import { test } from "node:test";
import assert from "node:assert/strict";
import { readdirSync } from "node:fs";
import { State } from "../../src/fact_store/mod.ts";
import { Constant, GroundFact, Variable } from "../../src/unification/mod.ts";
import { StepArguments } from "../../src/planner/schema.ts";
import type { ScenarioLoadError } from "./error.ts";
import type { Scenario } from "./model.ts";
import { loadScenarioFile, loadScenarioStr } from "./validate.ts";

function load(json: string, expectedName = "t"): Scenario {
  const r = loadScenarioStr("t.json", expectedName, json);
  assert.ok(r.ok, r.ok ? "" : String(r.error));
  return r.value;
}

function rejected(json: string, expectedName = "t"): ScenarioLoadError {
  const r = loadScenarioStr("t.json", expectedName, json);
  assert.ok(!r.ok, "expected the scenario to be rejected");
  assert.equal(r.error.file, "t.json");
  return r.error;
}

/**
 * A scenario with `body` spliced in after the name; `expect` defaults to alreadySatisfied. It
 * names the `backward` strategy, among the options of `body` if it has any.
 */
function scenario(body = "", expect = '{ "kind": "alreadySatisfied" }'): string {
  const named = body.includes('"options": {')
    ? body.replace('"options": {', '"options": { "strategy": "backward",')
    : `${body} "options": { "strategy": "backward" },`;
  return `{ "name": "t", ${named} "expect": ${expect} }`;
}

function ground(functor: string, ...args: string[]): GroundFact {
  const made = GroundFact.create(
    functor,
    args.map((a) => {
      const c = Constant.string(a);
      assert.ok(c.ok);
      return c.value;
    }),
  );
  assert.ok(made.ok);
  return made.value;
}

// ---- malformed JSON, unknown / duplicate properties, wrong types -------------------------------

test("validate/malformed JSON syntax is rejected", () => {
  for (const json of [
    '{ "name": "t", "facts": ["',
    "",
    "{",
    '{"name": "t"} extra',
    "[1,]",
    "{'a':1}",
  ]) {
    assert.match(rejected(json).detail, /^malformed JSON:/, json);
  }
});

// ---- cost registry -----------------------------------------------------------------------------

function costScenario(body: string): string {
  return `{ "name": "t", "schemas": [ { "name": "Foo", "parameters": ["?t"], "preconditions": ["at(?t)"],
    "add": ["done"], "cost": { ${body} } } ],
    "goal": [], "options": { "strategy": "backward" }, "expect": { "kind": "alreadySatisfied" } }`;
}

/** The cost that the computed cost of `body` gives for the one argument `value`. */
function priced(body: string): (value: string | number | undefined) => number {
  const cost = load(costScenario(body)).schemas[0].cost;
  assert.ok(cost.kind === "computed");
  const t = Variable.create("t");
  assert.ok(t.ok);
  return (value: string | number | undefined): number => {
    let constant: Constant | undefined;
    if (value !== undefined) {
      if (typeof value === "number") {
        constant = Constant.long(BigInt(value));
      } else {
        const made = Constant.string(value);
        assert.ok(made.ok);
        constant = made.value;
      }
    }
    return cost.evaluate(StepArguments.of([[t.value, constant]]), State.empty()).value;
  };
}

const KNOWN = '"fn": "argumentKnown", "parameter": "?t", "unknown": 1, "known": 5';

test("validate/argumentKnown gives one cost for a known argument and another for an unknown one", () => {
  const cost = priced(KNOWN);
  assert.equal(cost(undefined), 1);
  assert.equal(cost("oak3"), 5);
});

test("validate/argumentPrice gives a listed constant its price and any other the rest", () => {
  const cost = priced(
    '"fn": "argumentPrice", "parameter": "?t", "prices": [["oak3", 2], ["7", 3]], "otherwise": 9',
  );
  assert.equal(cost("oak3"), 2);
  assert.equal(cost(7), 3);
  // The string "7" is not the integer 7.
  assert.equal(cost("7"), 9);
  assert.equal(cost("birch7"), 9);
  assert.equal(cost(undefined), 9);
});

test("validate/a cost object naming an unknown fn is rejected, naming the value", () => {
  const e = rejected(costScenario('"fn": "boundParameterCount", "parameter": "?t"'));
  assert.match(e.detail, /unknown cost function 'boundParameterCount'/);
});

test("validate/a missing cost function field is rejected, naming it", () => {
  for (const [body, field] of [
    ['"parameter": "?t", "unknown": 1, "known": 5', "fn"],
    ['"fn": "argumentKnown", "unknown": 1, "known": 5', "parameter"],
    ['"fn": "argumentKnown", "parameter": "?t", "known": 5', "unknown"],
    ['"fn": "argumentKnown", "parameter": "?t", "unknown": 1', "known"],
    ['"fn": "argumentPrice", "prices": [], "otherwise": 5', "parameter"],
    ['"fn": "argumentPrice", "parameter": "?t", "otherwise": 5', "prices"],
    ['"fn": "argumentPrice", "parameter": "?t", "prices": []', "otherwise"],
  ]) {
    const { detail } = rejected(costScenario(body));
    assert.ok(detail.includes(`'${field}' is required`), detail);
  }
});

test("validate/a field of the other cost function is rejected", () => {
  for (const [body, field] of [
    [`${KNOWN}, "prices": []`, "prices"],
    [`${KNOWN}, "otherwise": 1`, "otherwise"],
    ['"fn": "argumentPrice", "parameter": "?t", "unknown": 1', "unknown"],
    ['"fn": "argumentPrice", "parameter": "?t", "known": 1', "known"],
  ]) {
    const { detail } = rejected(costScenario(body));
    assert.ok(detail.includes(`'${field}' is not a field of`), detail);
  }
});

test("validate/a cost function parameter must be a ?variable that the schema declares", () => {
  const at = (parameter: string): string =>
    rejected(
      costScenario(`"fn": "argumentKnown", "parameter": "${parameter}", "unknown": 1, "known": 5`),
    ).detail;
  assert.ok(at("t").includes("'?variable'"));
  assert.ok(at("?tt").includes("'?tt' is not one of the schema's parameters"));
});

test("validate/the costs of a cost function must be finite and non-negative", () => {
  for (const [body, field] of [
    ['"fn": "argumentKnown", "parameter": "?t", "unknown": -1, "known": 5', "unknown"],
    ['"fn": "argumentKnown", "parameter": "?t", "unknown": 1, "known": -1', "known"],
    ['"fn": "argumentPrice", "parameter": "?t", "prices": [], "otherwise": -1', "otherwise"],
    ['"fn": "argumentPrice", "parameter": "?t", "prices": [["a", -1]], "otherwise": 1', "prices"],
  ]) {
    const { detail } = rejected(costScenario(body));
    assert.ok(detail.includes(`'${field}' cost -1 is invalid`), detail);
  }
  const e = rejected(
    costScenario('"fn": "argumentKnown", "parameter": "?t", "unknown": 1, "known": 1e400'),
  );
  assert.match(e.detail, /malformed JSON/);
  assert.match(e.detail, /out of range/);
});

test("validate/a price list is pairs of one constant each, listed once", () => {
  const at = (prices: string): string =>
    rejected(
      costScenario(`"fn": "argumentPrice", "parameter": "?t", "prices": ${prices}, "otherwise": 1`),
    ).detail;
  assert.match(at('[["oak", 1], ["oak", 2]]'), /lists 'oak' twice/);
  assert.match(at('[["?x", 1]]'), /must be a constant/);
  assert.match(at('[["a, b", 1]]'), /must be one term/);
  assert.match(at('[["f(", 1]]'), /not a valid term/);
  for (const malformed of ['[["oak"]]', '[["oak", 1, 2]]', "[[1, 1]]", '["oak"]', "{}"]) {
    assert.match(at(malformed), /^malformed JSON:/, malformed);
  }
});

// ---- strategies --------------------------------------------------------------------------------

/** An `alreadySatisfied` scenario whose options are exactly the raw JSON `options`. */
function withOptions(options: string): string {
  return `{ "name": "t", "options": { ${options} }, "expect": { "kind": "alreadySatisfied" } }`;
}

test("validate/a scenario plans with the strategy it names", () => {
  for (const strategy of ["forward", "forwardFast", "backward"]) {
    assert.equal(load(withOptions(`"strategy": "${strategy}"`)).options.strategy, strategy);
  }
});

test("validate/a scenario that plans must name a known strategy", () => {
  for (const [options, expected] of [
    ["", "'options.strategy' is required"],
    ['"strategy": null', "'options.strategy' is required"],
    ['"maxIterations": 5', "'options.strategy' is required"],
    ['"strategy": "Forward"', "unknown strategy 'Forward'"],
    ['"strategy": "sideways"', "unknown strategy 'sideways'"],
    ['"strategy": 1', "malformed JSON"],
  ]) {
    const { detail } = rejected(withOptions(options));
    assert.ok(detail.includes(expected), `${options}: ${detail}`);
  }
});

test("validate/an option that the strategy does not read is rejected, naming both", () => {
  for (const [strategy, option, value] of [
    ["backward", "maxGroundSteps", "5"],
    ["forward", "maxSelectionRevisits", "5"],
    ["forward", "branchOverTiedConditions", "true"],
    ["forwardFast", "maxSelectionRevisits", "5"],
    ["forwardFast", "branchOverTiedConditions", "false"],
  ]) {
    const { detail } = rejected(withOptions(`"strategy": "${strategy}", "${option}": ${value}`));
    assert.ok(detail.includes(option) && detail.includes(`'${strategy}'`), detail);
  }
});

test("validate/maxGroundSteps is honoured and stays unset when omitted", () => {
  const limit = (options: string): number | undefined =>
    load(withOptions(`"strategy": "forward"${options}`)).options.maxGroundSteps;
  assert.equal(limit(', "maxGroundSteps": 0'), 0);
  assert.equal(limit(', "maxGroundSteps": 7'), 7);
  assert.equal(limit(""), undefined);
  const negative = rejected(withOptions('"strategy": "forward", "maxGroundSteps": -1'));
  assert.ok(negative.detail.includes("options.maxGroundSteps"), negative.detail);
  assert.match(
    rejected(withOptions('"strategy": "forward", "maxGroundSteps": 1.5')).detail,
    /integer/,
  );
});

/** A `forward` scenario that expects `kind`, with the raw JSON `extra` after it. */
function expectingFailure(kind: string, extra = ""): string {
  return `{ "name": "t", "options": { "strategy": "forward" },
    "expect": { "kind": "failure", "failureKind": "${kind}"${extra} } }`;
}

const REFUSED_OPERATOR = ', "refusedOperator": "Teleport"';
const REFUSED_PARAMETER = ', "refusedParameter": "?to"';

test("validate/a refusal names its operator and parameter", () => {
  const s = load(
    expectingFailure("strategyCannotHandleModel", REFUSED_OPERATOR + REFUSED_PARAMETER),
  );
  assert.ok(s.expectation.kind === "failure");
  assert.deepEqual(s.expectation.refusal, { operator: "Teleport", parameter: "?to" });
});

const REFUSED_GOAL = ', "refusedGoal": true';

test("validate/a refusal of numbers names an operator or the goal", () => {
  for (const [extra, operator] of [
    [REFUSED_OPERATOR, "Teleport"],
    [REFUSED_GOAL, undefined],
  ]) {
    const s = load(expectingFailure("strategyCannotHandleModel", extra));
    assert.ok(s.expectation.kind === "failure");
    assert.deepEqual(s.expectation.refusal, { operator, parameter: undefined });
  }
});

test("validate/refusal fields that are missing or misplaced are rejected", () => {
  for (const [kind, extra] of [
    ["strategyCannotHandleModel", ""],
    ["strategyCannotHandleModel", REFUSED_PARAMETER],
    ["strategyCannotHandleModel", REFUSED_OPERATOR + REFUSED_GOAL],
    ["strategyCannotHandleModel", REFUSED_PARAMETER + REFUSED_GOAL],
    ["strategyCannotHandleModel", ', "refusedGoal": false'],
    ["searchExhausted", REFUSED_OPERATOR + REFUSED_PARAMETER],
    ["searchExhausted", REFUSED_GOAL],
    ["groundStepLimitReached", REFUSED_OPERATOR],
  ]) {
    const { detail } = rejected(expectingFailure(kind, extra));
    assert.ok(detail.includes("refusedOperator"), `${kind}${extra}: ${detail}`);
  }
});

// --- comparisons and sums ---

/** A scenario with one operator, whose lists and the goal are given as JSON arrays. */
function numericScenario(pre: string, add: string, del: string, goal: string): string {
  return `{ "name": "t", "facts": ["hp(goblin, 7)"],
    "schemas": [{ "name": "Shoot", "parameters": ["?e"], "preconditions": ${pre},
                  "add": ${add}, "delete": ${del} }],
    "goal": ${goal}, "options": { "strategy": "forward" },
    "expect": { "kind": "failure", "failureKind": "searchExhausted" } }`;
}

test("validate/comparisons and sums are read as they are written", () => {
  const s = load(
    numericScenario(
      '["?a >= 1", "hp(?e, ?h)", "?h+2.5<?a - -1", "ammo(?a)"]',
      '["hp(?e, ?h - 3)", "ammo(?a-1)", "seen(?e, -3)", "log( ?a +1 , 2 - 3 -4 )"]',
      '["hp(?e, ?h)"]',
      '["?h <= -5", "hp(goblin, ?h)", " ?h>-9 "]',
    ),
  );

  const [shoot] = s.schemas;
  assert.deepEqual(shoot.preconditions.map(String), ["hp(?e, ?h)", "ammo(?a)"]);
  assert.deepEqual(shoot.comparisons.map(String), ["?a >= 1", "?h + 2.5 < ?a - -1"]);
  assert.deepEqual(shoot.addList.map(String), [
    "hp(?e, ?h - 3)",
    "ammo(?a - 1)",
    "seen(?e, -3)",
    "log(?a + 1, 2 - 3 - 4)",
  ]);
  assert.deepEqual(s.goal.conditions.map(String), ["hp(goblin, ?h)"]);
  assert.deepEqual(s.goal.comparisons.map(String), ["?h <= -5", "?h > -9"]);
});

test("validate/a comparison or a sum in the wrong place is rejected", () => {
  const needs = '["hp(?e, ?h)"]';
  const cases: ReadonlyArray<[string, string, string, string, string]> = [
    ['["hp(?e, ?h - 1)"]', "[]", "[]", "[]", "hp(?e, ?h - 1)"],
    [needs, '["?h > 1"]', "[]", "[]", "?h > 1"],
    [needs, '["hp(?e, ?h > 1)"]', "[]", "[]", "?h > 1"],
    [needs, "[]", '["hp(?e, ?h - 1)"]', "[]", "hp(?e, ?h - 1)"],
    [needs, "[]", '["?h > 1"]', "[]", "?h > 1"],
    [needs, "[]", "[]", '["hp(goblin, 7 - 1)"]', "7 - 1"],
    // Malformed.
    [needs, '["hp(?e, ?h - )"]', "[]", "[]", "?h - "],
    [needs, '["hp(?e, ?h - none)"]', "[]", "[]", "none"],
    [needs, '["hp(?e, none - 1)"]', "[]", "[]", "none - 1"],
    ['["?h"]', "[]", "[]", "[]", "?h"],
    ['["?h = 1"]', "[]", "[]", "[]", "?h = 1"],
    ['["?h > 1 > 0"]', "[]", "[]", "[]", "?h > 1 > 0"],
    ['["?h > none"]', "[]", "[]", "[]", "?h > none"],
    // Nothing gives the variable a value.
    [needs, "[]", "[]", '["hp(goblin, ?h)", "?x > 1"]', "?x"],
  ];
  for (const [pre, add, del, goal, named] of cases) {
    const json = numericScenario(pre, add, del, goal);
    const { detail } = rejected(json);
    assert.ok(detail.includes(named), `${json}: ${detail}`);
  }
  for (const json of [
    '{ "name": "t", "facts": ["hp(goblin, 10 - 3)"] }',
    '{ "name": "t", "limits": [{ "count": 1, "patterns": ["hp(?u, 1 + 1)"] }] }',
  ]) {
    rejected(json);
  }
});

test("validate/unknown property at the top level is rejected", () => {
  const e = rejected(scenario('"notAField": true,'));
  assert.match(e.detail, /malformed JSON/);
  assert.ok(e.detail.includes("notAField"));
});

test("validate/unknown property in expect is rejected (step instead of steps)", () => {
  const e = rejected(scenario("", '{ "kind": "plan", "step": ["GetAxe"] }'));
  assert.match(e.detail, /malformed JSON/);
  assert.ok(e.detail.includes("step"));
});

test("validate/unknown property in a schema is rejected", () => {
  const e = rejected(scenario('"schemas": [ { "name": "Foo", "precondition": [] } ],'));
  assert.ok(e.detail.includes("precondition"));
});

test("validate/unknown property in options is rejected (maxIteratons)", () => {
  const e = rejected(scenario('"options": { "maxIteratons": 5 },'));
  assert.ok(e.detail.includes("maxIteratons"));
});

test("validate/unknown property in a cost object is rejected", () => {
  const e = rejected(costScenario(`${KNOWN}, "extra": true`));
  assert.match(e.detail, /malformed JSON/);
  assert.ok(e.detail.includes("extra"));
});

test("validate/wrong-case property is an unknown property", () => {
  const e = rejected('{ "Name": "t", "expect": { "kind": "alreadySatisfied" } }');
  assert.ok(e.detail.includes("Name"));
});

test("validate/duplicate properties are rejected, never last-wins", () => {
  assert.ok(
    rejected(
      '{ "name": "t", "facts": [], "facts": ["done"], "expect": { "kind": "alreadySatisfied" } }',
    ).detail.includes("duplicate field `facts`"),
  );
  assert.ok(
    rejected(costScenario(`"fn": "argumentKnown", ${KNOWN}`)).detail.includes(
      "duplicate field `fn`",
    ),
  );
});

test("validate/wrong JSON types are rejected", () => {
  for (const body of [
    '"facts": "mature(oak3)",',
    '"facts": [3],',
    '"name2": 1,',
    '"goal": {},',
    '"schemas": [1],',
  ]) {
    assert.match(rejected(scenario(body)).detail, /malformed JSON/, body);
  }
  assert.match(
    rejected(scenario('"options": { "branchOverTiedConditions": "yes" },')).detail,
    /malformed JSON/,
  );
  assert.match(rejected(scenario('"description": 5,')).detail, /malformed JSON/);
});

// ---- name rules --------------------------------------------------------------------------------

test("validate/missing name is rejected", () => {
  assert.match(rejected('{ "expect": { "kind": "alreadySatisfied" } }').detail, /name/);
  assert.match(
    rejected('{ "name": "  ", "expect": { "kind": "alreadySatisfied" } }').detail,
    /name/,
  );
});

test("validate/name not matching the file name is rejected", () => {
  const e = rejected(
    '{ "name": "wrong-name", "expect": { "kind": "alreadySatisfied" } }',
    "expected-name",
  );
  assert.match(e.detail, /does not match/);
  assert.ok(e.detail.includes("wrong-name") && e.detail.includes("expected-name"));
});

test("validate/errors name the file", () => {
  const e = rejected(scenario('"facts": ["f("],'));
  assert.match(e.toString(), /^scenario 't\.json': /);
});

// ---- term strings, groundness ------------------------------------------------------------------

test("validate/non-ground fact in facts is rejected, naming the variable", () => {
  assert.ok(rejected(scenario('"facts": ["mature(?tree)"],')).detail.includes("?tree"));
});

test("validate/malformed term in facts names the string and position", () => {
  const e = rejected(scenario('"facts": ["f(g(x))"],'));
  assert.match(e.detail, /fact/);
  assert.ok(e.detail.includes("'f(g(x))'") && e.detail.includes("position 3"));
});

test("validate/out-of-range integer in a fact is rejected naming literal and position", () => {
  const e = rejected(scenario('"facts": ["f(9223372036854775808)"],'));
  assert.ok(e.detail.includes("9223372036854775808") && e.detail.includes("position 2"));
});

test("validate/malformed term in goal is rejected", () => {
  assert.match(rejected(scenario('"goal": ["f("],')).detail, /goal/);
});

test("validate/malformed terms in schema lists are rejected", () => {
  for (const list of ["preconditions", "add", "delete"]) {
    const e = rejected(scenario(`"schemas": [ { "name": "Foo", "${list}": ["f("] } ],`));
    assert.ok(
      e.detail.includes(`schema 'Foo' ${list === "preconditions" ? "precondition" : list}`),
      e.detail,
    );
  }
});

test("validate/non-ground plan step in expect.steps is rejected", () => {
  const e = rejected(scenario("", '{ "kind": "plan", "steps": ["ChopLog(?tree)"] }'));
  assert.ok(e.detail.includes("expect.steps") && e.detail.includes("?tree"));
});

test("validate/null entries inside lists are rejected", () => {
  assert.match(rejected(scenario('"facts": [null],')).detail, /null/);
  assert.match(rejected(scenario('"goal": [null],')).detail, /null/);
  assert.match(rejected(scenario('"schemas": [null],')).detail, /null/);
  assert.match(rejected(scenario('"schemas": [ { "name": "F", "add": [null] } ],')).detail, /null/);
  assert.match(
    rejected(scenario('"schemas": [ { "name": "F", "parameters": [null] } ],')).detail,
    /null/,
  );
  assert.match(rejected(scenario("", '{ "kind": "plan", "steps": [null] }')).detail, /null/);
});

// ---- explicit null is omitted ------------------------------------------------------------------

function oneSchema(extra: string): string {
  return `{ "name": "t", "schemas": [ { "name": "Foo", "add": ["done"] ${extra} } ],
    "goal": ["done"], "options": { "strategy": "backward" }, "expect": { "kind": "plan", "length": 1 } }`;
}

test("validate/explicit null for an optional field is treated as omitted", () => {
  const withNullCost = load(oneSchema(', "cost": null'));
  const cost = withNullCost.schemas[0].cost;
  assert.equal(cost.kind, "static");
  assert.ok(cost.kind === "static" && cost.cost.value === 1);
  assert.equal(load(oneSchema(', "delete": null')).schemas[0].deleteList.length, 0);
  assert.equal(
    load(oneSchema(', "parameters": null, "preconditions": null')).schemas[0].parameters.length,
    0,
  );

  const s = load(
    `{ "name": "t", "description": null, "facts": null, "schemas": null, "goal": null,
       "options": { "strategy": "backward", "maxGroundSteps": null, "maxIterations": null, "timeoutMs": null, "maxPlanLength": null, "branchOverTiedConditions": null },
       "expect": { "kind": "plan", "length": 0, "steps": null, "totalCost": null, "nodesExpanded": null } }`,
  );
  assert.equal(s.description, undefined);
  assert.equal(s.initialFacts.length, 0);
  assert.equal(s.options.maxIterations, undefined);
  assert.equal(s.options.branchOverTiedConditions, undefined);
  assert.ok(s.expectation.kind === "plan" && s.expectation.nodesExpanded === undefined);
});

test("validate/null for a required field is the same as missing", () => {
  assert.match(
    rejected('{ "name": null, "expect": { "kind": "alreadySatisfied" } }').detail,
    /name/,
  );
  assert.match(rejected('{ "name": "t", "expect": null }').detail, /expect/);
  assert.match(rejected(scenario("", '{ "kind": null }')).detail, /kind/);
  assert.match(rejected(scenario('"schemas": [ { "name": null } ],')).detail, /name/);
});

// ---- schema shape ------------------------------------------------------------------------------

test("validate/schema missing its name is rejected", () => {
  assert.match(
    rejected(scenario('"schemas": [ { "preconditions": ["axeAvailable"], "add": ["hasAxe"] } ],'))
      .detail,
    /name/,
  );
  assert.match(rejected(scenario('"schemas": [ { "name": " " } ],')).detail, /name/);
});

test("validate/schema parameter that is not a ?variable is rejected", () => {
  assert.ok(
    rejected(scenario('"schemas": [ { "name": "Foo", "parameters": ["tree"] } ],')).detail.includes(
      "must be a '?variable'",
    ),
  );
  assert.match(
    rejected(scenario('"schemas": [ { "name": "Foo", "parameters": ["?"] } ],')).detail,
    /not a valid variable/,
  );
  assert.match(
    rejected(scenario('"schemas": [ { "name": "Foo", "parameters": ["4"] } ],')).detail,
    /'\?variable'/,
  );
});

test("validate/schema cost must be finite and non-negative", () => {
  const e = rejected(scenario('"schemas": [ { "name": "Foo", "add": ["done"], "cost": -1 } ],'));
  assert.match(e.detail, /cost/);
  assert.ok(e.detail.includes("-1"));
  assert.match(
    rejected(scenario('"schemas": [ { "name": "Foo", "cost": 1e400 } ],')).detail,
    /out of range/,
  );
});

test("validate/schema cost of the wrong JSON type is rejected", () => {
  for (const cost of ['"5"', "true", '["argumentKnown", "?t", 1, 5]']) {
    const e = rejected(scenario(`"schemas": [ { "name": "Foo", "cost": ${cost} } ],`));
    assert.match(e.detail, /malformed JSON/, cost);
    assert.ok(e.detail.includes("cost"), cost);
  }
});

test("validate/numeric cost is a static cost; a missing cost defaults to 1", () => {
  const s = load(scenario('"schemas": [ { "name": "Foo", "cost": 3 }, { "name": "Bar" } ],'));
  const [foo, bar] = s.schemas;
  assert.ok(foo.cost.kind === "static" && foo.cost.cost.value === 3);
  assert.ok(bar.cost.kind === "static" && bar.cost.cost.value === 1);
});

// ---- expectation shape -------------------------------------------------------------------------

test("validate/unknown expectation kind is rejected", () => {
  assert.match(
    rejected(scenario("", '{ "kind": "somethingElse" }')).detail,
    /unknown expectation kind/,
  );
});

test("validate/plan expectation with none of steps/length/totalCost/maxTotalCost is rejected", () => {
  assert.match(rejected(scenario("", '{ "kind": "plan" }')).detail, /requires at least one of/);
  assert.match(
    rejected(scenario("", '{ "kind": "plan", "nodesExpanded": 3 }')).detail,
    /requires at least one of/,
  );
});

test("validate/failure expectation without failureKind is rejected", () => {
  assert.ok(rejected(scenario("", '{ "kind": "failure" }')).detail.includes("failureKind"));
});

test("validate/unknown failureKind is rejected (cancelled has no mapping)", () => {
  assert.match(
    rejected(scenario("", '{ "kind": "failure", "failureKind": "cancelled" }')).detail,
    /unknown failureKind/,
  );
});

test("validate/ungroundedSchema or ungroundedSymbol with another failureKind is rejected", () => {
  assert.ok(
    rejected(
      scenario(
        "",
        '{ "kind": "failure", "failureKind": "searchExhausted", "ungroundedSchema": "Explore" }',
      ),
    ).detail.includes("ungroundedSchema"),
  );
  assert.ok(
    rejected(
      scenario(
        "",
        '{ "kind": "failure", "failureKind": "iterationLimitReached", "ungroundedSymbol": "?to" }',
      ),
    ).detail.includes("ungroundedSymbol"),
  );
});

test("validate/ungroundedSchema and ungroundedSymbol are parsed when present, absent otherwise", () => {
  const present = load(
    scenario(
      "",
      '{ "kind": "failure", "failureKind": "ungroundPlanStep", "ungroundedSchema": "Explore", "ungroundedSymbol": "?to" }',
    ),
  );
  assert.deepEqual(present.expectation, {
    kind: "failure",
    failureKind: "ungroundPlanStep",
    ungroundedSchema: "Explore",
    ungroundedSymbol: "?to",
    refusal: undefined,
    brokenLimit: undefined,
    brokenAtStep: undefined,
    nodesExpanded: undefined,
  });
  const absent = load(scenario("", '{ "kind": "failure", "failureKind": "ungroundPlanStep" }'));
  assert.ok(absent.expectation.kind === "failure");
  assert.equal(absent.expectation.ungroundedSchema, undefined);
  assert.equal(absent.expectation.ungroundedSymbol, undefined);
});

test("validate/schemaRejection with missing, empty or unknown errorKinds is rejected", () => {
  assert.ok(rejected(scenario("", '{ "kind": "schemaRejection" }')).detail.includes("errorKinds"));
  assert.ok(
    rejected(scenario("", '{ "kind": "schemaRejection", "errorKinds": [] }')).detail.includes(
      "errorKinds",
    ),
  );
  assert.match(
    rejected(scenario("", '{ "kind": "schemaRejection", "errorKinds": ["totallyMadeUp"] }')).detail,
    /unknown errorKind/,
  );
  assert.match(
    rejected(scenario("", '{ "kind": "schemaRejection", "errorKinds": [null] }')).detail,
    /unknown errorKind/,
  );
});

test("validate/schemaRejection keeps every kind in order; failure maps every failureKind", () => {
  const s = load(
    scenario(
      "",
      '{ "kind": "schemaRejection", "errorKinds": ["unboundEffectVariable", "unusedParameter"] }',
    ),
  );
  assert.deepEqual(s.expectation, {
    kind: "schemaRejection",
    errorKinds: ["unboundEffectVariable", "unusedParameter"],
  });
  for (const k of [
    "searchExhausted",
    "iterationLimitReached",
    "nodeLimitReached",
    "timeoutReached",
    "ungroundPlanStep",
    "groundStepLimitReached",
  ]) {
    const f = load(scenario("", `{ "kind": "failure", "failureKind": "${k}" }`));
    assert.ok(f.expectation.kind === "failure" && f.expectation.failureKind === k);
  }
});

test("validate/expectation costs must be finite and non-negative", () => {
  assert.match(
    rejected(scenario("", '{ "kind": "plan", "totalCost": -1 }')).detail,
    /expect\.totalCost/,
  );
  assert.match(
    rejected(scenario("", '{ "kind": "plan", "maxTotalCost": -1 }')).detail,
    /expect\.maxTotalCost/,
  );
});

// ---- nodesExpanded -----------------------------------------------------------------------------

test("validate/nodesExpanded is accepted on plan and failure expectations", () => {
  const plan = load(
    scenario("", '{ "kind": "plan", "length": 3, "totalCost": 7, "nodesExpanded": 7 }'),
  );
  assert.ok(plan.expectation.kind === "plan" && plan.expectation.nodesExpanded === 7);
  const failure = load(
    scenario("", '{ "kind": "failure", "failureKind": "searchExhausted", "nodesExpanded": 0 }'),
  );
  assert.ok(failure.expectation.kind === "failure" && failure.expectation.nodesExpanded === 0);
});

test("validate/nodesExpanded that is a fraction or negative is rejected", () => {
  for (const kind of [
    '"kind": "plan", "length": 1',
    '"kind": "failure", "failureKind": "searchExhausted"',
  ]) {
    assert.match(
      rejected(scenario("", `{ ${kind}, "nodesExpanded": 4.5 }`)).detail,
      /nodesExpanded/,
    );
    const negative = rejected(scenario("", `{ ${kind}, "nodesExpanded": -1 }`)).detail;
    assert.ok(negative.includes("expect.nodesExpanded") && negative.includes("non-negative"));
  }
  assert.match(
    rejected(scenario("", '{ "kind": "plan", "length": 1, "nodesExpanded": 1e2 }')).detail,
    /integer/,
  );
  assert.match(
    rejected(scenario("", '{ "kind": "plan", "length": 1, "nodesExpanded": "3" }')).detail,
    /integer/,
  );
});

test("validate/nodesExpanded alongside alreadySatisfied or schemaRejection is rejected", () => {
  const a = rejected(scenario("", '{ "kind": "alreadySatisfied", "nodesExpanded": 0 }')).detail;
  assert.ok(a.includes("nodesExpanded") && a.includes("alreadySatisfied"));
  const b = rejected(
    scenario(
      "",
      '{ "kind": "schemaRejection", "errorKinds": ["unusedParameter"], "nodesExpanded": 0 }',
    ),
  ).detail;
  assert.ok(b.includes("nodesExpanded") && b.includes("schemaRejection"));
});

// ---- options and lengths -----------------------------------------------------------------------

test("validate/no options uses library defaults (all undefined)", () => {
  const s = load(scenario());
  assert.deepEqual(s.options, {
    strategy: "backward",
    maxGroundSteps: undefined,
    maxIterations: undefined,
    maxNodesCreated: undefined,
    timeoutMs: undefined,
    maxPlanLength: undefined,
    maxSelectionRevisits: undefined,
    branchOverTiedConditions: undefined,
  });
});

test("validate/partial options leave omitted fields undefined", () => {
  const s = load(scenario('"options": { "timeoutMs": 500, "branchOverTiedConditions": true },'));
  assert.equal(s.options.timeoutMs, 500);
  assert.equal(s.options.branchOverTiedConditions, true);
  assert.equal(s.options.maxIterations, undefined);
  assert.equal(s.options.maxPlanLength, undefined);
});

test("validate/negative options and lengths are rejected, never clamped", () => {
  for (const [field, body] of [
    ["options.maxIterations", '"options": { "maxIterations": -5 },'],
    ["options.timeoutMs", '"options": { "timeoutMs": -5 },'],
    ["options.maxPlanLength", '"options": { "maxPlanLength": -5 },'],
  ]) {
    const e = rejected(scenario(body));
    assert.ok(
      e.detail.includes(field) && e.detail.includes("-5") && /non-negative/.test(e.detail),
      e.detail,
    );
  }
  const e = rejected(scenario("", '{ "kind": "plan", "length": -1 }'));
  assert.ok(e.detail.includes("expect.length") && e.detail.includes("-1"));
});

test("validate/non-integer or unsafe-integer option values are rejected loudly", () => {
  assert.match(rejected(scenario('"options": { "maxIterations": 2.5 },')).detail, /integer/);
  assert.match(rejected(scenario('"options": { "maxIterations": 1e3 },')).detail, /integer/);
  const huge = rejected(scenario('"options": { "maxIterations": 9007199254740993 },'));
  assert.ok(huge.detail.includes("9007199254740993") && huge.detail.includes("MAX_SAFE_INTEGER"));
  const hugeLength = rejected(scenario("", '{ "kind": "plan", "length": 99999999999999999999 }'));
  assert.ok(hugeLength.detail.includes("MAX_SAFE_INTEGER"));
});

test("validate/zero-valued options and length are accepted", () => {
  const s = load(
    scenario(
      '"options": { "maxIterations": 0, "timeoutMs": 0, "maxPlanLength": 0 },',
      '{ "kind": "plan", "length": 0 }',
    ),
  );
  assert.equal(s.options.maxIterations, 0);
  assert.equal(s.options.timeoutMs, 0);
  assert.equal(s.options.maxPlanLength, 0);
  assert.ok(s.expectation.kind === "plan" && s.expectation.length === 0);
});

// ---- maxNodesCreated and nodeLimitReached (specs/scenario-corpus, "The format expresses the
// ---- created-node limit") ---------------------------------------------------------------------

test("validate/scenario: option honoured, maxNodesCreated 243", () => {
  const s = load(scenario('"options": { "maxNodesCreated": 243 },'));
  assert.equal(s.options.maxNodesCreated, 243);
  // Only that option moved.
  assert.equal(s.options.maxIterations, undefined);
  assert.equal(s.options.timeoutMs, undefined);
  assert.equal(s.options.maxPlanLength, undefined);
  assert.equal(s.options.branchOverTiedConditions, undefined);
});

test("validate/scenario: option omitted, maxNodesCreated stays unset so the library default applies", () => {
  assert.equal(load(scenario()).options.maxNodesCreated, undefined);
  // An options object that sets something else leaves the limit unset too.
  assert.equal(
    load(scenario('"options": { "maxIterations": 5 },')).options.maxNodesCreated,
    undefined,
  );
  // An explicit null is treated as omitted, as for every optional field.
  assert.equal(
    load(scenario('"options": { "maxNodesCreated": null },')).options.maxNodesCreated,
    undefined,
  );
});

test("validate/scenario: a zero maxNodesCreated is accepted as a limit of zero", () => {
  assert.equal(load(scenario('"options": { "maxNodesCreated": 0 },')).options.maxNodesCreated, 0);
});

test("validate/scenario: malformed limit rejected loudly, negative maxNodesCreated", () => {
  const e = rejected(scenario('"options": { "maxNodesCreated": -1 },'));
  assert.ok(e.detail.includes("options.maxNodesCreated"), e.detail);
  assert.ok(e.detail.includes("-1"), e.detail);
  assert.match(e.detail, /non-negative/);
});

test("validate/scenario: malformed limit rejected loudly, fractional maxNodesCreated", () => {
  for (const raw of ["243.5", "1e3", "2.0"]) {
    const e = rejected(scenario(`"options": { "maxNodesCreated": ${raw} },`));
    assert.ok(e.detail.includes("options.maxNodesCreated"), `${raw}: ${e.detail}`);
    assert.match(e.detail, /integer/, raw);
  }
});

test("validate/scenario: malformed limit rejected loudly, non-numeric maxNodesCreated", () => {
  for (const raw of ['"many"', "true", "[]"]) {
    const e = rejected(scenario(`"options": { "maxNodesCreated": ${raw} },`));
    assert.ok(e.detail.includes("maxNodesCreated"), `${raw}: ${e.detail}`);
  }
});

test("validate/scenario: failure kind expected, nodeLimitReached loads", () => {
  const s = load(
    scenario(
      '"options": { "maxNodesCreated": 243 },',
      '{ "kind": "failure", "failureKind": "nodeLimitReached", "nodesExpanded": 1 }',
    ),
  );
  assert.ok(s.expectation.kind === "failure");
  assert.equal(s.expectation.failureKind, "nodeLimitReached");
  assert.equal(s.expectation.nodesExpanded, 1);
});

test("validate/scenario: nodeLimitReached with an ungrounded field is rejected like any other kind", () => {
  // `ungroundedSymbol` is only meaningful with `ungroundPlanStep`.
  const e = rejected(
    scenario(
      "",
      '{ "kind": "failure", "failureKind": "nodeLimitReached", "ungroundedSymbol": "?to" }',
    ),
  );
  assert.ok(e.detail.includes("ungroundedSymbol"), e.detail);
});

test("validate/scenario: a node-limit kind spelled differently is rejected", () => {
  for (const raw of ["NodeLimitReached", "nodeLimit", "nodesCreatedLimitReached"]) {
    const e = rejected(scenario("", `{ "kind": "failure", "failureKind": "${raw}" }`));
    assert.match(e.detail.toLowerCase(), /unknown failurekind/, raw);
  }
});

// ---- maxSelectionRevisits (specs/scenario-corpus, "The corpus can pin the selection-revisit
// ---- bound") ----------------------------------------------------------------------------------

test("validate/scenario: option honoured, maxSelectionRevisits", () => {
  const at = (raw: string): number | undefined =>
    load(scenario(`"options": { "maxSelectionRevisits": ${raw} },`)).options.maxSelectionRevisits;
  assert.equal(at("0"), 0);
  assert.equal(at("3"), 3);
  // Omitted, it stays unset so the library default applies.
  assert.equal(
    load(scenario('"options": { "maxIterations": 5 },')).options.maxSelectionRevisits,
    undefined,
  );
});

test("validate/scenario: malformed limit rejected loudly, maxSelectionRevisits", () => {
  const negative = rejected(scenario('"options": { "maxSelectionRevisits": -1 },'));
  assert.ok(negative.detail.includes("options.maxSelectionRevisits"), negative.detail);
  for (const raw of ["1.5", '"1"']) {
    const e = rejected(scenario(`"options": { "maxSelectionRevisits": ${raw} },`));
    assert.ok(e.detail.includes("maxSelectionRevisits"), `${raw}: ${e.detail}`);
  }
});

// ---- positive: full mapping --------------------------------------------------------------------

test("validate/full example maps facts, schemas, goal, options and expectation", () => {
  const s = load(
    `{
      "name": "full-example",
      "description": "The planner design's worked trace.",
      "facts": ["mature(oak3)", "mature(birch7)", "axeAvailable"],
      "schemas": [
        { "name": "GetAxe", "preconditions": ["axeAvailable"], "add": ["hasAxe"], "cost": 2 },
        { "name": "ChopLog", "parameters": ["?tree"],
          "preconditions": ["mature(?tree)", "hasAxe"],
          "add": ["log(?tree)", "felled(?tree)"], "delete": ["mature(?tree)"], "cost": 4 },
        { "name": "MakeFirewood", "parameters": ["?log"],
          "preconditions": ["log(?log)"], "add": ["hasFirewood"], "cost": 1 }
      ],
      "goal": ["hasFirewood"],
      "options": { "strategy": "backward", "maxIterations": 10000 },
      "expect": { "kind": "plan", "steps": ["GetAxe", "ChopLog(oak3)", "MakeFirewood(oak3)"], "totalCost": 7 }
    }`,
    "full-example",
  );
  assert.equal(s.name, "full-example");
  assert.equal(s.description, "The planner design's worked trace.");
  assert.deepEqual(s.initialFacts.map(String), ["mature(oak3)", "mature(birch7)", "axeAvailable"]);
  assert.deepEqual(
    s.schemas.map((x) => x.name),
    ["GetAxe", "ChopLog", "MakeFirewood"],
  );
  assert.deepEqual(s.schemas[1].parameters.map(String), ["?tree"]);
  assert.deepEqual(s.schemas[1].deleteList.map(String), ["mature(?tree)"]);
  assert.ok(s.schemas[1].cost.kind === "static" && s.schemas[1].cost.cost.value === 4);
  assert.deepEqual(s.goal.conditions.map(String), ["hasFirewood"]);
  assert.equal(s.options.maxIterations, 10000);
  assert.equal(s.options.timeoutMs, undefined);
  assert.ok(s.expectation.kind === "plan");
  assert.deepEqual(
    s.expectation.steps?.map((x) => x.toString()),
    ["GetAxe", "ChopLog(oak3)", "MakeFirewood(oak3)"],
  );
  assert.equal(s.expectation.steps?.[1].equals(ground("ChopLog", "oak3")), true);
  assert.equal(s.expectation.totalCost?.value, 7);
  assert.equal(s.expectation.length, undefined);
  assert.equal(s.expectation.maxTotalCost, undefined);
});

test("validate/broken schemas still load as data (no SchemaSet registration here)", () => {
  const s = load(
    scenario(
      '"schemas": [ { "name": "Bad", "add": ["x(?unbound)"] }, { "name": "Bad", "add": ["y"] } ],',
      '{ "kind": "schemaRejection", "errorKinds": ["unboundEffectVariable", "duplicateSchemaSignature"] }',
    ),
  );
  assert.equal(s.schemas.length, 2);
});

// ---- the real corpus ---------------------------------------------------------------------------

function collectJson(dir: string): string[] {
  const out: string[] = [];
  for (const entry of readdirSync(dir, { withFileTypes: true })) {
    const path = `${dir}/${entry.name}`;
    if (entry.isDirectory()) out.push(...collectJson(path));
    else if (entry.name.endsWith(".json")) out.push(path);
  }
  return out.sort();
}

test("validate/every real corpus file loads successfully", () => {
  const root = new URL("../../../corpus", import.meta.url).pathname;
  const files = collectJson(root);
  assert.ok(files.length > 0, "expected at least one corpus scenario file");
  const failures: string[] = [];
  for (const file of files) {
    const r = loadScenarioFile(file);
    if (!r.ok) failures.push(String(r.error));
  }
  assert.deepEqual(failures, []);
});

test("validate/a missing file is a load error naming the path", () => {
  const r = loadScenarioFile("/nonexistent/dir/missing.json");
  assert.ok(!r.ok);
  assert.equal(r.error.file, "/nonexistent/dir/missing.json");
});

// ---- JSON reader edge cases ----------------------------------------------------------------

function withDescription(rawJsonString: string): string {
  return `{ "name": "t", "description": ${rawJsonString}, "options": { "strategy": "backward" }, "expect": { "kind": "alreadySatisfied" } }`;
}

test("reader/unicode escapes, a surrogate pair and simple escapes decode", () => {
  assert.equal(load(withDescription('"A\\u00e9\\u0041"')).description, "AéA");
  assert.equal(load(withDescription('"\\ud83d\\ude00"')).description, "\u{1F600}");
  assert.equal(load(withDescription('"q\\"b\\\\n\\n\\t\\/"')).description, 'q"b\\n\n\t/');
});

test("reader/lone or mispaired surrogate escapes are rejected", () => {
  for (const s of [
    '"\\ud800"',
    '"\\udc00"',
    '"\\ud800x"',
    '"\\ud800\\u0041"',
    '"\\ud800\\ud800"',
    '"\\ud83d\\"',
  ]) {
    assert.match(rejected(withDescription(s)).detail, /malformed JSON: .*surrogate|bad unicode/, s);
  }
});

test("reader/bad escapes, trailing commas, leading zeros, plus sign, control chars, BOM", () => {
  assert.match(rejected(withDescription('"\\x"')).detail, /bad escape/);
  assert.match(rejected(withDescription('"\\u12"')).detail, /bad unicode escape/);
  assert.match(
    rejected('{ "name": "t", "expect": { "kind": "alreadySatisfied" }, }').detail,
    /malformed JSON/,
  );
  assert.match(rejected(scenario('"options": { "maxIterations": 01 },')).detail, /malformed JSON/);
  assert.match(rejected(scenario('"options": { "maxIterations": +1 },')).detail, /malformed JSON/);
  assert.match(rejected(withDescription('"a\u0001b"')).detail, /control character/);
  assert.match(rejected(withDescription('"a\nb"')).detail, /control character/);
  assert.match(rejected(`﻿${scenario()}`).detail, /malformed JSON: unexpected character/);
});
