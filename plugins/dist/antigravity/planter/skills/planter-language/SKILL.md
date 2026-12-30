---
name: planter-language
description: 'Invoke when writing, editing, reviewing or fixing a .plant file: a Planter planning domain and problem with facts, limits (limit, per), operator schemas (operator, cost, needs, adds, drops), comparisons and sums (?a >= 1, ?h - 3) and goals (?-). Also when asked to "write a planning domain", model a GOAP or STRIPS problem for Planter, turn Prolog-style rules or facts into Planter, explain or fix a Planter load error (nonGroundFact, unboundEffectVariable, unexpectedToken, expressionNotAllowed, rulesNotSupported, and the rest) at a line and column, or resolve a planter-language-server lint PLANT001, PLANT002, PLANT003, PLANT004, PLANT005 or PLANT006. Skip for embedding the planner in host code (planter-embedding) and for installing the language server (planter-lsp).'
---

# Writing Planter `.plant` files

A `.plant` file holds one planning domain and its problem: the **initial facts**, the **operators**
an agent can take, and the **goals** to plan for. Planter's planner reads it through a loader that
every port (.NET, Rust, TypeScript) implements identically: text in, a document or errors out.
This skill describes Planter 0.4.0, and marks what only later releases have: the `limit` clause, its two
reserved words, its three error kinds, and `PLANT006`; and comparisons and sums, with their two error
kinds.

