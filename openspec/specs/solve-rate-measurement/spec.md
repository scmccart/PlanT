# solve-rate-measurement Specification

## Purpose

A measurement of how many reachable goals the planner finds: shared hand-written worlds grouped by type, a reference answer for every small goal from an exhaustive search, and a baseline of solved goals that every implementation's test run is compared with. It is the yardstick a change to the search is judged on. Because one problem can be held in several models, it is the yardstick modelling advice is judged on. Because the planner can be measured in several named configurations, it is the yardstick a way of calling the planner, such as a planning strategy, is judged on.

## Requirements

### Requirement: Worlds and goal pools are shared data
The repository SHALL hold a set of hand-written worlds at its root, outside any language folder. Each world SHALL be one Planter language text holding the start facts, the operators, and a goal pool. The pool SHALL be the text's named goals, each with exactly one condition, and no variable name SHALL appear in more than one of them. The measured goals of a world SHALL be every combination of one, two, or three pool conditions.

#### Scenario: Measured goals of a pool
- **WHEN** a world's pool holds four conditions
- **THEN** the world has 14 measured goals: 4 of one condition, 6 of two, and 4 of three

#### Scenario: Pool goal with two conditions
- **WHEN** a world's text holds a named goal with two conditions
- **THEN** the world is rejected with a message naming the world and that goal

#### Scenario: Variable shared between pool goals
- **WHEN** two named goals in one world both use the variable `?t`
- **THEN** the world is rejected with a message naming the world and the variable

#### Scenario: Worlds live outside any language folder
- **WHEN** the repository layout is inspected
- **THEN** the worlds and the document describing their format are at the repository root, and no language folder holds a copy

### Requirement: Every world has a type, a problem, and a model
Each world SHALL belong to exactly one world type, and SHALL be one model of one problem: one way of writing that problem's situation as facts and operators. The fixture's layout SHALL give a world's type, problem, and model, so no implementation reads them from a separate list. The fixture's document SHALL list every type with a sentence saying what kind of problem it is and what makes it hard for the search, and every type listed SHALL hold at least one problem.

#### Scenario: Type, problem, and model of a world
- **WHEN** a world is the `travel-folded-in` model of the `courier` problem in the `movement-and-carrying` type
- **THEN** every implementation's summary reports that world under that type, problem, and model, taken from where the world's files are

#### Scenario: A type without a description
- **WHEN** a world is placed under a type the fixture's document does not list
- **THEN** the staleness check fails, naming the type

#### Scenario: A listed type with no problem
- **WHEN** the fixture's document lists a type under which no world exists
- **THEN** the staleness check fails, naming the type

### Requirement: Each problem has a plain model
Every problem SHALL have one model named `plain`: the problem written the direct way, with one operator for each action and no modelling strategy applied. Any other model of the problem SHALL be named for the strategy it applies, and its entry in the fixture's list of worlds SHALL say what it changes from the plain model and what the host must do that the plain model left to the planner.

#### Scenario: A problem with one model
- **WHEN** a problem has a single world
- **THEN** that world is its `plain` model

#### Scenario: A strategy model without a plain one
- **WHEN** a problem has a model named for a strategy and no `plain` model
- **THEN** the staleness check fails, naming the problem

#### Scenario: What a strategy costs the host
- **WHEN** a reader looks up the `host-moves` model of the `courier` problem in the list of worlds
- **THEN** the entry says the planner no longer tracks where the robot is, and that the host must walk it to each step

### Requirement: Models of one problem ask the same questions
Within one problem, a pool goal name SHALL carry the identical condition in every model that has it, and a model MAY leave out a pool goal it cannot express. A measured goal whose pool names all exist in every model of the problem is a shared goal. For every shared goal, the models' reference answers SHALL agree on whether it is solvable, impossible, or holds at the start; least costs MAY differ. The staleness check SHALL fail on a disagreement.

#### Scenario: One name, two conditions
- **WHEN** two models of one problem both have a pool goal named `parcelInLab` and their conditions differ
- **THEN** the staleness check fails, naming the problem and the goal

#### Scenario: A goal a model cannot express
- **WHEN** a model that does not track the robot leaves out the pool goal about where the robot is
- **THEN** the model is accepted, and measured goals that use that pool goal are not shared goals of the problem

