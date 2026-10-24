import { test } from "node:test";
import assert from "node:assert/strict";
import { OperatorSchema } from "../../src/planner/schema.ts";
import { SchemaSet, type SchemaValidationError } from "../../src/planner/schema_set.ts";
import { Fact } from "../../src/unification/fact.ts";
import type { Result } from "../../src/unification/result.ts";
import type { TermError, Variable as VariableType } from "../../src/unification/term.ts";
import { Variable } from "../../src/unification/term.ts";

function unwrap<T, E extends { message: string }>(r: Result<T, E>): T {
  if (!r.ok) throw new Error(`unexpected err: ${r.error.message}`);
  return r.value;
}
const v = (n: string): VariableType => unwrap<VariableType, TermError>(Variable.create(n));
const fact = (functor: string, ...args: VariableType[]): Fact => unwrap(Fact.create(functor, args));
const schema = (
  name: string,
  parameters: VariableType[],
  preconditions: Fact[],
  addList: Fact[],
  deleteList: Fact[],
): OperatorSchema =>
  unwrap(OperatorSchema.create({ name, parameters, preconditions, addList, deleteList }));

// Firewood domain, one-parameter form: valid under every rule.
function chopLog(name: string): OperatorSchema {
  const tree = v("tree");
  return schema(
    name,
    [tree],
    [fact("mature", tree), fact("hasAxe")],
    [fact("log", tree), fact("felled", tree)],
    [fact("mature", tree)],
  );
}

function chopLogWithAxeParameter(): OperatorSchema {
  const tree = v("tree");
  const axe = v("axe");
  return schema(
    "ChopLog",
    [tree, axe],
    [fact("mature", tree), fact("hasAxe", axe)],
    [fact("log", tree), fact("felled", tree)],
    [fact("mature", tree)],
  );
}

const unboundEffectVariable = (): OperatorSchema => {
  const tree = v("tree");
  return schema("Careless", [tree], [fact("mature", tree)], [fact("marked", v("stray"))], []);
};
const unusedParameter = (): OperatorSchema => {
  const tree = v("tree");
  return schema(
    "Wasteful",
    [tree, v("unused")],
    [fact("mature", tree)],
    [fact("felled", tree)],
    [],
  );
};
const deleteOnlyParameter = (): OperatorSchema => {
  const spot = v("spot");
  const dirt = v("dirt");
  return schema(
    "Clean",
    [spot, dirt],
    [fact("at", v("agent"), spot)],
    [fact("clean", spot)],
    [fact("dirty", dirt)],
  );
};

function errorsOf(schemas: OperatorSchema[]): ReadonlyArray<SchemaValidationError> {
  const r = SchemaSet.create(schemas);
  if (r.ok) throw new Error("expected err");
  return r.error.errors;
}

test("passing schema succeeds", () => {
  assert.ok(SchemaSet.create([chopLog("ChopLog")]).ok);
});

test("unbound effect variable names the stray variable with a fix", () => {
  const errors = errorsOf([unboundEffectVariable()]);
  assert.equal(errors.length, 1);
  assert.equal(errors[0].kind, "unboundEffectVariable");
  assert.equal(errors[0].schemaName, "Careless");
  assert.equal(errors[0].offendingSymbol, "?stray");
  assert.equal(
    errors[0].message,
    "Schema 'Careless': effect variable '?stray' appears in no parameter or precondition; " +
      "add it to the parameters or constrain it in a precondition.",
  );
});

test("an unbound variable recurring across effect lists is reported once", () => {
  const tree = v("tree");
  const stray = v("stray");
  const errors = errorsOf([
    schema("Dup", [tree], [fact("p", tree)], [fact("a", stray)], [fact("d", stray)]),
  ]);
  assert.equal(errors.length, 1);
});

test("unused parameter also trips unbindable parameter", () => {
  const errors = errorsOf([unusedParameter()]);
  assert.deepEqual(
    errors.map((e) => e.kind),
    ["unusedParameter", "unbindableParameter"],
  );
  assert.equal(errors[0].schemaName, "Wasteful");
  assert.equal(errors[0].offendingSymbol, "?unused");
  assert.equal(
    errors[0].message,
    "Schema 'Wasteful': parameter '?unused' appears in no precondition or effect; " +
      "remove the parameter or use it — it can only ever reach a plan step unbound.",
  );
});

test("different arities are legal overloads", () => {
  assert.ok(SchemaSet.create([chopLog("ChopLog"), chopLogWithAxeParameter()]).ok);
});

test("duplicate signature names the signature", () => {
  const errors = errorsOf([chopLog("ChopLog"), chopLog("ChopLog")]);
  assert.equal(errors.length, 1);
  assert.equal(errors[0].kind, "duplicateSchemaSignature");
  assert.equal(errors[0].schemaName, "ChopLog");
  assert.equal(errors[0].offendingSymbol, "ChopLog/1");
  assert.equal(
    errors[0].message,
    "Schema 'ChopLog': signature 'ChopLog/1' is already registered by another schema; " +
      "plan steps are identified by name/arity, so rename one or change its parameters.",
  );
});

