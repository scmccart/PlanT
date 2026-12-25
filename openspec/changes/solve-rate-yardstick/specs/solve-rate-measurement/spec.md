# Spec Delta

## Purpose

A measurement of how many reachable goals the planner finds: shared hand-written worlds grouped by type, a reference answer for every small goal from an exhaustive search, and a baseline of solved goals that every implementation's test run is compared with. It is the yardstick a change to the search is judged on, and, because one problem can be held in several models, the yardstick modelling advice is judged on.

## ADDED Requirements

### Requirement: Worlds and goal pools are shared data
The repository SHALL hold a set of hand-written worlds at its root, outside any language folder. Each world SHALL be one PlanT language text holding the start facts, the operators, and a goal pool. The pool SHALL be the text's named goals, each with exactly one condition, and no variable name SHALL appear in more than one of them. The measured goals of a world SHALL be every combination of one, two, or three pool conditions.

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

### Requirement: Bounds are recorded counts and never the clock
The fixture SHALL record the bounds for every planning call of the measurement: an iteration limit and a created-node limit. Every implementation SHALL plan with exactly those bounds, with no timeout, no cancellation, no candidate ordering, and every other option at its default. An outcome SHALL therefore be the same in every run and in every implementation.

#### Scenario: Repeated runs
- **WHEN** the measurement runs twice on one implementation
- **THEN** every goal has the same outcome in both runs: solved or not, and on failure the same failure kind

#### Scenario: Outcome decided by a bound
- **WHEN** a goal's search reaches the recorded iteration limit
- **THEN** it fails with the iteration-limit failure kind in every run and in every implementation

#### Scenario: No clock
- **WHEN** an implementation's runner builds the planner options
- **THEN** it takes both limits from the fixture and sets no timeout

### Requirement: The measurement runs in every implementation's normal test run
Each implementation's normal test command SHALL plan every measured goal that does not hold at the start, in every world, reading the worlds, reference answers, bounds, and baselines from the shared location without copying or transforming them. A file there that is missing, malformed, or holds an unknown property SHALL fail the run, naming the file, and SHALL never be skipped.

#### Scenario: No separate command
- **WHEN** an implementation's normal test command runs
- **THEN** the measurement runs as part of it, with no switch to turn it on

#### Scenario: World without a recorded reference
- **WHEN** a world file has no recorded reference or no baseline
- **THEN** the run fails, naming the world and the missing file

#### Scenario: Unknown property
- **WHEN** a reference, bounds, or baseline file holds a property the format does not define
- **THEN** the run fails, naming the file

#### Scenario: New world discovered
- **WHEN** a world is added with its reference and baseline
- **THEN** every implementation measures it without a runner code change

### Requirement: The solved set is pinned by a shared baseline
Each world SHALL have a recorded baseline: the measured goals the planner solves under the recorded bounds. A run SHALL fail when a baseline goal is not solved, and SHALL fail when a goal outside the baseline is solved, each time naming the world and every such goal. Every implementation SHALL compare with the same baseline files, so all implementations solve the same goals.

#### Scenario: Goal lost
- **WHEN** a goal in a world's baseline is no longer solved
- **THEN** the run fails, naming the world, the goal, and the failure kind the planner returned

#### Scenario: Goal gained
- **WHEN** a goal outside a world's baseline is solved with a valid plan
- **THEN** the run fails, naming the world and the goal, until the baseline lists it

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
- **THEN** the same change regenerates every world's baseline under the new limit

### Requirement: Every returned plan is checked
A run SHALL validate every returned plan against its world's start state and SHALL fail on any plan that is not valid, naming the world and the goal. A run SHALL also fail when a valid plan is returned for a goal whose reference answer is impossible, or with a total cost below the reference's least cost, and SHALL say that the reference answer is contradicted.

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
A plan whose total cost is above the reference's least cost SHALL NOT fail the run, because the planner's plans are near-optimal and not promised to be cheapest. The run SHALL count, for each world, the solved goals whose plan cost equals the reference's least cost.

#### Scenario: Costlier plan
- **WHEN** a valid plan of total cost 13 is returned for a goal whose reference least cost is 7
- **THEN** the goal counts as solved and the run does not fail for it

#### Scenario: Count reported
- **WHEN** a world has 40 solved goals and 31 of their plans cost exactly the reference's least cost
- **THEN** the summary reports 40 solved and 31 at least cost for that world

### Requirement: Each run writes a machine-readable summary
Each run SHALL write one summary in the shape the fixture's format documents, whether or not the baseline comparison passes. For each world, for each type, and in total it SHALL give the measured goals, solvable goals, solvable goals solved, solved goals at least cost, impossible goals, impossible goals reported as failures, invalid plans, and failures counted by failure kind. It SHALL also give the bounds used.

#### Scenario: Passing run
- **WHEN** a run matches every baseline
- **THEN** its summary gives each world's counts, each type's counts, and totals equal to the sums over the plain models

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

### Requirement: Models of a problem are compared on their shared goals
For every problem with more than one model, the summary SHALL give the number of shared goals and, for each model, how many of the shared goals are solvable, how many it solved, and how many of the impossible ones it reported as exhausted and how many ended at a bound. The comparison SHALL count only shared goals, so the models are judged on the same questions.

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
- **THEN** the change also adds its reference answers, its baseline, and its entry in the list of worlds, and the staleness check passes

#### Scenario: Model added
- **WHEN** a change adds a second model of an existing problem
- **THEN** the change also adds that model's reference answers, baseline, and entry in the list of worlds, the staleness check passes on the models' shared goals, and the change's proposal gives the comparison of the two models

#### Scenario: Pool edited
- **WHEN** a change adds a condition to a world's pool
- **THEN** the same change regenerates that world's reference answers and baseline

#### Scenario: No generated worlds
- **WHEN** the measurement runs
- **THEN** every world and every measured goal comes from the committed fixture, and nothing is generated or sampled at run time
