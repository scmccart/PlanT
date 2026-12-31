# scenario-corpus Specification

## Purpose
A declarative corpus of planning scenarios, expressed as data files and run automatically by the test suite, that pins down the behaviors the planner design guarantees.

## Requirements

### Requirement: Problems are described declaratively
The system SHALL define a data format that fully describes a planning problem (facts, operator schemas, goal, planner options) with no code required per scenario.

#### Scenario: Complete problem as data
- **WHEN** a contributor writes a scenario file with facts, schemas, a goal, and options
- **THEN** the corpus runner can build and run the problem without any scenario-specific code

#### Scenario: Named cost function evaluated under ground bindings
- **WHEN** an operator carries `"cost": { "fn": "argumentKnown", "parameter": "?x", "unknown": 1, "known": 5 }` and a plan is returned
- **THEN** each step's reported cost equals the value computed with every argument of that step known, and the total cost is their sum

#### Scenario: Malformed cost rejected loudly
- **WHEN** a scenario's cost names an unknown function, carries an extra property, or is an array
- **THEN** loading the scenario fails with a validation error in every runner

### Requirement: Expected outcomes are expressible
The format SHALL express a successful plan (steps, bindings, cost), goal-already-satisfied, or a failure with its expected failure kind, including the ungrounded-plan-step failure kind and the unbindable-parameter schema-rejection kind. An already-satisfied expectation SHALL require the empty plan with cost zero and zero nodes expanded.

#### Scenario: Each outcome kind
- **WHEN** a scenario states a plan, already-satisfied, planning failure, or schema rejection expectation
- **THEN** the runner checks the actual result against that expectation

#### Scenario: Already satisfied pins zero nodes expanded
- **WHEN** a scenario's goal is entailed by its facts and expects already-satisfied
- **THEN** the runner requires no steps, total cost zero, and zero nodes expanded in the diagnostics

#### Scenario: Unbindable parameter rejection expressible
- **WHEN** a scenario expects a schema rejection of kind unbindable-parameter naming `?dirt`
- **THEN** the runner passes only if registration fails with that kind

### Requirement: Nondeterminism is tolerated
The format SHALL allow an expectation to state properties (length, cost, goal satisfaction) instead of an exact step sequence where several plans are equally acceptable.

#### Scenario: Property-based expectation
- **WHEN** a scenario expects only a plan length and total cost
- **THEN** any plan with those properties that reaches the goal passes

### Requirement: The format is documented
The format SHALL be documented well enough that a contributor can add a case without reading the planner's implementation.

#### Scenario: Contributor adds a case
- **WHEN** a contributor follows the format documentation
- **THEN** they can author a valid scenario without consulting planner source

### Requirement: Corpus covers worked domains and bindings
The corpus SHALL include the worked domains from the design and reference docs and binding-sensitive cases.

#### Scenario: Domains present
- **WHEN** the corpus is enumerated
- **THEN** it contains firewood, kettle-style, and blocks-world domains

#### Scenario: Binding-sensitive cases present
- **WHEN** the corpus is enumerated
- **THEN** it contains multiple-candidate-object cases, shared-variable cases across preconditions and effects, and standardize-apart collision cases

### Requirement: Corpus covers failure and soundness behavior
The corpus SHALL cover unsolvable goals, tripped iteration and plan-length bounds, schema validation rejections, cases where a naive planner would return a clobbered plan, and the behaviors implementations rely on that would otherwise be unpinned: the already-satisfied early exit, two-phase cost evaluation, delete-before-add effect ordering, and the ungrounded-plan-step failure and skip-and-continue behavior. Each such scenario SHALL fail against a deliberately broken implementation.

#### Scenario: Failure kinds pinned
- **WHEN** the corpus is enumerated
- **THEN** it contains unsolvable-goal, bound-tripped, and validation-rejection scenarios each naming the expected failure

#### Scenario: Clobbered plan avoided
- **WHEN** a soundness scenario is run
- **THEN** the planner returns the sound plan and simulating it reaches the goal

#### Scenario: Two-phase cost distinguished
- **WHEN** the two-phase cost scenario is run
- **THEN** its expected total equals the sum of costs evaluated under fully ground bindings, so reporting the regress-time estimate or dropping the second evaluation fails it

