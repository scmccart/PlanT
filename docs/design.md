# Overview

We're building a planner that is a hybrid of GraphPlan and STRIPS.
- We'll use the STRIPS action format
- We'll use Prolog style Facts to represent world state and as the base for predicates. 
   - C# Tuples would fit this format well. 

# Inspirational Algorithms

## GraphPlan

It's built on a planning graph comprised of states, actions, and optionally mutexes. 

GraphPlan works in two phases,
- Graph Expansion (Forward Phase)
   1. Start with state S<sub>0</sub>
   2. All applicable actions (those with preconditions met in S<sub>0</sub>) are added to A<sub>0</sub>
   3. Actions in A<sub>0</sub> are applied to S<sub>0</sub> creating S<sub>1</sub>
   4. S<sub>1</sub> is checked for the goal conditions
    - If met we proceed to Solution Extraction
	- Else, we repeat Graph Expansion
- Solution Extraction (Backward Phase)
   1. Starts from the last State S<sub>n</sub>
   2. Selects actions that contributed to the goal state while avoiding mutual exclusions
   3. The state is unwound to S<sub>n-1</sub>
   4. The preconditions of the selected actions become the new goal state.
   5. Repeat until there are no unsatisfied preconditions. 

## STRIPS

STRIPS models the world using logical predicates and models actions with:
- Preconditions: What must be true before the action can be performed
- Add list: Facts that become true after the action is performed
- Delete list: Facts that become false after the action is performed

The algorithm in a nutshell,
1. Start with the initial state S<sub>0</sub>
2. While the goal is not satisfied
	1. Choose an action whose preconditions are met in the current state. 
	2. Apply the action creating S<sub>1</sub>
3. When the goal is met, the sequence of actions applied is the plan. 