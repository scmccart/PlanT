# Goal Oriented Action Planning (GOAP)

**Document Type**: General Reference (Theory)  
**Last Updated**: 2026-07-04

## Purpose

This document provides **general GOAP theory and concepts**, independent of any specific engine or implementation. It explains what GOAP is, how it works, its history, advantages/disadvantages, and when to use it.

Together with the companion [STRIPS](strips.md) and [Unification](unification.md) references, it forms Planter's implementation-agnostic theory baseline. Planter's own architecture decisions are recorded separately in [docs/adr/](../adr/) — see [ADR-0001](../adr/0001-lifted-backward-search-over-prolog-style-fact-store.md) for the planner architecture.

---

## Table of Contents

- [Introduction](#introduction)
- [What is GOAP?](#what-is-goap)
- [History and Origins](#history-and-origins)
- [Core Concepts](#core-concepts)
  - [Actions](#actions)
  - [Preconditions and Effects](#preconditions-and-effects)
  - [World State](#world-state)
  - [Goals](#goals)
  - [Cost](#cost)
- [Variables and Lifted Planning](#variables-and-lifted-planning)
  - [Parameterized Actions](#parameterized-actions)
  - [Fact-Based World State](#fact-based-world-state)
  - [Grounding vs. Lifted Search](#grounding-vs-lifted-search)
  - [Lifted Planning in Practice](#lifted-planning-in-practice)
- [The GOAP Planner](#the-goap-planner)
  - [Planning Algorithm](#planning-algorithm)
  - [Search Process](#search-process)
  - [Planning Tree](#planning-tree)
- [Integration with Finite State Machines](#integration-with-finite-state-machines)
- [Implementation Architecture](#implementation-architecture)
- [When to Use GOAP](#when-to-use-goap)
- [Advantages and Disadvantages](#advantages-and-disadvantages)
- [Practical Considerations](#practical-considerations)
- [References](#references)

## Introduction

Goal Oriented Action Planning (GOAP) is an artificial intelligence system designed for autonomous agents in game environments. It allows agents to dynamically plan sequences of actions to achieve specific goals based on the current state of the world and the agent itself. Unlike traditional Finite State Machines (FSMs), GOAP provides a flexible, modular approach to AI decision-making that scales well with complexity.

## What is GOAP?

GOAP is an AI planning system that:

1. **Takes a goal** as input (e.g., "make firewood", "defend base", "gather resources")
2. **Examines available actions** the agent can perform
3. **Plans a sequence of actions** that will transform the current world state into a state that satisfies the goal
4. **Selects the optimal plan** based on action costs
5. **Executes the plan** by performing actions in sequence

The key innovation is that **the same goal can result in different action sequences** depending on the current circumstances, making agent behavior more dynamic and realistic than hard-coded state transitions.

### Example

Consider a wood chopper agent with the goal "MakeFirewood" and three available actions:

- `ChopLog` - Turn a log into firewood (requires: `hasAxe = true`)
- `GetAxe` - Pick up an axe (requires: `axeAvailable = true`; effect: `hasAxe = true`)
- `CollectBranches` - Gather branches to make firewood (no requirements)

Note the two distinct state keys: `hasAxe` means the agent is *holding* an axe; `axeAvailable` means one exists in the world to pick up. Depending on the world state, GOAP will produce different plans:

```plaintext
Scenario 1: Agent holds no axe, but one is available in the world
  Plan: GetAxe → ChopLog → Goal satisfied

Scenario 2: No axe anywhere
  Plan: CollectBranches → Goal satisfied
```

## History and Origins

GOAP was popularized by **Jeff Orkin** in the mid-2000s during his work at Monolith Productions. It was notably used in the AI system for **F.E.A.R.** (First Encounter Assault Recon, 2005), where it enabled enemy soldiers to exhibit intelligent, adaptive behavior that impressed players and critics alike.

The technique draws from classical AI planning research, particularly:

- **STRIPS** (Stanford Research Institute Problem Solver, 1971) — see the companion [STRIPS reference](strips.md)
- **Backward chaining** planning algorithms
- **Heuristic search** methods like A*

Orkin's innovation was adapting these academic planning techniques for real-time game environments, balancing computational efficiency with behavioral expressiveness.

## Core Concepts

### Actions

An **action** is a discrete behavior or task that an agent can perform. Each action is self-contained and encapsulates:

- **Name/Type**: Identifier for the action (e.g., "MineOre", "AttackEnemy")
- **Preconditions**: Required world/agent state for the action to be viable
- **Effects**: Changes to world/agent state after the action completes
- **Cost**: Numeric weight representing expense/preference
- **Target**: (Optional) GameObject or location the action operates on
- **Duration**: How long the action takes to perform

#### Action Example

```plaintext
Action: MineOreAction
  Cost: 4
  Preconditions:
    - hasTool: true
    - hasOre: false
  Effects:
    - hasOre: true
  RequiresTarget: true (IronRock)
```

### Preconditions and Effects

**Preconditions** define the required state for an action to be executable. They answer: "What must be true before this action can run?"

**Effects** define the state changes that occur when an action completes successfully. They answer: "What will be true after this action completes?"

Both are typically represented as **key-value pairs**:

```plaintext
Preconditions: { "hasAmmo": true, "enemyInRange": true }
Effects: { "enemyDefeated": true, "hasAmmo": false }
```

#### Procedural Preconditions

Some preconditions cannot be evaluated with simple boolean checks. **Procedural preconditions** run code to determine viability:

```plaintext
CheckProceduralPrecondition(agent):
  // Find nearest valid target
  rocks = FindAllObjectsOfType(IronRock)
  nearest = FindClosest(rocks, agent.position)
  
  if nearest exists and nearest.distance < MAX_DISTANCE:
    this.target = nearest
    return true
  return false
```

Procedural preconditions allow dynamic world queries during planning, enabling context-aware behavior. They are the classic propositional workaround for object selection — the "which target?" decision happens in imperative code the planner cannot see. For the declarative alternative, see [Variables and Lifted Planning](#variables-and-lifted-planning).

### World State

The **world state** is a snapshot of all relevant information about the game world and the agent. It's represented as a collection of key-value pairs:

```plaintext
World State = {
  "hasAxe": false,
  "axeAvailable": true,
  "hasFirewood": false,
  "sunIsShining": true,
  "nearTree": false
}
```

During planning, the world state is **temporary and hypothetical**—the planner simulates how actions would change state without actually modifying the real game world. Only during execution are real state changes applied.

### Goals

A **goal** is the desired end state the agent wants to achieve. Goals are also expressed as key-value pairs representing the target world state:

```plaintext
Goal: "MakeFirewood"
  Desired State: { "hasFirewood": true }

Goal: "DefendBase"
  Desired State: { "baseUnderAttack": false }
```

Goals are typically selected **outside** of GOAP by higher-level AI systems (e.g., a goal selection behavior tree or utility system). GOAP's job is to determine **how** to achieve a given goal, not **which** goal to pursue.

### Cost

Each action has an associated **cost**—a numeric value representing how "expensive" or "undesirable" the action is. Lower costs are preferred.

Costs allow the planner to choose between multiple valid plans:

```plaintext
Action: GetAxe
  Cost: 2

Action: ChopLog
  Cost: 4

Action: CollectBranches
  Cost: 8

Plan A: GetAxe (2) + ChopLog (4) = Total Cost: 6
Plan B: CollectBranches (8) = Total Cost: 8

Selected Plan: A (lower cost)
```

Costs can be:

- **Static**: Fixed values assigned at design time
- **Dynamic**: Calculated at runtime based on context (distance, danger, resource availability)

## Variables and Lifted Planning

Everything above describes **propositional** GOAP: the world state is a fixed set of named keys, and actions can only reference those keys. That representation cannot express "chop *a mature tree*" — there is no way to talk about individual objects, only about pre-baked summary flags like `matureTreeNearby` that something outside the planner must keep up to date.

Classic GOAP works around this with [procedural preconditions](#procedural-preconditions) and target fields: imperative code scans the world, picks an object, and reports a boolean back to the planner. That keeps planning fast, but it hides real decision-making from the planner — it cannot reason about *which* tree to chop, compare plans that use different trees, or refer in a later step to "the tree chopped in step 2."

**Lifted planning** brings object selection inside the declarative model by adding variables to actions.

### Parameterized Actions

A lifted action is a **schema** with parameters. ([STRIPS](strips.md) called these *operators* and supported parameters from the start — game GOAP dropped them for speed.)

```plaintext
Action: ChopLog(?tree)
  Cost: 4
  Preconditions:
    - mature(?tree)      // only matching trees are candidates
    - hasAxe
  Effects:
    - add: log(?tree), felled(?tree)
    - remove: mature(?tree)
```

`?tree` is a variable. The planner — not external targeting code — decides what it refers to, and the chosen binding becomes part of the plan: a plan step is the **instantiated** action `ChopLog(oak3)`. That instantiation both records the decision and communicates it to later steps, because the effect `log(oak3)` enters the projected world state where subsequent actions can match it.

### Fact-Based World State

Variables require a richer world state than boolean key-value pairs. Lifted planners represent state as a set of **ground facts** — predicates applied to specific objects:

```plaintext
World State = {
  mature(oak3),
  mature(birch7),
  sapling(pine1),
  axeAvailable,
  at(agent, camp)
}
```

A propositional key like `hasAxe: true` is just the degenerate case: a zero-argument fact that is either present or absent.

### Grounding vs. Lifted Search

There are two standard ways to integrate variables into the planner's search:

| | Grounding | Lifted search |
|---|---|---|
| **Idea** | Instantiate every schema against every compatible object up front (`ChopLog(oak3)`, `ChopLog(birch7)`, …), then plan propositionally | Keep variables symbolic during search; bind them by **unification** when preconditions are matched against facts |
| **Planner complexity** | Unchanged — existing propositional machinery works on the ground actions | Higher — needs substitutions, binding propagation, and backtracking over alternative bindings |
| **Scaling** | Ground action count is combinatorial in objects × parameters; needs aggressive pruning | Explores only the bindings the search actually reaches |
| **Typically used by** | Classical GraphPlan, most PDDL planners | Prolog-style backward chainers, partial-order planners (e.g., UCPOP) |

Hybrids are common: ground *lazily* during search, using unification against the current facts to enumerate only viable bindings instead of all combinations.

### Lifted Planning in Practice

In lifted search, matching a precondition is a **unification** problem: `mature(?tree)` unifies with the fact `mature(oak3)` under the binding `{ ?tree ↦ oak3 }`, and that binding immediately propagates to every other occurrence of `?tree` in the action and the rest of the plan branch. Multiple matching facts (`mature(birch7)` also unifies) create **choice points** the planner may backtrack over if a branch fails or proves too expensive.

The mechanics — terms, substitutions, most general unifiers, the algorithm itself, and how it drives precondition matching and goal regression — are covered in the companion reference: **[Unification](unification.md)**.

## The GOAP Planner

The **GOAP Planner** is the core algorithm that constructs action sequences. It takes:

**Inputs:**

- Current world state
- Available actions
- Goal state

**Outputs:**

- Ordered sequence of actions that transforms current state into goal state
- Or `null` if no plan is possible

### Planning Algorithm

Planning is a search problem, and GOAP implementations differ in which direction they search:

- **Backward (regressive) search** — Orkin's original F.E.A.R. approach. Start from the goal state and apply actions in reverse, treating unmet preconditions as sub-goals, until the chain grounds out in the current state.
- **Forward search** — common in tutorials and simpler implementations. Start from the current state and apply whichever actions are executable until a state satisfies the goal.
- **Other strategies** — planners built on classical AI techniques (e.g., GraphPlan's forward graph expansion followed by backward solution extraction) trade memory for speed on larger problems.

Whichever direction is used, **A\*** is the standard search algorithm: nodes are world states, edges are actions weighted by cost, and a heuristic (typically the number of goal conditions still unsatisfied) guides the search. Because A\* always expands the lowest-estimated-cost path first, the first complete plan it finds is the optimal one — there is no need to enumerate every possible plan and compare.

The classic backward-chaining process:

1. **Start from the goal**: Begin with the desired goal state
2. **Work backward**: Find actions whose effects satisfy (part of) the goal
3. **Evaluate preconditions**: Check if each action's preconditions are met by the current state
4. **Recurse**: If not, treat unmet preconditions as sub-goals and repeat
5. **Ground out**: A branch completes when all remaining preconditions already hold in the current state
6. **Reverse**: The discovered chain is reversed to produce the execution order (actions are found goal-first but must run current-state-first)

### Search Process

Here's a step-by-step example of the planning process. (For clarity, this walkthrough explores every path exhaustively and compares at the end; a real A\* search would expand the cheapest branch first and stop at the first complete plan.)

```plaintext
Goal: "hasFirewood": true
Current State: { "hasAxe": false, "axeAvailable": true }

Step 1: Which actions have effect "hasFirewood": true?
  → ChopLog (requires "hasAxe": true)
  → CollectBranches (no requirements)

Step 2: Evaluate ChopLog
  - Effect matches goal ✓
  - Precondition "hasAxe": true not met ✗
  - Add to plan, treat precondition as new sub-goal

Step 3: Which actions have effect "hasAxe": true?
  → GetAxe (requires "axeAvailable": true)

Step 4: Evaluate GetAxe
  - Effect satisfies ChopLog's precondition ✓
  - Precondition "axeAvailable": true is met ✓
  - Add to plan

Step 5: Complete plan found
  Path: GetAxe → ChopLog
  Total Cost: 2 + 4 = 6

Step 6: Evaluate CollectBranches (alternative path)
  - Effect matches goal ✓
  - No preconditions, can run immediately ✓
  - Complete plan found
  Path: CollectBranches
  Total Cost: 8

Step 7: Select lowest cost plan
  → GetAxe → ChopLog (cost: 6)
```

### Planning Tree

The planner builds a **tree structure** of possible action sequences:

```mermaid
graph TB
    Goal["🎯 Goal: hasFirewood = true"]
    
    ChopLog["ChopLog<br/>cost: 4<br/>requires: hasAxe"]
    CollectBranches["CollectBranches<br/>cost: 8<br/>no requirements ✓"]
    
    GetAxe["GetAxe<br/>cost: 2<br/>requires: axeAvailable ✓"]
    
    Path1["Path 1: GetAxe → ChopLog<br/>Total Cost: 6<br/>✅ SELECTED"]
    Path2["Path 2: CollectBranches<br/>Total Cost: 8"]
    
    Goal --> ChopLog
    Goal --> CollectBranches
    ChopLog --> GetAxe
    
    GetAxe -.-> Path1
    CollectBranches -.-> Path2
    
    style Goal stroke:#0077cc,stroke-width:3px
    style Path1 stroke:#28a745,stroke-width:3px
    style Path2 stroke:#ffc107,stroke-width:2px
    style GetAxe stroke:#28a745,stroke-width:2px
    style ChopLog stroke:#28a745,stroke-width:2px
    style CollectBranches stroke:#ffc107,stroke-width:2px
```

**Final Paths:**

- **Path 1**: GetAxe → ChopLog (total: 6) ← **SELECTED** (lowest cost)
- **Path 2**: CollectBranches (total: 8)

The tree explores all viable paths and prunes impossible branches (where preconditions cannot be satisfied).

## Integration with Finite State Machines

While GOAP handles **planning**, something still has to **execute** the resulting action queue — managing movement, timing, and failure. A common pattern (popularized by Brent Owens' Unity tutorial) is a small three-state FSM; behavior trees or custom executors work equally well:

```mermaid
stateDiagram-v2
    [*] --> Idle
    
    Idle --> Idle: No goal / Planning failed
    Idle --> MoveTo: Plan found
    Idle --> PerformAction: Plan found (no movement needed)
    
    MoveTo --> PerformAction: Target reached
    MoveTo --> Idle: Movement failed / Target unreachable
    
    PerformAction --> MoveTo: More actions (requires movement)
    PerformAction --> PerformAction: More actions (no movement)
    PerformAction --> Idle: All actions complete / Action failed
    PerformAction --> [*]: Goal achieved
    
    note right of Idle
        Get new goal
        Run GOAP planner
        Receive action queue
    end note
    
    note right of MoveTo
        Move agent to target
        Uses pathfinding
        Checks if in range
    end note
    
    note right of PerformAction
        Execute current action
        Update world state
        Pop action from queue
    end note
```

### State Descriptions

**IDLE State:**

- Agent selects a goal (via separate goal-selection system)
- Passes goal to GOAP planner along with current world state
- Receives action queue or failure
- Transitions to first action

**MOVE TO State:**

- Checks if current action requires proximity to a target
- If yes: moves agent to target location
- If no: skips to PERFORM ACTION
- Uses pathfinding/navigation systems

**PERFORM ACTION State:**

- Executes the current action
- Action may complete instantly or over multiple frames
- Updates real world state with action's effects
- Pops action from queue
- Transitions to next action or back to IDLE

### Replanning

If an action fails during execution (e.g., target destroyed, precondition invalidated), the agent should:

1. Clear the current plan
2. Return to IDLE state
3. Replan with updated world state

This allows dynamic adaptation to changing circumstances.

## Implementation Architecture

As a concrete reference point, here is the class layout from Brent Owens' Unity tutorial (see [References](#references)). This is one well-known implementation, not a canonical architecture — real systems vary widely:

### Core Components

1. **GoapAction** (base class for all actions)
   - Stores preconditions, effects, cost
   - Implements `checkProceduralPrecondition()`
   - Implements `perform()` (execution logic)
   - Implements `requiresInRange()`, `isDone()`

2. **GoapPlanner**
   - Implements planning algorithm
   - Builds action trees
   - Finds optimal paths
   - Returns action queue

3. **GoapAgent**
   - Maintains current world state
   - Owns available actions
   - Interfaces with FSM
   - Executes planned actions

4. **FSM / FSMState**
   - Manages Idle, MoveTo, PerformAction states
   - Drives agent through action execution
   - Handles transitions

5. **IGoap Interface**
   - Defines callbacks for:
     - `getWorldState()` - Provides current state
     - `createGoalState()` - Defines goal
     - `planFound()` - Receives plan
     - `planFailed()` - Handles failure
     - `actionFinished()` - Confirms completion

### Data Structures

**Preconditions and Effects:**

```csharp
// C# example (Owens tutorial uses HashSet<KeyValuePair<string, object>>;
// a Dictionary<string, object> is the more natural structure and
// prevents duplicate keys)
Dictionary<string, object> preconditions;
Dictionary<string, object> effects;
```

**World State:**

```csharp
// Dictionary/Map of state keys to values
Dictionary<string, object> worldState;
```

**Action Queue:**

```csharp
// Ordered list of actions to execute
Queue<GoapAction> actionQueue;
```

## When to Use GOAP

### Good Use Cases

✅ **Complex agent behaviors** with many possible actions and interactions
✅ **Dynamic environments** where optimal behavior changes based on context
✅ **Emergent gameplay** where you want agents to "figure out" solutions
✅ **Multiple valid strategies** for achieving the same goal
✅ **Scaling agent complexity** without exponential FSM growth
✅ **Modular AI development** where actions can be added/removed easily

### Poor Use Cases

❌ **Simple, predictable behaviors** (e.g., patrol, flee)
❌ **Real-time critical systems** with very tight performance budgets
❌ **Highly reactive AI** that needs instant responses (use behavior trees or utility AI instead)
❌ **One or two actions per agent** (overkill)

### Example Scenarios

**Perfect for GOAP:**

- RTS unit AI (gather, build, attack, defend)
- NPCs in simulation games (Sims, Rimworld)
- Enemy squads with tactical options
- Survival game AI (hunt, gather, craft, build shelter)

**Not ideal for GOAP:**

- Simple enemy patrol loops
- Instant reflex actions (dodging, blocking)
- Single-purpose agents (e.g., "always chase player")

## Advantages and Disadvantages

### Advantages

✅ **Modularity**: Actions are independent; adding new behaviors doesn't break existing ones
✅ **Maintainability**: No complex web of state transitions to manage
✅ **Emergent Behavior**: Agents can discover novel solutions to problems
✅ **Designer-Friendly**: Actions can be added/removed without code changes (if data-driven)
✅ **Scalability**: Handles dozens of actions better than FSMs
✅ **Context-Aware**: Same goal produces different behaviors based on circumstances
✅ **Testability**: Actions can be unit tested in isolation

### Disadvantages

❌ **Performance**: Planning can be expensive for large action sets (dozens of actions)
❌ **Complexity**: More complex to implement than simple FSMs
❌ **Debugging**: Harder to debug emergent behavior and understand "why" an agent chose a plan
❌ **Tuning**: Requires careful cost balancing to achieve desired behaviors
❌ **Delayed Response**: Planning takes time; not suitable for instant reactions
❌ **Predictability**: Emergent behavior may surprise designers (good or bad)

## Practical Considerations

### Performance Optimization

1. **Limit Action Count**: Keep available actions per agent reasonable (< 20-30)
2. **Async Planning**: Run planner on background threads or coroutines
3. **Caching**: Cache plans for common situations
4. **Satisficing Search**: For non-critical agents, a greedy or depth-first search that returns the first valid plan is cheaper than an optimal search (note: with proper A\*, the first complete plan found is already optimal, so this shortcut only applies to simpler search strategies)
5. **Action Filtering**: Pre-filter obviously invalid actions before planning

### Design Best Practices

1. **Keep Actions Atomic**: Each action should do one thing well
2. **Balance Costs**: Test extensively to ensure cost values produce desired behavior
3. **Provide Fallbacks**: Always include low-cost "backup" actions that work in any state
4. **Document State Keys**: Maintain a clear list of all world state keys and their meanings
5. **Visualize Plans**: Create debug tools to visualize planned action sequences
6. **Test Edge Cases**: What happens when all actions are invalid? Plan accordingly.

### Common Pitfalls

⚠️ **Infinite Loops**: Ensure action effects actually progress toward goals
⚠️ **Unsatisfiable Goals**: Always check if planner returns null and handle gracefully
⚠️ **Stale State**: Update world state frequently; stale data leads to invalid plans
⚠️ **Cost Imbalance**: Poorly balanced costs lead to suboptimal or nonsensical behavior
⚠️ **Over-Planning**: Don't plan too far ahead in dynamic environments; replan often

### Advanced Techniques

**Dynamic Costs:**

```plaintext
Action: AttackEnemy
  Base Cost: 5
  Runtime Cost: baseCost + (distanceToTarget * 0.1) + (enemyStrength * 2)
```

**Conditional Effects:**

```plaintext
Action: SearchContainer
  Preconditions: { containerUnopened: true }
  Effects: 
    { containerOpened: true }
    { hasLoot: true } (50% chance, handled in perform())
```

**Action Blacklisting:**
During execution, temporarily remove failed actions from available set to force alternative strategies.

**Multi-Agent Coordination:**
Share world state keys between agents (e.g., "teamNeedsHealer", "resourceDepleted") to enable emergent cooperation.

## References

### Academic Sources

- **STRIPS**: Fikes, R. E., & Nilsson, N. J. (1971). "STRIPS: A new approach to the application of theorem proving to problem solving." *Artificial Intelligence*, 2(3-4), 189-208.

### Industry Sources

- **Jeff Orkin's Work**: Orkin, J. (2004). "Applying Goal-Oriented Action Planning to Games." *AI Game Programming Wisdom 2*. [The canonical practical GOAP reference]
- **F.E.A.R. Postmortem**: Orkin, J. (2006). "Three States and a Plan: The A.I. of F.E.A.R." *Game Developers Conference*.
- **Practical Tutorial**: Orkin, J. (2006). "Goal-Oriented Action Planning (GOAP)" [Online article, MIT Media Lab]

### Community Resources

- Brent Owens (2014). "Goal Oriented Action Planning for a Smarter AI." *Envato Tuts+*. [Tutorial with Unity implementation]
- Various GDC talks on GOAP implementations in commercial games

### Open Source Implementations

- **Unity GOAP Example**: github.com/sploreg/goap (C# implementation by Brent Owens)
- **GOAP for Godot**: Community implementations available
- **JavaScript GOAP**: Multiple libraries available for web-based games
