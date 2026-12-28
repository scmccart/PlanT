# Design

## Context

See proposal.md for the motivation. The facts that shape the approach, each read from the file named:

- `docs/designs/planner.md`, "Completeness Boundary", says a solvable problem "still misses in exactly three ways" and numbers them as classes 1 to 3: unground solutions, tied-selection reach, selection commitment. Its last paragraph says a fix for class 3 would have "the cost profile `branchOverTiedConditions` already shows (about 40× nodes on `survival-agent`)". `history.md` records that this was reasoned, not measured.
- The same file, "Performance Controls", says "Unsolvable goals are discovered by search exhaustion". The same document later says exhaustion never means the goal is unreachable.
- The same file, "Heuristic and Ordering", says selection "is a pure function of the open condition set, the initial state, and the registered schemas". Stage 4, the canonical condition order, compares functor names, constant values and variable names.
- `docs/guide/concepts.md` says "there are three remaining causes" and lists the same three. `corpus/FORMAT.md` says "the three remaining classes".
- The audit's raw rows for the courier world (`results/worlds_c.txt`) show, for the unmodified Rust planner: eight goals solved, the largest in 92 nodes (`holding(badge)`); `in(parcel, lab)` and `in(badge, depot)` both at 20,000 nodes with no plan. The scratch variants that revisit selection found the parcel plan in 1,038 and 5,072 nodes and did not find the badge plan.
- `corpus/FORMAT.md` allows `options.maxIterations` and `failureKind: "iterationLimitReached"` with a `nodesExpanded` pin. `corpus/Soundness/nogood-chain-stays-bounded.json` already pins an outcome this way, with a cap of 40.
- ADR-0008 withdrew a claim on 2026-11-04 by adding a section `## Amendment (2026-11-04): …` before "Consequences". The original sentence stayed where it was.

Only the Rust port was run for the audit's figures. Every figure this change writes into a document says so.

## Goals / Non-Goals

**Goals:**

- Every living document gives the same account of the boundary, and that account matches what was measured.
- A reader can tell a diagnosed cause from a measured one.
- The movement limit is pinned as data, so a later change that moves it has to say so.
- Existing links, anchors and corpus scenario names keep working.

**Non-Goals:**

- Any change to the search, its bounds, or any port's code.
- An explanation of the movement cause.
- New measurements. This change quotes the audit and does not rerun it. The one exception is the two new corpus scenarios, which every port runs at 200 iterations.

## Decisions

### D1. The boundary is a list of known causes, with no count

The section stops saying how many ways a goal can be missed. It opens with: these are the known causes, not a complete list. `history.md` shows the count was stated three times and was wrong each time ("first of two", "the second of the two", "exactly three ways").

Alternative considered: replace "three" with the new number. It repeats the mistake. The audit itself says the movement cause is not fully diagnosed, so no one can say the list is closed.

The words "class 1", "class 2" and "class 3" go. Causes are referred to by name. Three corpus descriptions cite "class 3" (`fetch-and-return-selection-commitment`, `consume-and-restore-selection-commitment`, `selection-commitment-boundary`); each is edited to cite the selection cause by name. A description is free text and the shuffle seed is the `name` field, so no pin moves.

### D2. Tied-selection reach and selection commitment are one cause with two forms

The cause is stated once: selecting a condition fixes its achiever as the last step of the remaining plan, and the search never revisits that choice. Then the two forms:

| Form | When | `branchOverTiedConditions` | Corpus cases |
|---|---|---|---|
| Tied-selection reach | The conditions tie on candidate count and a later stage picks one | Tries each tied condition | `reuse-beyond-selection-default` and `-branching`; `woodcutter-three-condition-default` and `-branching` |
| Selection commitment | The conditions do not tie; fewest-candidates picks | Does not help | `selection-commitment-boundary`, `fetch-and-return-selection-commitment`, `consume-and-restore-selection-commitment` |

Both names stay. Corpus file names, the guide heading `### Selection commitment`, the TypeScript README and the plugin's link all use them, and renaming a pinned scenario redraws its shuffles.

Alternative considered: keep two classes and add a sentence linking them. That is what the committed design already does in places ("The mechanism is the same in both"), and it still reads as two causes with two different fixes.

The paragraph on what a fix would cost is replaced. The new text says: lifting this cause means letting the search revisit selection, which is a search design decision that needs an ADR; naive branching over every open condition was measured in September 2026 on a prototype that predates the constraint rules (ADR-0008, alternative 5); the December 2026 audit measured it again, beside an ordered variant, and its report has the figures. The design claims no cost profile.

