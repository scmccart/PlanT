import assert from "node:assert/strict";
import { Fact } from "../../src/unification/fact.ts";
import { Substitution } from "../../src/unification/substitution.ts";
import { type Term, Variable } from "../../src/unification/term.ts";
import { State } from "../../src/fact_store/state.ts";
import { Cost } from "../../src/planner/cost.ts";
import { ActionCost, OperatorSchema, SchemaShapeError } from "../../src/planner/schema.ts";

function cost(value: number): Cost {
  const result = Cost.create(value);
  assert.ok(result.ok);
  return result.value;
}

function v(name: string): Variable {
  const result = Variable.create(name);
  assert.ok(result.ok);
  return result.value;
}

function fact(functor: string, ...args: Term[]): Fact {
  const result = Fact.create(functor, args);
  assert.ok(result.ok);
  return result.value;
}

function schema(options: Parameters<typeof OperatorSchema.create>[0]): OperatorSchema {
  const result = OperatorSchema.create(options);
  assert.ok(result.ok);
  return result.value;
}

// The firewood domain: ?tree is shared between a precondition and both effect lists.
function chopLog(extra: { cost?: ActionCost } = {}): OperatorSchema {
  const tree = v("tree");
  return schema({
    name: "ChopLog",
    parameters: [tree],
    preconditions: [fact("mature", tree), fact("hasAxe")],
    addList: [fact("log", tree), fact("felled", tree)],
    deleteList: [fact("mature", tree)],
    ...extra,
  });
}

function onlyVariable(f: Fact): Variable {
  const arg = f.args[0];
  assert.ok(arg instanceof Variable);
  return arg;
}

Deno.test("create rejects an empty name as err", () => {
  const result = OperatorSchema.create({ name: "" });
  assert.ok(!result.ok);
  assert.ok(result.error instanceof SchemaShapeError);
  assert.equal(result.error.kind, "emptyName");
  assert.equal(result.error.value, "");
  assert.match(result.error.message.toLowerCase(), /name/);
  assert.equal(
    result.error.message,
    'operator schema name must not be empty or whitespace; got ""',
  );
});

Deno.test("create rejects a whitespace-only name", () => {
  assert.ok(!OperatorSchema.create({ name: "   " }).ok);
});

Deno.test("create round-trips all components and defaults the lists to empty", () => {
  const tree = v("tree");
  const s = chopLog();
  assert.equal(s.name, "ChopLog");
  assert.deepEqual(s.parameters, [tree]);
  assert.equal(s.preconditions.length, 2);
  assert.equal(s.addList.length, 2);
  assert.equal(s.deleteList.length, 1);

  const bare = schema({ name: "Idle" });
  assert.deepEqual(
    [
      bare.parameters.length,
      bare.preconditions.length,
      bare.addList.length,
      bare.deleteList.length,
    ],
    [0, 0, 0, 0],
  );
});

Deno.test("create copies and freezes its input arrays", () => {
  const tree = v("tree");
  const parameters = [tree];
  const s = schema({ name: "A", parameters });
  parameters.push(v("other"));
  assert.equal(s.parameters.length, 1);
  assert.ok(Object.isFrozen(s));
  assert.ok(Object.isFrozen(s.parameters));
  assert.ok(Object.isFrozen(s.preconditions));
  assert.ok(Object.isFrozen(s.addList));
  assert.ok(Object.isFrozen(s.deleteList));
});

Deno.test("default cost is static 1; an explicit cost replaces it", () => {
  const def = chopLog().cost;
  assert.equal(def.kind, "static");
  assert.ok(def.kind === "static" && def.cost.equals(cost(1)));

  const explicit = chopLog({ cost: ActionCost.static(cost(4)) }).cost;
  assert.ok(explicit.kind === "static" && explicit.cost.equals(cost(4)));
});

