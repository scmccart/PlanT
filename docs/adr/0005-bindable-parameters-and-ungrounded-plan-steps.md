# 5. Bindable parameters and ungrounded plan steps

Date: 2026-08-04

## Status

Accepted

## Context

An executable spike against the current planner (Epic 03's schema validation, Epic 04's search)
found a gap between what `SchemaSet::create` / `SchemaSet.Create` accepts and what the planner can
actually ground into a plan:

- `Clean(?spot, ?dirt)` — preconditions `at(agent, ?spot)`, add `clean(?spot)`, delete
  `dirty(?dirt)` — **passes** schema creation today. `?dirt` is a declared parameter (so the
  `UnboundEffectVariable` rule treats it as bound) and it *is* used, in the delete list (so
  `UnusedParameter` passes it too). It then **panics at extraction**: `planner bug: parameter
  '?dirt#2' of schema 'Clean' did not ground under the final substitution`. .NET mirrors this
  exactly — `Planner.GroundParameter` throws `InvalidOperationException` with the same message
  shape.
- The delete list is consulted only by the clobber check, which unifies delete effects against
  protected conditions to *reject* a candidate move; a successful unification kills the branch and
  commits no bindings. A variable that appears only in a delete list therefore has no route to a
  binding at all — this is not a corner case the search happens to miss, it is structurally
  impossible for the current algorithm to bind such a variable.
- `Move(?from, ?to)`, where `?to` appears only in the add list, **plans correctly** (one step, cost
  1). Add-only parameters are legitimate: regression binds them by unifying an add-list fact
  against an open goal condition. A rule requiring every parameter to appear in a precondition
  would reject this and every other conforming STRIPS domain that follows the same pattern.
- `Explore(?to)` — precondition `hasMap`, add `visited(?to)` — is well-formed under the rule this
  ADR adopts (`?to` is in the add list, hence bindable in principle), yet **still panics** under
  the existential goal `visited(?somewhere)` with `hasMap` already in the initial state: resolving
  the goal condition against `visited(?to)` binds `?to` to the goal's own variable and removes it
  from the open set, so nothing ever pins it to a constant. No registration-time rule — bindable-set
  membership or otherwise — can see this failure, because it depends on the *goal* the schema is
  eventually planned against, not on the schema's own shape.

These two findings are two different problems with two different natural fixes: one is a static
property of a schema's own definition, checkable once at registration; the other is a property of
a specific plan attempt, unknowable until search has produced a candidate solution. Epic 03
promised that a `SchemaSet` is safe to instantiate without further definition checks — validation
is eager and collect-all, never deferred to first use. The panic/throw the spike found instead
turns a plain authoring mistake into a crash the caller can only discover by attempting to plan,
and turns a caller-constructible planning call into a control-flow shape that
[ADR-0002](0002-bounded-search-exits-are-failure-values.md) already forbids for every other
bounded-search exit.

## Decision

1. **Bindable-parameter registration rule.** `SchemaSet::create` / `SchemaSet.Create` gains a new
   validation walk, alongside the existing `UnboundEffectVariable` and `UnusedParameter` rules and
   participating in the same collect-all-then-return pass (never failing fast). It computes the
   **bindable set** — the union of variables appearing in any precondition and variables appearing
   in any add-list fact — and reports every declared parameter outside that set as a
   `SchemaValidationError` of kind `UnbindableParameter`, naming the schema, the offending
   parameter, and the fix (add it to a precondition, move it into an add effect, or drop the
   parameter). The set is deliberately preconditions ∪ add list, not preconditions alone: regression
   binds a parameter in exactly those two ways (unifying a precondition against the initial state,
   or unifying an add-list fact against an open goal condition), and the add-only `Move(?from, ?to)`
   pattern is a legitimate, verified-by-spike case the rule must not reject.