#### Scenario: A model that changes what is possible
- **WHEN** a shared goal is impossible in the plain model and solvable in another model
- **THEN** the staleness check fails, naming the problem, the goal, and the two models, because the second model describes a different problem

#### Scenario: Costs may differ
- **WHEN** a shared goal is solvable at least cost 10 in one model and 6 in another
- **THEN** the check passes

### Requirement: A world an exhaustive search cannot judge is rejected
Every parameter of every operator in a world SHALL appear in at least one of that operator's preconditions, every operator cost SHALL be a whole number, and the world's reachable states SHALL number no more than the limit the fixture's format states. Generating reference answers for a world that breaks one of these rules SHALL fail, naming the world and the rule broken, and SHALL write nothing for that world.

#### Scenario: Parameter bound only by an effect
- **WHEN** a world holds `operator Move(?from, ?to) needs at(?from) adds at(?to) drops at(?from).`
- **THEN** generating its reference answers fails, naming the operator `Move` and the parameter `?to`

#### Scenario: Fractional cost
- **WHEN** a world holds an operator with `cost 2.5`
- **THEN** generating its reference answers fails, naming the operator and the cost rule

#### Scenario: Too many reachable states
- **WHEN** a world's reachable states exceed the stated limit
- **THEN** generating its reference answers fails, naming the world and the limit, without recording a partial answer

### Requirement: Every measured goal has a recorded reference answer
Each world SHALL have, recorded as data beside it, exactly one reference answer for each measured goal: solvable with the least total cost of any plan, impossible, or holding at the start. The answers SHALL be produced by an exhaustive search forward from the start state over every reachable ground state, and SHALL NOT be produced by the planner being measured.

#### Scenario: Solvable goal
- **WHEN** the cheapest reachable state that satisfies a goal is reached at total cost 7
- **THEN** the goal's reference answer is solvable with least cost 7

#### Scenario: Impossible goal
- **WHEN** no reachable state satisfies a goal
- **THEN** the goal's reference answer is impossible

#### Scenario: Goal that holds at the start
- **WHEN** the start state satisfies a goal
- **THEN** the goal's reference answer says it holds at the start, and the goal is counted neither as solvable nor as impossible

#### Scenario: Goal with a variable
- **WHEN** a goal holds the condition `log(?b)`
- **THEN** a state satisfies it when the state holds a `log` fact for any constant

### Requirement: Recorded reference answers are checked for staleness
A check SHALL regenerate every world's reference answers and SHALL fail when a recorded reference differs from the regenerated one, when a world has no recorded reference, or when a recorded reference has no world. The check SHALL change no file. Continuous integration SHALL run it whenever a world, a recorded reference, or the generator changes.

#### Scenario: World edited without regenerating
- **WHEN** an operator's cost in a world is changed and its recorded reference is not regenerated
- **THEN** the check fails, naming the world

#### Scenario: Reference edited by hand
- **WHEN** one recorded answer is changed from impossible to solvable by hand
- **THEN** the check fails, naming the world

#### Scenario: Everything current
- **WHEN** every recorded reference equals its regenerated one
- **THEN** the check passes and no file is changed

### Requirement: The reference search stays outside every library
The exhaustive forward search SHALL live in repository tooling that no library depends on. No published package SHALL contain it, and it SHALL NOT call the planner.

#### Scenario: Published packages
- **WHEN** the published packages of every implementation are inspected
- **THEN** none contains or depends on the reference search

#### Scenario: Generator does not plan
- **WHEN** the reference generator's dependencies are checked
- **THEN** the check fails if the generator calls the planning entry point

### Requirement: Configurations are recorded data
The fixture SHALL record a list of named configurations. A configuration is one way of calling the planner: a name and the planner options it sets, its strategy among them, under the option names the scenario corpus uses. A configuration SHALL NOT set a recorded bound, a ground-step limit, a timeout, a cancellation, or a candidate ordering. The list SHALL hold a configuration named `default` that sets no option.

#### Scenario: The default configuration
- **WHEN** the fixture's list of configurations is read
- **THEN** it holds `default`, which sets no option, so its planning calls differ from a host's default call in the recorded bounds only

#### Scenario: A configuration that sets a bound
- **WHEN** a configuration sets `maxIterations` or `timeoutMs`
- **THEN** the run fails, naming the configuration and the option

