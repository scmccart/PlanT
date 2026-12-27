# Design

## Context

See proposal.md for motivation. Facts from the design and the three ports that shape the approach:

- The search loop has one bound checkpoint, before each pop. It checks cancellation, then the iteration cap, then the timeout. Nothing is checked while a node is expanded.
- Every pushed node takes the next sequence number, starting with the root at 0. The number of nodes created so far is therefore already known in every port, and it equals the number of `NodeCreated` events.
- `nodesExpanded` counts pops only ("Search Space" in `docs/designs/planner.md`).
- "Push order" step 3 describes a regress as "the depth-first product over conditions". All three ports instead build the complete list of discharge branches for one operator and add effect first, one condition at a time, and loop over the finished list afterwards. The list for a node with `k` remaining conditions, each matched by `m` add effects, has up to `(m + 1)^k` entries before the first child is pushed.
- The failure kind is documented as a closed set in Rust and TypeScript, and is an enum in .NET. The diagnostics value has a public constructor in .NET and TypeScript.
- The default iteration cap is 20,000 in all three ports and in `corpus/FORMAT.md`. The planner design does not state it.
- The audit measured the Rust port, before `deterministic-candidate-order`: 125,894 nodes pushed at a peak of 127 MiB and 424,798 at 436 MiB on seed 8680, so about 1 KiB a node on that world. No other port and no other world was measured for node size.

## Goals / Non-Goals

**Goals:**
- A call under default options creates at most a fixed number of nodes.
- A tripped bound ends the call within the work of one candidate, not one expansion.
- A search that stays under the limit is the same search: same push order, same sequence numbers, same events, same pinned node counts.
- One rule in every port.

**Non-Goals:**
- A bound on bytes. The limit bounds a count, and the size of a node still grows with its open conditions, plan, and constraints.
- A bound on time under default options. Time is bounded when the host sets `timeout`.
- Returning a plan from a node that was created but not expanded when a bound trips.

## Decisions

### 1. Count nodes created, the root included

`nodesCreated` is the number of nodes pushed onto the open list during the call. It is the next sequence number, and the number of `NodeCreated` events. A goal that already holds runs no search and reports zero.

`maxNodesCreated` caps it. Before every push, the root's included, the planner checks `nodesCreated < maxNodesCreated`. If the check fails, the call returns `NodeLimitReached`. So `nodesCreated` never exceeds the limit, and the failure means a node that had passed every other check could not be pushed. A candidate that is rejected is never a reason to fail on the limit.

*Corrected while applying, 2026-12-26.* The spec scenario "A rejected candidate does not trip the limit" first used `Mark(?x)` alone. In that world `ready` has no candidate at all, so it is the condition selected and nothing is rejected. The scenario now has a second schema, `Ready` (adds `ready`, deletes `marked(a)`), so that each condition has one candidate and whichever is selected has it rejected. The outcome is the same.

A limit of zero fails before the root is pushed, with no event, whatever else is set. This is the one place where a cancelled call does not report `Cancelled`. It mirrors `maxIterations` zero and keeps the push rule free of special cases.

Why created and not live nodes: see "Alternatives considered".

### 2. Names

```plaintext
PlannerOptions:
  maxNodesCreated   — cap on nodes pushed onto the open list, root included (default 200,000)

Failure kind:    NodeLimitReached
Diagnostics:     nodesCreated
```

The option can be removed for a call in the way each port already removes `maxIterations`. `NodeLimitReached` sits beside `IterationLimitReached`: one names the cap on pops, the other the cap on pushes.

### 3. Default 200,000, and fixed

Ten times the default iteration cap. The grounds:

- On the one world with a measurement, 200,000 nodes is about 200 MiB in Rust. The audit's kill cap was 2 GiB.
- Ordinary searches are far below it. The largest `nodesExpanded` pin in the corpus is 164, and the design records 6,653 for `survival-agent` with `branchOverTiedConditions` on.
- With a ratio of ten, the iteration cap still trips first on a search that averages fewer than ten children an expansion, so existing `IterationLimitReached` outcomes are expected to stay.

