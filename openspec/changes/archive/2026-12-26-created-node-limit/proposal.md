# Proposal

**Status:** Approved on 2026-12-26.

> Follows `deterministic-candidate-order`, which must be archived first so that a result decided by
> a bound is repeatable. Relies on ADR-0001, ADR-0004, ADR-0005, ADR-0007 and ADR-0014. Adds a new
> ADR that **amends ADR-0002** (decisions 1 and 2). Supersedes none.

## Why

The iteration cap does not bound memory or time. It counts nodes taken off the open list, and one expansion can push thousands of nodes onto it. The December 2026 audit (`docs/investigations/2026-12-planner-audit/soundness.md`, section 6) measured this on the Rust port:

- A generated world with 2 operators and 4 facts (seed 8680), `branchOverTiedConditions` on, plan length capped at 10 and the default iteration cap, was killed at a 2 GiB memory cap. At 300 iterations it had pushed 125,894 nodes, and one expansion pushed 2,903.
- Another generated world (seed 52638), with `branchOverTiedConditions` off, plan length capped at 8 and an iteration cap of 1,500, was also killed at 2 GiB.
- `timeout` worked, but it is read only between expansions. A 1 s timeout returned after 1.96 s and 1.99 s on a third world (seed 62211). With no timeout, one call on that world was stopped by hand after 7 minutes.

ADR-0002 says every bounded exit is a failure value. For memory there is no bounded exit today: a host that relies on the default options can be killed by the operating system.

## What Changes

- Add a per-call bound on **nodes created**, `maxNodesCreated`: the number of nodes pushed onto the open list, the root included. It defaults to 200,000, ten times the default iteration cap, and a host can raise it or remove it.
- **BREAKING**: add the failure kind `NodeLimitReached`. It is distinct from the iteration cap and from exhaustion. The failure kind is a closed set in all three ports, so a host that matches on it completely must add a case.
- **BREAKING**: diagnostics gain `nodesCreated`, on success and on failure. In .NET and TypeScript the diagnostics value has a public constructor, which gains a parameter.
- **BREAKING** (behaviour): the bound is on by default. A call that creates more than 200,000 nodes today, and then returns a plan or trips the iteration cap, returns `NodeLimitReached` instead until the host raises the limit.
- Check bounds inside an expansion, not only between expansions. Cancellation and the timeout are checked before each candidate, and the created-node limit before each push. Once a bound has tripped, no further node is created.
- A regress looks at its discharge branches one at a time, in the order the design already gives. Today all three ports build the whole list of branches for an operator before pushing the first child, so a check at the push could not stop that list from growing.
- The corpus format gains the `maxNodesCreated` option and the `nodeLimitReached` failure kind. New corpus scenarios pin the bound, including the two audit worlds, and one new trace fixture pins that events stop when the bound trips.
- A new ADR records the decision and amends ADR-0002.

## Capabilities

### New Capabilities

None.

### Modified Capabilities

- `regressive-planning`: the bounds requirement gains the created-node limit, the diagnostics requirement gains nodes created, and new requirements say the limit is on by default and that bounds are checked inside an expansion.
- `search-observation`: adds that a bound tripped inside an expansion ends the events at that point, and that node-creation events equal the nodes-created diagnostic.
- `scenario-corpus`: adds the option and failure kind to the format, and the scenarios that pin the bound.

The per-language capabilities (`rust-implementation`, `typescript-implementation`, `dotnet-distribution`) and `planner-visualizer` keep every requirement as written. What they say about bounds and failure kinds stays true.

## Impact

- Code: options, failure kind, diagnostics, search loop, and the discharge walk in `dotnet/src/PlanT/Planning/`, `rust/crates/plant-planner/src/`, and `typescript/src/planner/`, with their public API records (`PublicAPI.Unshipped.txt`, the TypeScript surface test). The corpus runner in each port.
- Contract: `docs/designs/planner.md` ("Performance Controls", "Push order", "Pseudocode", "Search Observation"), `corpus/FORMAT.md`, `fixtures/search-trace/README.md`, the new ADR, and an amendment note on ADR-0002.
- Tests: new corpus scenarios under `corpus/Failures/`, one new trace fixture, and unit tests per port for the checks inside an expansion.
- Benchmarks: any benchmark whose search creates more than the default limit sets the limit itself, so it keeps measuring the same search. Benchmarks are rerun against the reference.
- Tools: the visualizer's outcome panel names the new failure kind. It gains no new control. The agent plugin's `plant-embedding` skill is updated after the release, because it documents released APIs.
- Guides: `docs/guide/tutorials/04-performance-controls.md`, `docs/guide/performance.md`, `docs/guide/concepts.md`, and each port's README.
- Release: a breaking change in all three packages. Under ADR-0007 decision 6 a breaking change before 1.0 bumps the shared minor version, so every language releases at the next `0.Y.0`. The pull request title carries `!`.
- ADRs: relies on ADR-0001 (the search), ADR-0004 (one behaviour in every port), ADR-0005 (a tripped bound outranks a skipped unground solution), ADR-0007 (versioning), and ADR-0014 (events, and stopping from an observer). The new ADR amends ADR-0002: it adds a failure kind to decision 1 and replaces the "per-expansion checkpoint" of decision 2.

## Out of Scope

- Making nodes smaller. The limit counts nodes, so the memory it allows still depends on how large a node is.
- Keeping a partly expanded node on the open list and creating its children later. This would change what the open list holds.
- Any change to what the search explores, to push order, or to the completeness boundary.
- A limit in bytes, and a limit on the size of the open list.
- A default timeout. Time under default options stays bounded only by the two counts, and a host that needs a time bound still sets `timeout`.
- A control for the new limit in the visualizer, and any use of it in the language server.
