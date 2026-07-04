# PRD: PlanT - Hybrid Planning Algorithm Library

> **⚠️ Status (2026-07-04): Superseded — pending rewrite.** This document predates the project restart and is **not authoritative**. Where it describes the planning approach (GraphPlan + STRIPS), defer to [ADR-0001](adr/0001-lifted-backward-search-over-prolog-style-fact-store.md) instead.

## 1. Product overview

### 1.1 Document title and version

* PRD: PlanT - Hybrid Planning Algorithm Library
* Version: 1.0

### 1.2 Product summary

PlanT is a cross-platform planning algorithm library that combines GraphPlan and STRIPS methodologies to provide efficient automated planning capabilities. The library enables developers to embed sophisticated planning logic into applications across game engines, AI systems, and autonomous agents.

The project delivers a portable knowledge base, allowing developers to apply planning concepts consistently across .NET, TypeScript, and Rust ecosystems. PlanT uses Prolog-style facts represented as C# tuples for world state modeling and follows the STRIPS action format with preconditions, add effects, and remove effects.

## 2. Goals

### 2.1 Business goals

* Establish PlanT as the leading open-source planning library for .NET ecosystem
* Create a knowledge-portable planning solution across multiple programming languages
* Enable rapid integration of planning capabilities into game engines and AI applications
* Build a foundation for advanced agent-based systems and autonomous decision-making

### 2.2 User goals

* Integrate planning algorithms into applications with minimal setup complexity
* Implement game AI that can dynamically plan actions based on changing world states
* Embed intelligent decision-making into autonomous agents
* Learn planning concepts that transfer across programming languages and platforms
* Access timeout and iteration controls for performance-sensitive applications

### 2.3 Non-goals

* Real-time constraint solving or optimization beyond planning scope
* Machine learning or neural network-based planning approaches
* GUI tools or visual planning interfaces
* Domain-specific planning languages or specialized modeling tools

## 3. User personas

### 3.1 Key user types

* Game developers implementing AI behavior systems
* AI researchers building autonomous agents
* Software engineers integrating planning into applications
* Students and academics studying planning algorithms

### 3.2 Basic persona details

* **Game Developer**: Integrates planning into game AI for NPCs, resource management, or strategy systems requiring dynamic decision-making based on game state
* **AI Engineer**: Builds autonomous agents that need to plan sequences of actions to achieve goals in changing environments
* **Application Developer**: Embeds planning capabilities into workflow automation, scheduling, or process optimization applications
* **Academic Researcher**: Uses the library for teaching planning concepts or as a foundation for planning research

### 3.3 Role-based access

* **Library Consumer**: Read access to public APIs, documentation, and example implementations
* **Library Contributor**: Write access to extend functionality, add language ports, or improve performance
* **Maintainer**: Full access to manage releases, review contributions, and guide architectural decisions

## 4. Functional requirements

