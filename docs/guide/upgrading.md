# Upgrading

What a host has to change to move from one release to the next, newest first. Each language's
`CHANGELOG.md` lists everything else.

## From 0.3.0

A planning call now runs the **strategy** you name, and a call that names none searches forward from
the state. Before, every call searched backward from the goal.
[Choosing the search](concepts.md#choosing-the-search) compares the three strategies.

### The project is now named Planter

PlanT is now Planter, and every package has a new name.
[ADR-0023](../adr/0023-the-project-is-named-planter.md) gives the reason. No package under an old name
forwards to the new one, so change each reference. Names inside the packages did not change.

| | Old name | New name |
|---|---|---|
| .NET packages and namespaces | `PlanT`, `PlanT.Storage`, `PlanT.Storage.Files` | `Planter`, `Planter.Storage`, `Planter.Storage.Files` |
| Rust crates | `plant-unification`, `plant-fact-store`, `plant-planner`, `plant-language` | `planter-unification`, `planter-fact-store`, `planter-planner`, `planter-language` |
| Rust paths | `plant_planner::…` | `planter_planner::…` |
| npm package | `@scmccart/plant` | `@scmccart/planter` |
| Language server | `plant-language-server` | `planter-language-server` |
| Install variables | `PLANT_INSTALL_DIR`, `PLANT_LSP_VERSION` | `PLANTER_INSTALL_DIR`, `PLANTER_LSP_VERSION` |
| Agent plugin | `plant@plant-plugins` | `planter@planter-plugins` |
| Its skills | `plant-language`, `plant-embedding`, `plant-lsp` | `planter-language`, `planter-embedding`, `planter-lsp` |
| Repository | `github.com/scmccart/PlanT` | `github.com/scmccart/Planter` |

**These did not change:** the `.plant` extension, the language id `plant`, the lints `PLANT001` onward,
their `plant_diagnostic` settings in `.editorconfig`, and the `plant-state` format of saved states. Your
`.plant` files and saved states load as before.

**The language server** is a new program beside the old one. Install it, change the command in your
editor's configuration to `planter-language-server`, and delete the old binary. The new install script
refuses a version below 0.4.0, and names the script that installs it.

**The agent plugin** does not update itself to the new name. Replace it:

```sh
claude plugin uninstall plant@plant-plugins
claude plugin marketplace remove plant-plugins
claude plugin marketplace add scmccart/Planter
claude plugin install planter@planter-plugins
```

### The default search is `forward`

A call without a strategy still compiles, and now runs another search. It returns the cheapest plan,
where 0.3.0 could return a dearer one, and `SearchExhausted` proves that no plan exists. Among plans of
equal cost you can get another one than before, and node counts and times differ.

To search backward from the goal, as 0.3.0 did, name `backward`:

| Port | The options of the call |
|---|---|
| .NET | `new PlannerOptions { Strategy = PlanningStrategy.Backward }` |
| Rust | `PlannerOptions::default().with_strategy(PlanningStrategy::backward())` |
| TypeScript | `PlannerOptions.create({ strategy: PlanningStrategy.backward() })` |

### `backward` finds more plans, and says "no" later

The backward search of 0.3.0 picked one open condition at each step and never reconsidered the pick, so
it missed plans and reported some of those goals as `SearchExhausted`. It now searches again with other
picks. Many goals it missed are now solved, but a goal with no plan can take much longer to report, and
can end at a limit instead.

A host that names `backward`, polls many goals and needs a fast "no" can turn the later searches off.
`SearchExhausted` then means only that this search found no plan:

| Port | The strategy of the call |
|---|---|
| .NET | `PlanningStrategy.Backward with { MaxSelectionRevisits = 0 }` |
| Rust | `BackwardSettings::default().with_max_selection_revisits(Some(0))` |
| TypeScript | `PlanningStrategy.backward({ maxSelectionRevisits: 0 })` |

Where several facts match a condition, `backward` now tries them in a fixed order, so it can return
another plan than before.

### Three settings moved onto the `backward` strategy

The heuristic, the candidate ordering and "branch over tied conditions" belong to `backward` and are no
longer planner options.

| Port | 0.3.0 | Now |
|---|---|---|
| .NET | `new PlannerOptions { CandidateOrdering = nearest }` | `new PlannerOptions { Strategy = PlanningStrategy.Backward with { CandidateOrdering = nearest } }` |
| Rust | `options.with_candidate_ordering(Some(nearest))` | `options.with_strategy(BackwardSettings::default().with_candidate_ordering(Some(nearest)))` |
| TypeScript | `PlannerOptions.create({ candidateOrdering: nearest })` | `PlannerOptions.create({ strategy: PlanningStrategy.backward({ candidateOrdering: nearest }) })` |

In .NET and Rust the old form does not compile. In TypeScript `tsc` rejects it, but plain JavaScript
gets no error: `create` ignores a key it does not know, so look for the three names yourself.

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

### Three new failure kinds

A forward strategy can give all three, so a host that names no strategy has to handle them. A model that
[states limits](#a-model-can-state-limits-and-two-words-are-now-reserved) can give one more.

| Kind | Meaning | What to do |
|---|---|---|
| `NodeLimitReached` | The call created as many search nodes as `MaxNodesCreated` allows, 200,000 by default. Under 0.3.0 nothing limited this count, and a search could use up the memory. Like the iteration limit, it never means that the goal is unreachable. | Raise the limit for a search known to be large; otherwise change the model. |
| `StrategyCannotHandleModel` | An operator has a parameter that none of its preconditions mentions. The failure names both. (`backward` gives it too, for [numbers](#operators-can-compare-and-change-numbers).) | Add a precondition that binds the parameter, or name `backward`. |
| `GroundStepLimitReached` | The model and the state give more steps than `MaxGroundSteps`, 500,000 by default. | Narrow the operator with a precondition, raise the limit, or name `backward`. |

An exhaustive `match` in Rust and an exhaustive `switch` in TypeScript need the three cases. A C#
`switch` compiles without them, so add them by hand.

The diagnostics gain two counts: the nodes created, and the ground steps found, which is zero under
`backward`. In .NET the constructor of `PlanningDiagnostics` takes them too.

### A timeout stops a call sooner

Cancellation and the timeout used to be checked only between nodes, and one node can take long. They are
now checked while a node is worked on. A test with a fake clock that counts reads sees the timeout
earlier.

### A host can watch the backward search

A new option, the **observer**, gets an event for each thing the search does. Only `backward` reports
events, so name that strategy with it.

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

### Operators can compare and change numbers

`needs` and goals can hold [comparisons](concepts.md#numbers-compare-and-change), and `adds` can hold
sums:

```plant
operator Shoot(?e)
    needs hp(?e, ?h), ammo(?a), ?a >= 1
    adds hp(?e, ?h - 3), ammo(?a - 1)
    drops hp(?e, ?h), ammo(?a).

goblinDown ?- hp(goblin, ?h), ?h <= 0.
```

**`forward` and `forwardFast` plan with them.** `backward` refuses the model before it searches, with
`StrategyCannotHandleModel`, and names the operator or the goal. Models without comparisons and sums
plan as before, under every strategy.

No text that loads changes its meaning. What a host or a tool may have to change:

- **Two new load error kinds.** `expressionNotAllowed` is a `+` or `-` after a variable or a number in an
  argument list outside `adds`, as in `needs ammo(?a - 1)`. Such a text used to fail with
  `unexpectedToken` or `unexpectedCharacter`. `unboundNumericVariable` is a variable in a comparison or
  a sum that no fact in `needs`, or in the goal, holds. An exhaustive `switch` over the kinds needs both.
- **A few errors are found one token later.** A goal or a `needs` can now begin with a variable or a
  number, so `?- 42.` fails at the period and not at the `42`. The kind is the same.
- **An operator's add list has another element type.** An element is now an *effect*: a fact, or a fact
  with a sum in it. Code that builds operators from facts compiles as it did. Code that reads the add
  list has to handle both.

| Port | The add list of an operator |
|---|---|
| .NET | `OperatorSchema.AddList` is an `ImmutableArray<Effect>` |
| Rust | `OperatorSchema::add_list()` is a `&[Effect]` |
| TypeScript | `OperatorSchema.addList` is a `ReadonlyArray<Effect>` |

The steps of a plan are unchanged: their add lists hold facts with the numbers worked out.
[Tutorial 06](tutorials/06-numbers.md) has a worked example.
