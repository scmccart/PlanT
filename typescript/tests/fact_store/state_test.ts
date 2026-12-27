import { test } from "node:test";
import assert from "node:assert/strict";
import { QueryMatch, State } from "../../src/fact_store/mod.ts";
import { bucketsOfState } from "../../src/fact_store/state.ts";
import type { CandidateOrdering } from "../../src/fact_store/ordering.ts";
import { Fact, GroundFact } from "../../src/unification/fact.ts";
import { Substitution } from "../../src/unification/substitution.ts";
import { Constant, type Term } from "../../src/unification/term.ts";
import { unifyFacts } from "../../src/unification/unify.ts";
import { c, unwrap, v } from "../helpers.ts";

const gfact = (functor: string, ...args: string[]): GroundFact =>
  unwrap(
    GroundFact.create(
      functor,
      args.map((a) => unwrap(Constant.string(a))),
    ),
  );
const pattern = (functor: string, ...args: Term[]): Fact => unwrap(Fact.create(functor, args));
const E: Substitution = Substitution.EMPTY;

const byText = (a: GroundFact, b: GroundFact): number => a.toString().localeCompare(b.toString());
const ascending: CandidateOrdering = byText;
const descending: CandidateOrdering = (a: GroundFact, b: GroundFact) => byText(b, a);

const holdsAll = pattern("holds", v("who"), v("what"));
const matchedFacts = (state: State, pat: Fact, theta = E, ordering?: CandidateOrdering): string[] =>
  [...state.matches(pat, theta, ordering)].map((m) => m.fact.toString());

test("empty state has no facts", () => {
  const state = State.empty();
  assert.equal(state.size, 0);
  assert.deepEqual([...state.facts()], []);
});

test("add increases size and membership; remove reverses it", () => {
  const f = gfact("at", "agent", "camp");
  const added = State.empty().add(f);
  assert.equal(added.size, 1);
  assert.ok(added.contains(f));
  const removed = added.remove(f);
  assert.equal(removed.size, 0);
  assert.ok(!removed.contains(f));
});

test("fromFacts deduplicates", () => {
  const state = State.fromFacts([
    gfact("at", "a", "b"),
    gfact("at", "a", "b"),
    gfact("at", "a", "c"),
  ]);
  assert.equal(state.size, 2);
  assert.equal([...state.facts()].length, 2);
  assert.ok(state.equals(State.fromFacts([gfact("at", "a", "c"), gfact("at", "a", "b")])));
});

test("apply deletes before adds: a fact in both lists stays present", () => {
  const f = gfact("at", "agent", "camp");
  const state = State.fromFacts([f]);
  const result = state.apply([f], [f]);
  assert.ok(result.contains(f));
  assert.equal(result.size, 1);
  assert.ok(State.empty().apply([f], [f]).contains(f));
});

test("apply deletes then adds arithmetic", () => {
  const state = State.fromFacts([gfact("at", "a", "b"), gfact("at", "c", "d")]);
  const result = state.apply(
    [gfact("at", "a", "b"), gfact("at", "zz", "zz")],
    [gfact("holds", "a", "x"), gfact("at", "c", "d")],
  );
  assert.equal(result.size, 2);
  assert.ok(result.contains(gfact("at", "c", "d")));
  assert.ok(result.contains(gfact("holds", "a", "x")));
  assert.equal(state.size, 2, "source unchanged");
  assert.ok(state.contains(gfact("at", "a", "b")));
});

test("emptied buckets are removed so equality and bucket keys stay canonical", () => {
  const state = State.fromFacts([gfact("at", "a", "b"), gfact("holds", "a", "x")]);
  const removed = state.remove(gfact("holds", "a", "x"));
  assert.deepEqual([...bucketsOfState(removed).keys()], ["at/2"]);
  assert.ok(removed.equals(State.fromFacts([gfact("at", "a", "b")])));
  const viaApply = state.apply([gfact("holds", "a", "x")], []);
  assert.deepEqual([...bucketsOfState(viaApply).keys()], ["at/2"]);
});

