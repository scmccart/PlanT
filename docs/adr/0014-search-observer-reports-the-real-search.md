# 14. A search observer reports the real search

Date: 2026-12-22

## Status

Accepted. Amends [ADR-0009](0009-complete-clobber-check-through-nogoods.md), decision 2.

## Context

A planning call returns a plan or a failure with summary diagnostics. It does not say which nodes
it visited, what it chose to work on, or why it discarded a candidate. A tool that wants to show
or teach the search needs all three. The first such tool is the planner visualizer.

The forces in play:

- **A copy of the loop drifts.** Without a hook, a tool must repeat the search loop over the
  planner's internals. It then shows a search that resembles the real one until the real one
  changes.
- **The search is a shared contract.** Per [ADR-0004](0004-multi-language-implementations-in-one-repository.md),
  a public feature of the planner belongs to every port, with the same behaviour.
- **The core is pure.** Hosts already pass callbacks (a heuristic, a candidate ordering, a clock),
  all documented as free of side effects. An observer exists for its side effects.
- **Planning runs on hot paths.** A feature for tools must cost other hosts nothing.
- **ADR-0009 keeps nogoods private.** It says a nogood is never shown to a user, yet the reason a
  candidate was rejected is often a nogood.

The alternatives considered:

1. **A copied loop in the tool**, checked against `plan` on every run. No library change, but the
   check detects drift rather than preventing it, and rejections stay invisible.
2. **A recorded trace in the outcome.** Simple to use, but it makes every interested host pay for
   recording everything, in memory that grows with the search.
3. **A stepping API** that hands the loop to the host. The most flexible, and a second way to
   drive the planner that all three ports would have to keep correct.
4. **An observer callback.** The planner keeps its loop and says what it does.

## Decision

We will add an optional observer to the planner options in every port.

1. **The planner reports; the observer watches.** `plan` calls the observer synchronously with
   immutable events. Nothing flows back, so an observed search is the same search. Stopping one
   goes through the existing cancellation signal.
2. **Events use the shared design's vocabulary.** They name nodes, conditions, moves, and reasons
   as [`planner.md`](../designs/planner.md#search-observation) defines them. Substitutions, selection
   tables, and pending nogoods stay private.
3. **A rejection names one fact.** Both clobber rejections happen only when the deleted fact and
   the needed fact are identical under the branch's bindings, so one fact states the collision.
   ADR-0009's rule is narrowed to nogoods that are still pending.
4. **No observer, no work.** Events are built only after testing that an observer is present.
5. **Shared fixtures pin the events.** Every port must match `fixtures/search-trace/` event for
   event, after variables are renumbered.
6. **Event kinds can grow** in a minor version. Hosts are told to ignore those they do not know.

*Amended 2026-12-27 by the `early-discharge-pruning` change.* A rejection may stand for several ways
of applying an operator. The planner now gives up a partial discharge branch as soon as the choices
made so far rule out every completion of it, and reports that once, with one reason and one fact.
Before, it completed every branch and reported each, which could be millions for one operator.

## Consequences

- Tools can show the search without copying it, and the planner's internals stay free to change.
- The order of events is now a contract. It adds little, because push order was already one: the
  corpus pins node counts that depend on it.
- Each port gains a public type family and a place in the search where an event must be raised.
  A new rejection rule must also define its reason.
- An observer that throws, blocks, or floods is the host's problem, as with every other callback.
- `fixtures/` gains cases that must be reviewed by hand when the search changes, alongside the
  corpus node counts.