### D3. The movement cause: what may be written and what may not

The design section says, attributed to the December 2026 audit on the Rust port:

- What was observed: the backward search builds condition sets no real state satisfies, such as the robot in the hall and in the lab together. It cannot tell, and keeps extending them. The call runs to a bound instead of exhausting.
- The figures: 8 of 80 solvable goals found in the courier world, 8 of 94 in the keys-and-doors world; the four-step goal `in(parcel, lab)` runs to the 20,000-iteration limit.
- Why it is listed as its own cause: a scratch variant that revisits selection found 16 of the 80 courier goals (22 with a widening schedule) and 28 of the 94 keys goals (36 with widening). Both causes are present in these worlds. Removing the selection cause does not remove this one.
- That declaring the location facts exclusive and pruning such nodes, as a scratch hack, raised the courier result only from 8 to 20 of 80. So the contradictory sets are not the whole explanation.
- That the cause is measured, not fully diagnosed, and that no fix is chosen. It points to the report's section 4.

The design section does not say:

- that contradictory condition sets are the cause, as opposed to something observed;
- that any direction the audit names would fix it;
- that the figures hold for the .NET or TypeScript port;
- anything about forward search beyond a pointer to the report. A forward engine is an ADR-0001 question and has no place in a section about what the planner does today.

Alternative considered: fold movement into the selection cause, since fetch-and-return is already filed there. The audit's variant solved the fetch-and-return pin (cost 3 in 26 nodes) and did not solve most courier goals, so they are not the same thing.

### D4. Name dependence is stated where selection is defined

In "Heuristic and Ordering", the sentence that calls selection a pure function of the open conditions, the initial state and the schemas gains: names are part of those inputs, because stage 4 compares them, so a consistent renaming is a different input and can change the selected condition. The selection cause in "Completeness Boundary" then gives the figures and the audit's smallest example (renaming constants `d` and `e` to `w` and `v` turns a cost-4 plan into `SearchExhausted` after 2 nodes), with the caution that the counts include cases decided by the iteration limit.

The spec requirement "Condition selection does not depend on goal order" is not modified. Its text is true as written once names are read as part of the conditions, state and schemas.

Alternative considered: treat name dependence as a defect to fix here. A fix changes which condition is selected, which is behaviour, and the dependence is the selection cause seen from the host's side.

### D5. The guide keeps its anchors and gains one section

`docs/guide/concepts.md`, under `## Two practical gotchas`:

- The sentence with "three remaining causes" becomes a list of known causes with no count.
- The unground bullet gains the recognition rule (D7).
- The "Tied-selection reach" and "Selection commitment" bullets become one "Selection" bullet that points to `### Selection commitment`. That section opens with the one-cause sentence, then gives the tied form (with the option and its measured cost, moved from the old bullet) and the untied form (the existing text), then one paragraph on names.
- A new section `### Fetch-and-carry goals` follows it (D6).

Anchors `#two-practical-gotchas`, `#selection-commitment` and the design's `#completeness-boundary` are linked from tutorials, the performance guide, the visualizer guide, the TypeScript README and the plugin. They do not change.

### D6. The plain statement and its workarounds

`### Fetch-and-carry goals` says, in this order:

1. Goals where an agent moves between places and carries things commonly fail today.
2. The figures and the courier example, with the world shown as PlanT text taken from `docs/investigations/2026-12-planner-audit/examples/2-courier-parcel.plant`, and the four-step plan it misses.
3. That a goal with one condition can fail, that the failure arrives as a tripped bound and not as `SearchExhausted`, and that a tripped limit here is not a sign of a small budget.
4. That the cause is measured and not fully diagnosed, with a link to the design.
5. The workarounds, each with what is known about it:

| Workaround | Already stated in | Measured on the audit's movement worlds |
|---|---|---|
| Leave movement out of the operators; the host moves the agent, and distance goes into a step's cost | `docs/guide/visualizer.md`, "Why nobody walks in the plan"; the design's "Plan Output and Execution" | No. The visualizer's walking preset shows the same job reaching the limit once places and a `Walk` operator are added |
| Plan sub-goals in sequence and replan from the resulting state | The design and guide, for selection commitment | No |
| Bound the call with a timeout or a plan-length limit | `docs/guide/concepts.md`, same section | No. It limits the cost of a failure. Whether a plan-length limit also lets the search find the plan is not known; task 4.1 measures it |

The guide says "not measured" where the table does. It does not promise that a workaround works.

**Amended while applying (2026-12-27).** Three of these were measured after the design was written, on the Rust port, so the guide gives the results in place of "not measured":

