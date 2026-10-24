import { test } from "node:test";
import assert from "node:assert/strict";
import fc from "fast-check";
import { isVariable, Substitution, unifyFacts, type Variable } from "../../src/unification/mod.ts";
import type { Fact, Term } from "../../src/unification/mod.ts";
import {
  factPair,
  groundHeavyTerm,
  liftedPatterns,
  mkFact,
  variableHeavyTerm,
} from "./arbitraries.ts";

const E: Substitution = Substitution.EMPTY;
const strategies: Record<string, fc.Arbitrary<Term>> = {
  groundHeavy: groundHeavyTerm,
  variableHeavy: variableHeavyTerm,
};

for (const [label, term] of Object.entries(strategies)) {
  test(`mgu is idempotent (${label})`, () => {
    fc.assert(
      fc.property(factPair(term), ([a, b]) => {
        const sigma = unifyFacts(a, b, E);
        if (sigma === undefined) return;
        for (const t of [...a.args, ...b.args]) {
          const once = sigma.apply(t);
          const wrap = (term: Term): Fact => mkFact("t", [term]);
          assert.ok(
            wrap(sigma.apply(once)).equals(wrap(once)),
            `sigma(sigma(${t})) != sigma(${t})`,
          );
        }
      }),
      { numRuns: 256 },
    );
  });

  test(`applying the mgu equalises both sides (${label})`, () => {
    fc.assert(
      fc.property(factPair(term), ([a, b]) => {
        const sigma = unifyFacts(a, b, E);
        if (sigma === undefined) return;
        assert.ok(sigma.applyFact(a).equals(sigma.applyFact(b)), `${a} vs ${b}`);
      }),
      { numRuns: 256 },
    );
  });

  test(`unify is symmetric up to renaming (${label})`, () => {
    fc.assert(
      fc.property(factPair(term), ([a, b]) => {
        const forward = unifyFacts(a, b, E);
        const backward = unifyFacts(b, a, E);
        assert.equal(forward !== undefined, backward !== undefined, `${a} vs ${b}`);
        if (forward === undefined || backward === undefined) return;
        const resolvedAb = forward.applyFact(a);
        const resolvedBa = backward.applyFact(a);
        assert.ok(resolvedAb.equals(forward.applyFact(b)));
        assert.ok(resolvedBa.equals(backward.applyFact(b)));
        assert.ok(
          unifyFacts(resolvedAb, resolvedBa, E) !== undefined,
          `${resolvedAb} ~ ${resolvedBa}`,
        );
      }),
      { numRuns: 256 },
    );
  });
}

const varsIn = (fact: Fact): Set<string> =>
  new Set(fact.args.filter(isVariable).map((v: Variable) => v.toString()));

const generality = {
  groundHeavy: liftedPatterns(false, 2),
  variableHeavySharedAdversarial: liftedPatterns(true, 8),
  nonLinearRepeatedVariables: liftedPatterns(true, 8, true),
};

for (const [label, patterns] of Object.entries(generality)) {
  test(`mgu is most general: complete, minimal, subsumes witness (${label})`, () => {
    fc.assert(
      fc.property(patterns, ([a, b, witness]) => {
        const sigma = unifyFacts(a, b, E);
        // Completeness: a common ground instance exists by construction.
        assert.ok(sigma !== undefined, `unify(${a}, ${b}) failed despite a common instance`);
        // No extraneous bindings.
        const allowed = new Set([...varsIn(a), ...varsIn(b)]);
        for (const [variable] of sigma.entries()) {
          assert.ok(allowed.has(variable.toString()), `${variable} occurs in neither term`);
        }
        // Subsumption: the instantiation still unifies with the witness.
        assert.ok(unifyFacts(sigma.applyFact(a), witness, E) !== undefined, `${a} over-committed`);
        assert.ok(unifyFacts(sigma.applyFact(b), witness, E) !== undefined, `${b} over-committed`);
      }),
      { numRuns: 256 },
    );
  });
}
