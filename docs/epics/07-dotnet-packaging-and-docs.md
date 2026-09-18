# Epic 07 — .NET Packaging, Examples, and Documentation

> **Status**: Implemented
> **Superseded in part by**: [Epic 15 — Automated Releases](15-automated-releases.md) — the feature
>   NuGet Distribution. The learning path, worked domains, and API reference are untouched.

Delivers the .NET distribution and learning path: a NuGet package a developer can install and
get to a first working plan in minutes, backed by worked example domains and reference
documentation. Depends on Epics 01–05 (the shipped surface).

## Features

### Feature: NuGet Distribution

Ships PlanT as an installable .NET package with a deliberate public surface.

- As a user, I can install PlanT from NuGet into a .NET project and reach a working plan without
  any configuration beyond the package reference
- As a user, the package's dependencies are minimal and documented
- As a user, the package declares its supported target frameworks and platforms
- As a developer, the public API surface is intentional: internals not meant for consumers are
  not exposed, and the package carries a versioning policy for future compatibility

### Feature: Quick-Start and Worked Domains

Gets a new user from installation to a first plan, then teaches modeling through complete
example domains.

- As a user, I can follow a quick-start that defines a small world, a few operators, and a goal,
  and produces a plan — end to end on one page
- As a user, I can study complete worked domains (e.g. the firewood domain from the design doc,
  kettle boiling, blocks world) that demonstrate modeling states, operators, costs, and goals
- As a user, examples show the failure paths too: what an unsolvable goal, a tripped bound, and
  a schema validation error look like and how to respond
- As a developer, example code compiles and runs as part of the build, so examples cannot rot
  silently

### Feature: API Reference and Tutorials

Documents the public surface and provides a learning progression from basic to advanced use.

- As a user, every public type and method has reference documentation with parameter
  descriptions and return semantics
- As a user, a tutorial progression takes me from a basic planning call through costs, candidate
  ordering, performance controls, and the simulate/validate execution loop
- As a user, documentation explains the conceptual model (facts, unification, regression) well
  enough that I can model a new domain without reading the library's source
