# 19. A created-node limit bounds a planning call

Date: 2026-12-26

## Status

Accepted. Amends [ADR-0002](0002-bounded-search-exits-are-failure-values.md), decisions 1 and 2.

## Context

[ADR-0002](0002-bounded-search-exits-are-failure-values.md) says every early exit from a planning
call is a failure value. For memory there was no such exit. The iteration cap counts nodes taken
off the open list, and one expansion can push thousands of nodes onto it.

The December 2026 audit ([`soundness.md`](../investigations/2026-12-planner-audit/soundness.md),
section 6) measured this on the Rust port:

- A generated world with 2 operators and 4 facts, under the default iteration cap, was killed at a
  2 GiB memory cap. At 300 iterations it had pushed 125,894 nodes.
- A second generated world was killed the same way with an iteration cap of 1,500.
- A 1 s timeout returned after almost 2 s on a third world, because the timeout was read only
  between expansions.

The forces in play:

- **A host relies on the defaults.** A call under default options could be killed by the operating
  system, which is not a failure value and carries no diagnostics.
- **A check between expansions is too late.** All three ports built the complete list of discharge
  branches for one operator before pushing the first child. A regress with `k` remaining
  conditions, each matched by `m` add effects, has up to `(m + 1)^k` branches.
- **The search is a shared contract.** Per [ADR-0004](0004-multi-language-implementations-in-one-repository.md),
  a bound must trip at the same point in every port, so that the corpus can pin it.
- **The failure kind is a closed set.** Hosts match on it completely, so a new kind breaks them.

The alternatives considered:

1. **Lazy child generation.** Keep a partly expanded node on the open list and create its children
   as later pops ask for them. It bounds the open list more tightly. It also changes sequence
   numbers, every pinned node count, the event contract and what "nodes expanded" means. That is a
   change to the search, not a bound on it.
2. **A limit on the size of the open list.** Closer to memory in use, because popped nodes are
   freed. The open list shrinks by one for each pop and the iteration cap already bounds pops, so
   under default options the two limits differ by at most 20,000. It adds a second count with no
   event to check it against.
3. **A limit in bytes.** This is what a host wants to cap. No runtime of the three gives a cheap,
   exact measure of the bytes a search holds, the same search would stop at a different point in
   each port, and no corpus scenario could pin it.
4. **A count of candidates examined**, created or rejected. It would also bound time under default
   options. It is a third count, with no meaning for memory.
5. **A limit that is off by default.** No host breaks, and no host is protected.
6. **A limit on nodes created, on by default.** The count already exists as the next sequence
   number, and it equals the number of node-creation events.

## Decision

We will bound the nodes a planning call creates, in every port, and check bounds inside an
expansion.

1. **The count is nodes created, the root included.** `nodesCreated` is the number of nodes pushed
   onto the open list during the call. It is the next sequence number and the number of
   `NodeCreated` events. Every outcome reports it, plan or failure. A goal that already holds runs
   no search and reports zero.
2. **`maxNodesCreated` caps it, and the cap is exact.** Before every push, the root's included, the
   planner checks that the count is below the limit. If it is not, the call returns the failure
   kind `NodeLimitReached`. The count never exceeds the limit, and the failure means that a node
   which had passed every other check could not be pushed. A rejected candidate never trips it. A
   limit of zero fails before the root is pushed, whatever else is set.
3. **The default is 200,000, and fixed.** It is ten times the default iteration cap, so the
   iteration cap still trips first on a search that averages fewer than ten children an expansion.
   It does not scale with the iteration cap a host sets: a host that raises one bound decides the
   other. A host can set another limit or remove it for a call.
4. **There are three checkpoints.**

   | Checkpoint | When | Checks, in order |
   |---|---|---|
   | Expansion | before each pop | cancellation, iteration cap, timeout |
   | Candidate | inside an expansion: before each condition is selected, and before each candidate is examined | cancellation, timeout |
   | Push | before each push, the root's included | created-node limit |

   A candidate is one matching fact of a resolve or one discharge branch of a regress. Once
   cancellation or the timeout has tripped, the planner finishes the candidate in hand, examines no
   other, creates no further node and delivers no further event.
5. **A regress yields its discharge branches one at a time**, in the order the design's push order
   already gives. The planner holds one path of the walk and never the whole product. The order,
   the sequence numbers and the events of a search that trips no bound do not change.
6. **A stop inside an expansion reports the search so far.** The node being expanded counts as
   expanded. The closest goal set covers every node created. The planner does not look through the
   open list for a solution node first: a stopped search returns a failure, as it does on the other
   bounds.

ADR-0002 is amended in two places. Decision 1's list of failure kinds gains `NodeLimitReached`.
Decision 2's "polled at the same per-expansion checkpoint as the bounds" becomes the expansion and
candidate checkpoints above.

## Consequences

- A call under default options creates at most 200,000 nodes. On the two audit worlds that is 204
  and 247 MiB at the limit in the Rust port, where each was killed at 2 GiB before.
- The limit bounds a count, not bytes. A node grows with its open conditions and its plan, so a
  world with large nodes can still use much more memory at the same count.
- Time is still unbounded under default options when candidates are rejected instead of created.
  The candidate checkpoint makes the timeout and cancellation end such a call within the work of
  one candidate. A host that needs a time bound sets a timeout.
- A slow success can become a failure. A goal with a one-step plan whose first expansion has
  531,441 children now fails under default options. The failure names the limit, and the host
  raises it.
- The change breaks hosts in three ways: a new member of a closed failure kind, a new parameter on
  the diagnostics constructors, and a bound that is on by default. Under
  [ADR-0007](0007-shared-minor-versions-with-per-language-patch-releases.md) it is a shared minor
  release.
- Each port reads the cancellation signal, and the clock when a timeout is set, once for each
  candidate. A test double that counts clock reads sees more of them.
- The corpus pins the limit's exact edge, the default, and the two audit worlds. A trace fixture
  pins that events stop where the bound trips.
- A later change can build a byte limit, or a count of candidates examined, on top of this count.

*Note added 2026-12-27 by the `early-discharge-pruning` change.* The largest known cause of the third
consequence is removed: a regress whose branches are all ruled out by one settled fact is now given
up at once, and counts as one candidate. Time is still not bounded under default options, and the
decision above stands as written.