#### Scenario: Delete-before-add distinguished
- **WHEN** an operator's add and delete lists overlap on one fact and the plan is simulated
- **THEN** the scenario requires `result = (state − deletes) ∪ adds`, so reversed application fails it

#### Scenario: Remaining conservative-prune loss pinned
- **WHEN** the corpus is enumerated
- **THEN** the woodcutter goal `[hasFirewood, mature(tree7)]` expects a plan, not `searchExhausted`, and every scenario that expects `searchExhausted` for a solvable problem names the scope that addresses its loss

#### Scenario: Recovered plan pinned by properties
- **WHEN** the woodcutter goal `[hasFirewood, mature(tree7)]` scenario is run
- **THEN** the runner requires a plan of length 3 and total cost 7 that reaches the goal, with 7 nodes expanded

#### Scenario: Constraint enforcement pinned, not conservatism
- **WHEN** the scenario in which `?x ≠ oak3` is recorded and the sole `taggable(oak3)` would violate it is run
- **THEN** the planner returns `SearchExhausted` because the constraint is enforced, and the scenario's description says so

### Requirement: Every corpus case runs in the normal test run
The corpus SHALL live at the repository root, outside any language folder, as the single source of behavioral truth for every implementation. Each implementation's test suite SHALL load and run every corpus case from that shared location without copying or transforming it, discover new files automatically, and fail with a message naming the case and the divergence on a mismatch.

#### Scenario: Mismatch fails the build
- **WHEN** a scenario's actual outcome diverges from its expectation
- **THEN** the test fails with a message naming the scenario and the divergence

#### Scenario: New file discovered
- **WHEN** a new corpus file is added
- **THEN** it is run without any runner code change

#### Scenario: Corpus lives outside any language folder
- **WHEN** the repository layout is inspected
- **THEN** the corpus data and its format documentation are at the repository root, not inside any language implementation's folder

#### Scenario: Relocation loses no coverage
- **WHEN** the .NET scenario runner executes
- **THEN** it consumes the corpus from the repository root and executes a test for every corpus file there

#### Scenario: Another implementation reuses the corpus
- **WHEN** a new language implementation points its runner at the shared corpus
- **THEN** it runs the same files without copying them into its own folder

### Requirement: The corpus can pin the tied-condition branching option
The scenario `options` object SHALL accept a boolean `branchOverTiedConditions`, defaulting to `false`, mapping to the planner option of the same meaning in every implementation, and an implementation that does not know the field SHALL fail loading with the format's unknown-property error rather than silently ignoring it.

#### Scenario: Every runner honors the field
- **WHEN** each implementation's corpus runner executes a scenario whose options set `branchOverTiedConditions` to `true`
- **THEN** the scenario loads without error and the planner runs with the option set

#### Scenario: A port that has not learned the field fails loudly
- **WHEN** an implementation whose loader does not know `branchOverTiedConditions` loads that scenario
- **THEN** loading fails with the unknown-property error

### Requirement: Corpus pins the step-reuse recoveries and goal-order independence
The corpus SHALL include scenarios pinning the step-reuse recovery on the woodcutter problem, the same problem with its goal conditions in reverse order returning the same plan and cost, a problem whose only valid plan uses one action instance for two goal conditions, and the opt-in tied-condition branching recovery, each with a description stating which rule it pins and why the expected outcome is the only possible one.

#### Scenario: Step reuse and order independence pinned
- **WHEN** the corpus is enumerated
- **THEN** it contains the woodcutter goal `[hasFirewood, felled(tree7)]` with its expected plan and cost, and the same problem with `[felled(tree7), hasFirewood]` expecting the identical plan and cost

#### Scenario: A clobbered second instance pinned separately from a costlier one
- **WHEN** the corpus is enumerated
- **THEN** it contains a scenario whose only valid plan reuses one action instance because a second instance would be clobbered, distinct from a scenario where a second instance is merely more expensive

#### Scenario: Existing expectations unchanged
- **WHEN** every corpus scenario is run under the step-reuse regression rule
- **THEN** it returns its expected plan, and any scenario whose expected plan is cheaper because of step reuse states that reason in its description

### Requirement: Optional node-count pin
A scenario's plan or failure expectation MAY carry an integer `nodesExpanded`, and runners SHALL fail the scenario unless the planner reports exactly that count under every ordering the format specifies: the default, the canonical order ascending, that order reversed, and a fixed set of seeded shuffles whose derivation the format states constant by constant.

