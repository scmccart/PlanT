# Proposal: Align Living Specs After the OpenSpec Migration

## Why

The migration from `docs/epics/` to OpenSpec rebuilt `openspec/specs/` by replaying the archived
deltas. The resulting living specs were correct as a replay but not as a current contract:

- Several requirements ran past OpenSpec's 500-character requirement-text guideline, so strict
  validation flagged them. A first pass split them directly in `openspec/specs/`, which left nine
  living requirements that no archived change contains. This change records those splits as
  deltas, so `openspec/specs/` stays the exact merged result of the archive.
- `repository-layout` still required Rust and TypeScript "skeletons" with placeholder tests, and
  its CI requirement omitted `fixtures/**` and the release-tool workflow. Both ports are complete.
- `post-port-hardening` made floating-point constants finite by construction in every
  implementation but wrote no language-agnostic requirement, so only `typescript-implementation`
  said so. `rust-implementation` likewise never caught up with step reuse and the complete
  clobber check, which `typescript-implementation` states.
- Several scenarios used history-relative wording ("now", "previously", "used to", "no longer",
  "under the new rule", "before the migration", "both languages"), one requirement duplicated
  another, one woodcutter scenario was pinned under two requirements, one scenario asserted more
  than its corpus case pins, and one used .NET vocabulary ("cancellation token").

This is migration-time cleanup. No algorithm, contract, public API, corpus case, or code changes.

## What Changes

- Record the nine requirement splits in `operator-schemas`, `regressive-planning`,
  `scenario-corpus`, and `typescript-implementation` the way OpenSpec's spec rules prescribe: the
  original is MODIFIED with its description shortened and every scenario kept, and each split-off
  behavior is ADDED as its own requirement with its own scenario. Every requirement stays under
  500 characters.
- `repository-layout`: replace the Rust and TypeScript skeleton requirements (REMOVED) with
  self-contained, buildable workspaces that encode the layering (ADDED); restate the CI
  requirement to filter on `corpus/**`, `fixtures/**`, and the workflow file, and name
  `release-tool-validation`.
- `unification`: add "Floating-point constants are finite by construction".
- `rust-implementation`: add "The Rust planner conforms to the current planning capabilities",
  covering step reuse and the complete clobber check, pinned by the shared corpus.
- Reword history-relative scenarios and requirements as timeless present-tense statements.
- `regressive-planning`: rename the history-relative "Branches that now survive may end
  unground" to "Ungrounded plan steps are failure values that do not end the search" and restate
  it as the split-off half of "The planner returns a plan or a failure result", so the duplicate
  and the split become one requirement; pin the 20-tree woodcutter recovery as planner behavior
  once, under "A possible clobber constrains instead of pruning"; say "cancellation signal"
  instead of "cancellation token".
- `scenario-corpus`: "Recovered plan pinned by properties" asserts only what
  `corpus/Soundness/clobber-prune-survives-step-reuse.json` pins (length 3, total cost 7,
  7 nodes expanded).

Relies on ADR-0001 (the planner design these specs describe), ADR-0004 (multi-language
repository), ADR-0008 (step reuse), and ADR-0009 (complete clobber check). Supersedes nothing.

Out of scope: archived change bodies, `CLAUDE.md`, README and CONTRIBUTING, the `.claude/`
directory, and any code, corpus, or fixture change. `repository-layout`'s one-time .NET
relocation requirement and `release-automation`'s Deno-to-Node wording are left as they are.

## Capabilities

### New Capabilities

None.

### Modified Capabilities

- `operator-schemas`: split "Malformed schemas are rejected at registration" and "Action costs
  are non-negative".
- `regressive-planning`: split two requirements, shorten the completeness-boundary requirement,
  remove a duplicate, make wording timeless, de-duplicate the 20-tree scenario.
- `scenario-corpus`: split two requirements, make wording timeless, soften one scenario.
- `typescript-implementation`: split two requirements, make wording timeless.
- `repository-layout`: workspaces instead of skeletons; CI path filters match the workflows.
- `unification`: finite floating-point constants.
- `rust-implementation`: planner conformance to step reuse and the complete clobber check.

## Impact

Documentation only: `openspec/specs/` for the seven capabilities above. Every implementation
already satisfies the restated requirements, and the shared corpus already pins the behavior
they describe, so no code, test, or corpus file changes.