- Leaving movement to the host: the `courier.host-moves` world of the solve-rate fixture, which `solve-rate-yardstick` added. All 22 of its solvable goals are solved. Not measured on the keys-and-doors world.
- A plan-length limit: task 4.1. Set to the length of the known plan, it makes both pinned goals exhaust; it does not find the plan. A timeout is still not measured.
- `branchOverTiedConditions`, which the spec asks about for every cause: 8 of 80 and 8 of 94 at the default iteration limit, as without it.

"Drop a delete the model does not need" and "add a second achiever" stay under selection commitment, where the November audit measured them. They are not offered for movement.

### D7. Recognising the unground cause

The guide's unground bullet gains: look for an operator parameter that appears in the add list and in no precondition. Such a parameter gets a value only when a condition with a constant in that place is matched against the add effect. It stays unbound when the goal has a variable there, or when the operator is chosen for another of its effects. The example is the audit's: `S5(?x)` needs `p4` and adds `p5(?x)`; goal `p5(?x)`. The remedies are the two the guide already gives.

ADR-0005 already records that such parameters are legitimate and that no registration rule can reject them. Nothing in it changes.

The corpus is not cited as a count. Reading the 53 scenario files gives 159 schemas, of which 10 have a declared parameter that the add list mentions and no precondition does, and 13 have a declared parameter that no precondition mentions at all (the extra three are unused or delete-only parameters in schema-rejection cases). None of the ten is in a firewood, woodcutter, kettle, blocks-world or survival-agent scenario. The guide says only that last fact.

### D8. ADR corrections are dated amendment notes

Each note is a section `## Amendment (2026-12-25): <title>` placed before "Consequences", after any earlier amendment. The date is the audit report's, as the 2026-11-04 amendment carries its audit's date. The original text is not edited.

- **ADR-0009**, "corrections from the December 2026 audit":
  1. Decision 12 says "decision 9's admissibility argument" keeps the surviving branches' plans no worse. Decision 9 makes no such argument; it says `h` was already inadmissible. The only support for "never returns a costlier plan" is the fuzz run decision 9 cites. The claim is empirical.
  2. The spec requirement "Constraints are renamed with their branch and distinguish nodes" reads as if a renaming step and a node identity exist. Decision 6 says there is no renaming step for a nogood, and decision 8 says no node identity is tracked. The requirement is to be read so: a nogood's variables are already the instance's fresh variables, so nothing more is renamed; and since no node is ever dropped in favour of another, its scenario holds trivially. The requirement becomes binding the day duplicate detection is added (D9).
  3. The Consequences bullet on the completeness boundary, and the design text it points to, described three classes. That account is replaced by the design's current "Completeness Boundary".
- **ADR-0008**, "selection depends on names, and its two recorded limits are one":
  1. Decision 4's canonical order compares names. The audit's figures and smallest example, as in D4.
  2. The "reachable limit" in Consequences and ADR-0009's "selection commitment" are two forms of one cause (D2).
- **ADR-0001**, "measured reach of backward search on movement worlds":
  1. The Consequences say unsolvable goals "are discovered by search exhaustion". Exhaustion does not identify an unsolvable goal: a solvable goal can exhaust or run to a bound, and an unsolvable one can run to a bound.
  2. The recorded risk is that "long plans in large domains may search poorly". The audit measured a four-step plan in a ten-fact world running to the default limit. The figures, and the statement that the decision is unchanged and the question is open.

Alternative considered: edit the sentences in place. The repository keeps wrong claims visible with a dated note beside them, and `history.md` counts that practice in the record's favour.

Alternative considered: leave ADR-0001 alone. Its risk statement is not false. But the design cites ADR-0001 for the exhaustion sentence this change corrects, and the next decision about movement will be weighed against what ADR-0001 says the risk is. This note is a separate task and can be struck without touching the rest.

### D9. The spec and ADR-0009 disagree on renaming and node identity; the requirement is left alone

The mismatch is real: `openspec/specs/regressive-planning/spec.md` requires that standardize-apart "rename the variables in a constraint" and that nodes differing only in constraints be "treated as distinct", while ADR-0009 decisions 6 and 8 say neither mechanism exists. It is a mismatch of wording, not of behaviour: nothing the requirement forbids can happen.

This change records the reading in ADR-0009 (D8) and does not modify the requirement. Two reasons. Other changes are being written against `regressive-planning`, and this change modifies only "The completeness boundary is stated". And the audit's direction for lifting the selection cause removes duplicate nodes, at which point "treated as distinct" starts to constrain a real mechanism. That change is the right place to reword it.