No better-grounded number was found. Task 1.1 measures what the corpus, the trace fixtures, the benchmarks, and the visualizer presets create today, and task 6.2 measures peak memory at the limit in each port. Either can send the number back to the user. It is not adjusted during implementation.

The default is a fixed number, not ten times whatever `maxIterations` the host sets. A host that raises the iteration cap to 1,000,000 would otherwise get a limit of 10,000,000 nodes without asking for it, which is the problem this change removes. A host that raises one bound decides the other.

### 4. Three checkpoints

| Checkpoint | When | Checks, in order |
|---|---|---|
| Expansion | before each pop (as today) | cancellation, iteration cap, timeout |
| Candidate | inside an expansion: before each condition is selected, and before each candidate is examined | cancellation, timeout |
| Push | before each push, the root's included | created-node limit |

A candidate is what "Search Observation" already calls one: a matching fact in a resolve, or one discharge branch in a regress. Each gives exactly one `NodeCreated` or `CandidateRejected`.

*Added while applying, 2026-12-26.* The candidate checkpoint also runs before each condition is selected. Without it, a signal set during the last candidate of one selected condition would still be followed by the `ConditionSelected` event of the next one under `branchOverTiedConditions`, which contradicts "delivers no further event" below and the `search-observation` scenario "Cancelled from inside an event". The pseudocode below shows the checks at the candidates only.

This is what "cannot overrun by much" means:

- **Created-node limit:** not at all. `nodesCreated` never exceeds it.
- **Cancellation and timeout:** once the signal is set or the clock has passed the timeout, the planner finishes the candidate in hand and examines no other. It creates no further node and delivers no further event.
- **Work between two checks:** at most one candidate. That is one unification of the selected condition, one step of the discharge walk (at most one unification for each remaining condition and add effect), one clobber probe, one constraint check, one heuristic call, and one observer call. None of these grows with the number of children. Time spent inside a host callback is the host's.

The clock is read only when a timeout is set, as today. The iteration cap is not rechecked inside an expansion, because the count of pops cannot change there.

```plaintext
loop:
  if cancelled | iterations exceeded | timed out:   return Failure(kind, diagnostics)     // expansion checkpoint
  ...
  for c in C:
    for fact in s0.candidates(c):
      if cancelled | timed out:                     return Failure(kind, diagnostics)     // candidate checkpoint
      ... unify, checkNogoods ...
      if nodesCreated = maxNodesCreated:            return Failure(NodeLimitReached, ...) // push checkpoint
      push(...)
    for schema in schemas, effect in o.add that unifies with c:
      for each discharge branch, produced one at a time:
        if cancelled | timed out:                   return Failure(kind, diagnostics)     // candidate checkpoint
        ... clobberProbe, checkNogoods, planLengthExceeded ...
        if nodesCreated = maxNodesCreated:          return Failure(NodeLimitReached, ...) // push checkpoint
        push(...)
```

Alternative: check every N candidates. It saves a flag read and a clock read for each candidate, but the guarantee becomes "at most N more nodes" and N has to be justified. A candidate already costs a unification, a probe, and usually an allocation, so the check is small beside it. Tasks 2.4 and 3.4 measure it.

### 5. The discharge walk yields one branch at a time

"Push order" step 3 already gives the order: for each remaining condition in turn, the free-match discharge, the binding discharges in add-list order, then the not-discharged branch, as a depth-first product. Each port produces branches in exactly that order, one at a time, and hands each to the candidate checkpoint before producing the next. It holds one path of the walk, whose length is the number of remaining conditions, and never the whole product.

This is required for decision 4 to hold. With the list built first, a check at the push runs only after the list exists, and the list is the part that grows without bound.