#### Scenario: No default configuration
- **WHEN** the list of configurations does not hold `default`, or `default` sets an option
- **THEN** the run fails, naming the file

### Requirement: Every implementation measures every configuration
Every implementation SHALL measure every recorded configuration and SHALL skip none. When a configuration sets an option the implementation does not know, its run SHALL fail, naming the configuration and the option.

#### Scenario: A configuration that sets one option
- **WHEN** a configuration named `branch-over-ties` sets `branchOverTiedConditions` to true
- **THEN** every implementation plans that configuration's calls with that option, the recorded bounds, and every other option at its default

#### Scenario: A configuration an implementation cannot run
- **WHEN** a configuration sets an option that one implementation does not have
- **THEN** that implementation's run fails, naming the configuration and the option, and measures nothing in its place

### Requirement: Bounds are recorded counts and never the clock
The fixture SHALL record the bounds for every planning call of the measurement: an iteration limit and a created-node limit, the same for every configuration. Every implementation SHALL plan with exactly those bounds and the options of the configuration being measured, with no timeout, no cancellation, no candidate ordering, and every other option at its default. An outcome SHALL therefore be the same in every run and in every implementation.

#### Scenario: Repeated runs
- **WHEN** the measurement runs twice on one implementation
- **THEN** every goal has the same outcome in both runs: solved or not, and on failure the same failure kind

#### Scenario: Outcome decided by a bound
- **WHEN** a goal's search reaches the recorded iteration limit
- **THEN** it fails with the iteration-limit failure kind in every run and in every implementation

#### Scenario: No clock
- **WHEN** an implementation's runner builds the planner options
- **THEN** it takes both limits from the fixture and sets no timeout

#### Scenario: Equal limits for every configuration
- **WHEN** two configurations are measured
- **THEN** both plan under the same iteration limit and the same created-node limit

### Requirement: The measurement runs in every implementation's normal test run
Each implementation's normal test command SHALL plan every measured goal that does not hold at the start, in every world, under every configuration, reading the worlds, reference answers, bounds, configurations, and baselines from the shared location without copying or transforming them. A file there that is missing, malformed, or holds an unknown property SHALL fail the run, naming the file, and SHALL never be skipped.

#### Scenario: No separate command
- **WHEN** an implementation's normal test command runs
- **THEN** the measurement runs as part of it, with no switch to turn it on

#### Scenario: World without a recorded reference
- **WHEN** a world file has no recorded reference or no baseline
- **THEN** the run fails, naming the world and the missing file

#### Scenario: Unknown property
- **WHEN** a reference, bounds, configurations, or baseline file holds a property the format does not define
- **THEN** the run fails, naming the file

#### Scenario: New world discovered
- **WHEN** a world is added with its reference and baseline
- **THEN** every implementation measures it without a runner code change

#### Scenario: New configuration discovered
- **WHEN** a configuration that sets only options every implementation already has is added to the list, with its baselines
- **THEN** every implementation measures it without a runner code change

### Requirement: The solved set is pinned by a shared baseline
Each world SHALL have a recorded baseline for each configuration: the measured goals the planner solves in that configuration under the recorded bounds. A run SHALL fail when a baseline goal is not solved or a goal outside the baseline is solved, naming the world, the configuration, and every such goal. Every implementation SHALL compare with the same baseline files, so all implementations solve the same goals.

#### Scenario: Goal lost
- **WHEN** a goal in a world's baseline for a configuration is no longer solved in that configuration
- **THEN** the run fails, naming the world, the configuration, the goal, and the failure kind the planner returned

#### Scenario: Goal gained
- **WHEN** a goal outside a world's baseline for a configuration is solved with a valid plan
- **THEN** the run fails, naming the world, the configuration, and the goal, until the baseline lists it

#### Scenario: Configurations are pinned apart
- **WHEN** one configuration solves a goal that another does not
- **THEN** the goal is in the first configuration's baseline and not in the second's, and the run passes

### Requirement: A baseline covers exactly the recorded configurations
A world's baseline SHALL hold an entry for every recorded configuration and for no other. A run SHALL fail otherwise, naming the world and the configuration.

#### Scenario: Baseline without a configuration
- **WHEN** a world's baseline has no entry for a recorded configuration
- **THEN** the run fails, naming the world and the configuration

#### Scenario: Baseline for an unknown configuration
- **WHEN** a world's baseline holds an entry for a configuration the fixture does not record
- **THEN** the run fails, naming the world and the configuration