Deno.test("ActionCost.static and computed build frozen tagged values", () => {
  const fixed = ActionCost.static(cost(4));
  assert.equal(fixed.kind, "static");
  assert.ok(Object.isFrozen(fixed));

  const calls: Array<[Substitution, State]> = [];
  const state = State.empty();
  const computed = ActionCost.computed((bindings, s) => {
    calls.push([bindings, s]);
    return cost(9);
  });
  assert.equal(computed.kind, "computed");
  assert.ok(Object.isFrozen(computed));
  assert.ok(computed.kind === "computed");
  assert.ok(computed.evaluate(Substitution.EMPTY, state).equals(cost(9)));
  assert.equal(calls.length, 1);
  assert.equal(calls[0][0], Substitution.EMPTY);
  assert.equal(calls[0][1], state);
});

Deno.test("equal schemas built separately are equal", () => {
  assert.ok(chopLog().equals(chopLog()));
});

Deno.test("equality excludes cost, static or computed", () => {
  const a = chopLog({ cost: ActionCost.static(cost(4)) });
  const b = chopLog({ cost: ActionCost.static(cost(99)) });
  const c = chopLog({ cost: ActionCost.computed(() => cost(4)) });
  assert.ok(a.equals(b));
  assert.ok(a.equals(c));
});

Deno.test("schemas differing in name or any sequence are not equal", () => {
  const tree = v("tree");
  const log = v("log");
  const base = { name: "ChopLog", parameters: [tree] };
  const a = schema({ ...base, preconditions: [fact("mature", tree)] });
  assert.ok(!a.equals(schema({ ...base, name: "Fell", preconditions: [fact("mature", tree)] })));
  assert.ok(
    !a.equals(
      schema({ name: "ChopLog", parameters: [log], preconditions: [fact("mature", tree)] }),
    ),
  );
  assert.ok(!a.equals(schema({ ...base, preconditions: [fact("young", tree)] })));
  assert.ok(
    !schema({ ...base, addList: [fact("log", tree)] })
      .equals(schema({ ...base, addList: [fact("felled", tree)] })),
  );
  assert.ok(
    !schema({ ...base, deleteList: [fact("mature", tree)] })
      .equals(schema({ ...base, deleteList: [fact("young", tree)] })),
  );
});

Deno.test("standardizeApart keeps shared variables shared within one copy", () => {
  const copy = chopLog().standardizeApart();
  const param = copy.parameters[0];
  assert.ok(onlyVariable(copy.preconditions[0]).equals(param));
  assert.ok(onlyVariable(copy.addList[0]).equals(param));
  assert.ok(onlyVariable(copy.addList[1]).equals(param));
  assert.ok(onlyVariable(copy.deleteList[0]).equals(param));
});

Deno.test("standardizeApart is fresh against the original and across copies", () => {
  const original = chopLog();
  const a = original.standardizeApart();
  const b = original.standardizeApart();
  assert.ok(!original.parameters[0].equals(a.parameters[0]));
  assert.equal(original.parameters[0].generation, 0);
  assert.notEqual(a.parameters[0].generation, 0);
  assert.ok(!a.parameters[0].equals(b.parameters[0]));
});

Deno.test("standardizeApart leaves the original unchanged and keeps name and ground facts", () => {
  const original = chopLog();
  const copy = original.standardizeApart();
  assert.ok(original.equals(chopLog()));
  assert.equal(original.parameters[0].generation, 0);
  assert.equal(copy.name, "ChopLog");
  assert.ok(copy.preconditions[1].equals(fact("hasAxe")));
});

Deno.test("standardizeApart transfers the same cost untouched", () => {
  const cost0 = ActionCost.computed(() => Cost.ZERO);
  assert.equal(chopLog({ cost: cost0 }).standardizeApart().cost, cost0);
});

Deno.test("standardizeApart twice replaces the generation rather than stacking", () => {
  const twice = chopLog().standardizeApart().standardizeApart();
  assert.match(twice.parameters[0].toString(), /^\?tree#\d+$/);
});
