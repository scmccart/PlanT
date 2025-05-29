# General Guidance

- Refer to `docs/design.md` for the overall design.
- The first level of the repo has folders for different programming languages with implementations for each. 
   - The `dotnet` folder is for C# implementations.
   - The `typescript` folder is for TypeScript implementations.
   - The `rust` folder is for Rust implementations.
- If you need to run shell commands, run `pwd` to get the current working directory first, so you know what folder you're in.

# Project-Specific Guidelines

## PlanT Planning Library
- This is a hybrid planner combining GraphPlan and STRIPS algorithms
- Uses STRIPS action format with Prolog-style facts for world state representation
- C# implementation uses tuples and records to represent facts and operators

## Core Concepts
- **State**: Represented using `IStructuralEquatable` collections (tuples work well)
- **Operators**: Use the `Operator` record with Name, Preconditions, AddEffects, and RemoveEffects
- **Facts**: Use records or tuples that implement `IStructuralEquatable` for proper equality comparison
- **Planning**: Forward search applying operators until goal conditions are met

# Coding Standards

## C# (.NET)
- Use record types for immutable data structures (Facts, Operators, States)
- Prefer `IReadOnlyList<T>` and `IEnumerable<T>` for collections in public APIs
- Use `FrozenSet<T>` for performance when dealing with large collections of operators
- Follow standard C# naming conventions (PascalCase for public members, camelCase for private fields)
- Use primary constructors where appropriate
- Add XML documentation comments for public APIs

## General
- Write comprehensive unit tests using xUnit for .NET implementations
- Use descriptive names for test methods that explain the scenario being tested
- Create domain-specific test models (like `KettleModel`) to demonstrate usage
- Keep test code in separate projects with `.Tests` suffix

# Development Workflow
- When adding new features, start with failing tests
- Ensure all tests pass before submitting changes
- Use meaningful commit messages that describe the change
- Consider performance implications when working with large state spaces
- Document any new algorithms or significant design decisions in `docs/design.md`

# Multi-Language Implementation Notes
- Currently only C# implementation exists in the `dotnet` folder
- When implementing in other languages:
  - TypeScript implementation should go in `typescript` folder
  - Rust implementation should go in `rust` folder
  - Maintain consistent API design across all language implementations
  - Use each language's idiomatic patterns while preserving core algorithm behavior
  - Cross-reference test cases to ensure behavioral consistency

# Testing Guidelines
- All implementations should pass equivalent test cases across languages
- Use each language's standard testing framework (xUnit for C#, Jest for TypeScript, Cargo test for Rust)
- Test edge cases: empty states, impossible goals, circular dependencies
- Include performance benchmarks for large problem spaces
- Test both successful plans and failure scenarios

# Architecture Principles
- Keep the core planning algorithm language-agnostic
- Use immutable data structures where possible
- Separate domain modeling from planning logic
- Design for extensibility - new operator types, heuristics, or search strategies
- Consider memory efficiency for large state spaces

# Examples and Patterns
- See `KettleModel.cs` for examples of how to model domains using records and enums
- Use the planner by providing initial state, operators, and goal conditions
- Remember that facts must implement `IStructuralEquatable` for proper state comparison