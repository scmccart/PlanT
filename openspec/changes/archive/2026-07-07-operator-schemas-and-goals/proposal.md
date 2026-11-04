# Proposal: Operator Schemas and Goals

> Formerly Epic 03. Archived as Implemented (2026-07-07).
> **Superseded in part by**: `post-port-hardening` (formerly Epic 12) — feature Registration-Time Validation

## Why

The planner needs a STRIPS representation layer: parameterized operator schemas with preconditions, add lists, and delete lists, plus goal expressions. This change delivers it. Schemas are validated eagerly at registration so modeling errors surface before any planning happens. It depends on `unification-engine` and `fact-store`.

## What Changes

### Feature: Schema Definition

Defines actions as lifted operator schemas in STRIPS form.

- As a user, I can define an operator schema with a name, parameters, preconditions, an add
  list, and a delete list — e.g. `ChopLog(?tree)` with precondition `mature(?tree)`
- As a user, schema preconditions and effects can share variables, so an object chosen to
  satisfy a precondition flows into the effects
- As a user, I can register a collection of schemas once and reuse it across many planning calls

### Feature: Registration-Time Validation

Rejects malformed schemas eagerly, with errors that say what is wrong and how to fix it.

- As a user, a schema whose add or delete list uses a variable that appears in no parameter or
  precondition is rejected at registration — an unconstrained effect variable is a definition
  error, not a plan-time surprise
- As a user, a schema containing nested (non-flat) terms is rejected at registration
- As a user, validation errors name the offending schema, the offending term or variable, and
  suggest the likely fix
- As a developer, a schema collection that passes registration is guaranteed safe to instantiate
  during search without further definition checks

### Feature: Action Costs

Expresses preference between valid plans through per-action numeric costs.

- As a user, I can give a schema a static numeric cost
- As a user, I can instead supply a cost function that receives the candidate bindings and the
  current facts, so costs like "distance to `?tree`" are expressible
- As a developer, a negative cost (static or computed) is rejected with a clear error, because
  the search's optimality behavior depends on non-negative costs
- As a developer, a schema with no explicit cost gets a documented default

### Feature: Goal Expression

Expresses what the host wants achieved as a conjunction of facts.

- As a user, I can state a goal as one or more facts, with variables read existentially —
  `log(?any) ∧ at(agent, camp)` means "some log exists and the agent is at camp"
- As a user, I can check whether a goal is already satisfied by a given state, receiving the
  satisfying bindings when it is
- As a developer, goal selection is out of scope: the host decides *which* goal to pursue,
  PlanT decides *how*

## Capabilities

### New Capabilities

- `operator-schemas`: lifted STRIPS operator schemas, registration-time validation, action costs, and goal expressions with satisfaction checking

### Modified Capabilities

None.

## Impact

The .NET core (`dotnet/src/PlanT`), the third layer of the strict layering in ADR-0001, adding the peer namespaces `PlanT.Operators` and `PlanT.Goals` above the fact store. Consumed by `regressive-planner`. Out of scope: the planner itself and goal selection.