#### Scenario: Ordering-sensitive pin rejected
- **WHEN** a runner executes a scenario whose count differs under the reversed ordering
- **THEN** the scenario fails and the message names the ordering that disagreed

#### Scenario: Renaming a pinned scenario revalidates it
- **WHEN** a scenario carrying `nodesExpanded` has its `name` changed
- **THEN** its shuffles are drawn from the new name, and the pin must be re-run and confirmed before the rename is committed

#### Scenario: A failing shuffle is reproducible in both languages
- **WHEN** any implementation's runner executes a scenario whose count differs under one seeded shuffle
- **THEN** the scenario fails, the message names the shuffle index and prints its permutation, and every other implementation's runner fails on the same shuffle index

### Requirement: Corpus pins constraint behavior with ablations
The corpus SHALL include scenarios pinning a multi-argument clobber whose only valid plan binds exactly one argument to the protected value, a case where a constraint recorded early causes a later binding to fail, and a case where the delete effect and the protected condition must denote the same fact so the check still prunes.

#### Scenario: Descriptions state rule, uniqueness, and ablation
- **WHEN** a new or re-aimed scenario's description is read
- **THEN** it states which rule it pins, why the expected outcome is the only possible one, and the ablation that proves it, where removing the mechanism it pins makes the scenario fail

#### Scenario: Disjunctive shape covered
- **WHEN** the corpus is enumerated
- **THEN** it contains a multi-argument clobber scenario that fails if the constraint is recorded as independent disequalities

#### Scenario: Constraint propagation covered
- **WHEN** a scenario whose constraint is recorded early and violated by a later resolve or regress is run
- **THEN** the planner returns the failure the constraint forces, and the planner would return an unsound plan if constraints were recorded but never checked

#### Scenario: Genuine clobber still pruned
- **WHEN** a scenario whose delete effect and protected condition must denote the same fact is run
- **THEN** the planner returns `SearchExhausted`

### Requirement: Scenario costs use a fixed named registry
A schema's cost in a scenario SHALL be either a number or a reference to a fixed named cost-function registry containing exactly two functions, `argumentKnown` and `argumentPrice`, each of which reads one argument of the step by its operator's parameter name. A parameter the operator does not have, an unknown function name, an extra property, or a non-number, non-object cost SHALL be a loud validation failure of the scenario file.

#### Scenario: Numeric cost
- **WHEN** a scenario's schema gives its cost as a number
- **THEN** every step of that schema in the returned plan reports that cost

### Requirement: Remaining limitations are pinned, not undocumented
The corpus SHALL pin each solvable problem that the planner reports as `SearchExhausted` with a description naming the scope that addresses the loss, and no scenario's description SHALL attribute its expectation to conservative clobber pruning; each states the rule it pins.

#### Scenario: Description states the forcing rule
- **WHEN** the description of a scenario that expects `searchExhausted` is read
- **THEN** it states the rule or planner limit that forces that outcome, and does not blame conservative clobber pruning

### Requirement: The recovered woodcutter plan is pinned by properties
The corpus SHALL pin the woodcutter goal `[hasFirewood, mature(tree7)]` as a recovered plan with an expected length and total cost rather than exact steps, since any tree other than `tree7` is equally valid.

#### Scenario: Any tree but tree7 passes
- **WHEN** the planner returns a three-step plan of cost 7 for that goal that chops any tree other than `tree7`
- **THEN** the scenario passes, because it pins length and total cost rather than which tree is chopped

### Requirement: Corpus pins the discharge-fork and protected-discharge recoveries
The corpus SHALL include scenarios pinning the plan recovered by keeping the not-discharged branch of a free match, the plan recovered by discharging a protected ground condition the same step deletes and re-adds, and the plan recovered when that discharge binds a variable, each with a description stating the rule it pins and the ablation under which it fails.

#### Scenario: Free-discharge recovery pinned
- **WHEN** the corpus is enumerated
- **THEN** it contains a scenario with schemas `Mk` (precondition `k`; adds `g`, `h(a)`) and `Sx(?x)` (adds `h(?x)`, `k`) and goal `[g, h(a)]` expecting the plan `Sx(a), Mk` at total cost 2, whose description states that dropping the not-discharged branch of the free match makes it return `ungroundPlanStep`

