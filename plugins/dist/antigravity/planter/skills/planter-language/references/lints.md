# Planter lints: `PLANT001`–`PLANT006`

`planter-language-server` (Planter 0.4.0; `PLANT006` needs a later release) reports lints as warnings for
likely mistakes. A lint
never changes whether a file loads: every example below loads. Lints run only when the file has no
syntax error. Their IDs are stable; an ID always means the same check. The source is the
[language server guide](https://github.com/scmccart/Planter/blob/main/docs/guide/language-server.md#lints).

## How the lints read a file

A predicate is its name **and arity**: `mature/1` and `mature/0` are different predicates. Each
use of a predicate plays one role:

- **supplies** it: an initial fact, or a term in `adds`;
- **reads** it: a term in `needs`, or a goal condition;
- **drops** it: a term in `drops`;
- **limits** it: a pattern of a `limit`. This neither supplies nor reads the predicate.

The lints compare these roles across the whole file. The file is all they see: a fact the host
asserts at runtime, or an effect the host reacts to, looks unsupplied or unread. Exclude those
predicates in `.editorconfig` (below).

| ID | Reports |
|---|---|
| `PLANT001` | A predicate is needed or queried, but no fact or operator supplies it. |
| `PLANT002` | An operator adds a predicate that nothing needs or queries. |
| `PLANT003` | An operator drops a predicate that is never true. |
| `PLANT004` | One predicate name is used with different numbers of arguments. |
| `PLANT005` | An initial fact's predicate is never needed or queried. |
| `PLANT006` | A limit counts a predicate that no fact or operator supplies. |

## `PLANT001`: unsupplied predicate

**Reports** a `needs` term or goal condition whose predicate no fact and no `adds` supplies. The
planner can never satisfy it, so every operator needing it is dead.

```plant
mature(oak).
axeAvailable.

operator GetAxe
    needs axeAvailable
    adds hasAx.

operator ChopLog(?tree)
    needs mature(?tree), hasAxe
    adds log(?tree).

?- log(oak).
```

`hasAxe` in `ChopLog`'s `needs` is reported, since the only supplier adds `hasAx`. The same typo
makes `hasAx` a `PLANT002`.

**Resolve:** fix the spelling or arity, add the operator or fact that supplies it, or, if the host
asserts it at runtime, exclude it: `plant_diagnostic.PLANT001.excluded_predicates = hasAxe/0`.

## `PLANT002`: unread effect

**Reports** an `adds` term whose predicate no `needs` term and no goal reads. It cannot help any
plan.

```plant
mature(oak).

operator ChopLog(?tree) cost 4
    needs mature(?tree)
    adds log(?tree), felled(?tree).

?- log(oak).
```

`felled(?tree)` is reported.

**Resolve:** if it is a typo for a predicate something reads, fix it. If nothing should read it,
remove it. If the host reads it (a game playing an animation, a log), keep it and exclude it:
`plant_diagnostic.PLANT002.excluded_predicates = felled/1`.

## `PLANT003`: pointless drop

**Reports** a `drops` term whose predicate no fact holds and no operator adds, so the drop can
never remove anything.

```plant
dry.

operator Swim
    needs dry
    drops wet.
```

`wet` is reported. The intent was probably `drops dry` (and `adds wet`).

**Resolve:** drop the predicate that is actually true, fix the spelling, or remove the term. If
the host asserts the predicate at runtime, exclude it.

## `PLANT004`: arity mismatch

**Reports** a use of a predicate name with a different number of arguments than its other uses.
The arity used most often is taken as intended (a tie goes to the arity used first), and the other
uses are reported.

```plant
mature(oak).
mature(elm).

operator ChopLog
    needs mature
    adds log.

?- log.
```

The `mature` in `needs` is reported, not the facts. The same mistake shows up as `PLANT001` on the
`needs` term (nothing supplies `mature/0`) and `PLANT005` on the facts (nothing reads `mature/1`).

**Resolve:** make the arities agree. Here, add a parameter and use it:

```plant
mature(oak).
mature(elm).

operator ChopLog(?tree)
    needs mature(?tree)
    adds log(?tree).

?- log(oak).
```

If two different predicates really share a name, rename one.

## `PLANT005`: unread fact

**Reports** an initial fact whose predicate no `needs` term and no goal reads. It cannot affect
any plan.

```plant
raining.
axeAvailable.

operator GetAxe
    needs axeAvailable
    adds hasAxe.

?- hasAxe.
```

`raining` is reported.

**Resolve:** remove it, use it where it was meant to matter (a `needs` term), or, for world files
the host keeps for its own use, turn the lint off for those files.

## `PLANT006`: pointless limit

**Reports** a pattern of a `limit` whose predicate no fact holds and no operator adds. The pattern
counts nothing, so the limit you meant to state is missing.

```plant
onTable(cup).

limit 2 hoding(?item).

operator Take(?item)
    needs onTable(?item)
    adds holding(?item)
    drops onTable(?item).

?- holding(cup).
```

`hoding(?item)` is reported. In a limit with several patterns, each one that nothing supplies is.

**Resolve:** fix the spelling or the arity, or remove the pattern. If the host asserts the predicate at
runtime, exclude it.

## Configuring and silencing lints

Lints are configured in `.editorconfig`, read the way any EditorConfig tool reads it: the nearest
file wins, and `root = true` stops the search upward. Load errors cannot be configured. Two keys
exist for each ID:

| Key | Values |
|---|---|
| `plant_diagnostic.<ID>.severity` | `none` (off), `suggestion` (information), `warning` (default), `error` |
| `plant_diagnostic.<ID>.excluded_predicates` | comma-separated `name/arity` entries, such as `felled/1, raining/0` |

```ini
root = true

[*.plant]
# A precondition nothing supplies is a real bug here: make it an error.
plant_diagnostic.PLANT001.severity = error
# Except this fact, which the game asserts at runtime.
plant_diagnostic.PLANT001.excluded_predicates = daylight/0
# The game engine reads these effects.
plant_diagnostic.PLANT002.excluded_predicates = felled/1, doorOpened/1

[host/*.plant]
# World files list every fact the game knows about, used or not.
plant_diagnostic.PLANT005.severity = none
```

- The ID may be written in any case: `PLANT001` and `plant001` are the same key.
- An excluded predicate is exempt from that one lint only.
- An unrecognized severity leaves the lint at its default. A malformed exclusion entry (such as
  `felled` without `/1`) is skipped and the rest of the list still applies. Both are logged to the
  editor's language-server log.
- Unsaved buffers use the defaults. Saving `.editorconfig` updates open files' diagnostics in
  editors that let the server watch files; otherwise the change applies on the next open or save.

Prefer fixing the file over silencing a lint. Silence one only when the host, not the file,
supplies or reads the predicate.
