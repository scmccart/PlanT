# PlanT Design Document

> **⚠️ Status (2026-07-04): Superseded — not authoritative.** In particular, this document's GraphPlan-based search strategy has been replaced by lifted backward search. See [ADR-0001](adr/0001-lifted-backward-search-over-prolog-style-fact-store.md) for the decision, [design/planner.md](design/planner.md) for the current planner design, and [docs/reference/](reference/) for the theory baseline.

## Overview

PlanT is a hybrid planning algorithm library that combines GraphPlan's planning graph approach with STRIPS' action representation. The library provides efficient automated planning capabilities across multiple programming languages (.NET, TypeScript, Rust) while maintaining consistent conceptual models and portable knowledge.

### Core Design Principles

- **Hybrid Algorithm**: Combines GraphPlan's graph expansion with STRIPS action format for efficient planning
- **Fact-Based State**: Uses Prolog-style facts (C# tuples, equivalent structures in other languages) for world state representation
- **Immutable State Management**: Thread-safe, immutable state transitions with structural sharing
- **Pluggable Storage**: Multi-layered storage architecture supporting world, user, and conversation state persistence
- **Cross-Language Consistency**: Consistent functionality with idiomatic implementations per language ecosystem
- **Performance Controls**: Per-session timeout and iteration controls with graceful degradation

## Architecture Overview

```mermaid
graph TB
    subgraph "Application Layer"
        App[Application Code]
        GameEngine[Game Engine]
        Agent[AI Agent]
    end
    
    subgraph "PlanT Core"
        Planner[Planner]
        StateManager[State Manager]
        OperatorEngine[Operator Engine]
        PerfControls[Performance Controls]
    end
    
    subgraph "Storage Layer"
        StorageInterface[Storage Interface]
        WorldState[World State Storage]
        UserState[User State Storage]
        ConvState[Conversation State Storage]
    end
    
    subgraph "Storage Backends"
        Memory[In-Memory]
        FileSystem[File-Based]
        Database[Database]
    end
    
    App --> Planner
    GameEngine --> Planner
    Agent --> Planner
    
    Planner --> StateManager
    Planner --> OperatorEngine
    Planner --> PerfControls
    
    StateManager --> StorageInterface
    StorageInterface --> WorldState
    StorageInterface --> UserState
    StorageInterface --> ConvState
    
    WorldState --> Memory
    WorldState --> FileSystem
    WorldState --> Database
    
    UserState --> Memory
    UserState --> FileSystem
    UserState --> Database
    
    ConvState --> Memory
    ConvState --> FileSystem
    ConvState --> Database
```

## Core Components

### Planner

The main planning engine that orchestrates the hybrid GraphPlan/STRIPS algorithm.

```mermaid
classDiagram
    class Planner {
        -State initialState
        -Operator[] operators
        -PerformanceControls controls
        +Plan(goals, cancellationToken) PlanStep[]
        +PlanAsync(goals, cancellationToken) Task~PlanStep[]~
        -ExpandGraph(state) State
        -ExtractSolution(finalState) PlanStep[]
    }
    
    class State {
        -ImmutableDictionary~Type, Facts~ facts
        +Satisfies(preconditions) bool
        +Apply(operators) State
        +GetFacts~T~() IEnumerable~T~
    }
    
    class Operator {
        +string Name
        +Fact[] Preconditions
        +Fact[] AddEffects
        +Fact[] RemoveEffects
        +IsApplicable(state) bool
    }
    
    class PerformanceControls {
        +TimeSpan Timeout
        +int MaxIterations
        +bool EnableMemoryMonitoring
        +CancellationToken Token
    }
    
    Planner --> State
    Planner --> Operator
    Planner --> PerformanceControls
```

### Multi-Layered Storage Architecture

The storage system supports three conceptual layers that can be independently configured:

```mermaid
graph TB
    subgraph "Storage Layers"
        ConvLayer[Conversation State Layer]
        UserLayer[User State Layer] 
        WorldLayer[World State Layer]
    end
    
    subgraph "Layer Details"
        ConvDetails["• Session-specific facts<br/>• Temporary context<br/>• Short-lived state"]
        UserDetails["• User preferences<br/>• Personal context<br/>• Medium-term state"]
        WorldDetails["• Domain knowledge<br/>• Universal facts<br/>• Long-term state"]
    end
    
    subgraph "Storage Backends"
        MemoryBackend[In-Memory<br/>• Fast access<br/>• No persistence]
        FileBackend[File-Based<br/>• Simple persistence<br/>• Local storage"]
        DatabaseBackend[Database<br/>• Enterprise scale<br/>• Concurrent access"]
    end
    
    ConvLayer -.-> ConvDetails
    UserLayer -.-> UserDetails
    WorldLayer -.-> WorldDetails
    
    ConvLayer --> MemoryBackend
    ConvLayer --> FileBackend
    ConvLayer --> DatabaseBackend
    
    UserLayer --> MemoryBackend
    UserLayer --> FileBackend
    UserLayer --> DatabaseBackend
    
    WorldLayer --> MemoryBackend
    WorldLayer --> FileBackend
    WorldLayer --> DatabaseBackend
```

### State Management

State composition follows a layered approach where facts from different layers are merged:

```mermaid
sequenceDiagram
    participant App as Application
    participant SM as State Manager
    participant WS as World Storage
    participant US as User Storage
    participant CS as Conversation Storage
    
    App->>SM: GetCompositeState()
    SM->>WS: GetWorldFacts()
    WS-->>SM: World Facts
    SM->>US: GetUserFacts(userId)
    US-->>SM: User Facts
    SM->>CS: GetConversationFacts(sessionId)
    CS-->>SM: Conversation Facts
    SM->>SM: MergeLayers(world, user, conversation)
    SM-->>App: Composite State
```

## Hybrid Algorithm Implementation

Our hybrid approach combines the best aspects of both GraphPlan and STRIPS:

### Graph Expansion (Forward Phase)

```mermaid
flowchart TD
    Start([Start with S₀]) --> CheckGoal{Goals Satisfied?}
    CheckGoal -->|Yes| Extract[Solution Extraction]
    CheckGoal -->|No| FindOps[Find Applicable Operators]
    FindOps --> CheckMutex{Check Mutex Constraints}
    CheckMutex --> ApplyOps[Apply Operators to Create S₁]
    ApplyOps --> CheckTimeout{Timeout/Iteration Limit?}
    CheckTimeout -->|Yes| Fail[Planning Failed]
    CheckTimeout -->|No| CheckGoal
    Extract --> Success[Return Plan]
```

### Solution Extraction (Backward Phase)

```mermaid
flowchart TD
    StartExtract([Start from Final State Sₙ]) --> SelectOps[Select Contributing Operators]
    SelectOps --> CheckMutexExtract{Avoid Mutex Conflicts}
    CheckMutexExtract --> UnwindState[Unwind to Sₙ₋₁]
    UnwindState --> NewGoals[Preconditions → New Goals]
    NewGoals --> CheckComplete{All Preconditions Satisfied?}
    CheckComplete -->|No| SelectOps
    CheckComplete -->|Yes| BuildPlan[Build Final Plan]
    BuildPlan --> PlanReady([Return Plan Steps])
```

### Key Differences from Pure Algorithms

| Aspect | Pure STRIPS | Pure GraphPlan | PlanT Hybrid |
|--------|-------------|----------------|--------------|
| Search Strategy | Forward-chaining only | Graph expansion + extraction | Forward expansion with backward extraction |
| Mutex Detection | None | Explicit mutex relationships | Implicit through state validation |
| Parallelism | Sequential operators | Parallel operator application | Configurable parallel/sequential |
| Memory Usage | Linear state progression | Full planning graph | Optimized graph with pruning |

## Performance Controls

Performance controls operate at the session level and integrate seamlessly with the planning loop:

```mermaid
sequenceDiagram
    participant App as Application
    participant Planner as Planner
    participant PC as Performance Controls
    participant CT as Cancellation Token
    
    App->>Planner: Plan(goals, controls)
    Planner->>PC: Initialize(timeout, maxIterations)
    
    loop Planning Iteration
        Planner->>CT: IsCancellationRequested?
        CT-->>Planner: Status
        alt Cancelled
            Planner-->>App: PlanningCancelledException
        else Continue
            Planner->>PC: CheckIteration()
            PC->>PC: IncrementCounter()
            alt Max Iterations Exceeded
                PC-->>Planner: MaxIterationsException
            else Continue
                Planner->>Planner: Expand Graph
            end
        end
    end
    
    Planner-->>App: Successful Plan
```

## Cross-Language Implementation Strategy

While maintaining functional consistency, each language implementation follows ecosystem conventions:

### C# (.NET)
```csharp
// Idiomatic C# with nullable reference types, async/await, and LINQ
public async Task<IEnumerable<PlanStep>> PlanAsync(
    IEnumerable<IStructuralEquatable> goals,
    CancellationToken cancellationToken = default)
{
    // Implementation using C# idioms
}
```

### TypeScript
```typescript
// Idiomatic TypeScript with async/await and strong typing
async function plan(
    goals: ReadonlyArray<Fact>,
    options?: PlanningOptions
): Promise<PlanStep[]> {
    // Implementation using TypeScript idioms
}
```

### Rust
```rust
// Idiomatic Rust with Result types and ownership
pub async fn plan(
    &self,
    goals: &[Fact],
    controls: PlanningControls,
) -> Result<Vec<PlanStep>, PlanningError> {
    // Implementation using Rust idioms
}
```

### Shared Conceptual Model

Despite language differences, core concepts remain consistent:

```mermaid
classDiagram
    class Fact {
        <<interface>>
        +equals(other) bool
        +hash() number
    }
    
    class Operator {
        +name string
        +preconditions Fact[]
        +addEffects Fact[]
        +removeEffects Fact[]
    }
    
    class State {
        +satisfies(preconditions) bool
        +apply(operators) State
        +getFacts() Fact[]
    }
    
    class PlanStep {
        +operators Operator[]
        +description string
    }
    
    State --> Fact : contains
    Operator --> Fact : references
    PlanStep --> Operator : contains
```

## Inspirational Algorithms

### GraphPlan

GraphPlan builds a planning graph comprised of states, actions, and mutual exclusions.

**Graph Expansion (Forward Phase)**:
1. Start with state S₀
2. All applicable actions (those with preconditions met in S₀) are added to A₀
3. Actions in A₀ are applied to S₀ creating S₁
4. S₁ is checked for goal conditions
   - If met, proceed to Solution Extraction
   - Else, repeat Graph Expansion

**Solution Extraction (Backward Phase)**:
1. Start from the last State Sₙ
2. Select actions that contributed to the goal state while avoiding mutual exclusions
3. Unwind the state to Sₙ₋₁
4. The preconditions of selected actions become the new goal state
5. Repeat until there are no unsatisfied preconditions

### STRIPS

STRIPS models the world using logical predicates and actions with:
- **Preconditions**: What must be true before the action can be performed
- **Add list**: Facts that become true after the action is performed  
- **Delete list**: Facts that become false after the action is performed

**Algorithm**:
1. Start with the initial state S₀
2. While the goal is not satisfied:
   1. Choose an action whose preconditions are met in the current state
   2. Apply the action creating S₁
3. When the goal is met, the sequence of actions applied is the plan

### PlanT Hybrid Approach

Our hybrid combines GraphPlan's systematic graph expansion with STRIPS' intuitive action model:

1. **Forward Expansion**: Use GraphPlan's approach to systematically explore the state space
2. **STRIPS Actions**: Represent all actions using the clear STRIPS format (preconditions, add/delete effects)
3. **Implicit Mutexes**: Rather than explicit mutex detection, use state validation to prevent conflicts
4. **Backward Extraction**: Extract solutions using GraphPlan's backward chaining when goals are reached
5. **Performance Controls**: Add modern performance management (timeouts, iteration limits, cancellation)

This approach provides:
- **Systematic Exploration**: GraphPlan's thorough state space exploration
- **Clear Action Model**: STRIPS' intuitive precondition/effect representation
- **Efficient Implementation**: Optimized state management and memory usage
- **Modern Controls**: Performance management suitable for interactive applications 