# Upgrading

What a host has to change to move from one release to the next, newest first. Each language's
`CHANGELOG.md` lists everything else.

## From 0.4.0

A planning call now runs the **strategy** you name, and a call that names none searches forward from
the state. Before, every call searched backward from the goal.
[Choosing the search](concepts.md#choosing-the-search) compares the three strategies.

### The default search is `forward`

A call without a strategy still compiles, and now runs another search. It returns the cheapest plan,
where 0.4.0 could return a dearer one, and `SearchExhausted` proves that no plan exists. Among plans of
equal cost you can get another one than before, and node counts and times differ.

To keep the search of 0.4.0 for a call, name it:

| Port | The options of the call |
|---|---|
| .NET | `new PlannerOptions { Strategy = PlanningStrategy.Backward }` |
| Rust | `PlannerOptions::default().with_strategy(PlanningStrategy::backward())` |
| TypeScript | `PlannerOptions.create({ strategy: PlanningStrategy.backward() })` |

Name it wherever you pass an **observer**: a forward search reports no events.

### Four settings moved onto the `backward` strategy

The heuristic, the candidate ordering, "branch over tied conditions" and "max selection revisits"
belong to `backward` and are no longer planner options.

| Port | 0.4.0 | Now |
|---|---|---|
| .NET | `new PlannerOptions { CandidateOrdering = nearest }` | `new PlannerOptions { Strategy = PlanningStrategy.Backward with { CandidateOrdering = nearest } }` |
| Rust | `options.with_candidate_ordering(Some(nearest))` | `options.with_strategy(BackwardSettings::default().with_candidate_ordering(Some(nearest)))` |
| TypeScript | `PlannerOptions.create({ candidateOrdering: nearest })` | `PlannerOptions.create({ strategy: PlanningStrategy.backward({ candidateOrdering: nearest }) })` |

In .NET and Rust the old form does not compile. In TypeScript `tsc` rejects it, but plain JavaScript
gets no error: `create` ignores a key it does not know, so look for the four names yourself.

If you used an ordering to prefer the nearest or cheapest object, a cost says the same thing to every
strategy.

### A cost function receives the step's arguments

A computed cost used to get the search's substitution, in which it had to find its operator's
variables. It now gets the step's arguments by parameter name, without the `?`, or by position. The
second parameter is the start state of the call, as before.

| Port | Reading the argument `?tree` |
|---|---|
| .NET | `arguments.Get("tree").KnownValue`, `null` while it is not known |
| Rust | `arguments.get("tree").known()`, `None` while it is not known |
| TypeScript | `args.get("tree")`, with `kind` `"known"` and a `value`, or `"notYetKnown"` |

The forward strategies ask only with every argument known, once for each step that could be part of a
plan. So the function is asked about steps that no plan uses, and must answer for them.
`backward` still asks before every argument is known; return the least the step could cost.
[Tutorial 02](tutorials/02-costs.md#computed-costs) has an example.

### Two new failure kinds

Both come only from a forward strategy, so a host that names no strategy has to handle them.

| Kind | Meaning | What to do |
|---|---|---|
| `StrategyCannotHandleModel` | An operator has a parameter that none of its preconditions mentions. The failure names both. | Add a precondition that binds the parameter, or name `backward`. |
| `GroundStepLimitReached` | The model and the state give more steps than `MaxGroundSteps`, 500,000 by default. | Narrow the operator with a precondition, raise the limit, or name `backward`. |

An exhaustive `match` in Rust and an exhaustive `switch` in TypeScript need the two cases. A C# `switch`
compiles without them, so add them by hand.

The diagnostics gain the number of ground steps found, which is zero under `backward`.

### A model can state limits, and two words are now reserved

A `.plant` file, or a schema set built in code, can state a
[limit](concepts.md#limits-what-you-promise-the-planner): how many matching facts can be true together.

```plant
limit 1 at(robot, ?place).
limit 1 per ?item in(?item, ?room), holding(?item).
```

**`limit` and `per` are reserved words.** A file that uses one as a bare name no longer loads: the error
is `reservedWord`, or `unexpectedToken` where a clause starts with `limit`. Where it is an argument, put
it in quotes: `label(sign, limit)` becomes `label(sign, "limit")`, which is the same constant. Where it
is the name of a predicate, an operator or a goal, or a variable such as `?limit`, choose another name.

**There is one more failure kind, `LimitBroken`.** Only a model that states limits can end in it. It
means that a limit is false, and names the limit and the facts that break it. As above, an exhaustive
`match` or `switch` needs the case. A goal that breaks a limit ends in `SearchExhausted` with no node
expanded, and the failure names the limit.

What to expect from limits, as measured:

- **They answer an impossible goal at once.** Without limits, `backward` proved none of 92 impossible
  goals in a small world of moving and carrying, and 1 of 74 in one of keys and doors. With limits it
  proves 92 and 68. `forward` proves all of them either way, but in a warehouse of 300 items it needs the
  limits for four of five.
- **They seldom find a plan that was missed.** On those two small worlds, no strategy solved a goal
  more. In the warehouse `backward` solved one more goal.
- **The planner trusts them.** A false limit can hide a plan.
  [How to check one by hand](modelling.md#state-what-is-already-true).
