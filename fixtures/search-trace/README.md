# Search-trace fixtures

Each JSON file here holds the events a [search observer](../../docs/designs/planner.md#search-observation)
must receive for one planning problem. Every implementation's test suite runs all of them, so the
ports cannot describe the same search differently.

These are not corpus scenarios. A scenario states an outcome and can be read without knowing the
search. A trace states how the search got there.

## Running a case

1. Load the scenario named by `scenario` from [`corpus/`](../../corpus/FORMAT.md). Names are unique
   across the corpus.
2. Apply `options` over the scenario's own options, when present. The strategy stays the scenario's,
   which must be `backward`: the forward strategies report no events.
3. Plan with an observer twice. Both runs are required:
   - once using the **canonical order, ascending** as the candidate ordering (`corpus/FORMAT.md`,
     "Optional node-count pin");
   - once with **no candidate ordering**, from a state that has no default ordering.

   With no ordering the planner tries the facts that match a condition in the canonical condition
   order, ascending ([`planner.md`, "Push order"](../../docs/designs/planner.md#push-order)), so
   both runs give the same events.
4. Encode each run's events as below, and compare each list with `events` exactly.
5. For each run, count the node-created events and compare the count with the outcome's
   nodes-created diagnostic. They must be equal, however the call ended.

A mismatch must name the case, which of the two runs it was, and the first event that differs. A
count that differs must name the case, the run, and both numbers.

## File shape

| Field | Type | Required | Meaning |
|---|---|---|---|
| `scenario` | string | yes | The corpus scenario to plan. |
| `description` | string | yes | What the case pins. |
| `options` | object | no | Overrides, with the field names of `corpus/FORMAT.md`. `strategy` is not one of them. |
| `events` | object[] | yes | The expected events, in order. |

The file's name is free, and unknown fields are rejected.

## Event encoding

An event's first key names its kind, and its value is the node. The one event that belongs to no node,
pass started, has the pass's revisit limit as its value.

| Kind | Encoding |
|---|---|
| pass started | `{ "pass": 1, "iterations": 5000 }`, where `pass` is the revisit limit, or `null` when the pass has none, and `iterations` is how many nodes the pass may expand, or `null` when there is no limit |
| node created (root) | `{ "created": 0, "open": [...], "g": 0, "h": 1, "planLength": 0 }` |
| node created by a resolve | `{ "created": n, "parent": p, "condition": c, "fact": f, "open": [...], "g", "h", "planLength" }` |
| node created by a regress | `{ "created": n, "parent": p, "condition": c, "operator": o, "supplied": [...], "open": [...], "g", "h", "planLength" }` |
| node expanded | `{ "expanded": n }` |
| condition selected | `{ "selected": n, "condition": c }` |
| condition selected as an alternative | `{ "selected": n, "condition": c, "alternative": true }` |
| fact rejected | `{ "rejected": n, "condition": c, "fact": f, "reason": r, "collision": x }` |
| operator rejected | `{ "rejected": n, "condition": c, "operator": o, "reason": r, "collision": x }` |
| fact or operator rejected by a limit | as above, but with `"limit": l, "conditions": [...]` in place of `collision` |
| solution accepted | `{ "accepted": n }` |
| solution skipped | `{ "skipped": n, "operator": o, "symbol": s }` |

- `reason` is `deletesNeeded`, `violatesConstraint`, `breaksLimit`, or `planLengthLimit`.
  `collision` is the reason's fact, and is absent for `breaksLimit` and `planLengthLimit`.
- `limit` is the limit as the language writes it, without the full stop:
  `limit 1 per ?item in(?item, ?room), holding(?item)`. Its variables are its own and are not
  renumbered. `conditions` are the ones that break it, in the order the reason gives them.
- Facts are written in display form: `mature(?tree)`, `hasAxe`.
- In a created event, `operator` is the name with its arguments, `ChopLog(?tree)`, or the bare name
  when it has none. In a rejected or skipped event it is the bare name.
- `symbol` is the ungrounded symbol as the planner reports it, and is not renumbered.
- Numbers compare by value.

## Variable numbering

Renamed variables carry process-wide numbers that differ between runs, so they are renumbered.
Read the events in order and, within an event, its fields in the order shown above, and arguments
left to right. For each variable name, the first distinct variable met is written `?name`, the next
`?name'1`, then `?name'2`, and so on. A variable keeps its form for the whole trace.

## The cases

| Case | Pins |
|---|---|
| `firewood-basic` | `created` by resolve and regress, `accepted` |
| `woodcutter-step-reuse` | `supplied` with an open condition |
| `protected-condition-readded-with-binding` | `supplied` with a protected condition |
| `selection-commitment-boundary` | operator `rejected`, `deletesNeeded`; uses `options` |
| `nogood-violated-by-regress-binding` | operator `rejected`, `violatesConstraint`; uses `options` |
| `clobber-multi-argument` | fact `rejected`, `violatesConstraint` |
| `length-cap-exhaustion` | operator `rejected`, `planLengthLimit`; uses `options` |
| `deletes-needed-before-length-limit` | `deletesNeeded` is reported ahead of the length limit; uses `options` |
| `doomed-regress-stops-early` | one `rejected` event for every way of applying an operator that one deleted fact rules out; uses `options` |
| `constraint-before-length-limit` | `violatesConstraint` is reported ahead of the length limit; uses `options` |
| `limit-two-places` | operator `rejected`, `breaksLimit`, with a condition that was already matched to a start fact; uses `options` |
| `unground-solution-keeps-searching` | `skipped`, then `accepted` |
| `selection-loses-order-independent-plan-branching` | two `selected` events at one node, and variable numbering |
| `unsolvable-goal` | `selected` with nothing after it |
| `resolve-many-candidates` | eight facts matching one condition, listed out of canonical order and `created` in it |
| `node-limit-ends-the-events` | the created-node limit trips: `selected` is the last event although a fact could supply the condition; uses `options` |
| `consume-and-restore-revisit` | `pass`, a `selected` event marked `alternative`, and node numbers that run on from one pass to the next |

## Worked example

The goal `[marked(a), ready]` of `selection-commitment-boundary`, which sets `maxSelectionRevisits`
to 0. `Mark(?x)` adds `marked(?x)` and deletes `ready`, which the goal needs.

```json
[
  { "created": 0, "open": ["marked(a)", "ready"], "g": 0, "h": 2, "planLength": 0 },
  { "expanded": 0 },
  { "selected": 0, "condition": "marked(a)" },
  { "rejected": 0, "condition": "marked(a)", "operator": "Mark", "reason": "deletesNeeded", "collision": "ready" }
]
```

The list ends there: the only node has been expanded and has no children, and the option allows no
other pass, so the search is exhausted. `consume-and-restore-revisit` shows a search that goes on to
a second pass.

## Changing a case

A trace changes only when the search does. Work out the new events from `planner.md` and check them
by hand. Copying a port's output unread would only record what that port does.