#### Scenario: Implementations disagree
- **WHEN** one implementation solves a goal that another does not
- **THEN** at least one of them fails against the shared baseline, and no implementation has a baseline of its own

### Requirement: The baseline moves only in a change that says what moved
A baseline SHALL be changed only by a reviewed change whose proposal states, for each world, how many goals are gained and lost, names every goal lost, and says why it is lost. A change to the search SHALL state its effect on the baselines even when there is none. A change to the recorded bounds SHALL regenerate every baseline in the same change.

#### Scenario: Search change that gains goals
- **WHEN** a change to the search solves goals outside a baseline
- **THEN** the same change updates that baseline, and its proposal gives the gain per world

#### Scenario: Search change that loses a goal
- **WHEN** a change to the search stops solving a baseline goal
- **THEN** its proposal names the goal and the reason, and the baseline no longer lists it

#### Scenario: Bounds changed
- **WHEN** a change edits the recorded iteration limit
- **THEN** the same change regenerates every world's baseline, for every configuration, under the new limit

### Requirement: A configuration is added only by a reviewed change
A configuration SHALL be added, edited, or removed only by a reviewed change that ships its baseline for every world and whose proposal gives, for each type, the configuration's counts beside those of `default`. The measurement SHALL NOT take a configuration from anywhere but the fixture.

#### Scenario: Configuration added
- **WHEN** a change adds a configuration for a new planning strategy
- **THEN** the same change adds that configuration's baseline to every world, and its proposal gives, for each type, the solvable goals solved, the solved goals at least cost, and the impossible goals reported exhausted, for the new configuration and for `default`

### Requirement: Every returned plan is checked
A run SHALL validate every returned plan, in every configuration, against its world's start state and SHALL fail on any plan that is not valid, naming the world, the configuration, and the goal. A run SHALL also fail when a valid plan is returned for a goal whose reference answer is impossible, or with a total cost below the reference's least cost, and SHALL say that the reference answer is contradicted.

#### Scenario: Invalid plan
- **WHEN** a returned plan has a step whose preconditions do not hold, or does not reach its goal from the start state
- **THEN** the run fails, naming the world and the goal

#### Scenario: Plan for an impossible goal
- **WHEN** a valid plan is returned for a goal the reference records as impossible
- **THEN** the run fails and says the reference answer for that goal is contradicted

#### Scenario: Plan cheaper than the least cost
- **WHEN** a valid plan of total cost 5 is returned for a goal whose reference least cost is 7
- **THEN** the run fails and says the reference answer for that goal is contradicted

### Requirement: Cost above the least cost is reported, not enforced
A plan whose total cost is above the reference's least cost SHALL NOT fail the run when its strategy does not promise the cheapest plan. The run SHALL count, for each world and configuration, the solved goals whose plan cost equals the reference's least cost.

#### Scenario: Costlier plan
- **WHEN** `backward` returns a valid plan of total cost 13 for a goal whose reference least cost is 7
- **THEN** the goal counts as solved and the run does not fail for it

#### Scenario: Count reported
- **WHEN** a world has 40 solved goals and 31 of their plans cost exactly the reference's least cost
- **THEN** the summary reports 40 solved and 31 at least cost for that world

### Requirement: Each run writes a machine-readable summary
Each run SHALL write one summary in the shape the fixture's format documents, whether or not the baseline comparison passes. For each configuration, and within it for each world, for each type, and in total, it SHALL give the measured goals, solvable goals, solvable goals solved, solved goals at least cost, impossible goals, impossible goals reported as failures, invalid plans, and failures counted by failure kind. It SHALL also give the bounds used and each configuration's options.

#### Scenario: Passing run
- **WHEN** a run matches every baseline
- **THEN** its summary gives, for each configuration, each world's counts, each type's counts, and totals equal to the sums over the plain models

#### Scenario: One section for each configuration
- **WHEN** the fixture records two configurations
- **THEN** the summary holds two sections, each with every world, every type, and the totals, counted from that configuration's planning calls only

#### Scenario: Failing run still reports
- **WHEN** a run solves goals outside a baseline, as a candidate change to the search would
- **THEN** the run fails and the summary is still written with the counts the run observed