* **Core Planning Engine** (Priority: High)
  * Implement hybrid GraphPlan/STRIPS algorithm with forward search and solution extraction
  * Support STRIPS-style operators with preconditions, add effects, and remove effects
  * Handle world state representation using structured facts (C# tuples, equivalent structures in other languages)
  * Provide goal satisfaction checking and plan generation capabilities

* **State Management** (Priority: High)
  * Immutable state representation for thread safety and backtracking
  * Efficient fact storage and retrieval using type-grouped collections
  * State transition application with operator effects
  * Goal state validation and matching
  * Pluggable storage abstraction for persistent state management

* **Storage Abstraction** (Priority: Low)
  * Configurable storage backends (in-memory, file-based, database)
  * Persistent world state storage and retrieval
  * State serialization and deserialization capabilities
  * Transaction support for atomic state updates

* **Performance Controls** (Priority: Medium)
  * Configurable timeout mechanisms for planning operations
  * Maximum iteration limits to prevent infinite planning loops
  * Memory usage monitoring and optimization
  * Performance profiling and benchmarking tools

* **Multi-Language Support** (Priority: Medium)
  * Equivalent implementations in C#/.NET, TypeScript, and Rust
  * Consistent API design patterns across language implementations
  * Shared test cases and validation suites
  * Cross-platform compatibility and build systems

* **Integration Framework** (Priority: Medium)
  * NuGet package distribution for .NET ecosystem
  * NPM package for TypeScript/JavaScript environments
  * Cargo crate for Rust ecosystem
  * Clear dependency management and versioning strategy

## 5. User experience

### 5.1 Entry points & first-time user flow

* Package installation through standard package managers (NuGet, NPM, Cargo)
* Quick-start documentation with kettle boiling or similar simple domain examples
* API reference documentation with clear method signatures and parameter descriptions
* Tutorial progression from basic planning to advanced use cases

### 5.2 Core experience

* **Define World State**: Users create initial state using structured facts that represent the current world condition
  * This provides a clear starting point and forces explicit modeling of the problem domain

* **Create Operators**: Users define available actions with preconditions and effects using the STRIPS format
  * This ensures users understand the action model and can express complex behaviors

* **Plan Execution**: Users call the planner with goal conditions and receive a sequence of actions
  * This delivers immediate value and demonstrates the library's core functionality

* **Plan Validation**: Users can inspect and validate generated plans before execution
  * This builds confidence in the planning results and enables debugging

### 5.3 Advanced features & edge cases

* Custom fact types and complex domain modeling
* Performance tuning with timeouts and iteration limits
* Integration with existing game engines and AI frameworks
* Error handling for unsolvable planning problems
* Plan optimization and alternative solution generation
* Persistent world state storage across planning sessions

### 5.4 UI/UX highlights

* Fluent API design that reads naturally in code
* Strong typing to catch modeling errors at compile time
* Minimal boilerplate for common planning scenarios
* Clear error messages for planning failures and constraint violations

## 6. Narrative

A game developer working on an NPC AI system discovers they need characters to dynamically plan sequences of actions based on changing game conditions. They install PlanT via NuGet, define their game world using simple facts like "Character at Location" and "Item at Location", create operators for movement and interaction, and within minutes have NPCs that can plan multi-step strategies to achieve their goals. The planning knowledge they gain transfers directly when they later prototype in TypeScript for a web-based game, using the same conceptual model and similar API patterns.

## 7. Success metrics

### 7.1 User-centric metrics

* Package download and installation rates across all supported languages
* Developer onboarding time from installation to first working plan
* Community engagement through issues, discussions, and contributions
* Documentation clarity measured through user feedback and support requests

### 7.2 Business metrics

* Market penetration in game development and AI communities
* Cross-language adoption rates demonstrating knowledge portability
* Integration success rates in target application domains
* Open source community growth and contributor retention

### 7.3 Technical metrics

* Planning performance benchmarks across problem sizes and domains
* Memory usage efficiency and optimization improvements
* API stability and backward compatibility maintenance
* Test coverage and quality metrics across all language implementations

## 8. Technical considerations

### 8.1 Integration points

* Game engine integration through standard library interfaces
* AI framework compatibility with existing agent architectures
* Package manager distribution and dependency resolution
* Cross-platform build and deployment systems

### 8.2 Data storage & privacy

* Immutable state management for thread safety and reproducibility
* Pluggable storage architecture supporting in-memory, file-based, and database backends
* User-controlled fact representation and storage location with no external data collection
* Local execution with optional persistent storage capabilities
* State serialization formats that maintain cross-language compatibility

### 8.3 Scalability & performance

* Efficient state representation using type-grouped immutable collections
* Memory optimization through structural sharing and efficient copying
* Timeout and iteration controls for performance-critical applications
* Benchmarking framework for performance regression detection

### 8.4 Potential challenges

* Algorithm complexity scaling with large state spaces and operator sets
* Memory usage growth with deep planning searches
* Cross-language API consistency while respecting language idioms
* Balancing planning expressiveness with performance requirements

## 9. Milestones & sequencing

### 9.1 Project estimate

* Medium: 4-6 months for core C# implementation and initial language ports

### 9.2 Team size & composition

* Small team (2-3 developers): Planning algorithm specialist, cross-platform developer, documentation/community manager

### 9.3 Suggested phases

* **Phase 1**: Core C# implementation with complete STRIPS/GraphPlan hybrid algorithm (6-8 weeks)
  * Complete planning engine with state management
  * Performance controls and timeout mechanisms
  * Comprehensive test suite and example domains

* **Phase 2**: TypeScript port and API refinement (4-6 weeks)
  * TypeScript implementation maintaining API consistency
  * Cross-language test validation
  * Package distribution setup

* **Phase 3**: Rust port and ecosystem completion (4-6 weeks)
  * Rust implementation with performance optimizations
  * All three languages feature-complete
  * Community documentation and contribution guidelines

* **Phase 4**: Community and optimization (2-4 weeks)
  * Performance benchmarking and optimization
  * Advanced documentation and tutorials
  * Community engagement and feedback integration

## 10. User stories

### 10.1. Basic planning scenario

* **ID**: PL-001
* **Description**: As a developer, I want to create a simple planning problem with initial state, operators, and goals so that I can generate a sequence of actions to achieve my objectives.
* **Acceptance criteria**:
  * I can define initial world state using structured facts
  * I can create operators with preconditions, add effects, and remove effects
  * I can specify goal conditions and receive a valid plan
  * The plan contains a sequence of operators that transform initial state to goal state
  * Planning completes within reasonable time for simple problems

### 10.2. Game AI integration

* **ID**: PL-002
* **Description**: As a game developer, I want to integrate PlanT into my game engine so that NPCs can dynamically plan actions based on changing game conditions.
* **Acceptance criteria**:
  * I can install PlanT as a NuGet package dependency
  * I can model game world state using custom fact types
  * I can define game actions as operators with appropriate preconditions and effects
  * NPCs can generate plans that respond to player actions and environmental changes
  * Planning performance is suitable for real-time game execution

### 10.3. Performance control

* **ID**: PL-003
* **Description**: As a developer building performance-critical applications, I want to control planning execution time and resource usage so that planning doesn't block my application.
* **Acceptance criteria**:
  * I can set maximum planning time limits and receive timeout notifications
  * I can specify maximum iteration counts to prevent infinite search
  * I can monitor memory usage during planning operations
  * Planning fails gracefully when limits are exceeded
  * I receive meaningful error messages for timeout or iteration limit scenarios

### 10.4. Cross-language consistency

* **ID**: PL-004
* **Description**: As a developer working across multiple programming languages, I want consistent API patterns and planning concepts so that my knowledge transfers between .NET, TypeScript, and Rust implementations.
* **Acceptance criteria**:
  * Core planning concepts (state, operators, goals) are represented similarly across languages
  * API method names and parameter patterns follow each language's conventions while maintaining conceptual consistency
  * Example problems work equivalently across all three language implementations
  * Documentation demonstrates parallel examples in all supported languages
  * Planning behavior produces equivalent results across language implementations

### 10.5. Error handling and debugging

* **ID**: PL-005
* **Description**: As a developer debugging planning problems, I want clear error messages and diagnostic information so that I can identify and fix issues in my planning models.
* **Acceptance criteria**:
  * I receive specific error messages when goals are unreachable
  * I can identify which preconditions are preventing operator application
  * I get warnings for potential modeling issues like unreachable operators
  * The library validates operator definitions for common mistakes
  * Error messages include suggestions for fixing common planning problems

### 10.6. Example domains and documentation

* **ID**: PL-006
* **Description**: As a new user learning planning concepts, I want comprehensive examples and documentation so that I can understand how to model my domain and use the library effectively.
* **Acceptance criteria**:
  * Documentation includes complete worked examples like kettle boiling, blocks world, or simple pathfinding
  * API reference covers all public methods with parameter descriptions and return types
  * Tutorial progression guides users from basic to advanced planning scenarios
  * Examples demonstrate best practices for modeling states, operators, and goals
  * Documentation is available for all supported programming languages

### 10.7. Package distribution and installation

* **ID**: PL-007
* **Description**: As a developer wanting to use PlanT in my project, I want easy installation through standard package managers so that I can quickly add planning capabilities to my application.
* **Acceptance criteria**:
  * PlanT is available as a NuGet package for .NET projects
  * TypeScript version is available through NPM
  * Rust version is available through Cargo
  * Package dependencies are clearly documented and minimal
  * Installation instructions are provided for all supported platforms

### 10.8. Agent system integration

* **ID**: PL-008
* **Description**: As an AI engineer building autonomous agents, I want to embed PlanT into my agent architecture so that agents can plan action sequences to achieve dynamic goals.
* **Acceptance criteria**:
  * I can integrate PlanT with existing agent frameworks and architectures
  * Agents can update world state based on action execution and environmental changes
  * Planning can be triggered by goal changes or world state updates
  * Multiple agents can use separate planner instances without interference
  * Planning integrates smoothly with agent perception and action execution cycles

### 10.9. Memory and performance optimization

* **ID**: PL-009
* **Description**: As a developer working with large planning problems, I want efficient memory usage and performance optimization so that planning scales to complex domains.
* **Acceptance criteria**:
  * State representation uses memory efficiently through structural sharing
  * Planning performance degrades gracefully as problem size increases
  * Memory usage is predictable and bounded for typical planning scenarios
  * Performance benchmarks are available for different problem types and sizes
  * Library provides guidance on optimizing planning performance for specific use cases

### 10.10. Pluggable storage systems

* **ID**: PL-010
* **Description**: As a developer building long-running applications, I want configurable storage backends so that I can persist world state and planning history across application restarts.
* **Acceptance criteria**:
  * I can configure in-memory storage for ephemeral planning scenarios
  * I can use file-based storage for simple persistence requirements
  * I can integrate database storage for enterprise applications
  * State serialization maintains data integrity and cross-language compatibility
  * Storage backend can be swapped without changing planning logic
  * Transaction support ensures atomic state updates during planning

### 10.11. Testing and validation framework

* **ID**: PL-011
* **Description**: As a library maintainer, I want comprehensive testing and validation so that all language implementations maintain correctness and consistency.
* **Acceptance criteria**:
  * Unit tests cover all core planning functionality
  * Integration tests validate planning behavior across different domains
  * Cross-language tests ensure equivalent behavior between implementations
  * Performance regression tests detect optimization issues
  * Test coverage metrics are maintained across all supported languages
