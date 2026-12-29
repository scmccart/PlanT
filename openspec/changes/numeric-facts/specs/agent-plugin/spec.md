# Spec Delta

## ADDED Requirements

### Requirement: The skills teach comparing and changing numbers
The `plant-language` skill SHALL show where comparisons and sums may stand, that a changed number needs both a `drops` of the old fact and an `adds` of the new one, and what to write instead of the forms the language lacks. The `plant-embedding` skill SHALL say that `backward` refuses such a model.

#### Scenario: Forgetting to drop the old value
- **WHEN** an agent writes an operator that adds `hp(?e, ?h - 3)`
- **THEN** the skill tells it to drop `hp(?e, ?h)` as well, and offers `limit 1 per ?e hp(?e, ?h)` to catch the mistake

#### Scenario: A sum in the wrong place
- **WHEN** an agent has the load error `expressionNotAllowed`
- **THEN** the skill gives the rewrite with a variable and a comparison
