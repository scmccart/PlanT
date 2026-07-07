# Epic 05 — Plan Values and Execution Support

> **Status**: Implemented

Delivers the plan as an inspectable value plus the two helpers a host's execution loop needs:
simulation and validation. PlanT does not execute plans — execution and replanning triggers
belong to the host — so this epic defines the seam between planner and host. Depends on
Epics 02–04.

## Features

### Feature: Plan as an Inspectable Value

Represents a plan as data the host can examine, store, and compare before acting on it.

- As a user, I can enumerate a plan's steps in execution order, and each step exposes its
  operator name and the concrete bindings chosen for it
- As a user, I can read a plan's total cost
- As a user, I can render a plan in a human-readable form (e.g. `GetAxe → ChopLog(oak3) →
  MakeFirewood(oak3)`) for logging and debugging
- As a developer, plans are immutable values safe to hold across frames, threads, or sessions

### Feature: Plan Simulation

Applies a plan's effects step by step without executing anything in the host's world.

- As a user, I can simulate a plan from a given state and receive every intermediate state in
  order, so I can debug models and preview outcomes
- As a user, simulating a plan whose preconditions fail at some step reports which step and
  which condition failed
- As a developer, simulation never mutates the input state or the plan

### Feature: Plan Validation

Checks whether a previously computed plan is still executable against a current state.

- As a user, I can validate a plan against any state and get a yes/no answer; a "no" is my
  signal to replan
- As a user, a failed validation tells me the first step whose preconditions no longer hold and
  which conditions are missing
- As a developer, validation is cheap relative to planning, so a host can run it every
  perception cycle in an agent loop