It looks like Prolog, but it is not Prolog. There are no rules, no nested terms, and no negation, and
the only arithmetic is [comparing and adding numbers](#numbers-compare-and-change). Everything the
planner needs is spelled out as flat facts and operators.

## The four clause forms

Every clause ends with a period. Clauses may come in any order; `//` starts a comment that runs
to the end of the line.

```plant
// facts: ground terms, the initial state
mature(oak3).
axeAvailable.

// operators: a name, optional variable parameters, and up to four sections
operator GetAxe cost 2
    needs axeAvailable
    adds hasAxe.

operator ChopLog(?tree) cost 4
    needs mature(?tree), hasAxe
    adds log(?tree), felled(?tree)
    drops mature(?tree).

// goals: a conjunction of terms after ?-
?- log(oak3).
```

- **Fact**: a term with no variables. The facts form the initial state, a set (a repeat is
  harmless). Anything not stated is false (closed world).
- **Limit** (releases after 0.4.0): `limit N t1, t2.` or `limit N per ?k t1, t2.`. A promise to the
  planner that no more than `N` matching facts are ever true together. Most files need none. See
  [Limits](#limits-a-promise-the-planner-trusts) before writing one.
- **Operator**: `operator Name(?p, ?q)` (or `operator Name` with no list), then any of `cost N`,
  `needs`, `adds`, `drops`, each at most once, in any order. `needs` are preconditions, `adds` the
  facts it makes true, `drops` the facts it makes false. An omitted section is empty; an omitted
  cost is 1. A cost is a non-negative number.
- **Goal**: `?- t1, t2.` is anonymous; `name ?- t1, t2.` is named. `?- .` is the empty goal.
  Variables in a goal are read existentially (`?- log(?any).`). A file with one goal may leave it
  unnamed; with two or more goals, every goal needs a distinct name.

A **term** is `functor` or `functor(arg, ...)`. An argument is a variable (`?tree`), a bare
identifier (`oak3`, a string constant), an integer (`42`, `-7`), a double (`4.5`, `1E-3`), `true`
or `false`, or a quoted string (`"Old Tom"`). `oak` and `"oak"` are the same constant; `4` and
`4.0` are not.

## Rules that trip writers most

1. **Terms are flat.** An argument is never another term: `at(robot, room(lab))` is a
   `nestedTerm`. Add an argument or a separate fact instead: `at(robot, lab)`, `room(lab)`.
2. **No `()` for zero arguments.** Write `hasAxe`, not `hasAxe()` (`emptyArguments`).
3. **Facts are ground.** A variable in a fact is a `nonGroundFact`. Write each instance out.
4. **Every effect variable must be bound.** A variable in `adds` or `drops` must also be a
   parameter or appear in `needs`, or the load fails with `unboundEffectVariable`.
5. **Every parameter must be bindable.** A parameter must appear in `needs` or `adds`
   (`unbindableParameter`); one that appears nowhere is also an `unusedParameter`.
6. **Identifiers are ASCII:** a letter, then letters, digits, or `_`. `café`, `_tmp` and `x-y`
   fail. Names and functors are case-sensitive.
7. **Reserved words** are `operator`, `cost`, `needs`, `adds`, `drops`, `true`, `false`, and, after
   0.4.0, `limit` and `per`. None can be a functor, a name, or a variable (`?cost`), and only
   `true`/`false` can be a bare argument. Quote one to use it as a string: `label(item, "cost")`.

## Numbers: compare and change

This section needs a release after 0.4.0. Release 0.4.0 rejects these forms with `unexpectedCharacter`
or `unexpectedToken`; there, write the values out as facts (`next(3, 2)`).

```plant
ammo(2).
hp(goblin, 8).

limit 1 per ?e hp(?e, ?h).

operator Shoot(?e)
    needs hp(?e, ?h), ammo(?a), ?h > 0, ?a >= 1
    adds hp(?e, ?h - 3), ammo(?a - 1)
    drops hp(?e, ?h), ammo(?a).

operator Reload cost 2
    needs ammo(?a), ?a < 2
    adds ammo(?a + 1)
    drops ammo(?a).

goblinDown ?- hp(goblin, ?h), ?h <= 0.
```

- **A comparison** (`<`, `<=`, `>`, `>=`) stands in `needs` or in a goal, as an item of its own.
- **A sum** (`+` and `-` between variables and numbers) stands as an argument in `adds`, or on either
  side of a comparison. Nowhere else: not in a fact, a `needs` term, `drops`, `cost` or a `limit`.
- **Changing a number takes two lines.** `adds` the new fact **and** `drops` the old one. An operator
  that adds `hp(?e, ?h - 3)` and does not drop `hp(?e, ?h)` leaves both numbers true, and it still
  loads. `limit 1 per ?e hp(?e, ?h).` helps to catch the mistake: a plan that leaves two numbers true
  then fails with `limitBroken`.
- **Every variable in a comparison or a sum must be in a `needs` term** (or in a term of the goal). A
  parameter is not enough. Otherwise the load fails with `unboundNumericVariable`.
- **Give every number a lowest and a highest value**, as `?h > 0` and `?a < 2` do. With a number that
  can rise for ever, a goal with no plan runs until a limit trips.
- **Only the forward strategies plan with numbers.** The `backward` strategy refuses the file's model.

A sum in the wrong place is an `expressionNotAllowed`, at the sign:

```plant fails=expressionNotAllowed@2:32
operator Finish(?e)
    needs hp(?e, ?h), armor(?h - 3)
    adds down(?e).
```

Name the value with a variable, and compare it with the sum:

```plant
operator Finish(?e)
    needs hp(?e, ?h), armor(?x), ?x >= ?h - 3, ?x <= ?h - 3
    adds down(?e).
```

What the language lacks, and what to write instead:

| Wanted | Write |
|---|---|
| `?h = 0` with a fixed number | The number in the fact: `hp(?e, 0)`. |
| `?x = ?y` | The same variable in both terms. For a sum, two comparisons: `?x >= ?h - 3, ?x <= ?h - 3`. |
| `?h != 0` | Two operators, one with `?h < 0` and one with `?h > 0`. Often one of them is enough. |
| `min(?h + 5, 10)` | Two operators: one for `?h + 5 <= 10`, which adds `hp(?e, ?h + 5)`, and one for `?h < 10, ?h + 5 > 10`, which adds `hp(?e, 10)`. |
| `?h * 2` | `?h + ?h`. For anything else, a table of facts that the host works out. |
| `a - (b + c)` | `?a - ?b - ?c`. There are no brackets. |

`references/modeling.md` says how to keep a model that counts small.

## Limits: a promise the planner trusts

This section needs a release after 0.4.0. Release 0.4.0 stops at a limit's count with
`unexpectedToken`.

A limit states what the operators already guarantee: a robot is in one place, an item is in one room
or in the hand.

```plant
at(robot, hall).
in(cup, hall).
path(hall, lab).

limit 1 at(robot, ?place).
limit 1 per ?item in(?item, ?room), holding(?item).

operator Move(?from, ?to)
    needs at(robot, ?from), path(?from, ?to)
    adds at(robot, ?to)
    drops at(robot, ?from).

operator Take(?item, ?room)
    needs at(robot, ?room), in(?item, ?room)
    adds holding(?item)
    drops in(?item, ?room).

operator Put(?item, ?room)
    needs at(robot, ?room), holding(?item)
    adds in(?item, ?room)
    drops holding(?item).

?- in(cup, lab).
```

The number is a whole number, 1 or more. Facts that match any of the patterns are counted together.
With `per`, they are counted separately for each value of the key, and every pattern must contain
every key variable. A variable outside the key may not appear in two patterns.

**The planner trusts a limit. It does not check it against the operators.** A false limit can hide a
plan that exists, and often nothing reports it. Check each limit before you write it:

1. The facts at the start keep it.
2. Every operator that `adds` a fact the limit counts keeps it. For a limit of 1, the operator must
   also `need` and `drop` a fact the limit counts, for the same key. Above, `Take` adds
   `holding(?item)`, and needs and drops `in(?item, ?room)` for the same item.
3. **When in doubt, leave the limit out.** The planner finds plans without it.

A limit is not a rule that the planner enforces. To stop an operator from putting two things in one
place, give it a precondition. What limits are good for is turning down a goal that breaks one, such
as a robot in two places, at once and with the limit named. `references/modeling.md` says when that is
worth having.

## Prolog habits and their Planter form

| Prolog habit | What the loader says | Planter way |
|---|---|---|
| `canChop(T) :- mature(T), hasAxe.` | `rulesNotSupported` at the `:` | Put the body in the `needs` of each operator that relies on it, or have the host compute the facts and list them. |
| `at(robot, room(lab))` | `nestedTerm` at the inner `(` | Flatten: `at(robot, lab)`, plus `room(lab)` if the type matters. |
| `at(X, Y)` meaning variables | Loads, but `X` and `Y` are **constants** | Variables start with `?`: `at(?x, ?y)`. |
| `_` for "don't care" | `unexpectedCharacter` | Name it: `at(robot, ?anywhere)`. |
| `\+ raining` | `unexpectedCharacter` | Keep a positive fact for the opposite state (`dry`) and keep it in step through `adds` and `drops`. |
| `% comment` | `unexpectedCharacter` | `// comment` |
| `[a, b]` lists | `unexpectedCharacter` | One fact per item. |
| `N1 is N + 1` | `unexpectedToken` | After 0.4.0, the sum in the effect: `adds count(?n + 1)`. In 0.4.0, successors as facts: `next(1, 2). next(2, 3).` |
| `a ; b` (or) | `unexpectedCharacter` | One operator per alternative. |

The rule above, written the Planter way:

```plant
mature(oak3).
hasAxe.

// The body of canChop(T) :- mature(T), hasAxe. moved into needs.
operator ChopLog(?tree)
    needs mature(?tree), hasAxe
    adds log(?tree)
    drops mature(?tree).

?- log(oak3).
```

## Binding an effect variable

`operator Move(?from) needs at(?from) adds at(?to).` fails with `unboundEffectVariable`: `?to` is
in `adds` but in no parameter and no precondition. Make it a parameter (the planner binds it from
the goal), or name it in `needs` (bound by matching a fact), or both:

```plant
connected(hall, lab).
at(hall).

operator Move(?from, ?to)
    needs at(?from), connected(?from, ?to)
    adds at(?to)
    drops at(?from).

?- at(lab).
```

## The five load errors you will see most

How loading reports: the **syntax phase** stops at the first error and reports only that one. If
the syntax is clean, the **semantic phase** (goal names, operator and limit checks) reports every error,
sorted by line and column. Each error has a kind, a 1-based line, and a 1-based column.

| Kind | Usual cause | Fix |
|---|---|---|
| `unboundEffectVariable` (at the operator's name) | A variable in `adds` or `drops` that no parameter or `needs` term names | Add it as a parameter or bind it in `needs`. |
| `unbindableParameter` (at the operator's name) | A parameter used only in `drops`, or nowhere (then `unusedParameter` too) | Use it in `needs` (or `adds`), or remove it. |
| `nonGroundFact` (at the first variable) | A variable in a fact; often a goal missing its `?-` | Write ground facts, or make it the goal it was meant to be. |
| `unnamedGoal` (at the `?-`) | A second goal in a file whose first goal is anonymous | Name every goal: `chop ?- log(oak3).` |
| `unexpectedToken` or `unexpectedEndOfText` | A missing comma or period, a stray token, or no final `.` | End every clause with `.`; separate list items with `,`. |

`references/errors.md` has all 28 kinds, each with a failing example and its fix.

## Canonical layout

Write files in the layout the Planter writer and the language server's formatter produce: facts,
then limits (one per line), then operators, then goals, one blank line between groups and between operators; the operator
head on one line, then `needs`, `adds`, `drops` in that order, each on its own line indented four
spaces; list items separated by `, `; no `cost` when it is 1. The writer also sorts the facts; the
formatter keeps your clause order and comments.

## Lints

`planter-language-server` adds warnings that never stop a file loading: `PLANT001` (a need or goal
condition nothing supplies, usually a typo), `PLANT002` (an `adds` nothing reads), `PLANT003` (a
`drops` of something never true), `PLANT004` (one predicate name used with different arities),
`PLANT005` (a fact nothing reads), and, after 0.4.0, `PLANT006` (a limit on something nothing
supplies). `references/lints.md` has the causes, fixes, and the
`.editorconfig` settings that silence them.

## When to open each reference

- `references/grammar.md`: the full grammar, the lexical rules (identifiers, numbers, strings,
  escapes, comments, positions), and the exact canonical layout. Open it when a token or literal
  does something unexpected.
- `references/errors.md`: every load error kind with its meaning, usual cause, a failing example,
  and the fix. Open it for any load error.
- `references/lints.md`: `PLANT001`–`PLANT006`, each with an example and how to resolve or
  silence it.
- `references/modeling.md`: how to model a domain (closed world, flat terms, operators instead of
  rules, costs, named goals) and one complete worked domain. Open it before writing a new domain.

The authoritative contract is the
[Planter language design](https://github.com/scmccart/Planter/blob/main/docs/designs/language.md).
Where this skill and the design disagree, the design is right.
