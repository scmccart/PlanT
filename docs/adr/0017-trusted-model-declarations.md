# 17. A model can declare limits that the planner trusts

Date: 2026-12-26

## Status

Accepted 2026-12-29. Builds on [ADR-0016](0016-planning-strategies.md). It changes the meaning of
some existing `.plant` files, as [ADR-0011](0011-plant-language-is-a-shared-contract.md) decision 2
requires an ADR to do.

It was proposed on the evidence of a spike, and accepted with the `declared-limits` change, once the
solve-rate measurement met the condition under Consequences. See
[The condition, met](#the-condition-met-2026-12-29).

## Context

A model's author knows things about a world that its operators only imply: a unit stands in one
place, an item is in a room or in a hand, a robot with two hands holds at most two things. The
planner cannot see them. Backward regression in particular spends its search on sets of conditions
that no reachable state could satisfy, and it cannot tell that a goal asking for a robot in two
rooms is impossible.

The forces in play:

- **Trust or check.** A planner could accept only declarations it can verify against the
  operators. Verifying one is the same problem as discovering it. The project's owner chose
  declarations the planner trusts.
- **Where a declaration lives.** It describes the world, not one planning call. The owner chose
  the model over planner options.
- **Layering.** The language sits above the planner and nothing below depends on it, so a
  declaration needs a value in the planner's own layer.
- **Every reserved word breaks files.** A bare identifier is a constant, so a new reserved word
  changes the meaning of any file that uses it as one. No release has consumers yet.
- **A declaration is not a rule.** A declaration states what the operators already guarantee. A
  rule would forbid states the operators can reach and so change which plans are valid. Rules are
  not asked for here.
- **Only one kind of declaration has evidence.**

### What was measured

All of it comes from a scratch copy of the Rust port, with backward regression as ADR-0016
repairs it. The [investigation](../investigations/2026-12-planning-strategies/report.md) has the
runs, in its section 7.

| World | Without declarations | With declarations |
|---|---|---|
| Warehouse, 10 to 300 items: deliver one item and return | 2,280 nodes, 446 to 808 ms | 39 nodes, 1.8 ms |
| Warehouse: five impossible goals | none proved; each runs to the node limit | four proved with no search |
| Audit's courier world: solvable goals solved (of 80) | 30 | 41 |
| Audit's courier world: impossible goals proved (of 92) | 0 | 68 |
| Audit's keys world: impossible goals proved (of 74) | 1 | 35 |
| Two-handed warehouse: hold three items, hands not named | runs to the node limit | proved with no search, by "at most two held" alone |
| Warehouse: deliver two items, deliver three | node limit | node limit |
| Tactics map, 400 facts | | no cost changed; 5 of 63 goals took 2 nodes fewer |

Every declaration in those runs has the same shape: at most k facts of a kind, per value of a key.
With k of 1 it did all the work on solvable goals. With k of 2 it sped up no solvable goal, and
proved one impossible goal that no declaration with k of 1 could.

One shape in the decision below was not measured: a limit that spans two kinds of fact and has a
key, such as "an item is in a room or held". The fifth impossible warehouse goal needs it.

### What was measured again on 2026-12-28

The runs above used backward regression with the repairs ADR-0016 measured. One of them, the
revisited choice of condition, has since been built. The new estimate and queue order have not.
Limits were therefore measured again on the backward search as it is now, in a scratch copy of the
TypeScript port, over every goal of the solve-rate fixture's courier and keys worlds.

| World | Expansions allowed | Solvable goals solved, without and with limits | Impossible goals proved, without and with limits |
|---|---|---|---|
| Courier | 500, the fixture's bound | 8 and 8 of 80 | 0 and 92 of 92 |
| Courier | 2,000 | 16 and 16 of 80 | 0 and 92 of 92 |
| Keys | 500, the fixture's bound | 8 and 8 of 94 | 1 and 68 of 74 |
| Keys | 2,000 | 22 and 22 of 94 | 1 and 68 of 74 |

- **Limits prove far more goals impossible than the table above says.** These runs also stated the
  limits with a key over two kinds of fact, and tested conditions already matched to a start fact.
- **Limits did not help today's backward search find one more plan.** The gain above, courier from 30
  to 41, did not appear. It may need the repairs that have not been built.
- **Under forward progression, which ADR-0016 makes the default, neither world needs limits.** A
  scratch forward search solved every solvable goal of both and proved every impossible one.

What limits still give a host on the default strategy is an answer without a search for a goal that
breaks one, in a world of any size, and a report when a model does something its author ruled out.
The project's owner was shown these figures on 2026-12-28, chose to go ahead, and agreed to accept
this ADR on the impossible goals alone. The condition under Consequences is restated to match.

### The condition, met (2026-12-29)

The finished ports measure both worlds as two models each, one with limits and one without, over
every goal of the fixture. All three ports agree. Under `backward`, at the fixture's bound of 500
expansions:

| World | Solvable goals solved, without and with limits | Impossible goals proved, without and with limits | Nodes expanded over all goals, without and with limits |
|---|---|---|---|
| Courier | 8 and 8 of 80 | 0 and 92 of 92 | 82,163 and 36,158 |
| Keys | 8 and 8 of 94 | 1 and 68 of 74 | 79,565 and 46,061 |

No goal was lost to a limit under any strategy. `forward` and `forwardFast` solve and prove every one
of these goals with and without limits. With them, `forward` expands 1,565 nodes and not 10,029 in
the courier world, and 1,084 and not 3,550 in the keys world, because a goal that breaks a limit needs
no search.

The warehouse of 300 items is planned by the Rust benchmark `strategies`, at the planner's default
bounds, with three limits: the robot is in one place, an item is in one room or held, and at most one
item is held and then the hand is not empty.

| Goal | `forward`, without and with limits | `backward`, without and with limits |
|---|---|---|
| Deliver one item and return | solved in 4.2 ms, and in 4.5 ms | iteration limit after 1.2 s, and solved in 678 ms |
| The robot in two rooms | proved impossible in 1.2 ms, and in 0.12 ms with no search | iteration limit after 2.0 s, and proved in 0.10 ms with no search |
| The four other impossible goals | iteration limit after 1.1 to 2.5 s, and proved in 0.12 to 0.13 ms with no search | iteration or created-node limit after 1.3 to 3.0 s, and proved in 0.09 to 0.10 ms with no search |

`forwardFast` solves and proves the same goals as `forward`. The times are from an AMD Ryzen 7 8745HS,
the median of 11 runs, or of one run where a call ends at a limit.

So the fixture's small worlds understate what limits do. In a large world the default strategy cannot
exhaust most impossible goals within its bounds, and a limit answers them at once. The unrepaired
backward search does gain a solvable goal here, which it did not on the fixture. The fifth impossible
goal, an item in a room and held, is proved too: it needs the limit with a key over two kinds of fact
that the first table did not measure.

### The alternatives considered

1. **No declarations; the planner derives them.** Not tried. It would need no trust, and may come
   later. A derived limit is checked, so it would sit beside this decision, not replace it.
2. **Declarations the planner checks before using.** Safe, and as hard as deriving them.
3. **Declarations as planner options.** Cheaper to build. It separates a fact about the world from
   the model that describes the world, and every host would repeat it on every call.
4. **Trusted declarations in the model.**
5. **More kinds of declaration.** "At least k" gives the searches nothing to use: both only ask
   whether facts can be true together, and the language has no negation. "Never this fact" adds
   little, because the estimate already finds most facts that can never hold. Interchangeable
   objects are detected (ADR-0016). "This operator never needs to follow itself" was worth two to
   four times on a 400-position map and has a different shape; it is left for later.

## Decision

We will let a model declare limits, and the planner will trust them.

1. **There is one kind of declaration, a limit.** It names one or more fact patterns, a count k,
   and optionally some of the patterns' variables as a key. It states that in every state the
   operators can reach, for each value of the key, at most k facts match the patterns.
2. **The planner trusts a limit.** It does not verify one against the operators.
3. **A limit only removes search.** No strategy uses one to accept a plan or to skip a validity
   check. A false limit can therefore cost a plan, a cheaper plan, or a true "impossible". It
   cannot produce a plan that fails.
4. **The guarantees of ADR-0016 hold given the limits.** A strategy's cheapest-plan, finds-a-plan
   and proves-impossible guarantees are stated for models whose limits are true.
5. **Evidence that a limit is false is reported, never ignored.** A planning call checks the
   initial facts and every state of a plan it is about to return. A breach is a failure value
   that names the limit. The plan is not returned with a warning: a broken limit means the search
   that found the plan relied on a false statement.
6. **A goal that breaks a limit fails before any search**, under every strategy, as a goal proved
   impossible.
7. **Limits belong to the model.** In the planner's layer the schema set carries them, so a host
   that builds a model in code can state them. In the language they are a new clause form that
   starts with a new leading word. The words are chosen by the change that implements this, with
   one constraint: `at` is the commonest predicate name, so "at most" cannot be the keywords.
8. **The language's exclusion of predicate declarations is lifted for limits only.** The language
   still adds no rule of its own: a text with limits loads if and only if the schema set accepts
   them.
9. **A strategy says how it uses limits, and may ignore them.** Backward regression drops a node
   whose conditions break one.

Not adopted: "at least", "never", an interchangeability declaration, "never follows itself", and
rules that a plan must respect.

## Consequences

- Backward regression proves most impossible goals of the movement worlds, and large worlds gain
  impossibility proofs that no search could reach by exhaustion. Whether limits help it find more
  plans depends on repairs that have not been built, and is measured again if they are.
- A model's author gains a way to be wrong that the planner cannot detect in general. The checks
  in decision 5 catch some false limits. The yardstick can catch more by running each fixture
  world with and without its limits and comparing goals solved and costs.
- The hard delivery goals are not helped. Limits remove impossible combinations; they do not make
  a long plan short.
- The language surface grows in every port: the loaders, the writer's canonical layout, document
  equality, the conformance fixtures, the language server, and the agent plugin's examples.
- New reserved words change the meaning of any file that uses them as constants. Doing this
  before the first release with consumers costs nothing; doing it after is a breaking change.
- Schema set equality must now include limits, or two models that differ only in a limit would
  compare equal.
- A planning call does a little more work on every call: one pass over the initial facts and one
  over the returned plan.
- This ADR rests on spikes, like ADR-0016. Before it is accepted, the yardstick must show the gain
  on impossible goals from this repository: under backward regression, with the courier and keys
  worlds each measured as two models, one with its limits and one without. No solvable goal may be
  lost to a limit. A gain on solvable goals is reported if there is one and is not required
  (restated 2026-12-28).
- The yardstick cannot reproduce the warehouse and tactics rows. It records no time, and its reference answers
  come from an exhaustive search that cannot cover the warehouse at 300 items or the 400-position
  map. Those rows are reproduced by tests and benchmarks, in at least one port.

The decision is carried out by one change, after the strategies of ADR-0016 exist.