#### Scenario: Protected refresh recovery pinned
- **WHEN** the corpus is enumerated
- **THEN** it contains a scenario with facts `p(a)`, `fuel`, schemas `Refresh` (precondition `fuel`; adds `p(a)`, `q`; deletes `p(a)`, `fuel`), `Op1` (precondition `q`; adds `s`), and two decoy achievers of `s` with an unsatisfiable precondition, goal `[p(a), s]`, expecting `Refresh, Op1` at total cost 2, whose description states that probing protected conditions the instance re-adds makes it return `searchExhausted`

#### Scenario: Protected refresh through a binding pinned
- **WHEN** the corpus is enumerated
- **THEN** it contains the binding variant with `Refresh2(?y)` (preconditions `fuel`, `r(?y)`; adds `p(?y)`, `q`; deletes `p(a)`, `fuel`) and fact `r(a)`, expecting `Refresh2(a), Op1`, whose description states that an exemption limited to add effects already identical to the protected condition makes it return `searchExhausted`

### Requirement: Corpus pins the ordinary selection-commitment domains
The corpus SHALL pin a fetch-and-return domain and a consume-and-restore domain at the plans the search now reaches by revisiting condition selection, with descriptions naming the first-pass twin that pins the earlier outcome and stating that neither `branchOverTiedConditions` nor goal order is needed to reach the plan.

#### Scenario: Fetch-and-return pinned
- **WHEN** the corpus is enumerated
- **THEN** it contains a scenario with facts `at(yard)`, `path(yard, shop)`, `path(shop, home)`, schemas `Walk(?x, ?y)` (preconditions `at(?x)`, `path(?x, ?y)`; adds `at(?y)`; deletes `at(?x)`) and `PickUp` (precondition `at(shop)`; adds `has(item)`), goal `[has(item), at(home)]`, and `maxPlanLength` 3, expecting the plan `Walk(yard, shop), PickUp, Walk(shop, home)`, and a second scenario with the same problem and no length bound expecting the same plan under default options

#### Scenario: Consume-and-restore pinned
- **WHEN** the corpus is enumerated
- **THEN** it contains a scenario with fact `key`, schemas `Use` (precondition `key`; adds `item`; deletes `key`), `Return` (adds `key`), and `Op2` (preconditions `item`, `key`; adds `done`), goal `[done]`, expecting the plan `Use, Return, Op2`

#### Scenario: A pinned limitation flips when lifted
- **WHEN** this change lifts selection commitment
- **THEN** these scenarios' expectations are changed in this change, and their twins with `maxSelectionRevisits` 0 expect `searchExhausted` as before, so the boundary moves visibly rather than silently

### Requirement: Corpus pins results across fact order
The corpus SHALL pin, with exact steps or an exact failure kind, problems whose result used to depend on the order of the initial facts. Each such problem SHALL appear twice, as two scenarios whose fact lists hold the same facts, with the facts that match one condition in opposite orders, and whose expectations are identical. Each description SHALL say that the scenario pins the default candidate order and is expected to change under another ordering.

#### Scenario: The plan that depended on fact order
- **WHEN** the corpus is enumerated
- **THEN** it contains two scenarios with schema `Use(?x)` (precondition `has(?x)`; adds `done`) and goal `[done]`, one listing facts `has(a)`, `has(b)` and one listing `has(b)`, `has(a)`, both expecting steps `Use(a)`

#### Scenario: The outcome under a cap that depended on fact order
- **WHEN** the corpus is enumerated
- **THEN** it contains two scenarios with schemas `S0(?x)` (adds `p2(?x)`), `S1(?x)` (preconditions `p2(?x)`, `p0(?x)`; adds `p3(?x)`), and `S2(?x)` (precondition `p2(?x)`; adds `p4(?x)`), goal `[p4(c), p3(?x)]`, and `maxIterations` 5, one listing facts `p0(b)`, `p0(c)`, `p2(a)` and one listing `p0(c)`, `p0(b)`, `p2(a)`, both expecting `iterationLimitReached`

#### Scenario: The same problem without the cap
- **WHEN** the corpus is enumerated
- **THEN** it contains the same two fact lists with default options, both expecting steps `S0(c), S2(c), S1(c)` at total cost 3

