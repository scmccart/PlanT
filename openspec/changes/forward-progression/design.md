# Design

## Context

See proposal.md for why. What shapes the approach:

- The entry point is one function in each port, taking a state, a schema set, a goal and options. The options already carry the bounds, so a strategy fits there and no signature changes.
- A cost function is already evaluated against the start state only. So a ground step has one price for the whole call, in both directions.
- A forward search shares no code with ADR-0008, ADR-0009 or ADR-0020. It needs unification, the fact store's matching, and the option checks.
- Results must be the same in three languages, down to node counts (ADR-0016 decision 12). Every place where two things could tie needs a stated order.
- A throwaway forward search was run over the solve-rate fixture on 2026-12-28 to test the choices below. Its figures are in proposal.md. The ports restate them.

## Goals / Non-Goals

**Goals:**

- One algorithm, stated closely enough that three ports agree on every node count.
- A second search that leaves the first one untouched: `backward` returns what it returns today.

**Non-Goals:**

- Speed parity between ports.
- A general interface for third-party strategies. The three built-in ones are a closed set.

## Decisions

### D1. A strategy is a closed set of values that carry their own settings

`forward`, `forwardFast` and `backward` are three cases of one type. `backward` carries the heuristic, the candidate ordering, `branchOverTiedConditions` and `maxSelectionRevisits`. The bounds, the clock, the cancellation signal and the observer stay on the options, because they are not particular to one direction.

*Alternative: a flat option list, with settings that some strategies ignore.* A host that set `maxSelectionRevisits` and forgot to name `backward` would get no sign of it. Carrying the settings on the case makes that impossible to write. In data files, where the options are flat, the loader rejects the combination.

*Alternative: expose direction, estimate and queue order as three free choices.* Most combinations have never been measured, and each would need its guarantees stated. The estimate stays an axis of the design, as ADR-0016 decision 7 has it: `forward` and `forwardFast` differ in nothing else.

### D2. Setup lists the ground steps by ignoring deletes

1. **Reach.** Start with the start facts. Match every operator's preconditions against the facts reached so far, add the add effects of each match, and repeat until nothing new appears. Each match is one ground step. A step is its operator and the values of all the operator's variables, including those that are not parameters: two matches that differ only in such a variable are two steps, because their effects can differ.
2. **Limit.** Before a step is kept, compare the count with `maxGroundSteps`. This is the same exact check the created-node limit makes.
3. **Reject early.** If some goal condition matches no reached fact, the goal is impossible: return `SearchExhausted` with no node created.
4. **Drop steps that cannot contribute.** Start from the reached facts that match a goal condition. Keep each step that adds a wanted fact, and want its preconditions in turn. Drop the rest. Any plan stays valid when a dropped step is taken out of it, because no kept step needs what it adds, and its deletes can only have hurt.
5. **Price.** Ask for the cost of each kept step once, in step order.

**Step order** is registration order of the operator, then the parameters' values left to right in the canonical order of constants from the planner design, then the values of the other variables in the order in which the preconditions first use them. Reached facts are numbered in the canonical condition order. Nothing depends on the order in which step 1 found them.

A fact that no operator adds or deletes is fixed. It takes part in matching and is left out of a state's identity.

*Alternative: match operators against each state as it is expanded, with no setup.* It needs no step limit. It repeats the same matching in every state, and the estimate needs the reached steps in any case.

### D3. The search

```plaintext
node = (state, cost so far g, estimate h, whether h is worked out, length, parent, step)

push start with g = 0, h = 0, not worked out
loop:
  check cancellation, timeout                                     // the expansion checkpoint
  n = pop the first node in queue order                           // none left: SearchExhausted
  if a better route to n.state is known:  continue
  if n.h is not worked out:
      e = estimate(n.state)
      if e is "cannot be reached":        continue                // a dead end
      raised = e > n.h
      n.h = e, or max(n.h, e) under forward
      if raised: put n back;              continue
  if n.state satisfies the goal:          return the plan
  if n is at maxPlanLength:               continue
  check the iteration cap;  count one expansion
  for each step in step order that applies in n.state and is not skipped by D6:
      check cancellation, timeout                                 // the candidate checkpoint
      s = (n.state − deletes) ∪ adds;  g′ = n.g + cost
      if a known route to s is as good:   continue
      check the created-node limit                                // the push checkpoint
      record the route; push (s, g′, max(0, n.h − cost), not worked out)
```