test("no-op add/remove/apply return the same instance", () => {
  const f = gfact("at", "a", "b");
  const state = State.fromFacts([f]);
  assert.equal(state.add(f), state);
  assert.equal(state.remove(gfact("at", "x", "y")), state);
  assert.equal(state.remove(gfact("nothing", "x")), state);
  assert.equal(state.apply([gfact("at", "x", "y")], [f]), state);
  assert.equal(State.empty().apply([], []).size, 0);
});

test("add and remove share untouched buckets by reference", () => {
  const state = State.fromFacts([gfact("at", "a", "b"), gfact("holds", "a", "x")]);
  const before = bucketsOfState(state);
  for (const next of [state.add(gfact("at", "c", "d")), state.remove(gfact("at", "a", "b"))]) {
    const after = bucketsOfState(next);
    assert.equal(after.get("holds/2"), before.get("holds/2"));
  }
  const grown = bucketsOfState(state.add(gfact("at", "c", "d")));
  assert.notEqual(grown.get("at/2"), before.get("at/2"));
  assert.equal(before.get("at/2")?.size, 1, "parent bucket untouched");
});

test("apply shares untouched buckets across the whole call", () => {
  const state = State.fromFacts([
    gfact("at", "a", "b"),
    gfact("holds", "a", "x"),
    gfact("tree", "oak3"),
  ]);
  const before = bucketsOfState(state);
  const result = state.apply(
    [gfact("at", "a", "b")],
    [gfact("at", "c", "d"), gfact("lit", "fire")],
  );
  const after = bucketsOfState(result);
  assert.equal(after.get("holds/2"), before.get("holds/2"));
  assert.equal(after.get("tree/1"), before.get("tree/1"));
  assert.notEqual(after.get("at/2"), before.get("at/2"));
  assert.equal(after.get("at/2")?.size, 1);
});

test("adding an already-present fact to a bucket does not rebuild that bucket", () => {
  const state = State.fromFacts([gfact("at", "a", "b"), gfact("holds", "a", "x")]);
  const before = bucketsOfState(state);
  const result = state.apply([], [gfact("at", "a", "b"), gfact("lit", "fire")]);
  assert.equal(bucketsOfState(result).get("at/2"), before.get("at/2"));
});

test("State, its maps, and its public surface are immutable", () => {
  const state = State.fromFacts([gfact("at", "a", "b")]);
  assert.ok(Object.isFrozen(state));
  assert.throws(() => {
    (state as unknown as { size: number }).size = 9;
  }, TypeError);
  assert.throws(() => {
    (state as unknown as { extra: number }).extra = 1;
  }, TypeError);
  // Object.freeze cannot stop Map.set; the real guarantee is that no public member exposes the
  // maps (the @internal bucketsOfState is the only accessor and is off the barrel).
  const buckets = bucketsOfState(state);
  assert.ok(Object.isFrozen(buckets));
  for (const bucket of buckets.values()) assert.ok(Object.isFrozen(bucket));
  // No own or prototype property hands out a map, mutable or otherwise.
  const surface = [
    ...Object.getOwnPropertyNames(state),
    ...Object.getOwnPropertyNames(Object.getPrototypeOf(state)),
  ];
  assert.deepEqual(surface.sort(), [
    "add",
    "apply",
    "constructor",
    "contains",
    "defaultOrdering",
    "equals",
    "facts",
    "matches",
    "remove",
    "size",
  ]);
  // Derived values come from fresh storage: results never alias a mutable parent map.
  for (const f of state.facts()) assert.ok(f instanceof GroundFact);
});

test("matches: present ground pattern yields one match with the theta unchanged", () => {
  const state = State.fromFacts([gfact("at", "agent", "camp")]);
  const results = [...state.matches(pattern("at", c("agent"), c("camp")), E)];
  assert.equal(results.length, 1);
  assert.ok(results[0] instanceof QueryMatch);
  assert.ok(results[0].fact.equals(gfact("at", "agent", "camp")));
  assert.equal(results[0].bindings, E);
});

test("matches: absent ground pattern yields nothing", () => {
  const state = State.fromFacts([gfact("at", "agent", "camp")]);
  assert.deepEqual(matchedFacts(state, pattern("at", c("agent"), c("shed"))), []);
  assert.deepEqual(matchedFacts(State.empty(), pattern("at", c("agent"), c("shed"))), []);
});

