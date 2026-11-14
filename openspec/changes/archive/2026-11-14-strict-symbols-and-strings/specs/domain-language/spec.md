# Spec Delta

## MODIFIED Requirements

### Requirement: Quoted strings write any string constant
A double-quoted literal SHALL be a string constant whose value is the text between the quotes, with `\"` denoting a quote, `\\` denoting a backslash, and `\n` denoting a line feed; any other backslash sequence SHALL be a syntax error. A quoted literal SHALL close on the line it opens on: a line feed between the quotes SHALL be a syntax error positioned at the opening quote. A quoted literal and a bare identifier with the same text SHALL denote the same constant.

#### Scenario: String that looks like a number
- **WHEN** the fact `code(vault, "0042")` is loaded
- **THEN** its second argument is the string `0042`, not an integer

#### Scenario: String with a space
- **WHEN** the fact `name(guard, "Old Tom")` is loaded
- **THEN** its second argument is the string `Old Tom`

#### Scenario: Quoted and bare forms agree
- **WHEN** the facts `at(guard, lobby)` and `at(guard, "lobby")` are loaded
- **THEN** they are the same fact

#### Scenario: Escapes
- **WHEN** the literal `"say \"hi\" \\ bye"` is loaded
- **THEN** its value is `say "hi" \ bye`

#### Scenario: Line feed escape
- **WHEN** the literal `"Keep out.\nNo chopping."` is loaded
- **THEN** its value is `Keep out.`, a line feed, then `No chopping.`

#### Scenario: Unterminated string
- **WHEN** a quoted literal has no closing quote before the end of the text
- **THEN** loading fails with a syntax error positioned at the opening quote

#### Scenario: Line break inside a string
- **WHEN** a quoted literal has no closing quote before the end of its line, and a `"` appears on a later line
- **THEN** loading fails with the same kind of syntax error as an unterminated string, positioned at the opening quote

#### Scenario: Unknown escape
- **WHEN** a quoted literal contains `\t`
- **THEN** loading fails with a syntax error positioned at the backslash

#### Scenario: Blank string
- **WHEN** a quoted literal is empty or holds only code points from the language's fixed list of Unicode White_Space code points, such as a single no-break space (U+00A0) or a single `\n`
- **THEN** loading fails with a syntax error positioned at the opening quote, in every implementation

### Requirement: Writing produces canonical text that loads back equal
Writing SHALL take a document and return a text in a single documented canonical layout, identical in every implementation, such that loading the text yields a document equal to the one written. A string constant SHALL be written bare when it is an identifier that is not a reserved word and quoted otherwise. A line feed in a quoted string SHALL be written as `\n`, so that every written string closes on the line it opens on. A floating-point constant SHALL be written so that it loads back as a floating-point constant.

#### Scenario: Round trip
- **WHEN** a document is written and the text is loaded
- **THEN** the loaded document equals the original

#### Scenario: Quote only when needed
- **WHEN** a document holding the strings `lobby`, `Old Tom`, `0042`, and `true` is written
- **THEN** they appear as `lobby`, `"Old Tom"`, `"0042"`, and `"true"`

#### Scenario: String holding a line feed
- **WHEN** a document holding a string constant with a line feed in it is written
- **THEN** the string is written on one line with the line feed as `\n`, and it loads back equal

#### Scenario: Integral floating-point constant
- **WHEN** a document holding the floating-point constant 4 is written
- **THEN** it is written `4.0` and loads back as a floating-point constant, not an integer

#### Scenario: Writing is stable
- **WHEN** canonical text is loaded and written again
- **THEN** the second text is identical to the first

#### Scenario: Default cost omitted
- **WHEN** an operator with static cost 1 is written
- **THEN** its clause has no `cost` section

### Requirement: Unwritable documents fail as values
Writing SHALL return a failure value, and SHALL NOT raise an exception or panic, when a document holds something the language cannot express: a functor, variable, operator name, or goal name that is not an identifier or is a reserved word, a variable that is not in its authored form, or an operator whose cost is computed by the host. Every string constant SHALL have a written form.

#### Scenario: Functor with a space
- **WHEN** a document holding a fact whose functor is `has axe` is written
- **THEN** writing fails with an error naming the unwritable name

#### Scenario: Host cost function
- **WHEN** a document holding an operator with a host-computed cost is written
- **THEN** writing fails with an error naming that operator

#### Scenario: Blank string constant
- **WHEN** a host tries to build a document holding a string constant whose only character is a no-break space (U+00A0)
- **THEN** the string constant itself cannot be constructed in any implementation, so no such document reaches the writer and the writer has no error kind for it

#### Scenario: Any string constant is writable
- **WHEN** a document holding string constants with quotes, backslashes, line feeds, tabs, and non-ASCII text is written
- **THEN** writing succeeds and the text loads back equal
