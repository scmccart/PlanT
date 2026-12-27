# 2. Bounded-search exits are failure values, including cancellation

Date: 2026-07-06

## Status

Accepted

## Context

The planner (Epic 04) is a bounded search: every invocation carries performance controls — an
iteration cap, a wall-clock timeout, a plan-length cap — and any of them may end the call before
a plan is found. The repo's error-handling convention ([railway-oriented
programming](../reference/railway-oriented-programming.md)) already dictates that these exits are
**values**: `Planner.Plan` returns `Result<PlanningSuccess, PlanningFailure>`, and a tripped
bound is a `PlanningFailure` carrying diagnostics (nodes expanded, elapsed time, closest goal set
reached), never an exception.

Cooperative cancellation forces a decision the convention does not settle by itself. Game loops
and server hosts want to abort an in-flight planning call promptly (frame budget blown, agent
died, shutdown). The idiomatic .NET shape is a `CancellationToken` parameter that exits by
throwing `OperationCanceledException` — an exception-shaped escape that cuts directly across the
failure-value design: hosts would need a `try/catch` beside their `Result` match, and the
diagnostics that every other early exit carries would be lost or bolted onto an exception.

The same question arises in reverse for the storage layer (Epic 08), whose async writes also
accept a `CancellationToken`. A store write is not a bounded search; it is host-initiated IO,
where .NET's OCE convention carries real interop weight (composition with `Task` combinators,
`await` pipelines, framework shutdown patterns).

## Decision

1. **Every early exit from a planning call is a `PlanningFailure` value.**
   `PlanningFailureKind` enumerates them: `SearchExhausted`, `IterationLimitReached`,
   `TimeoutReached`, and `Cancelled`. All four carry full `PlanningDiagnostics`.
2. **`Planner.Plan` accepts a `CancellationToken` and marshals it onto the railway**: the token
   is polled at the same per-expansion checkpoint as the bounds, and a cancelled token returns
   `PlanningFailureKind.Cancelled` — it does **not** throw `OperationCanceledException`. The
   deviation from platform convention is documented on the method.
3. **The rule that decides between the two shapes**: an outcome that is an *expected result of
   the operation's own contract* (a bounded search stopping early, for any reason including the
   host asking it to) is a failure value; an interruption of *host-initiated IO* follows
   platform cancellation convention and throws. Concretely: the planner returns `Cancelled`;
   `IStateStore.ApplyAsync` throws `OperationCanceledException`. Exceptions remain reserved for
   bugs and argument violations, per the existing convention.

*Amended 2026-12-26 by [ADR-0019](0019-a-created-node-limit-bounds-a-planning-call.md).* Decision 1's
list gains `NodeLimitReached`, for a cap on the nodes a call creates that is on by default. In
decision 2, the token is no longer polled once for each expansion only: cancellation and the
timeout are also checked inside an expansion, before each condition is selected and before each
candidate is examined. "Cancellation is exactly as prompt as the bounds are (checked per node
expansion)" under Consequences now reads "checked per candidate". (`UngroundPlanStep` joined the
list earlier, by [ADR-0005](0005-bindable-parameters-and-ungrounded-plan-steps.md).)

## Consequences

**Positive:**

- Hosts handle every "no plan this time" outcome — exhausted, over budget, timed out, cancelled —
  through one uniform `Result` match, with diagnostics present in all cases; there is no second
  control-flow path to test or forget.
- Cancellation is exactly as prompt as the bounds are (checked per node expansion), and its exit
  path is exercised by the same tests that exercise the bounds.
- The planner never throws for environmental or scheduling reasons, preserving the guarantee
  that an exception from `Planner.Plan` always indicates a bug (in PlanT or in a host callback).

**Negative / risks:**

- Deviates from the .NET convention that a cancelled token surfaces as
  `OperationCanceledException`. Code that composes the planner into token-aware frameworks
  (e.g. linked-token teardown that expects OCE to propagate) must translate the `Cancelled`
  failure explicitly. Mitigation: the deviation is documented on the method and in the
  packaging epic's failure-paths guidance.
- Two cancellation shapes exist in one library (planner: value; storage: exception). The
  decision rule in point 3 is the contract; without it the asymmetry would read as
  inconsistency. This ADR is that record.
- `PlanningFailureKind.Cancelled` is public API surface; removing or renaming it later is a
  breaking change.