2. **An ungrounded plan step is a `PlanningFailure`, not a bug.** The residual case the static rule
   cannot catch — a schema that passes the bindable-parameter rule but whose parameter still
   resolves to a variable, not a constant, under a specific solution node's final substitution — is
   reclassified from a defect (Rust `unreachable!`, C# `InvalidOperationException`) to an expected
   outcome of the planning call's own contract. Extraction returns
   `PlanningFailure { kind: UngroundPlanStep, ungrounded: Some(UngroundedStep { schema, parameter }), diagnostics }`
   instead of panicking or throwing, with the same `PlanningDiagnostics` every other failure carries
   (nodes expanded, elapsed time, closest goal set reached). The check covers parameters,
   preconditions, adds, and deletes, reporting the first offending item in that order, so the
   diagnostic is deterministic. This is a genuine amendment to
   [ADR-0002](0002-bounded-search-exits-are-failure-values.md) point 3's bug-versus-failure-value
   boundary: ADR-0002's *rule* — an outcome that is an expected result of the operation's own
   contract is a failure value; a defect is an exception/panic — is unchanged. What moves is this
   outcome's classification under that unchanged rule: an unground solution step was treated as
   evidence of a planner bug, and is now understood to be a residual, caller-reachable case of the
   bounded search producing no usable plan, on exactly the same footing as `SearchExhausted` or a
   tripped bound.

   *Amended 2026-09-15, before this ADR's epic merged.* As first written, extraction returned the
   failure on the first solution node that did not ground. That made the search incomplete: a
   cheaper unground solution could hide a more expensive groundable plan. Now an unground solution
   node is skipped like a pruned branch and the search continues. `UngroundPlanStep`, with the first
   recorded `UngroundedStep`, is returned only when the search exhausts after skipping at least one
   such node. A tripped bound still reports its own kind, and a groundable plan always wins. This
   finally makes the "no usable plan" framing above literally true. The ADR is amended in place,
   not superseded, because the change refines an unmerged decision on the branch that introduced
   it. A separate ADR would record a decision that never shipped. See the Epic 12 design's
   use-case amendment.
3. **Recorded once, binding on every port.** Per [ADR-0004](0004-multi-language-implementations-in-one-repository.md),
   a divergence in algorithm or contract between ports — not merely in language idiom — requires an
   ADR, and both decisions here are exactly that: they change what `SchemaSet::create` accepts and
   what the planning call can return. Rust and .NET must implement both the bindable-parameter rule
   and the `UngroundPlanStep` failure identically — same acceptance decisions, same diagnostic
   content, same order of the four-stage groundness check. The TypeScript port inherits this
   contract; its own port epic is responsible for scheduling the work, not for redeciding it.

## Consequences

**Positive:**

- No caller-constructible input can panic or throw out of a planning call on the groundness path;
  the two `unreachable!` sites in Rust and the two `InvalidOperationException` throws in C# are
  deleted outright, not merely bypassed.
- A plain authoring mistake (a delete-only parameter) is now caught at registration, where Epic 03
  already promised eager, collect-all validation, instead of surfacing only when a plan happens to
  be attempted.
- The residual case that no static rule can catch is handled through the same `Result`/failure-value
  channel every other bounded-search exit already uses ([ADR-0002](0002-bounded-search-exits-are-failure-values.md)),
  so hosts gain no second control-flow path to test or forget; the `UngroundedStep` payload tells
  them exactly which schema and parameter failed to ground.
- The rule is provably not over-broad: the add-only `Move(?from, ?to)` pattern, and
  precondition-only parameters, both still register, verified by executable spike.

**Negative / risks:**

- **Compatibility: this narrows an implemented contract.** Schemas accepted by `SchemaSet::create`
  before this ADR — specifically, any schema with a parameter appearing only in a delete-list fact,
  which would previously have registered successfully and then panicked or thrown the first time a
  plan was attempted against it — are now rejected at registration with `UnbindableParameter`. This
  is a deliberate breaking narrowing, not an oversight: it converts a class of inputs from
  "accepted, then crashes on first use" to "rejected immediately, with a fix in the message," which
  is a strictly better contract, but any existing caller relying on such a schema registering (even
  if it never actually attempted to plan with it) will see a new registration-time failure it did
  not see before.
- `PlanningFailureKind` gains a fifth member (`UngroundPlanStep`), and `PlanningFailure` gains a new
  optional typed field (`ungrounded` / `Ungrounded`) populated only for that kind. Both are public
  API surface; the enum member follows the same "flat, ADR-governed, matched by name in the corpus"
  discipline `PlanningFailureKind` already has under ADR-0002, and this ADR is the required record
  for adding to it, exactly as `SchemaValidationErrorKind::UnbindableParameter` is the required
  record for extending that closed enum.
- The two rules must stay in lockstep across Rust and .NET (per ADR-0004); a fix or extension
  landing in one language and not the other is a parity bug, not a valid variation, and the shared
  scenario corpus is the mechanism that catches it.
- The bindable-parameter rule does not and cannot eliminate the `UngroundPlanStep` failure class —
  the `Explore(?to)` case shows a schema can be well-formed under the rule and still fail to ground
  against a specific goal. Both decisions are necessary; neither alone closes the gap the spike
  found.