The estimate is worked out when a node is first popped, not when it is pushed, because many pushed nodes are never popped. Putting a node back creates no node.

**The checkpoint counts pops today**, and here some pops expand nothing. The iteration cap is therefore compared with the count of expansions just before an expansion starts, so `maxIterations` states expanded are allowed and one more is not. A goal state popped when the cap is already reached is still returned.

**Queue order:** smallest `g + h`, then smallest `h`, then the most recently created node. The last rule makes the order total, and prefers to go on with the route in hand.

**Known routes.** With no `maxPlanLength`, one cost is kept for each state, and a route is dropped when it is not cheaper. With `maxPlanLength`, each state keeps every route that no other beats on both cost and length, and a node at the limit is not expanded. Without the second rule a cheap long route could hide a dear short one, and exhaustion would no longer be proof.

### D4. The two estimates

Both price facts by ignoring deletes, from the state in hand. A fact in the state costs 0. A step costs its own price plus the price of its preconditions. Any other fact costs the least over the steps that add it.

- `forward` prices a set of preconditions, and the goal, by its **dearest** member. That is never too high, and it falls by at most the cost of a step when a step is taken. So the first goal state popped is cheapest, and a state is never expanded twice, unless `maxPlanLength` keeps several routes to it or rounding makes a later route look cheaper.
- `forwardFast` prices them by the **sum**, which counts shared work twice. A state can then be reached more cheaply after it was expanded, and is expanded again.

A goal condition with variables costs the least over the reached facts that match it. Conditions that share a variable are priced separately. That can only lower the estimate, so the guarantee holds. The preconditions of one step are a set: two that become the same fact count once. Sums are taken in declared order, because floating-point addition is not associative and the ports must agree.

"Cannot be reached" is its own answer and not an infinite number, so that adding very large costs cannot turn a reachable goal into a dead end.

A price is that of a finite chain of steps from facts in the state. The equations above alone would also let a ring of free steps support itself, and the ports would then count different nodes.

**A sum that passes the largest double is the largest double**, in every sum of forward progression. The review found that infinite totals let `forward` prefer an infinitely dear plan to a finite one, and that the ports' cost types fail on such a sum, which could end a call because of a step no plan uses. *Alternative: keep infinity inside the search and fail when the plan's total is infinite.* It needs one more failure kind, for costs no model has.

*Alternative: `h` from joining goal conditions.* It is tighter when conditions share a variable, and its work grows with every pair of matching facts. The measured worlds do not need it.

### D5. What each guarantee rests on

- **Finds a plan, and exhaustion is proof.** The reached facts include every fact any real state can hold, so no useful step is missing. States over a finite set of facts are finite in number, and each is dropped only for a route at least as good or as a dead end. A state whose goal is unreachable with deletes ignored is unreachable with them.
- **Cheapest.** The standard argument for A\* with an estimate that is never too high, given that D2 step 4 and D6 each keep one cheapest plan. The logician reviews all three parts, D6 first, before any port is written (task 1.2).

### D6. Interchangeable objects

**Found once, in setup.** Take the constants of the start facts that no operator and no goal condition names, and that are not the value of a parameter of a kept step with a computed cost. Two of them are alike when swapping them maps the start facts to themselves. Being alike carries over from pair to pair, so the constants fall into groups.

**Used at each expansion.** A fact is changeable when a kept step adds or deletes it. A member's situation is the set of changeable facts of the state that name it, with the member blanked out. Among members in the same situation, a step whose values name exactly one distinct group member is tried only for the first member in the canonical order of constants. Two members that one fact names together never have equal situations, so such facts need no rule of their own. Swapping two members with equal situations leaves the state as it is, so the steps skipped lead to states that are copies of ones that are tried.

This was needed and not only fast. On the 50 impossible goals of `lumberjack.plain`, the search expands up to 238 states with it and more than 500 without it, which is above the yardstick's bound.

*Alternative: merge states that are copies of each other.* It prunes more. It needs a canonical form for a state, which is hard in general, and the plan's steps would have to be renamed on the way out.