The breadth-first list the ports build today and the depth-first walk give the same order: the choice at the first condition is the most significant, and within a condition the order is free match, bindings, kept. So sequence numbers, pinned node counts, and trace fixtures do not move. The existing corpus pins and fixtures are the check.

This is not the "lazy child generation" that proposal.md puts out of scope. Every child of an expanded node is still created during that expansion, in the same order.

Alternative: keep the list and cap its length. A long list can still yield few children, because the clobber check rejects branches, so a cap on the list would fail searches that the created-node limit allows.

### 6. What a stop inside an expansion reports

- `nodesExpanded` includes the node being expanded. It was popped.
- `nodesCreated` and the closest goal set cover every node pushed so far.
- The kind is the bound that tripped, even if an unground solution was skipped earlier (ADR-0005's rule for the other bounds).
- The planner does not look through the open list for a solution node first. A stopped search returns a failure, as it does on the other bounds, even when a node with no open conditions has already been created. The diagnostics do not say whether one was.

### 7. Events

No event kind is added. A bound is an outcome, and outcomes are not events today.

A stop inside an expansion cuts the events short. They are the first events of the unbounded search and nothing follows. One reading rule changes: "a `ConditionSelected` with nothing after it means nothing could supply the condition" holds except for the last selection of a call that ended on cancellation, the timeout, or the created-node limit. "Search Observation" in the planner design gains that sentence.

### 8. Corpus and fixtures

`corpus/FORMAT.md` gains the option `maxNodesCreated` and the failure kind `nodeLimitReached`. No expectation field is added. A runner that sees `nodeLimitReached` expected also requires `nodesCreated` to equal the limit in force, which costs nothing to author. Agreement on `nodesCreated` for plans comes from the trace fixtures, whose runners compare it with the count of created events.

The hand-written world: no facts, `Fill` adds `done`, `p(a)`, `p(b)`, and the goal is `done` plus `n` conditions `p(?v1)` to `p(?vn)`. `done` has one candidate and `p/1` has two, so `done` is selected. The one regress walks the `n` remaining conditions, and each can be discharged by `p(a)`, discharged by `p(b)`, or kept. That is `3^n` children, none rejected, and the first one has no open conditions. For `n = 5` the search needs 1 + 243 = 244 nodes and then pops the first child as the plan `Fill`. **These counts are worked out from "Push order". They have not been run.** Task 5.1 runs them. A different count is a finding to report, and the spec delta is corrected and approved again before the scenario is committed.

The audit worlds:

- Seed 8680's operator `S0` had a computed cost that always returned 1. The corpus cost registry cannot express that, so the scenario uses the static cost 1. Task 1.2 confirms the search is the same.
- The audit ran seed 52638 with `maxIterations` 1,500 and `maxPlanLength` 8, not with default options. The scenario keeps `maxPlanLength` 8 and uses the default iteration cap and node limit.
- Both were measured before `deterministic-candidate-order`, under Rust's hash order. Task 1.2 measures them again under the canonical order before any port work starts.
- Each default-limit scenario creates 200,000 nodes, which is slower and larger than the corpus's other scenarios. Three scenarios do this (`node-limit-default` and the two audit worlds). Tasks 5.2 and 5.3 record the added time and memory for each port.

One trace fixture, `node-limit-ends-the-events`, plans `firewood-basic` with `maxNodesCreated` 4. Its events are the first twelve of the `firewood-basic` trace, ending with the selection of `axeAvailable` at node 3: the fact that would resolve it is the fifth node.

### 9. A new ADR that amends ADR-0002

ADR-0002 decision 1 lists the failure kinds and decision 2 says the token "is polled at the same per-expansion checkpoint as the bounds". This change adds a kind, adds a bound that is on by default, and moves the checkpoint. The failure kind is called an ADR-governed contract in the code. So the decision is recorded in a new ADR, and ADR-0002 gets a dated amendment note that points to it, as ADR-0009 did for ADR-0014. The new ADR takes the next free number when task 1.3 is done.

### 10. Versioning

Under ADR-0007 decision 6, a breaking change before 1.0 bumps the shared minor version and releases every language. The new failure kind, the diagnostics constructors, and the default-on limit are each breaking, so the pull request title is `feat!:` with no scope.

## Alternatives considered

- **Lazy child generation**: keep a partly expanded node on the open list and create its children as later pops ask for them. It bounds the open list much more tightly. It also changes sequence numbers, every pinned node count, the event contract, and what `nodesExpanded` means, and it needs a proof that the same plans are found. That is a change to the search, and it belongs with the work on condition selection, not with a bug fix.
- **A limit on the size of the open list** (live nodes, not nodes created): closer to memory in use, because popped nodes are freed. But the open list only shrinks by one for each pop, and the iteration cap already bounds pops, so the two limits differ by at most 20,000 under default options. It adds a second count to explain, and it has no existing event to check against. `nodesCreated` is already the sequence number.
- **A limit in bytes**: what a host actually wants to cap. None of the three runtimes gives a cheap, exact measure of the bytes a search holds, the same search would stop at different points in each port, and no corpus scenario could pin it. It can be built later on top of this count.
- **A count of candidates examined**, created or rejected: this would also bound time under default options. It is a third count with no meaning for memory. See the first risk below.
- **Off by default**: no host breaks, and no host is protected.

## Risks / Trade-offs

- [Time under default options is still unbounded when candidates are rejected instead of created. The audit's seed 62211 call ran for 7 minutes at a steady 1.3 GiB, and steady memory suggests few nodes were being created.] → The candidate checkpoint makes `timeout` and cancellation end such a call promptly. Task 6.3 measures seed 62211 under the new default and records the result. If it still runs for minutes, that is reported as a finding for a later change.
- [The limit bounds a count. A world with large nodes can still use much more than 200 MiB.] → Task 6.2 measures peak memory at the limit on both audit worlds in each port. Above 1 GiB in any port, the task stops and the default goes back to the user.
- [A slow success becomes a failure. `node-limit-default` has a one-step plan and fails under default options, because expanding the root needs 531,442 nodes.] → The failure names the limit, and the guide says to raise it. The corpus pins this openly.
- [An existing outcome moves. The .NET benchmarks set iteration caps of 200,000 and 1,000,000, and a visualizer preset expects `iterationLimitReached` at the default cap.] → Task 1.1 counts nodes created for all of them before any code changes. A benchmark that needs more sets the limit itself. A corpus, fixture, or preset outcome that would move stops the work.
- [The audit worlds may behave differently under the canonical candidate order.] → Task 1.2 measures first. If a world no longer reaches the limit, the scenario is not written and the user chooses a replacement.
- [A clock read for each candidate costs time when a timeout is set.] → Benchmarks compare before and after, with and without a timeout.
- [Unit tests that step a fake clock or cancel from a callback assume the check comes after the expansion.] → Each port's task updates them and lists which moved.
- [A host that matches the failure kind completely stops compiling, or in .NET falls through at run time.] → The release note says what to add. In .NET the new member goes at the end of the enum, so existing numeric values stay.

## Migration Plan

1. Contract first: the ADR, the planner design, and the format documents.
2. One port at a time. Each port's own tests cover the new behaviour, and its corpus runner learns the new option and kind without any corpus file using them yet.
3. The corpus scenarios and the trace fixture land once, after all three runners accept them.
4. Hosts: add a case for `NodeLimitReached`; pass `nodesCreated` where they construct diagnostics; set `maxNodesCreated` higher, or remove it, for searches known to be large.

Rollback is a revert of the pull request. No stored data is involved.

## Open Questions

- Should the visualizer let the user change the limit, as it does the iteration cap? Deferred: the library default applies there today, and the answer does not change this design.
- Should a later change bound candidates examined, if task 6.3 shows calls that still run long? It depends on that measurement.