#### Scenario: The pins do not carry an order-invariant node count
- **WHEN** one of these scenarios is read
- **THEN** it carries no `nodesExpanded` pin, because that pin must hold under every candidate ordering and these scenarios exist to pin one

### Requirement: The format expresses the created-node limit
A scenario's options SHALL accept `maxNodesCreated`, a whole number of zero or more, and a scenario that omits it SHALL run under the library default. A failure expectation SHALL accept the failure kind `nodeLimitReached`. When a scenario expects that kind, the runner SHALL also require the nodes-created diagnostic to equal the limit the scenario ran under.

#### Scenario: Option honoured
- **WHEN** a scenario sets `"maxNodesCreated": 243`
- **THEN** every runner plans it with a created-node limit of 243

#### Scenario: Failure kind expected
- **WHEN** a scenario expects `"failureKind": "nodeLimitReached"` and the planner returns the iteration-cap failure
- **THEN** the scenario fails

#### Scenario: Nodes created checked with the kind
- **WHEN** a scenario that omits `maxNodesCreated` expects `nodeLimitReached`
- **THEN** the runner requires 200,000 nodes created

#### Scenario: Malformed limit rejected loudly
- **WHEN** a scenario's `maxNodesCreated` is negative or a fraction
- **THEN** loading the scenario fails with a validation error in every runner

### Requirement: Corpus pins the created-node limit
The corpus SHALL pin the limit's exact edge with a pair of scenarios over one world, one a node short and one with exactly enough, and SHALL pin the default limit with a scenario that sets no options. The world SHALL have no facts, so the pins hold under every candidate ordering.

#### Scenario: One node short
- **WHEN** the corpus is enumerated
- **THEN** it contains `node-limit-one-short`: no facts, schema `Fill` (adds `done`, `p(a)`, `p(b)`), goal `[done, p(?v1), p(?v2), p(?v3), p(?v4), p(?v5)]`, and `maxNodesCreated` 243, expecting `nodeLimitReached` with 1 node expanded

#### Scenario: Exactly enough
- **WHEN** the corpus is enumerated
- **THEN** it contains `node-limit-exact`: the same world with `maxNodesCreated` 244, expecting steps `Fill` at total cost 1 with 2 nodes expanded

#### Scenario: The default limit
- **WHEN** the corpus is enumerated
- **THEN** it contains `node-limit-default`: the same schema with twelve goal conditions `p(?v1)` to `p(?v12)` beside `done`, and no options, expecting `nodeLimitReached`, with no `nodesExpanded` pin so that it is planned once and not under eleven orderings

### Requirement: Corpus pins the worlds that exhausted memory
The corpus SHALL contain the two generated worlds that the December 2026 audit found to exceed a 2 GiB memory cap, seeds 8680 and 52638, with the plan-length cap and branching option the audit ran them under and with the default iteration cap and created-node limit. Each SHALL expect `nodeLimitReached`, SHALL carry no `nodesExpanded` pin, and SHALL say in its description that it pins the default candidate order.

#### Scenario: The world that needs the branching option
- **WHEN** the corpus is enumerated
- **THEN** it contains `node-limit-audit-seed-8680`: facts `p0(b,a,a)`, `p0(c,a,c)`, `p1(b)`, `p1(c)`; schemas `S0(?x)` (precondition `p0(?x,a,?x)`; adds `p1(c)`, `p1(b)`, `p0(b,c,c)`; deletes `p1(?x)`, `p0(?x,c,?x)`; cost 1) and `S1(?u,?x,?z)` (preconditions `p1(?z)`, `p1(?u)`, `p1(b)`; adds `p1(b)`, `p0(c,?x,b)`; deletes `p0(c,?x,b)`; cost 2.5); goal `[p0(c,?y,?y), p1(c), p0(c,a,?y)]`; `branchOverTiedConditions` true and `maxPlanLength` 10; expecting `nodeLimitReached`

#### Scenario: The world that needs no option
- **WHEN** the corpus is enumerated
- **THEN** it contains `node-limit-audit-seed-52638`: the nine facts, five schemas, and goal `[p0(e,d)]` recorded in the audit's probe log for that seed, with `maxPlanLength` 8 and no other option, expecting `nodeLimitReached`

#### Scenario: Every implementation agrees
- **WHEN** the two scenarios are run in every implementation
- **THEN** each returns `nodeLimitReached` with 200,000 nodes created

