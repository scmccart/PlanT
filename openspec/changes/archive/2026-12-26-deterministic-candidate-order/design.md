# Design

## Context

See proposal.md for the motivation. The facts that shape the approach:

- The resolve move pushes one child per fact that matches the selected condition, in the order the fact store yields them. Each child takes the next sequence number, and sequence numbers break ties on `f`. So the yield order decides which of several equal-`f` nodes is expanded first, and through that the plan, the node count, and the closest goal set of a failure.
- With no host ordering, Rust and .NET yield a bucket in hash order, seeded per process (and per set in Rust). TypeScript yields in insertion order. With a host ordering, all three sort stably, so facts the host ranks equal keep the underlying order.
- The audit checked every other place the Rust planner iterates a hash collection and found none that reaches the search (`docs/investigations/2026-12-planner-audit/determinism.md`, section 1). Sorting the candidates removed all variation in 16 of 16 runs.
- The design says "in store order" once and defines it nowhere.
- The canonical condition order already exists in the design, is a total order over ground facts, and is implemented in all three planners and all three corpus runners.

## Goals / Non-Goals

**Goals:**

- One specified order for resolve candidates, the same in every port.
- No change to the fact store's behaviour, its data structures, or the layering. The one addition is a read accessor (D7).
- No change to any existing corpus expectation or trace fixture.

**Non-Goals:**

- A defined enumeration order for the fact store's public queries.
- Removing dependence on schema registration order or on names.

## Decisions

### D1. The planner orders resolve candidates; the store does not

In the resolve move, the planner collects the matches for the selected condition and orders them by the host's candidate ordering, then by the canonical condition order applied to the matched facts. With no host ordering the canonical order is the only key. "Push order" step 2 becomes: for each candidate fact, in the host's order, with ties and the no-ordering case in canonical order, ascending.

Why here: the resolve loop already consumes every match, so collecting them costs nothing new, and the canonical comparison already lives in the planner. Three functions change and no data structure does.

Alternatives considered:

- **Define store order as canonical order.** Every public query becomes repeatable, and "store order" gets a meaning. It moves the canonical comparison down into the fact store, changes the bucket structure in three ports, and either sorts on each query or keeps buckets sorted, which touches the benchmark budgets. It can follow later without undoing this change.
- **Define store order as insertion order.** It reads like Prolog clause order. But two states that compare equal would plan differently, the order after a delete and re-add would need a rule, the state serializer writes facts sorted so a save and load would change the plan, and .NET has no immutable insertion-ordered set.
- **A fixed hasher in Rust.** One line, but the order stays arbitrary, differs from the other ports, and .NET has no matching switch.
- **Withdraw the promises.** No code, but it leaves a success-or-failure flip under a cap in two ports and disagreement between all three.

### D2. Canonical order also breaks the host's ties

A host ordering that ranks some facts equal (nearest-first with two facts at the same distance) is common. Leaving those ties to the store would keep the defect for exactly the hosts that use the feature. The canonical order is appended as the last key, so a total host ordering is unaffected.

### D3. The host comparator is applied to the matched fact, as today

The ordering compares ground facts from the state, not the bindings a match produces. Two matches cannot share a fact, and the design states that two conditions that compare equal under the canonical order are structurally identical, so the combined order is total over a condition's matches and the sort need not be stable.

### D4. Sort only when there is more than one match

A resolve with one match skips the sort. Most resolves in the corpus have at most one.

**What the sort costs, measured (task 8.2, 2026-12-26).** The first benchmark comparison against the pinned reference breached the time threshold on four .NET benchmarks, the worst +128% on a condition matching 50 facts. The comparison itself was the cost: it compared the functor rune by rune on every call, though all the matches of one condition share a functor, and with a host ordering the store sorted the bucket and the planner sorted the matches again. Three changes inside the .NET assembly removed the breach, with no change to the order or to any public API:

- the planner compares the arguments only, since the matches come from one bucket;
- strings are compared by their first differing code unit when neither is a surrogate, which gives the code-point order, and rune by rune otherwise;
- the planner reads the matches unordered through an internal method on the state and sorts once.

