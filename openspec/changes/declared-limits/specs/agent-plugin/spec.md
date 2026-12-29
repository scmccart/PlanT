# Spec Delta

## MODIFIED Requirements

### Requirement: The language skill teaches writing .plant files
The `plant-language` skill SHALL teach an agent to write a `.plant` file that loads. It SHALL cover the clause forms (facts, limits, operators with their parameters and sections, and named and anonymous goals), the lexical rules, the constraints that most often trip a writer, and the canonical layout. Its rules SHALL agree with the shared language design.

#### Scenario: Prolog habits
- **WHEN** an agent reaches for a Prolog rule (`:-`) or a nested term
- **THEN** the skill states that the language has neither and shows the PlanT way to model it

#### Scenario: A limit is a promise
- **WHEN** an agent adds a limit to a file
- **THEN** the skill states that the planner trusts it, shows how to check it against the operators, and says to leave it out when in doubt

#### Scenario: Unbound effect variable
- **WHEN** an agent writes an operator whose `adds` uses a variable that neither its parameters nor its `needs` bind
- **THEN** the skill states the rule the operator breaks and how to bind the variable

### Requirement: The language skill teaches fixing .plant files
The `plant-language` skill SHALL give every load error kind of the shared language design with a likely cause and a fix, and every lint `PLANT001`–`PLANT006` with what it reports and how to resolve or silence it.

#### Scenario: Fixing a load error
- **WHEN** an agent has a load error of kind `nonGroundFact` at a line and column
- **THEN** the skill tells it what that kind means and how to fix the clause

#### Scenario: Resolving a lint
- **WHEN** an agent sees `PLANT002` on an `adds` term
- **THEN** the skill explains that nothing reads the effect and gives the usual fixes