### Requirement: Corpus pins that a doomed regress stops early
The corpus SHALL contain a scenario whose only regress has more discharge branches than an implementation can examine in a test run, all of them ruled out by one deleted fact, so that an implementation which examines complete branches does not finish it. The world SHALL have one fact, so the pin holds under every candidate ordering.

#### Scenario: Thirty conditions one instance supplies
- **WHEN** the corpus is enumerated
- **THEN** it contains `doomed-regress-stops-early`: fact `site`, schema `Build` (no preconditions; adds `part(p01)` to `part(p30)`; deletes `site`; cost 1), goal `site` and `part(p01)` to `part(p30)`, and no options, expecting `searchExhausted` with 2 nodes expanded

#### Scenario: The events are pinned too
- **WHEN** the shared trace fixtures are enumerated
- **THEN** one replays `doomed-regress-stops-early`, and its last event is a single rejection of `Build` that names `site`

### Requirement: Corpus pins the movement-and-carry limit
The corpus SHALL pin the courier world at its current outcome for two goals of one condition that each have a plan, under a small explicit iteration cap, expecting the iteration-limit failure with a node count equal to the cap. Each description SHALL name the plan that exists and SHALL say that the cause is measured and not fully diagnosed.

#### Scenario: The parcel goal pinned
- **WHEN** the corpus is enumerated
- **THEN** it contains a scenario with facts `at(robot, depot)`, `path(depot, hall)`, `path(hall, depot)`, `path(hall, lab)`, `path(lab, hall)`, `path(hall, office)`, `path(office, hall)`, `in(parcel, depot)`, `in(badge, office)`, and `handEmpty`, schemas `Move(?from, ?to)` (preconditions `at(robot, ?from)`, `path(?from, ?to)`; adds `at(robot, ?to)`; deletes `at(robot, ?from)`; cost 2), `PickUp(?i, ?p)` (preconditions `at(robot, ?p)`, `in(?i, ?p)`, `handEmpty`; adds `holding(?i)`; deletes `in(?i, ?p)`, `handEmpty`; cost 1), and `PutDown(?i, ?p)` (preconditions `at(robot, ?p)`, `holding(?i)`; adds `in(?i, ?p)`, `handEmpty`; deletes `holding(?i)`; cost 1), goal `[in(parcel, lab)]`, and `maxIterations` 200, expecting `iterationLimitReached` with 200 nodes expanded, whose description names the valid plan `PickUp(parcel, depot), Move(depot, hall), Move(hall, lab), PutDown(parcel, lab)` at total cost 6

#### Scenario: The badge goal pinned
- **WHEN** the corpus is enumerated
- **THEN** it contains a scenario with the same facts, schemas, and `maxIterations` 200 and the goal `[in(badge, depot)]`, expecting `iterationLimitReached` with 200 nodes expanded, whose description names the valid plan `Move(depot, hall), Move(hall, office), PickUp(badge, office), Move(office, hall), Move(hall, depot), PutDown(badge, depot)` at total cost 10

#### Scenario: Descriptions say what was measured and what is not known
- **WHEN** the description of either scenario is read
- **THEN** it states that the December 2026 audit measured the same goal running to the default 20,000-iteration limit on the Rust port, that the cap of 200 is a test budget and not the size of the search, and that the cause is measured and not fully diagnosed, and it does not name a rule as the cause or claim an ablation

#### Scenario: The pins hold under every candidate ordering
- **WHEN** either scenario is run under each of the eleven candidate orderings the format specifies, in every implementation
- **THEN** every run reports `iterationLimitReached` with 200 nodes expanded

#### Scenario: A pinned limit flips when the planner improves
- **WHEN** a later change lets the planner find either plan within 200 iterations
- **THEN** that scenario fails until its expectation is changed in that change, so the boundary moves visibly rather than silently

### Requirement: The corpus can pin the selection-revisit bound
The scenario `options` object SHALL accept an integer `maxSelectionRevisits` of 0 or more, defaulting to unbounded, mapping to the planner option of the same meaning in every implementation. An implementation that does not know the field SHALL fail loading with the format's unknown-property error, and a negative or non-integer value SHALL be a scenario-validation failure.