After them the comparison reports no breach in 25 benchmarks. The 50-fact case costs 28% to 32% more time and 7% more memory than before the change, the 10-fact case 9%, and a host ordering costs nothing more. Rust and TypeScript still sort twice when a host ordering is set; they have no benchmark gate, and the same two changes can be made there later.

### D5. The fact store says its order is unspecified

The three ports' comments already call the order unspecified. The fact-store spec gains a requirement that says the same, so no later test or document treats insertion or hash order as a contract.

### D6. How the fix is pinned

- **Corpus.** The audit's two smallest worlds, each with a twin listing the same facts in the other order: the plan world (`Use(a)` expected), and the node-count world both with default options (exact steps) and with `maxIterations` 5 (`iterationLimitReached`, because the canonical order gives 6 nodes and the other order gave 5). These scenarios are sensitive to the candidate ordering on purpose. `corpus/FORMAT.md` says an ordering-sensitive scenario is a scenario bug; it gains one stated exception for scenarios whose description says they pin the default order. They carry no `nodesExpanded`, since that pin is checked under eleven orderings.
- **Trace fixtures.** Each runner plans every fixture a second time with no candidate ordering and expects the same events. One new fixture has a condition matching at least eight facts listed out of canonical order. Before the fix, Rust and .NET pass it by chance about once in 8! runs, and TypeScript never does.
- **Unit tests.** Per port, the tests the tasks list: no ordering, a host ordering that ranks every fact equal, a host ordering that decides, a state default ordering with ties and one that decides, and a state built many times. A test that builds one state shows one hash order, so a test meant to fail before the fix builds the state many times (Rust seeds each set) or compares the whole order of eight candidates through the observer (.NET seeds once per process, so repeated builds in one process agree).

### D7. The planner reads the state's default ordering

Added while applying the change. The host's candidate ordering is the one supplied for the call, or else the state's default ordering. All three ports already fall back to the state default inside the store's query. The planner must break that ordering's ties too, or the defect stays for every host that sets a default with ties. It also cannot sort by the canonical order alone when the call supplies no ordering, because that would override a state default.

So the planner needs the effective ordering in hand. In .NET the state already exposes its default inside the assembly. In Rust the field is private to another crate, and in TypeScript it is a private class field, so each gains a read accessor on the state: `default_ordering()` in Rust and `defaultOrdering` in TypeScript, returning the ordering the state was given or nothing. .NET's stays internal, because the planner is in the same assembly and nothing else needs it.

Alternatives considered:

- **Have the store break ties.** That is the first alternative of D1, with the same costs.
- **A query that takes a tie-break comparator.** A larger addition to the store's interface than a getter, for the same effect.
- **Leave a state default's ties unspecified.** Rejected: it keeps the defect for hosts that use the feature, and the "same result in every run" requirement would then need an exception.

The corpus twins alone are weak evidence in Rust and .NET, where the order does not follow the fact list, so the scenarios passed in about half of runs before the fix. The eight-fact trace fixture is the test that fails reliably without the fix.

## Risks / Trade-offs

- [A plan a host has been seeing changes to another plan of the same cost] → Cost does not change; the audit found cost never differed across orders. The release note says which choice is now made and how to steer it with a candidate ordering.
- [A TypeScript host steered the choice by the order it added facts] → Called out in the proposal and the release note. The candidate ordering is the supported way.
- [The canonical order compares names, so renaming a constant changes which fact is tried first] → True today for condition selection as well. Out of scope here.
- [Sorting slows resolves over large buckets] → The sort is skipped for a single match. The benchmarks are rerun against the reference, and a breach is handled as the benchmarking spec says.
- [An existing pin moves after all] → The audit's 42-order corpus run and the fixtures' recorded ordering say none will. The first task group confirms it before anything else is built on the change.

## Migration Plan

No data migrates. The three ports land together because the corpus and fixtures are shared: a port without the fix would fail the new scenarios.