### D7. A cost function receives arguments, not a substitution

The function gets the step's arguments, found by the operator's own parameter names or by position, and the start state. An argument is a constant or "not yet known". Asking for a name the operator does not have is a different answer, so that a typing mistake does not look like an unknown argument.

Backward regression makes the arguments by resolving the renamed parameters at the moment it asks. It still asks twice: once to steer, once for the plan. The steering price is now based on arguments that are often known, so `backward` can order its search differently for a model with a cost function that reads them. Static costs, which are all the language can write, are not affected.

*Alternative: keep the substitution beside the arguments.* The only thing it adds is reading goal variables, which mean nothing going forward. A cost that reads them would work under one strategy and not the other.

### D8. The failure kinds

`StrategyCannotHandleModel` carries the strategy, the operator and a reason. There is one reason today, a parameter that no precondition binds. Later changes add reasons, not kinds. `GroundStepLimitReached` joins the other bounds. Both are found before the search, after the check that the goal already holds.

The closest goal set counts the conditions that match no fact, each on its own. It can be empty on a failure, when every condition matches and no single binding serves them all. The documentation says so.

### D9. `maxGroundSteps` defaults to 500,000

ADR-0016 measured 160,000 steps for a folded map of 400 positions, which is a model a host might really write. ADR-0019 set 200,000 nodes for the same reason, to stop a call filling memory. A step is smaller than a node. The default is lowered if any port needs more than 1 GB at the limit.

Measured for task 3.7 in the Rust port, with 500 things that each move over 1,000 paths between 200 rooms, so exactly 500,000 ground steps: the process peaked at **158 MB**, and setup took 0.4 s. The default stays at 500,000.

The limit bounds memory and not time. In that world one estimate takes about 26 ms, one expansion puts 1,000 states in the queue, and most of them get an estimate, so one expansion took 26 s. With 32,000 steps in a similar world, three expansions took 0.2 s. A host whose model has hundreds of thousands of steps needs a timeout, because `maxIterations` alone would let a call run for days. `docs/guide/performance.md` says so (task 8.2).

### D10. The corpus and the ports move in an order that stays green

The strategy arrives with `backward` as the default. Every existing scenario, trace, benchmark and test then names `backward`, which changes nothing. Forward progression lands in one port at a time behind its name. The default changes last, in all three ports in one step, after which anything that forgot to name a strategy fails.

### D11. The solve-rate configurations

`configurations.json` gets `forwardFast` and `backward`. `default` stays empty, as its spec requires, and changes its meaning when the default does. The recorded `default` sets move to `backward` unedited. That is the check that the earlier search is still there.

The measurement has a time budget of 60 seconds in each port, and TypeScript is at 52 with one configuration. The throwaway search took about 6 seconds for `forward` and 3 for `forwardFast`, over all worlds. If the total passes 60, the budget is raised, and the reason is recorded where the budget is stated.

## Risks / Trade-offs

- **[Setup costs more than an easy goal is worth]** → The guide says when `backward` can be faster, and the Rust port's `strategies` benchmark times both on ADR-0016's worlds. ADR-0016's 0.3 ms for an easy delivery in a store of 300 items belongs to the repaired backward search, which is not built; today's is slower than forward there, so the guide does not repeat it.
- **[A cost function with side effects, or one that is slow, is now called for every step]** → It is called once for each kept step. The documentation states the count, and the function's contract stays: same arguments, same answer.
- **[The estimate visits every step at every expansion]** → It works from the facts outward and stops when the goal is priced. Ports may choose their data structures, because only the value is observable.
- **[Three ports disagree on a node count]** → Forward scenarios pin counts, the fixture's baselines pin solved sets, and a test in each port compares forward's cost with backward's on every corpus scenario.
- **[Every host sees a new default]** → No release has consumers yet. The release note gives the one line that brings the old search back.

## Migration Plan

1. Contract and proof, then strategy selection with `backward` as the default, then forward progression in Rust, .NET and TypeScript.
2. The default changes, with the fixture and the guides.
3. ADR-0016 becomes Accepted in the same pull request, when all three ports report 623 of 623 and 356 of 356. If one does not, the default stays `backward` and the ADR stays Proposed.

Rollback is one value: the default strategy.