#### Scenario: Every runner honors the field
- **WHEN** each implementation's corpus runner executes a scenario whose options set `maxSelectionRevisits` to `0`
- **THEN** the scenario loads without error and the planner runs with the option set

#### Scenario: A port that has not learned the field fails loudly
- **WHEN** an implementation whose loader does not know `maxSelectionRevisits` loads that scenario
- **THEN** loading fails with the unknown-property error

#### Scenario: A negative value is malformed
- **WHEN** a scenario sets `maxSelectionRevisits` to `-1`
- **THEN** the scenario fails validation

### Requirement: Each recovered selection miss keeps a first-pass twin
For every scenario that expected a failure because of condition selection and now expects a plan, the corpus SHALL hold a twin with `maxSelectionRevisits` 0 that keeps the earlier expectation, so the first pass stays pinned. Each twin's description SHALL name the plan that exists and say that the default options find it.

#### Scenario: Twins exist
- **WHEN** the corpus is enumerated
- **THEN** each of `fetch-and-return-selection-commitment`, `consume-and-restore-selection-commitment`, `selection-commitment-boundary`, and `reuse-beyond-selection-default` has a twin with `maxSelectionRevisits` 0 expecting the failure the scenario expected before this change

#### Scenario: Plan expectations did not move
- **WHEN** the corpus scenarios that expected a plan before this change are compared with their earlier versions
- **THEN** none has a changed `steps`, `length`, `totalCost`, or `nodesExpanded`

### Requirement: Every scenario names its strategy
A scenario that expects a plan, an already satisfied goal, or a failure SHALL name a strategy in its options: `forward`, `forwardFast` or `backward`. A scenario that names none, names another, or sets an option that its strategy does not read SHALL be rejected when it is loaded. Requirements of this capability that describe a scenario without naming a strategy SHALL be read as describing one that names `backward`.

#### Scenario: Earlier scenarios
- **WHEN** a scenario that existed before strategies is run with `"strategy": "backward"` added
- **THEN** it passes with no other edit, unless it uses the cost registry

#### Scenario: A backward option under forward
- **WHEN** a scenario names `forward` and sets `maxSelectionRevisits`
- **THEN** loading it fails with a message naming the option and the strategy

#### Scenario: No strategy
- **WHEN** a scenario that expects a plan names no strategy
- **THEN** loading it fails, naming the missing field

### Requirement: The format expresses forward progression's limits and refusals
The format SHALL accept `maxGroundSteps` under a forward strategy, and SHALL express the failure kinds `strategyCannotHandleModel`, with the operator and parameter it names, and `groundStepLimitReached`.

#### Scenario: A refusal pinned
- **WHEN** a scenario expects `strategyCannotHandleModel` naming `Move` and `?to`
- **THEN** the runner passes only if the call fails with that kind, that operator, that parameter, and zero nodes expanded

### Requirement: The strategies are compared on every scenario
Every runner SHALL plan each scenario that names `backward` and expects a plan once more with `forward`, and SHALL fail if `forward` returns a plan that costs more than the plan `backward` returned, or reports the goal exhausted. A refusal by `forward` SHALL be accepted only for a model with a parameter that no precondition binds.

#### Scenario: Forward is never costlier
- **WHEN** a scenario's backward plan costs 7
- **THEN** the forward plan for the same problem costs 7 or less, or the scenario fails

### Requirement: Corpus pins forward progression
The corpus SHALL hold scenarios that name a forward strategy and pin: the parcel and badge goals of the courier world at their least costs of 6 and 10; an impossible goal reported as exhausted in a world with a cycle; the same goal with 10 and with 50 interchangeable trees at one node count; a cheap route that `maxPlanLength` rules out; the refusal of an unbound parameter; the ground-step limit at its exact count and one below; and a move priced by its arguments.
#### Scenario: Interchangeable trees pinned
- **WHEN** the two tree scenarios run in every implementation
- **THEN** both report the same `nodesExpanded`

#### Scenario: A plan that forwardFast gets wrong
- **WHEN** the corpus is searched for the difference between the two forward strategies
- **THEN** it holds one problem pinned under both names, where `forward` returns a cheaper plan than `forwardFast`

### Requirement: Rules that change only counts are pinned
The corpus SHALL hold a scenario that pins `nodesExpanded` for each rule of forward progression whose breach changes a node count and no plan: how alike objects are compared and skipped, how equal preconditions are merged, and how a ring of free steps is priced.

