# Spec Delta

## ADDED Requirements

### Requirement: Symbols are never blank
Every implementation SHALL reject, at construction, a functor, a variable name, or a string constant that is blank. A symbol SHALL be blank when it is empty or when every code point in it has the Unicode White_Space property, and every implementation SHALL use that same definition for all three kinds of symbol. The rejection SHALL be the implementation's ordinary construction failure, and no blank symbol SHALL be obtainable through any public constructor or factory.

#### Scenario: Empty symbol
- **WHEN** a functor, a variable name, or a string constant is built from the empty string
- **THEN** construction fails

#### Scenario: Whitespace-only string constant
- **WHEN** a string constant is built from a string holding only spaces, tabs, or line breaks
- **THEN** construction fails in every implementation

#### Scenario: Non-ASCII whitespace
- **WHEN** a string constant is built from a single no-break space (U+00A0)
- **THEN** construction fails in every implementation

#### Scenario: A control character that is not whitespace
- **WHEN** a string constant is built from the single code point U+001C, which does not have the White_Space property
- **THEN** construction succeeds in every implementation

#### Scenario: Whitespace beside other text
- **WHEN** a string constant is built from `Old Tom` or from a string with leading or trailing spaces around other text
- **THEN** construction succeeds and the value is kept exactly as given

### Requirement: A variable name does not begin with the variable marker
Every implementation SHALL reject, at construction, a variable name whose first code point is `?`. The `?` SHALL be notation added when a variable is rendered and SHALL NOT be part of any variable's name. A `?` elsewhere in a name SHALL NOT be rejected by this rule.

#### Scenario: Name written with the marker
- **WHEN** a variable is built from the name `?tree`
- **THEN** construction fails with an error that identifies the leading `?` as the cause

#### Scenario: Name written without the marker
- **WHEN** a variable is built from the name `tree`
- **THEN** construction succeeds and the variable renders as `?tree`

#### Scenario: Marker inside a name
- **WHEN** a variable is built from the name `is?done`
- **THEN** construction succeeds

#### Scenario: Renamed copies are unaffected
- **WHEN** a term set holding the variable `tree` is standardized apart
- **THEN** the fresh copy is produced as before, and its name does not begin with `?`
