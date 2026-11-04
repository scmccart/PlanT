## MODIFIED Requirements

### Requirement: Pattern queries enumerate matches with bindings
The system SHALL answer a pattern query by enumerating every matching fact together with the bindings that make it match, optionally extending a caller-supplied substitution. The bindings of a match SHALL compare by the same walked-resolution equality as any other substitution, so a host that deduplicates or caches by bindings gets the same membership and lookup answers in every implementation.

#### Scenario: Enumerate matches
- **WHEN** a state is queried with `mature(?tree)`
- **THEN** every `mature` fact is yielded with the binding for `?tree`

#### Scenario: Conjunctive accumulation
- **WHEN** a query is run with an existing substitution
- **THEN** only matches consistent with those bindings are yielded, and the bindings are extended

#### Scenario: Equal bindings deduplicate
- **WHEN** two query matches carry bindings that resolve every bound variable to the same value through differently shaped binding chains
- **THEN** their bindings compare equal and a set keyed by bindings holds one entry
