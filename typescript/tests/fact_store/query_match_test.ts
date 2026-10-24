import { test } from "node:test";
import assert from "node:assert/strict";
import { QueryMatch } from "../../src/fact_store/mod.ts";
import { GroundFact } from "../../src/unification/fact.ts";
import { Substitution } from "../../src/unification/substitution.ts";
import { Constant } from "../../src/unification/term.ts";

const fact = (name: string): GroundFact => {
  const arg = Constant.string(name);
  const g = arg.ok ? GroundFact.create("at", [arg.value]) : undefined;
  if (!g?.ok) throw new Error("setup");
  return g.value;
};

test("QueryMatch is frozen and compares fact and bindings structurally", () => {
  const m = QueryMatch.create(fact("a"), Substitution.EMPTY);
  assert.ok(Object.isFrozen(m));
  assert.ok(m.equals(QueryMatch.create(fact("a"), Substitution.EMPTY)));
  assert.ok(!m.equals(QueryMatch.create(fact("b"), Substitution.EMPTY)));
});