### D10. The pins

Two scenarios in `corpus/Domains/`, both the courier world from the audit's `examples/2-courier-parcel.plant`:

| Name | Goal | Plan that exists | In the audit, variants that revisit selection |
|---|---|---|---|
| `courier-carry-parcel-movement-limit` | `[in(parcel, lab)]` | four steps, cost 6 | found it, in 1,038 and 5,072 nodes |
| `courier-fetch-badge-movement-limit` | `[in(badge, depot)]` | six steps, cost 10 | did not find it |

Options `{ "maxIterations": 200 }`. Expectation `{ "kind": "failure", "failureKind": "iterationLimitReached", "nodesExpanded": 200 }`.

Why two. The parcel goal is the one the guide quotes. But the audit's own variants solved it, so it does not separate the movement cause from the selection cause. The badge goal is the one nothing in the audit solved. If `revisit-condition-selection` lands, the pair shows which part of the limit it moved.

Why 200. The largest node count among the eight courier goals the planner solves in the audit is 92. A cap of 200 is more than twice that, so the pin is not passing merely because the budget is too small for this world. It is small enough to run under eleven orderings in three ports. The earlier pin of this kind uses 40 for the same reason.

Why `nodesExpanded`. It makes every runner check the outcome under all eleven candidate orderings, so the pin states that no ordering finds the plan within the cap.

What each description says: the plan that exists; that the audit measured the same goal at the default 20,000-iteration limit on the Rust port; that 200 is a test budget; that the cause is measured and not fully diagnosed; and what the audit's variants did with this goal. It names no rule and claims no ablation. The existing scenario "Descriptions state rule, uniqueness, and ablation" belongs to the constraint-behaviour requirement; these two descriptions say in its place that no rule is known.

Stop rule. If any port, under any of the eleven orderings, returns a plan or a different failure, the task stops and the result goes to the user. The cap is not raised or lowered to make the pin pass, because the spec names 200.

Alternatives considered:

- **No cap, default options.** It pins the figure the guide quotes. It costs 20,000 iterations times eleven orderings in each port, and the audit found the iteration limit bounds neither memory nor time.
- **A plan-length bound in place of the iteration cap**, as `fetch-and-return-selection-commitment` uses. If the search exhausts under `maxPlanLength` 4, the pin would not be decided by a cap at all. Nobody has run it: the audit planned these worlds with no plan-length limit. Task 4.1 runs it once and records the result. Whatever it shows goes to the user as a possible follow-up; it does not change this change's pins.
- **One pin.** Cheaper, but it leaves the question in "Why two" unanswered.
- **The keys-and-doors world as well.** It adds a third operator shape and no new information about the cause.

### D11. Order against the other changes

- **`deterministic-candidate-order` is applied and archived first.** A result decided by an iteration cap depends on the order candidates are tried in, and with no host ordering that order is not repeatable today in two ports. Ordering 1 of the eleven is that default order. After that change the default is the canonical order and all eleven are fixed. The document tasks (groups 1 to 3 and 5) do not depend on it and may be applied before it; group 4 may not.
- **`revisit-condition-selection` comes later and is not assumed.** Nothing here refers to a fix as coming. If it lands, it modifies "The completeness boundary is stated" again and re-measures both pins.
- **`created-node-limit` adds a default limit of 200,000 nodes created.** Nobody has counted how many nodes the courier world creates in 200 expansions. If that change is archived first, task 4.2 and 4.3 already run under it and the stop rule covers a different failure kind. If this change is archived first, that change reruns the corpus and meets the same rule.
- **`solve-rate-yardstick` will pin the whole courier and keys worlds** as a baseline of solved goals under its own bounds. It overlaps these two pins. They stay, because the corpus is what the design and the guide link to and what `scenario-corpus` asks for. If both land, a change that moves one moves the other in the same change.
- **Shared files.** `deterministic-candidate-order` edits the "Push order" and candidate-ordering text of the design, another section of `corpus/FORMAT.md`, and the candidate-ordering text of the guide. `created-node-limit` edits the performance tutorial, the performance guide and the guide's concepts page. `solve-rate-yardstick` adds one sentence to "Completeness Boundary". This change edits other paragraphs of the same files. The second to merge rebases.

### D12. The plugin

Two statements in `plugins/src/` understate the limit:

