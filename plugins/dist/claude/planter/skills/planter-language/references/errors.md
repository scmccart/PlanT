# Planter load errors

Every load error carries a **kind** from a fixed list of 28, a 1-based **line**, and a 1-based
**column** (counted in Unicode code points). The kinds and positions are the same in every port;
the message wording is not, so go by the kind. This list is for Planter 0.4.0, plus five kinds of later
releases: `invalidLimit`, `limitKeyNotInPattern`, and `limitVariableShared`, which come with the
`limit` clause, and `expressionNotAllowed` and `unboundNumericVariable`, which come with comparisons
and sums. The authoritative table is in the
[language design](https://github.com/scmccart/Planter/blob/main/docs/designs/language.md#error-kinds).

- **Syntax** kinds stop the load at the first one. Only that error is reported, so fixing it may
  reveal the next one.
- **Semantic** kinds are checked only once the syntax is clean, and all of them are reported
  together, sorted by line, column, and then kind name.

Each entry gives what the kind means, the usual cause, a failing example (with the error it
reports), and the fix.

| Kind | Phase | Position |
|---|---|---|
| [`unexpectedCharacter`](#unexpectedcharacter) | Syntax | The code point |
| [`unexpectedToken`](#unexpectedtoken) | Syntax | The token's first code point |
| [`unexpectedEndOfText`](#unexpectedendoftext) | Syntax | The end of the text |
| [`unterminatedString`](#unterminatedstring) | Syntax | The opening quote |
| [`invalidEscape`](#invalidescape) | Syntax | The backslash |
| [`blankString`](#blankstring) | Syntax | The opening quote |
| [`malformedNumber`](#malformednumber) | Syntax | The number's first code point |
| [`integerOutOfRange`](#integeroutofrange) | Syntax | The literal's first code point |
| [`numberOutOfRange`](#numberoutofrange) | Syntax | The literal's first code point |
| [`reservedWord`](#reservedword) | Syntax | The word, or a variable's `?` |
| [`rulesNotSupported`](#rulesnotsupported) | Syntax | The `:` |
| [`nestedTerm`](#nestedterm) | Syntax | The inner `(` |
| [`emptyArguments`](#emptyarguments) | Syntax | The `)` |
| [`nonGroundFact`](#nongroundfact) | Syntax | The fact's first variable |
| [`parameterNotVariable`](#parameternotvariable) | Syntax | That token |
| [`duplicateSection`](#duplicatesection) | Syntax | The second occurrence |
| [`invalidCost`](#invalidcost) | Syntax | The literal's first code point |
| [`invalidLimit`](#invalidlimit) | Syntax | The number's first code point |
| [`expressionNotAllowed`](#expressionnotallowed) | Syntax | The sign |
| [`unnamedGoal`](#unnamedgoal) | Semantic | The goal's `?-` |
| [`duplicateGoalName`](#duplicategoalname) | Semantic | The later goal's name |
| [`unboundEffectVariable`](#unboundeffectvariable) | Semantic | The operator's name |
| [`duplicateSchemaSignature`](#duplicateschemasignature) | Semantic | The later operator's name |
| [`unusedParameter`](#unusedparameter) | Semantic | The operator's name |
| [`unbindableParameter`](#unbindableparameter) | Semantic | The operator's name |
| [`unboundNumericVariable`](#unboundnumericvariable) | Semantic | The operator's or goal's name, or the `?-` of an unnamed goal |
| [`limitKeyNotInPattern`](#limitkeynotinpattern) | Semantic | The word `limit` |
| [`limitVariableShared`](#limitvariableshared) | Semantic | The word `limit` |

## Syntax kinds

### `unexpectedCharacter`

**Means:** a code point that cannot begin any token, or a lone `-`, `?`, `:`, or `/`.

**Usual cause:** Prolog or other syntax Planter doesn't have: `_`, `;`, `%` comments, `[` lists,
`\+`, `=`; a non-ASCII letter in a name (`café`); a `?` with a space after it; a pasted no-break
space.

```plant fails=unexpectedCharacter@1:11
at(robot, _).
```

**Fix:** name the variable, use `//` comments, keep names ASCII, and replace operators like `;`
with separate clauses. A fact can't hold a variable, so here use a constant:

```plant
at(robot, dock).
```

### `unexpectedToken`

**Means:** a valid token in a place the grammar doesn't accept it.

**Usual cause:** a missing comma between arguments or terms, a missing period between clauses, a
`.` inside an argument list, or a stray word after a goal.

```plant fails=unexpectedToken@1:10
at(robot dock).
```

**Fix:** put the missing comma or period back:

```plant
at(robot, dock).
```

A missing period between two operators often shows up at the next `operator` word, since the
first operator's last section has ended and a section word or `.` was expected:

```plant fails=unexpectedToken@3:1
operator Wait
    adds rested
operator Sleep
    needs rested
    adds slept.
```

### `unexpectedEndOfText`

**Means:** the text ends where a token is still required.

**Usual cause:** the last clause has no period, or the file was cut off mid-clause.

```plant fails=unexpectedEndOfText@4:1
mature(oak3).

?- mature(oak3)
```

**Fix:** end the clause with `.`:

```plant
mature(oak3).

?- mature(oak3).
```

### `unterminatedString`

**Means:** a line feed or the end of the text came before a string's closing quote.

**Usual cause:** a missing closing `"`, a string split over two lines (use `\n` for a line break
in the value), or an escaped quote `\"` at the end where a plain `"` was meant.

```plant fails=unterminatedString@1:11
name(dog, "Old Tom).
```

**Fix:** close the string on the line it opens on:

```plant
name(dog, "Old Tom").
```

### `invalidEscape`

**Means:** a `\` followed by anything other than `"`, `\`, or `n`.

**Usual cause:** `\t`, `\r`, `\u…`, or a Windows path with single backslashes.

```plant fails=invalidEscape@1:17
path(config, "C:\temp").
```

**Fix:** double the backslash (`\\`), or use one of the three escapes. A tab can be written
literally inside the quotes.

```plant
path(config, "C:\\temp").
```

### `blankString`

**Means:** a string whose value is empty or only whitespace (checked after escapes, so `"\n"` and
`" "` are blank).

**Usual cause:** using `""` as "no value". The language has no blank string constant.

```plant fails=blankString@1:15
nickname(ann, "").
```

**Fix:** leave the fact out (absent is false), or use a real value or a separate predicate:

```plant
noNickname(ann).
```

### `malformedNumber`

**Means:** a number directly followed by an ASCII letter or `_`.

**Usual cause:** an identifier that starts with a digit (`3rd`, `2b`), a unit stuck to a number
(`10kg`), or an incomplete exponent (`2E`).

```plant fails=malformedNumber@1:12
place(ann, 3rd).
```

**Fix:** identifiers start with a letter; otherwise quote the text or split the number out:

```plant
place(ann, third).
place(bob, "3rd").
weight(crate, 10, kg).
```

### `integerOutOfRange`

**Means:** an integer literal (no `.` and no exponent) outside 64 signed bits,
-9223372036854775808 to 9223372036854775807.

**Usual cause:** an ID or hash written as a number.

```plant fails=integerOutOfRange@1:13
serial(box, 18446744073709551616).
```

**Fix:** write it as a quoted string, which keeps every digit:

```plant
serial(box, "18446744073709551616").
```

### `numberOutOfRange`

**Means:** a double literal that converts to infinity (beyond about `1.8E308`).

**Usual cause:** using a huge number as "infinite". Underflow (`1E-400`) is not an error; it
becomes 0.

```plant fails=numberOutOfRange@1:16
distance(a, b, 1E309).
```

**Fix:** use a value in range, or model "unreachable" by leaving the fact out:

```plant
distance(a, b, 1E300).
```

### `reservedWord`

**Means:** one of `operator`, `cost`, `needs`, `adds`, `drops`, `limit`, `per`, `true`, `false` where a
functor, operator name, goal name, or variable name is required, or any of them but `true` and `false`
as an argument.

**Usual cause:** a predicate or argument named `cost` or `needs`; a variable named `?cost`; a
missing period, so the next clause's word lands inside the previous clause. A file written for 0.4.0
that uses `limit` or `per` as a name fails this way in later releases.

```plant fails=reservedWord@1:13
label(item, cost).
```

**Fix:** quote it as a string, or rename it:

```plant
label(item, "cost").
label(price, itemCost).
```

### `rulesNotSupported`

**Means:** `:-` outside a string or comment. Planter has no rules; `:-` is reserved for a possible
future rule form.

**Usual cause:** a Prolog rule.

```plant fails=rulesNotSupported@1:13
canChop(?t) :- mature(?t), hasAxe.
```

**Fix:** move the rule body into the `needs` of the operators that rely on it, or have the host
compute the derived facts and list them:

```plant
mature(oak3).
hasAxe.

operator ChopLog(?t)
    needs mature(?t), hasAxe
    adds log(?t).

?- log(oak3).
```

### `nestedTerm`

**Means:** `(` directly after an argument. Terms are flat; an argument is never a term.

**Usual cause:** a Prolog compound inside a term, such as `at(robot, room(lab))`.

```plant fails=nestedTerm@1:15
at(robot, room(lab)).
```

**Fix:** flatten it into more arguments or a separate fact:

```plant
at(robot, lab).
room(lab).
```

### `emptyArguments`

**Means:** `()` after a functor or an operator name.

**Usual cause:** writing a zero-argument predicate or operator like a function call.

```plant fails=emptyArguments@1:8
hasAxe().
```

**Fix:** drop the parentheses. A zero-argument term is its bare functor, and an operator with no
parameters has no list:

```plant
hasAxe.

operator Wait
    needs hasAxe.
```

### `nonGroundFact`

**Means:** a fact clause that contains a variable. Raised at the clause's period, positioned at
the first variable. Facts must be ground.

**Usual cause:** a goal written without its `?-`, an operator effect written as a fact, or an
attempt at a general statement ("every tree is mature").

```plant fails=nonGroundFact@1:8
mature(?tree).
```

**Fix:** list each ground instance, or make it a goal if it was meant as one:

```plant
mature(oak3).
mature(birch7).

?- mature(?tree).
```

### `parameterNotVariable`

**Means:** an operator parameter that is an identifier, reserved word, number, or string.
Parameters must be variables.

**Usual cause:** a missing `?`, or trying to fix an operator to one constant.

```plant fails=parameterNotVariable@1:15
operator Chop(tree)
    needs mature(tree)
    adds log(tree).
```

**Fix:** add the `?`, or drop the parameter and use the constant in the sections:

```plant
operator Chop(?tree)
    needs mature(?tree)
    adds log(?tree).
```

### `duplicateSection`

**Means:** a section word (`cost`, `needs`, `adds`, `drops`) used twice in one operator.

**Usual cause:** two `needs` lines instead of one comma-separated list.

```plant fails=duplicateSection@3:5
operator ChopLog(?tree)
    needs mature(?tree)
    needs hasAxe
    adds log(?tree).
```

**Fix:** merge them into one section:

```plant
operator ChopLog(?tree)
    needs mature(?tree), hasAxe
    adds log(?tree).
```

### `invalidCost`

**Means:** a cost literal whose value is negative. `-0` and `-0.0` are cost 0 and are fine.

**Usual cause:** using a negative cost as a reward. The search assumes costs are non-negative.

```plant fails=invalidCost@1:20
operator Rest cost -1
    adds rested.
```

**Fix:** use a cost of 0 or more. Make the preferred route cheaper rather than another route
negative:

```plant
operator Rest cost 0
    adds rested.
```

### `invalidLimit`

**Means:** a limit's count that is not a whole number from 1 to 2147483647. `1.0` and `1E0` are not
accepted either.

**Usual cause:** `limit 0` to say that something never happens.

```plant fails=invalidLimit@1:7
limit 0 broken(?thing).
```

**Fix:** use a count of 1 or more. To say that a fact is never true, leave out every operator that adds
it: a fact that nothing supplies is false.

```plant
limit 1 at(robot, ?place).
```

### `expressionNotAllowed`

**Means:** a `+` or `-` directly after a variable or a number in an argument list that is not in `adds`.
A sum may stand only as an argument in `adds` and on either side of a comparison.

**Usual cause:** computing where the operator should match: a sum in a `needs` term, in `drops`, in a
fact, or in a goal's term.

```plant fails=expressionNotAllowed@2:19
operator Reload(?n)
    needs ammo(?n - 1)
    adds ammo(?n).
```

**Fix:** match the number that is there, and compute in `adds`:

```plant
operator Reload
    needs ammo(?a)
    adds ammo(?a + 1)
    drops ammo(?a).
```

To test a number against a sum, bind both to variables and compare them: `needs hp(?e, ?h), armor(?x),
?h - 3 <= ?x`. In a fact, write the result: `ammo(2)`, not `ammo(3 - 1)`.

## Semantic kinds

These are reported together. A fixed file reports none of them.

### `unnamedGoal`

**Means:** an anonymous goal (`?- …`) in a file with two or more goals. Reported at each anonymous
goal's `?-`.

**Usual cause:** adding a second goal to a file that had one unnamed goal.

```plant fails=unnamedGoal@3:1
log(oak3).

?- log(oak3).
?- log(birch7).
```

**Fix:** name every goal, with distinct names:

```plant
log(oak3).

oak ?- log(oak3).
birch ?- log(birch7).
```

### `duplicateGoalName`

**Means:** a goal name already used by an earlier goal. Reported at each later goal's name.

**Usual cause:** a copied goal line whose name wasn't changed.

```plant fails=duplicateGoalName@4:1
log(oak3).

chop ?- log(oak3).
chop ?- log(birch7).
```

**Fix:** give each goal its own name:

```plant
log(oak3).

chopOak ?- log(oak3).
chopBirch ?- log(birch7).
```

### `unboundEffectVariable`

**Means:** a variable in `adds` or `drops` that is neither a parameter nor in any `needs` term.
The planner would have no way to give it a value. Reported at the operator's name; two such
variables in one operator give one error.

**Usual cause:** forgetting to list a variable as a parameter, or a typo in a variable name
(`?form` for `?from`).

```plant fails=unboundEffectVariable@1:10
operator Move(?from)
    needs at(?from)
    adds at(?to)
    drops at(?from).
```

**Fix:** make it a parameter, or bind it in `needs`. Here both: `?to` is a parameter, and
`connected(?from, ?to)` limits it to real moves:

```plant
operator Move(?from, ?to)
    needs at(?from), connected(?from, ?to)
    adds at(?to)
    drops at(?from).
```

### `duplicateSchemaSignature`

**Means:** an operator with the same name and the same number of parameters as an earlier one.
Reported at each later operator's name. Same name with a different count is a legal overload.

**Usual cause:** two variants of an action given one name.

```plant fails=duplicateSchemaSignature@5:10
operator Open(?door)
    needs closed(?door), hasKey(?door)
    adds open(?door).

operator Open(?door)
    needs closed(?door), crowbar
    adds open(?door), broken(?door).
```

**Fix:** give each variant its own name:

```plant
operator Unlock(?door)
    needs closed(?door), hasKey(?door)
    adds open(?door).

operator Force(?door)
    needs closed(?door), crowbar
    adds open(?door), broken(?door).
```

### `unusedParameter`

**Means:** a parameter in no precondition and no effect. Reported at the operator's name.

**Usual cause:** a leftover parameter after editing the sections, or a parameter that was meant to
appear in a term but was misspelled.

A parameter that appears nowhere also has no way to be bound, so it is **always reported as
`unbindableParameter` too**, at the same position. That kind sorts first by name, so the first
error is `unbindableParameter`, followed by `unusedParameter`:

```plant fails=unbindableParameter@1:10
operator Wait(?minutes)
    adds rested.
```

**Fix:** remove the parameter, or use it in `needs` or `adds`:

```plant
operator Wait
    adds rested.
```

### `unbindableParameter`

**Means:** a parameter in no precondition and no add effect. Regression binds parameters through
`adds` (matching a goal) and `needs` (matching facts), so a parameter in neither, even one used in
`drops`, can never get a value. Reported at the operator's name.

**Usual cause:** a parameter used only in `drops`, such as an operator that clears something
without checking it was there.

```plant fails=unbindableParameter@1:10
operator Clean(?room)
    drops dirty(?room).
```

**Fix:** require what you drop, which is almost always the intent, or use the parameter in
`adds`:

```plant
operator Clean(?room)
    needs dirty(?room)
    adds clean(?room)
    drops dirty(?room).
```

### `unboundNumericVariable`

**Means:** a variable in a comparison or a sum that is in no `needs` term of the operator, or in no term
of the goal. The planner can compare and compute only with a number that a fact gives. Reported at the
operator's or goal's name, once for each variable.

**Usual cause:** a comparison without the fact it is about. A parameter is not enough: it can be left
without a value.

```plant fails=unboundNumericVariable@1:10
operator Shoot(?e)
    needs hp(?e, ?h), ?a >= 1
    adds hp(?e, ?h - 3)
    drops hp(?e, ?h).
```

**Fix:** add the fact that holds the number:

```plant
operator Shoot(?e)
    needs hp(?e, ?h), ammo(?a), ?a >= 1
    adds hp(?e, ?h - 3), ammo(?a - 1)
    drops hp(?e, ?h), ammo(?a).
```

### `limitKeyNotInPattern`

**Means:** a variable after `per` that is missing from one of the limit's patterns. The planner counts
separately for each value of the key, so every fact it counts must have one. Reported at the word
`limit`.

**Usual cause:** a pattern without the key, such as a flag, listed beside patterns that have it.

```plant fails=limitKeyNotInPattern@1:1
limit 1 per ?item in(?item, ?room), handEmpty.
```

**Fix:** keep only patterns that have the key, or leave out `per` if the count is for all of them
together:

```plant
limit 1 per ?item in(?item, ?room), holding(?item).
limit 1 holding(?item), handEmpty.
```

### `limitVariableShared`

**Means:** a variable in two of the limit's patterns that is not in the key. It looks as if it links
the patterns, but only the key does that. Reported at the word `limit`.

**Usual cause:** a forgotten `per`.

```plant fails=limitVariableShared@1:1
limit 1 in(?item, ?room), on(?item, ?shelf).
```

**Fix:** put the variable after `per` if the count is for each of its values. If the patterns are to be
counted together whatever the values are, give the variables different names:

```plant
limit 1 per ?item in(?item, ?room), on(?item, ?shelf).
```