#### Scenario: Failures by kind
- **WHEN** a world has 30 solvable goals that failed, 12 by search exhaustion and 18 at the iteration limit
- **THEN** the summary reports those two counts under their failure kinds for that world

#### Scenario: Counts by type
- **WHEN** a type holds two problems, each with a plain model only
- **THEN** the summary gives that type's counts as the sums over those two worlds

#### Scenario: A type's counts use plain models only
- **WHEN** a problem has a plain model and two strategy models
- **THEN** the type's counts and the totals include the plain model once and leave the strategy models out, so adding a model does not change a type's solve rate

### Requirement: The summary gives exhaustion and search cost as counts
For each configuration, and within it for each world, for each type, and in total, the summary SHALL give the solvable goals reported exhausted, the impossible goals reported exhausted, and the cost of the search as two counts summed over every planning call: nodes expanded and nodes created. The summary SHALL give no time.

#### Scenario: Exhaustion that is not proof
- **WHEN** a configuration reports 25 impossible goals and 5 solvable goals of a world as exhausted
- **THEN** the summary gives both counts for that world and configuration, so a reader can see that this configuration's exhaustion does not prove a goal impossible

#### Scenario: Exhaustion that could be proof
- **WHEN** a configuration reports every impossible goal of a type as exhausted and no solvable goal
- **THEN** the summary gives the first count equal to the type's impossible goals and the second as zero

#### Scenario: Search cost in counts
- **WHEN** a world's planning calls in one configuration expand 41,200 nodes and create 388,000 in all
- **THEN** the summary gives those two counts for that world and configuration, and they are the same in every run and every implementation

### Requirement: Configurations are compared on the goals all of them solved
When the fixture records more than one configuration, the summary SHALL give, for each type and in total, the number of solvable goals that every configuration solved and, for each configuration, the nodes expanded and nodes created summed over those goals only. The comparison SHALL count plain models only. Search cost SHALL be compared on these goals and not on all goals, because a configuration that fails a goal at a bound spends the whole bound on it.

#### Scenario: Two configurations compared
- **WHEN** in one type the `default` configuration solves 40 goals, a second configuration solves 66, and 38 goals are solved by both
- **THEN** the summary reports 38 goals solved by every configuration for that type, and each configuration's nodes expanded and nodes created on those 38

#### Scenario: Solve counts are read from the sections
- **WHEN** a reader wants each configuration's solved goals, goals at least cost, and impossible goals reported exhausted for a type
- **THEN** each configuration's own section gives them for that type, counted over the same worlds and the same measured goals

#### Scenario: One configuration
- **WHEN** the fixture records only `default`
- **THEN** the summary holds no comparison of configurations

### Requirement: Models of a problem are compared on their shared goals
For every configuration and every problem with more than one model, the summary SHALL give the number of shared goals and, for each model, how many of the shared goals are solvable, how many it solved, and how many of the impossible ones it reported as exhausted and how many ended at a bound. The comparison SHALL count only shared goals, so the models are judged on the same questions.

#### Scenario: Two models compared
- **WHEN** a problem's plain model solves 8 of its 80 solvable shared goals and its `travel-folded-in` model solves 62 of the same 80
- **THEN** the summary reports 80 solvable shared goals for the problem, 8 solved for `plain`, and 62 solved for `travel-folded-in`

#### Scenario: A model with a smaller pool
- **WHEN** one model of a problem leaves out three pool goals
- **THEN** the comparison counts only measured goals built from pool goals every model has, and each model's own world entry still counts all of its measured goals

#### Scenario: Unsolvable goals
- **WHEN** a model exhausts on 25 impossible shared goals and reaches a bound on 67
- **THEN** the summary reports those two counts for that model

### Requirement: Worlds change only by a reviewed change
A world SHALL be added, edited, or removed only by a reviewed change that ships together: the world text, its regenerated reference answers, its baseline generated under the recorded bounds, and its entry in the fixture's list of worlds, which says what the world models and what makes it hard for the search. A type SHALL be added only by a reviewed change that adds its description and at least one problem. The measurement SHALL NOT generate worlds and SHALL NOT draw goals at random.

#### Scenario: World added
- **WHEN** a change adds a world
- **THEN** the change also adds its reference answers, its baseline for every recorded configuration, and its entry in the list of worlds, and the staleness check passes

