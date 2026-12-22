# Design

## Context

See proposal.md for motivation. The three ports share one search loop and push order (`docs/designs/planner.md`, "Push order"), and corpus scenarios pin node counts across them. Relevant facts from the code:

- Sequence numbers are assigned only to nodes that are pushed, starting with the root at 0, in all three ports. They already identify a node within a call.
- The three rejection points are the resolve constraint check, the regress clobber probe with its constraint check, and the plan-length check. Today each discards the candidate without saying why.
- Options already carry host callbacks (heuristic, candidate ordering, clock), documented as pure.
- Variable generations come from a process-wide counter in every port, so raw variable numbers differ between runs.
- ADR-0009 says a nogood is "never shown to a user".

## Goals / Non-Goals

**Goals:**
- One search loop per port, observed in place.
- No event work when there is no observer.
- The same event sequence in every port.

**Non-Goals:**
- A stable serialized format. The fixture format is for tests.

## Decisions

### 1. An optional callback in the planner options

| Port | Shape |
|---|---|
| .NET | `Action<SearchEvent>? Observer { get; init; }` |
| Rust | `with_observer(Option<SearchObserver>)`, where `SearchObserver = Arc<dyn Fn(&SearchEvent) + Send + Sync>`, like `PlanningHeuristic` |
| TypeScript | `observer?: (event: SearchEvent) => void` |

Alternatives: returning a recorded trace in the outcome would force an unbounded recording on every host that wants part of it. An iterator that steps the search would turn the planner inside out and add a second way to drive it. A separate `planWithTrace` would invite a second loop.

An observer has side effects, unlike the heuristic. That is acceptable because nothing flows back: the planner ignores it, and events are immutable values. Concurrent calls sharing an observer deliver to it concurrently, and synchronizing it is the host's job.

### 2. The events

```plaintext
SearchEvent =
  NodeCreated       { node, parent?, move?, open, g, h, planLength }
  NodeExpanded      { node }
  ConditionSelected { node, condition }
  CandidateRejected { node, condition, candidate, reason }
  SolutionAccepted  { node }
  SolutionSkipped   { node, ungrounded }

Move      = Resolved { condition, fact } | Regressed { condition, operator name, operator arguments, supplied }
Candidate = Fact(fact) | Operator(name)
Reason    = DeletesNeeded { fact } | ViolatesConstraint { fact } | PlanLengthLimit
```

- `node` and `parent` are sequence numbers. `f` is `g + h`, so it is not repeated.
- The operator's arguments are its parameters under the child's bindings, so the move reads as `Chop(oak1)` or `Chop(?t)`.
- `supplied` holds the other open or protected conditions the instance discharged, in the order the discharge walk visits them: open ones, then protected ones, each in canonical order.
- `condition` is rendered under the expanded node's bindings, and `open` under the created node's.
- An operator candidate is named only. A rejected way of applying it has no node, and its bindings could mislead.

Each port expresses these as its usual closed-union idiom. Rust marks them `#[non_exhaustive]`. .NET and TypeScript document that kinds may be added.

There is no end event: the returned outcome already says how the search ended.

### 3. Order

Events follow the documented push order. For each expansion: `NodeExpanded`; then either the solution event, or for each selected condition `ConditionSelected` followed by its creations and rejections in candidate order. An event is delivered at the point where its action happens, after the node has been pushed.

A rejection is reported where the candidate is discarded today, so the checks keep their order. The first violated constraint in walk order is the one reported, and so is the first identical delete in probe order. A branch that breaks more than one rule therefore has one deterministic reason.

An add effect that does not unify with the condition is not a candidate and is not reported. Neither is a stored fact that does not match.

### 4. Reporting a rejection without exposing nogoods

Both clobber rejections happen only when the deleted fact and the needed fact have become identical under the bindings. One fact therefore describes the collision, and no `(deleted, needed)` pair has to become public. Nogoods still pending on a live branch are not reported. ADR-0014 amends ADR-0009's sentence to say this, and `planner.md` is updated to match.

This requires the constraint check to return which nogood was violated instead of only that one was. That is internal in every port.

### 5. No cost without an observer

Bindings are applied to facts only inside a branch that has tested for an observer. The hot path gains that test at each event point and nothing else. The existing same-runner benchmark comparison checks this in .NET, and the Criterion benches check it in Rust.

### 6. Shared fixtures

`fixtures/search-trace/<case>.json` holds a corpus scenario's name, an optional options override, and the expected events. A `README.md` specifies the format. Each runner loads the scenario from `corpus/`, plans under the canonical ascending candidate ordering that `corpus/FORMAT.md` defines (the default order is hash-dependent in Rust), and renumbers variables by first appearance within the trace: `?t`, `?t'1`, and so on, per name.

They are not corpus scenarios because the corpus states outcomes and must stay readable to someone who does not know the search. `fixtures/**` already triggers all three workflows.

| Case | Pins |
|---|---|
| `firewood-basic` | resolve and regress on the design's worked trace |
| `woodcutter-step-reuse` | supplied conditions |
| `protected-condition-readded-with-binding` | a supplied protected condition |
| `selection-commitment-boundary` | an operator rejected for deleting a needed fact |
| `nogood-violated-by-regress-binding` | an operator rejected by a constraint |
| `clobber-multi-argument` | a stored fact rejected by a constraint |
| `length-cap-exhaustion` | the plan-length limit |
| `deletes-needed-before-length-limit`, `constraint-before-length-limit` | which reason wins when two apply, and the `options` override |
| `unground-solution-keeps-searching` | a skipped and then an accepted solution |
| `selection-loses-order-independent-plan-branching` | several selected conditions at one node |
| `unsolvable-goal` | a condition nothing can supply |

Every case is short enough to check by hand. The first draft listed `fetch-and-return-selection-commitment` (380 events) and `reuse-beyond-selection-branching` (298), which are not, so smaller scenarios with the same events replaced them during implementation.

Expected events are generated once from one port and then checked by hand against `planner.md` before the other ports are compared with them. Otherwise the fixture would only record that port's behaviour.

## Risks / Trade-offs

- [Adding events changes the search by accident] → Corpus node-count pins stay untouched, and each port also runs the corpus with and without an observer and compares outcomes.
- [The event shape hardens search details into public API] → Events describe the vocabulary of `planner.md`, which every port already shares. Nogoods, substitutions, and tables stay out. Kinds may be added.
- [Large searches flood an observer] → The host filters, or cancels from inside the observer.
- [A slow observer trips the timeout] → Documented. The outcome is still a normal failure value.
- [Three ports in one change is large] → The tasks go one port at a time against the same fixtures, and each task leaves its port green.

## Migration Plan

Additive, so hosts need no change. All three ports ship it in the next shared minor release. Reverting removes one option and its event types.
