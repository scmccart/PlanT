import fc from "fast-check";
import {
  Constant,
  Fact,
  type Result,
  type Term,
  type TermError,
  Variable,
} from "../../src/unification/mod.ts";

function unwrap<T>(r: Result<T, TermError>): T {
  if (!r.ok) throw new Error(`unexpected err: ${r.error.message}`);
  return r.value;
}

/** Builds a fact, failing the test on an invalid functor. */
export const mkFact = (functor: string, args: ReadonlyArray<Term>): Fact =>
  unwrap(Fact.create(functor, args));

/** Builds a variable, failing the test on an invalid name. */
export const mkVar = (name: string): Variable => unwrap(Variable.create(name));

// Small alphabets maximise collisions, so shared variables and equal constants come up often.
const functor = fc.constantFrom("f", "g", "h");

// Every constant kind, with cross-kind look-alikes (string "1", long 1, double 1) so a unifier
// that compares constants by rendered text instead of kind and value is caught.
const constants: ReadonlyArray<Term> = [
  unwrap(Constant.string("a")),
  unwrap(Constant.string("b")),
  unwrap(Constant.string("1")),
  Constant.long(1n),
  Constant.long(2n),
  unwrap(Constant.double(1)),
  unwrap(Constant.double(1.5)),
  Constant.bool(true),
  Constant.bool(false),
];

const constant: fc.Arbitrary<Term> = fc.constantFrom(...constants);

const variable: fc.Arbitrary<Term> = fc.constantFrom("x", "y", "z").map(mkVar);

/** Ground-heavy term: mostly constants, occasionally a variable. */
export const groundHeavyTerm: fc.Arbitrary<Term> = fc.oneof(
  { weight: 8, arbitrary: constant },
  { weight: 2, arbitrary: variable },
);

/** Variable-heavy term: mostly variables from a 3-name alphabet, so both sides share variables. */
export const variableHeavyTerm: fc.Arbitrary<Term> = fc.oneof(
  { weight: 2, arbitrary: constant },
  { weight: 8, arbitrary: variable },
);

/** A pair of facts sharing functor and arity, with arguments drawn independently. */
export const factPair = (term: fc.Arbitrary<Term>): fc.Arbitrary<[Fact, Fact]> =>
  fc
    .tuple(
      functor,
      fc.integer({ min: 1, max: 3 }),
      fc.array(term, { minLength: 3, maxLength: 3 }),
      fc.array(term, { minLength: 3, maxLength: 3 }),
    )
    .map(([f, arity, argsA, argsB]) => [
      mkFact(f, argsA.slice(0, arity)),
      mkFact(f, argsB.slice(0, arity)),
    ]);

/**
 * Two patterns lifted from a shared ground instance (so a common ground instance exists by
 * construction), plus that witness. `shared` draws variable names from a pool common to both
 * sides; otherwise each side gets a disjoint pool. With `nonLinear`, a variable is named after the
 * ground value it replaces, so the same variable can recur across positions of one fact while every
 * occurrence still agrees with the witness; grounds then come from a three-value pool to make
 * repeats likely. Otherwise variables are named by position (linear patterns).
 */
export const liftedPatterns = (
  shared: boolean,
  varWeight: number,
  nonLinear = false,
): fc.Arbitrary<[Fact, Fact, Fact]> =>
  fc
    .tuple(
      functor,
      fc.array(fc.integer({ min: 0, max: nonLinear ? 2 : constants.length - 1 }), { maxLength: 4 }),
    )
    .chain(([f, indices]) => {
      const useVar = fc.array(
        fc.oneof(
          { weight: varWeight, arbitrary: fc.constant(true) },
          { weight: 10 - varWeight, arbitrary: fc.constant(false) },
        ),
        { minLength: indices.length, maxLength: indices.length },
      );
      return fc.tuple(fc.constant(f), fc.constant(indices), useVar, useVar);
    })
    .map(([f, indices, useA, useB]) => {
      const grounds = indices.map((i) => constants[i]);
      const lift = (use: boolean[], prefix: string): Term[] =>
        grounds.map((g, i) => {
          if (!use[i]) return g;
          const tag = nonLinear ? `v${indices[i]}` : `${i}`;
          return mkVar(shared || nonLinear ? `s${tag}` : `${prefix}${tag}`);
        });
      return [mkFact(f, lift(useA, "a")), mkFact(f, lift(useB, "b")), mkFact(f, grounds)];
    });