#### Scenario: Model added
- **WHEN** a change adds a second model of an existing problem
- **THEN** the change also adds that model's reference answers, baseline, and entry in the list of worlds, the staleness check passes on the models' shared goals, and the change's proposal gives the comparison of the two models

#### Scenario: Pool edited
- **WHEN** a change adds a condition to a world's pool
- **THEN** the same change regenerates that world's reference answers and baseline

#### Scenario: No generated worlds
- **WHEN** the measurement runs
- **THEN** every world and every measured goal comes from the committed fixture, and nothing is generated or sampled at run time

### Requirement: The fixture defines host strategies
The fixture SHALL define a set of named host strategies. A host strategy is a way of calling the planner that a host could follow without knowing the answer: either a procedure of more than one planning call, or one call that sets planner options. Each call SHALL run under the recorded bounds, and SHALL set no other option than those the strategy's definition names. Each definition SHALL name the planning strategy its calls use.

#### Scenario: A single call that sets an option
- **WHEN** a host strategy is one call that turns on `branchOverTiedConditions`
- **THEN** each measured goal is planned once with `backward`, that option, the recorded bounds, and every other option at its default

#### Scenario: The strategy does not see the answer
- **WHEN** a strategy's definition is read
- **THEN** it uses no reference answer, least cost, or plan length taken from the reference

### Requirement: Host strategies are measured and recorded
The repository's solve-rate tooling SHALL measure every host strategy on the `plain` model of every problem, and SHALL record the measured goals each one solves. A goal SHALL count as solved only when every plan validates and the plans together lead from the start state to a state that satisfies the whole goal.

#### Scenario: One condition at a time
- **WHEN** the strategy that plans a goal's conditions one at a time is measured on a goal of three conditions
- **THEN** it plans the first condition from the start state, each later condition from the state the earlier plans leave, in pool order, and counts the goal solved only when the state after the last plan satisfies all three conditions

#### Scenario: A later plan undoes an earlier one
- **WHEN** the plan for the second condition removes the fact the first condition asked for
- **THEN** the goal is not counted solved for that strategy

#### Scenario: A plan the reference contradicts
- **WHEN** a host strategy returns a plan for a goal the reference says is impossible, or one below the least cost
- **THEN** the measurement fails, naming the world, the strategy, and the goal, and records nothing for that world

### Requirement: Recorded host-strategy measurements are checked for staleness
A check SHALL measure the host strategies again and SHALL fail when a recorded result differs, when a `plain` world or a strategy has no recorded result, or when a recorded result has no such world or strategy. The check SHALL change no file. A change that moves a baseline SHALL regenerate the host-strategy measurements in the same change.

#### Scenario: Search changed without regenerating
- **WHEN** a change to the search alters what a host strategy solves and the recorded results are not regenerated
- **THEN** the check fails, naming the world and the strategy

#### Scenario: Everything current
- **WHEN** every recorded result equals the regenerated one
- **THEN** the check passes and no file is changed

### Requirement: Host strategies are measured on one implementation
Host-strategy measurements SHALL be produced by the repository's solve-rate tooling on one implementation and SHALL NOT be part of every implementation's test run. An option a host strategy sets SHALL be one the shared scenario corpus tests in every implementation. A way of calling the planner that every implementation must be shown to agree on, goal by goal, SHALL be recorded as a configuration instead.

#### Scenario: A port's test run
- **WHEN** an implementation's normal test command runs
- **THEN** it measures the worlds against their baselines, does not measure host strategies, and accepts their recorded results beside the worlds without reading them

### Requirement: Each strategy is measured as a configuration
The fixture SHALL record a configuration for each built-in strategy: `default`, which sets no option and so measures `forward`; `forward-fast`, which names `forwardFast`; and `backward`. Every world SHALL hold a baseline for each.

#### Scenario: Three sets for each world
- **WHEN** a world's baseline is read
- **THEN** it lists the goals solved under `default`, under `forward-fast` and under `backward`

#### Scenario: The earlier search is still measured
- **WHEN** strategies are introduced
- **THEN** each world's `backward` set equals the set recorded for `default` before the change

### Requirement: A strategy's guarantees are enforced on the fixture
The run SHALL fail when a configuration breaks a guarantee its strategy states: when a strategy that guarantees the cheapest plan returns one above the reference's least cost, or when a strategy whose exhaustion is proof reports a solvable goal as exhausted. A configuration that sets `maxPlanLength` SHALL be held to neither, because the reference answers have no length limit. The message SHALL name the world, the configuration and the goal.

