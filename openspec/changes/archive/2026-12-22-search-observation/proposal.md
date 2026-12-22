# Proposal

## Why

The planner reports what a search concluded, not what it did. A host that wants to show, debug, or teach a search has to copy the planner's loop and call its internals, and that copy can fall out of step with the real one. The planner visualizer (change `planner-visualizer`) needs this now, and it should watch the real search.

## What Changes

- Add an optional **search observer** to the planner options in .NET, Rust, and TypeScript. While `plan` runs, it calls the observer with an event for each node created, node expanded, condition selected, candidate rejected, and solution node skipped or accepted.
- A rejection event gives its reason: a delete effect removes a fact the plan still needs, a constraint recorded earlier is violated, or the plan-length bound was reached.
- The observer only watches. Outcomes, node counts, and search order are the same with and without one, and a call without an observer does no event work.
- Add shared trace fixtures under `fixtures/search-trace/`. Every port must produce the same event sequence for them.
- Amend ADR-0009's statement that constraints are never shown to a host: the single fact behind a rejection is now reported. Pending constraints stay private.

The change is additive in all three public APIs. Nothing is breaking.

## Capabilities

### New Capabilities
- `search-observation`: how a host watches a planning call as it runs: the events, their order and content, the guarantee that watching does not change the search, and agreement between implementations.

### Modified Capabilities

None. `regressive-planning` keeps every requirement as written.

## Impact

- Code: planner options and search loop in `dotnet/src/PlanT/Planning/`, `rust/crates/plant-planner/src/`, and `typescript/src/planner/`, with their public API records (`PublicAPI.Unshipped.txt`, the TypeScript surface test).
- Contract: `docs/designs/planner.md` gains a "Search Observation" section and corrects the nogood visibility sentence. ADR-0014 records the decision and amends ADR-0009.
- Tests: `fixtures/search-trace/` with a format README, and a runner in each port. The scenario corpus is unchanged; its pinned node counts guard against the search changing.
- Guides: `docs/guide/concepts.md` and each port's README.
- Release: a feature in all three packages, so the next shared minor version.
- ADRs: extends ADR-0001 and ADR-0002, relies on ADR-0004, ADR-0008, and ADR-0011, and amends ADR-0009.

## Out of Scope

- Letting an observer steer, prune, or reorder the search. The heuristic and candidate ordering already cover guidance, and cancellation covers stopping.
- A built-in recorder, tree type, renderer, or file format for hosts. An observer can build what it needs.
- Exposing pending constraints, substitutions, or the selection tables.
- Any change to search behaviour or its completeness boundary.
- Showing traces in the language server or the agent plugin.