test("matches: ground probe enumerates no bucket and never consults an ordering", () => {
  let calls = 0;
  const counting: CandidateOrdering = (a: GroundFact, b: GroundFact) => {
    calls++;
    return byText(a, b);
  };
  const state = State.fromFacts(
    [gfact("at", "a", "b"), gfact("at", "c", "d"), gfact("at", "e", "f")],
    counting,
  );
  const probe = pattern("at", c("c"), c("d"));
  assert.equal([...state.matches(probe, E)].length, 1);
  assert.equal([...state.matches(probe, E, counting)].length, 1);
  assert.equal([...state.matches(pattern("at", c("c"), c("zz")), E, counting)].length, 0);
  assert.equal(calls, 0);
  // Contrast: a non-ground query over the same bucket does sort.
  [...state.matches(pattern("at", v("x"), v("y")), E)];
  assert.ok(calls > 0);
});

test("matches applies theta before checking groundness", () => {
  const state = State.fromFacts([gfact("at", "agent", "camp")]);
  const pat = pattern("at", v("who"), c("camp"));
  const theta = unifyFacts(pattern("who", v("who")), pattern("who", c("agent")), E);
  assert.ok(theta !== undefined);
  const results = [...state.matches(pat, theta)];
  assert.equal(results.length, 1);
  assert.equal(results[0].bindings, theta, "fast path hands theta back unchanged");
});

test("matches: missing bucket yields nothing", () => {
  assert.deepEqual(matchedFacts(State.empty(), pattern("at", v("w"), v("x"))), []);
});

test("matches: non-ground pattern binds variables per candidate", () => {
  const state = State.fromFacts([gfact("at", "agent", "camp"), gfact("at", "axe1", "shed")]);
  const results = [...state.matches(pattern("at", c("agent"), v("where")), E)];
  assert.equal(results.length, 1);
  assert.ok(results[0].fact.equals(gfact("at", "agent", "camp")));
  assert.equal(results[0].bindings.walk(v("where")).toString(), "camp");
});

test("matches: only the functor/arity bucket is enumerated", () => {
  const state = State.fromFacts([
    gfact("at", "agent", "camp"),
    gfact("holds", "agent", "axe1"),
    gfact("holds", "agent"),
  ]);
  assert.deepEqual(matchedFacts(state, holdsAll), ["holds(agent, axe1)"]);
});

test("matches is lazy: the bucket is not sorted until iteration begins", () => {
  let calls = 0;
  const counting: CandidateOrdering = (a: GroundFact, b: GroundFact) => {
    calls++;
    return byText(a, b);
  };
  const state = State.fromFacts([gfact("holds", "a", "x"), gfact("holds", "a", "y")]);
  const it = state.matches(holdsAll, E, counting);
  assert.equal(calls, 0);
  it.next();
  assert.ok(calls > 0);
});

test("ordering argument controls yield order", () => {
  const state = State.fromFacts([gfact("holds", "agent", "saw1"), gfact("holds", "agent", "axe1")]);
  assert.deepEqual(matchedFacts(state, holdsAll, E, ascending), [
    "holds(agent, axe1)",
    "holds(agent, saw1)",
  ]);
  assert.deepEqual(matchedFacts(state, holdsAll, E, descending), [
    "holds(agent, saw1)",
    "holds(agent, axe1)",
  ]);
});

test("per-call ordering wins over the default ordering", () => {
  const state = State.fromFacts(
    [gfact("holds", "agent", "axe1"), gfact("holds", "agent", "saw1")],
    ascending,
  );
  assert.deepEqual(matchedFacts(state, holdsAll, E, descending), [
    "holds(agent, saw1)",
    "holds(agent, axe1)",
  ]);
});

test("default ordering applies when no per-call ordering is given, and survives apply", () => {
  const state = State.fromFacts(
    [gfact("holds", "agent", "axe1"), gfact("holds", "agent", "saw1")],
    descending,
  );
  assert.deepEqual(matchedFacts(state, holdsAll), ["holds(agent, saw1)", "holds(agent, axe1)"]);
  const derived = state.apply([], [gfact("holds", "agent", "hatchet1")]);
  assert.deepEqual(matchedFacts(derived, holdsAll), [
    "holds(agent, saw1)",
    "holds(agent, hatchet1)",
    "holds(agent, axe1)",
  ]);
  assert.deepEqual(
    matchedFacts(state.add(gfact("holds", "agent", "zz")), holdsAll)[0],
    "holds(agent, zz)",
  );
  assert.deepEqual(matchedFacts(state.remove(gfact("holds", "agent", "saw1")), holdsAll), [
    "holds(agent, axe1)",
  ]);
});