#### Scenario: A dear plan under default
- **WHEN** `default` returns a plan of cost 8 for a goal whose least cost is 6
- **THEN** the run fails, naming the world, `default` and the goal

#### Scenario: The same plan under forwardFast
- **WHEN** `forwardFast` returns that plan
- **THEN** the goal counts as solved, not as solved at least cost, and the run does not fail

#### Scenario: A solvable goal reported as exhausted
- **WHEN** any configuration without `maxPlanLength` reports `SearchExhausted` for a goal the reference says is solvable
- **THEN** the run fails

### Requirement: The recorded acceptance figures hold
On the plain worlds of the six problems the December 2026 audit used, the `default` configuration SHALL solve all 623 solvable goals and report all 356 impossible goals as exhausted, at the recorded bounds and in every implementation.

#### Scenario: The figures ADR-0016 rests on
- **WHEN** the solve-rate run finishes in any implementation
- **THEN** its summary gives 623 of 623 and 356 of 356 for `default` over `lumberjack`, `kitchen`, `smith`, `blocks`, `courier` and `keys`

### Requirement: The configurations' figures are recorded beside the host strategies
For the `plain` model of every problem the tooling SHALL record four figures for every configuration: goals solved, plans at the least cost, impossible goals reported as exhausted, and nodes expanded. The modelling guide takes its table of planning strategies from them.

#### Scenario: Strategies side by side
- **WHEN** the host strategies of the `courier` problem are recorded
- **THEN** the same file holds the four figures of `default`, `forward-fast` and `backward` for its `plain` model

### Requirement: A world's limits hold in every reachable state
The reference generator SHALL check every limit of a world in every state it reaches. A world with a limit that some reachable state breaks SHALL be rejected, naming the world, the limit and the state, and nothing SHALL be written for it. The generator SHALL NOT use limits to answer a goal.

#### Scenario: A false limit in a world
- **WHEN** a world states `limit 1 holding(?item)` and its operators can lead to a state with two held items
- **THEN** generating its reference answers fails, naming the world and the limit

### Requirement: Limits are measured beside the plain model
The `courier` and `keys` problems SHALL each have a model named `with-limits` that differs from the `plain` model in its limits only. The summary SHALL compare the two on every goal, for every configuration.

#### Scenario: A limit that costs a plan
- **WHEN** a configuration solves a goal in the plain model and not in the `with-limits` model
- **THEN** the run fails, naming the world, the configuration and the goal

#### Scenario: The default configuration
- **WHEN** the two models are measured under `default`
- **THEN** both solve the same goals at the same costs and prove the same goals impossible

### Requirement: The fixture holds a type for counting and thresholds
The fixture SHALL hold a world type for problems that turn on amounts, with one problem, `skirmish`, in at least two models: `plain`, which uses comparisons and sums, and `levels-as-facts`, which uses neither and lists each value as a fact. Both SHALL ask the same questions, through facts such as `down(goblin)` that an operator of cost 0 adds when a threshold is reached.

#### Scenario: The two models agree
- **WHEN** the reference answers of both models are compared
- **THEN** they agree on every shared goal, and on its least cost

#### Scenario: The acceptance figures of ADR-0021
- **WHEN** the solve-rate run finishes in any implementation
- **THEN** `default` has solved every solvable goal of `skirmish.plain` at least cost and exhausted every impossible one

### Requirement: The reference search counts by its own arithmetic
The exhaustive search SHALL work out comparisons and sums itself and SHALL NOT call the arithmetic of the planner it judges. A world whose numbers have no limit SHALL be rejected by the rule on reachable states.

#### Scenario: A world without a last state
- **WHEN** a world lets an operator add 1 to a counter for ever
- **THEN** generating its reference answers fails, naming the world and the limit on states

### Requirement: A configuration may be unable to plan a world
When a configuration's strategy refuses a world, the run SHALL record an empty set for it and SHALL report the world as refused, apart from goals that were tried and missed. A refusal SHALL fail the run when the world has neither a comparison nor a sum.

#### Scenario: Backward and the skirmish
- **WHEN** `backward` is measured on `skirmish.plain`
- **THEN** the summary reports the world as refused, and its goals do not count as missed in the totals for `backward`
