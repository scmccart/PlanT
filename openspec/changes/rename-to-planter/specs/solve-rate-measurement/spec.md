# Spec Delta

## MODIFIED Requirements

### Requirement: Worlds and goal pools are shared data
The repository SHALL hold a set of hand-written worlds at its root, outside any language folder. Each world SHALL be one Planter language text holding the start facts, the operators, and a goal pool. The pool SHALL be the text's named goals, each with exactly one condition, and no variable name SHALL appear in more than one of them. The measured goals of a world SHALL be every combination of one, two, or three pool conditions.

#### Scenario: Measured goals of a pool
- **WHEN** a world's pool holds four conditions
- **THEN** the world has 14 measured goals: 4 of one condition, 6 of two, and 4 of three

#### Scenario: Pool goal with two conditions
- **WHEN** a world's text holds a named goal with two conditions
- **THEN** the world is rejected with a message naming the world and that goal

#### Scenario: Variable shared between pool goals
- **WHEN** two named goals in one world both use the variable `?t`
- **THEN** the world is rejected with a message naming the world and the variable

#### Scenario: Worlds live outside any language folder
- **WHEN** the repository layout is inspected
- **THEN** the worlds and the document describing their format are at the repository root, and no language folder holds a copy