#### Scenario: Objects compared without a blank
- **WHEN** an implementation compares two alike objects by the facts that name them, without replacing each object by a blank
- **THEN** a scenario fails on its count, although every plan is still the cheapest

### Requirement: A forward node-count pin holds for both fact orders
A scenario that names a forward strategy and carries `nodesExpanded` SHALL be planned from its facts as written and from the same facts in reverse order, and SHALL fail unless both report exactly that count. No candidate ordering applies to it.

#### Scenario: A count that follows the order of the facts
- **WHEN** an implementation expands a different number of nodes after the facts are reversed
- **THEN** the scenario fails and the message names the reversed run

### Requirement: The two registry functions are defined
`argumentKnown` SHALL take `parameter`, `unknown` and `known`, and yield `known` when that argument of the step is a constant and `unknown` otherwise. `argumentPrice` SHALL take `parameter`, `prices` and `otherwise`, and yield the price listed for the argument's constant, or `otherwise` when the argument is not listed or not yet known.

#### Scenario: Trees priced one by one
- **WHEN** `Chop(?t)` carries `{ "fn": "argumentPrice", "parameter": "?t", "prices": [["oak1", 9], ["oak2", 2]], "otherwise": 1 }` and the plan chops `oak2`
- **THEN** that step reports a cost of 2

### Requirement: A scenario can state limits
The format SHALL accept an optional list of limits, each with a count, an optional list of key variables, and a list of patterns. It SHALL express the failure kind `limitBroken` with the limit's position in the list and the step it broke at, if any, the limit named by an exhausted search, and the schema-rejection kinds for a malformed limit.

#### Scenario: A broken limit expected
- **WHEN** a scenario expects `limitBroken` for limit 0 at step 2
- **THEN** the runner passes only if the call fails with that kind, that limit and that step

#### Scenario: A malformed limit in the data
- **WHEN** a scenario's limit has a count of 0 or an unknown property
- **THEN** loading the scenario fails, unless it expects that schema rejection

### Requirement: Corpus pins the use of limits
The corpus SHALL pin: a goal that breaks a limit under `forward` and under `backward`, with zero nodes; a goal whose conditions could be one fact, which does not break it; start facts that break a limit although the goal holds; a plan refused because it breaks a false limit; a limit of two with a goal that asks for three; and an impossible courier goal that breaks no limit itself, which `backward` exhausts with limits and does not without.

#### Scenario: The same goal with and without limits
- **WHEN** the two courier scenarios run in every implementation
- **THEN** the one with limits reports `searchExhausted` and the one without reports `iterationLimitReached`

### Requirement: Scenarios can hold comparisons and sums
The format SHALL accept a comparison as an item of a schema's preconditions and of a goal, and a sum as an argument in a schema's add list, in the notation of the Planter language. A comparison or sum anywhere else, or one that does not parse, SHALL be a validation failure of the scenario file. A refusal that names the goal SHALL be expressible.

#### Scenario: A shot as data
- **WHEN** a schema has the preconditions `["hp(?e, ?h)", "ammo(?a)", "?a >= 1"]` and the add list `["hp(?e, ?h - 3)", "ammo(?a - 1)"]`
- **THEN** every runner builds the same operator from it

### Requirement: Corpus pins what numbers mean
The corpus SHALL pin: a goal reached by repeated damage at least cost; a step ruled out by a comparison; a goal that one binding must satisfy; a sum of an integer and a double; an integer beside a double, too large for exact conversion; an overflow that leaves a step out; an operand that is not a number; and the rejection of an unbound variable.

#### Scenario: Every implementation counts alike
- **WHEN** the numeric scenarios run in every implementation
- **THEN** each gives the same steps, costs and pinned node counts

### Requirement: Corpus pins the search with numbers
The corpus SHALL pin: a goal reached with a counter that has no limit; an impossible goal with bounded counters, reported as exhausted; a goal that nothing can change, beside a counter with no limit; the step limit reached during the search; and the refusals by `backward` for an operator and for a goal.

#### Scenario: Bounded and unbounded
- **WHEN** one impossible goal is pinned with bounded counters and again with unbounded ones
- **THEN** the first expects `searchExhausted` and the second expects `iterationLimitReached`