- `skills/plant-language/references/modeling.md`, "Shapes the planner finds hard": "Lifted movement over many rooms also grows the search fast; keep maps small or let the host plan routes." The audit's courier world has four rooms. The text is replaced with the plain statement, the figures, and "leave movement out of the operators". The same section gains the recognition rule for add-only parameters (D7), in prose.
- `skills/plant-embedding/SKILL.md`, "The execution loop": the advice to plan conditions one at a time applies only to "a goal with several conditions" that "comes back `searchExhausted`". It is widened to goals of one condition and to `iterationLimitReached`, with a pointer to the guide.

No tagged `.plant` example is added or changed, so the example check has nothing new to load. The packages under `plugins/dist/` and the marketplace file are regenerated, never edited by hand.

### D13. Other documents checked

| Document | Finding | Action |
|---|---|---|
| `corpus/FORMAT.md`, "A solvable goal can still exhaust" | "the three remaining classes" | Reword to "the known causes" |
| `docs/guide/tutorials/04-performance-controls.md` | Says a tripped iteration limit means "raise the budget or simplify the domain" | Add one sentence: a tripped limit is not always a small budget, with the audit's four-step example and a link to `#fetch-and-carry-goals` |
| `docs/guide/performance.md` | The same advice, in "Lever 3: planner bounds" | The same sentence and link |
| `docs/guide/visualizer.md`, "See the planner's limits" | Says the design "explains why the planner misses them" | Reword: the design describes these limits, and the walking one is measured and not fully diagnosed |
| `README.md`, `rust/README.md`, `typescript/README.md` | No statement of the three-way account | None |
| `docs/guide/quick-start.md`, other tutorials | None found | None |

### D14. Check phrases

Tasks verify documents with these. Each phrase sits on one line of its file, so `grep` finds it.

| File | Must be gone | Must be present |
|---|---|---|
| `docs/designs/planner.md` | `exactly three ways`; `Class 3`; `class 3`; `Unsolvable goals are discovered by search exhaustion`; `recorded here as boundary, not scope` | `## Completeness Boundary`; `not a complete list`; `the search never revisits that choice`; `not fully diagnosed`; `8 of 80`; `8 of 94`; `29 of 4,000`; `9 of 4,000`; `a consistent renaming` |
| `docs/guide/concepts.md` | `three remaining causes` | `## Two practical gotchas`; `### Selection commitment`; `### Fetch-and-carry goals`; `commonly fail today`; `8 of 80`; `8 of 94`; `never revisits`; `not fully diagnosed`; `in no precondition`; `renaming` |
| `corpus/FORMAT.md` | `three remaining classes` | `known causes` |
| `docs/adr/0001-…`, `0008-…`, `0009-…` | nothing | `## Amendment (2026-12-25)`, once in each |
| `docs/adr/0009-…` | nothing | `decision 9's admissibility argument` still present in decision 12, and named in the amendment |
| `plugins/src/…/modeling.md` | `keep maps small` | `commonly fail` |
| `docs/guide/visualizer.md` | `explains why the planner misses them` | `not fully diagnosed` |
| `docs/guide/tutorials/04-performance-controls.md`, `docs/guide/performance.md` | nothing | `#fetch-and-carry-goals` |
| `corpus/` | `class 3` in any description (case-insensitive) | nothing |

## Risks / Trade-offs

- [A cap of 200 does not notice a change that finds a plan in more than 200 nodes] → The descriptions say what the audit's variants needed (1,038 and 5,072 nodes for the parcel goal). A change that touches selection re-measures both goals at the default limit; D11 says so. The guide's 20,000 figure is an audit measurement, attributed and dated, not a tested fact.
- [The pins fail under some ordering, or in a port the audit did not run] → The stop rule in D10. The audit ran only Rust on this world.
- [The figures age] → Every figure carries "December 2026 audit" and "Rust port". The spec scenarios name the figures, so a change that moves them must modify the requirement.
- [A document says more about the movement cause than is known] → D3 lists what may be said. The check phrase `not fully diagnosed` is required in the design, the guide, and both corpus descriptions.
- [A workaround is read as a promise] → The guide says "not measured" for each one the audit did not run.
- [The visualizer's guide and preset text give an informal account of the walking limit ("each way of arriving somewhere opens more ways of having got there first")] → It describes what the search view shows. It is left as it is; the preset text is tool code and is out of scope.
- [The ADR-0001 note is more than the audit's history report asked for] → It is one task and can be struck on its own (D8).

## Migration Plan

Nothing migrates. Groups 1 to 3 and 5 are document edits and can merge at any time. Group 4 waits for `deterministic-candidate-order` to be archived. Rollback is a revert; no behaviour depends on any of it.