// --- reading the default ordering (change `deterministic-candidate-order`, design D7; openspec
// `fact-store`: "A state's default ordering can be read by the planner") ---

test("defaultOrdering: reads the ordering the state was given", () => {
  const state = State.fromFacts(
    [gfact("holds", "agent", "axe1"), gfact("holds", "agent", "saw1")],
    descending,
  );
  assert.equal(state.defaultOrdering, descending);
  // It is read-only: a write throws in strict mode and changes nothing.
  assert.throws(() => {
    (state as unknown as { defaultOrdering: CandidateOrdering }).defaultOrdering = ascending;
  }, TypeError);
  assert.equal(state.defaultOrdering, descending);
});

test("defaultOrdering: is undefined for a state given no ordering", () => {
  const facts = [gfact("holds", "agent", "axe1")];
  for (const state of [State.empty(), State.fromFacts(facts), State.fromFacts(facts, undefined)]) {
    // The member must exist: without this, a state with no such member reads `undefined` too.
    assert.ok("defaultOrdering" in state, "State has no defaultOrdering member");
    assert.equal(state.defaultOrdering, undefined);
  }
});

test("defaultOrdering: is the same on every derived state", () => {
  const axe = gfact("holds", "agent", "axe1");
  const hatchet = gfact("holds", "agent", "hatchet1");
  const state = State.fromFacts([axe, gfact("holds", "agent", "saw1")], descending);

  // A derivation that changes the fact set, and one that changes nothing.
  assert.equal(state.apply([axe], [hatchet]).defaultOrdering, descending);
  assert.equal(state.apply([], []).defaultOrdering, descending);
  assert.equal(state.add(hatchet).defaultOrdering, descending);
  assert.equal(state.remove(axe).defaultOrdering, descending);
  // Through a state that holds nothing: the last bucket is removed, the ordering is not.
  assert.equal(state.apply([...state.facts()], []).add(hatchet).defaultOrdering, descending);

  // A state given no ordering does not gain one by derivation.
  const unordered = State.fromFacts([axe]);
  for (const derived of [
    unordered.add(hatchet),
    unordered.remove(axe),
    unordered.apply([axe], [hatchet]),
  ]) {
    assert.ok("defaultOrdering" in derived, "State has no defaultOrdering member");
    assert.equal(derived.defaultOrdering, undefined);
  }
});

test("ordering never affects equality or the result set", () => {
  const facts = [gfact("at", "agent", "camp"), gfact("at", "axe1", "shed")];
  const plain = State.fromFacts(facts);
  const ordered = State.fromFacts(facts, () => 0);
  assert.ok(plain.equals(ordered));
  assert.ok(ordered.equals(plain));
  assert.deepEqual(
    matchedFacts(plain, pattern("at", v("a"), v("b")), E, ascending).sort(),
    matchedFacts(ordered, pattern("at", v("a"), v("b")), E, descending).sort(),
  );
});

test("equality ladder: insertion order, differing sets, differing sizes", () => {
  const a = State.fromFacts([gfact("at", "a", "b"), gfact("holds", "a", "x")]);
  const b = State.fromFacts([gfact("holds", "a", "x"), gfact("at", "a", "b")]);
  assert.ok(a.equals(b));
  assert.ok(!a.equals(State.fromFacts([gfact("at", "a", "b"), gfact("holds", "a", "y")])));
  assert.ok(!a.equals(State.fromFacts([gfact("at", "a", "b")])));
  assert.ok(!a.equals(State.fromFacts([gfact("at", "a", "b"), gfact("at", "a", "c")])));
  assert.ok(!a.equals(State.empty()));
  assert.ok(State.empty().equals(State.empty()));
  assert.ok(a.add(gfact("lit", "f")).remove(gfact("lit", "f")).equals(a));
});