test("three same-signature schemas yield exactly two duplicate errors", () => {
  const errors = errorsOf([chopLog("ChopLog"), chopLog("ChopLog"), chopLog("ChopLog")]);
  assert.equal(errors.length, 2);
  assert.ok(errors.every((e) => e.kind === "duplicateSchemaSignature"));
});

test("multiple violations across schemas are all collected in rule order", () => {
  const errors = errorsOf([
    unboundEffectVariable(),
    unusedParameter(),
    chopLog("ChopLog"),
    chopLog("ChopLog"),
  ]);
  assert.deepEqual(
    errors.map((e) => e.kind),
    ["unboundEffectVariable", "unusedParameter", "unbindableParameter", "duplicateSchemaSignature"],
  );
});

test("empty input yields an empty set", () => {
  const r = SchemaSet.create([]);
  assert.ok(r.ok);
  assert.equal(r.value.schemas.length, 0);
});

test("get round-trips and distinguishes arities", () => {
  const one = chopLog("ChopLog");
  const two = chopLogWithAxeParameter();
  const r = SchemaSet.create([one, two]);
  assert.ok(r.ok);
  assert.equal(r.value.get("ChopLog", 1), one);
  assert.equal(r.value.get("ChopLog", 2), two);
});

test("get of an unregistered signature is undefined", () => {
  const r = SchemaSet.create([chopLog("ChopLog")]);
  assert.ok(r.ok);
  assert.equal(r.value.get("ChopLog", 99), undefined);
  assert.equal(r.value.get("Missing", 1), undefined);
});

test("schemas preserves registration order", () => {
  const list = [chopLog("First"), chopLog("Second"), chopLog("Third")];
  const r = SchemaSet.create(list);
  assert.ok(r.ok);
  assert.deepEqual(r.value.schemas, list);
});

test("a variable bound only by a precondition is legal in effects", () => {
  const tree = v("tree");
  assert.ok(
    SchemaSet.create([
      schema("PreconditionBound", [], [fact("mature", tree)], [fact("felled", tree)], []),
    ]).ok,
  );
});

test("a parameter used only in effects is not unused", () => {
  const tree = v("tree");
  assert.ok(
    SchemaSet.create([schema("EffectOnlyParameter", [tree], [], [fact("felled", tree)], [])]).ok,
  );
});

test("delete-only parameter is rejected as unbindable", () => {
  const errors = errorsOf([deleteOnlyParameter()]);
  assert.equal(errors.length, 1);
  assert.equal(errors[0].kind, "unbindableParameter");
  assert.equal(errors[0].schemaName, "Clean");
  assert.equal(errors[0].offendingSymbol, "?dirt");
  assert.equal(
    errors[0].message,
    "Schema 'Clean': parameter '?dirt' appears in no precondition and no add effect; " +
      "nothing can bind it — add it to a precondition, move it into an add effect, " +
      "or drop the parameter.",
  );
});

test("add-only Move(?from, ?to) registers", () => {
  const from = v("from");
  const to = v("to");
  const agent = v("agent");
  assert.ok(
    SchemaSet.create([
      schema(
        "Move",
        [from, to],
        [fact("at", agent, from)],
        [fact("at", agent, to)],
        [fact("at", agent, from)],
      ),
    ]).ok,
  );
});

test("unbindable alongside a different rule returns both in schema order", () => {
  const errors = errorsOf([deleteOnlyParameter(), unboundEffectVariable()]);
  assert.deepEqual(
    errors.map((e) => e.kind),
    ["unbindableParameter", "unboundEffectVariable"],
  );
});

test("errors are iterable and toString joins messages with '; '", () => {
  const r = SchemaSet.create([unusedParameter()]);
  assert.ok(!r.ok);
  const messages = [...r.error].map((e) => e.message);
  assert.equal(messages.length, 2);
  assert.equal(r.error.toString(), messages.join("; "));
});

test("results are frozen and detached from the input array", () => {
  const input = [chopLog("First")];
  const ok = SchemaSet.create(input);
  assert.ok(ok.ok);
  input.push(chopLog("Second"));
  assert.equal(ok.value.schemas.length, 1);
  assert.ok(Object.isFrozen(ok.value));
  assert.ok(Object.isFrozen(ok.value.schemas));

  const bad = SchemaSet.create([unusedParameter()]);
  assert.ok(!bad.ok);
  assert.ok(Object.isFrozen(bad.error));
  assert.ok(Object.isFrozen(bad.error.errors));
  assert.ok(bad.error.errors.every((e) => Object.isFrozen(e)));
});
