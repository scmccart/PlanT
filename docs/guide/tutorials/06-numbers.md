# Tutorial 06: Numbers

**This tutorial's code**: [`examples/Planter.Examples.Skirmish/Program.cs`](../../../dotnet/examples/Planter.Examples.Skirmish/Program.cs).
The Rust and TypeScript ports plan the same text in their tests, and get the same plan.

A fact can hold a number, such as `hp(goblin, 8)`. This tutorial shows operators that compare such a
number and change it.

## The scenario

A goblin with 8 health stands in the yard. A shot takes 3 health and one round of ammunition. You are
at the door with two rounds, and the gun holds no more than two:

```plant
ammo(2).
at(door).
hp(goblin, 8).
path(door, yard).
sees(yard, goblin).

operator Go(?to) cost 2
    needs at(?from), path(?from, ?to)
    adds at(?to)
    drops at(?from).

operator Shoot(?e)
    needs at(?p), sees(?p, ?e), hp(?e, ?h), ammo(?a), ?h > 0, ?a >= 1
    adds hp(?e, ?h - 3), ammo(?a - 1)
    drops hp(?e, ?h), ammo(?a).

operator Reload cost 2
    needs ammo(?a), ?a < 2
    adds ammo(?a + 1)
    drops ammo(?a).

goblinDown ?- hp(goblin, ?h), ?h <= 0.
```

## Step by step

1. **A fact gives the variable its number.** `hp(?e, ?h)` matches `hp(goblin, 8)`, so `?h` is 8. Every
   variable you compare or compute with must also stand in a fact in `needs`, or in a fact of the
   goal. Otherwise the text does not load (`unboundNumericVariable`).

2. **A comparison is a condition of its own.** `?a >= 1` says that a shot needs a round. You can use
   `<`, `<=`, `>` and `>=`, in `needs` and in a goal.

3. **A sum stands in `adds`.** `hp(?e, ?h - 3)` adds the fact with the new number, here
   `hp(goblin, 5)`. A sum has only `+` and `-`.

4. **Drop the old number yourself.** Without `drops hp(?e, ?h)`, the goblin would have 8 health and 5
   health at once. The [limit](../concepts.md#limits-what-you-promise-the-planner)
   `limit 1 per ?e hp(?e, ?h).` helps to catch that mistake.

5. **Every number has a lowest and a highest value.** `?h > 0` stops shots at a beaten goblin, and
   `?a < 2` stops reloading a full gun. Without the second one, ammunition could rise for ever, and a
   goal with no plan would run until a limit trips.

## The plan

```text
Plan: Go(yard) → Shoot(goblin) → Reload → Shoot(goblin) → Shoot(goblin)
Total cost: 7
```

Three shots are needed and there are two rounds, so the planner reloads once. The health falls from 8
to 5, 2 and -1, and -1 meets the goal's `?h <= 0`. To reload between the two last shots would cost the
same. Which of two equal plans you get is the same in every run.

## When a number drifts

A plan is exact about numbers. Its first shot expects `hp(goblin, 8)`. If the goblin has 7 when you
carry the plan out, `Validate` reports it, although three shots would still do:

```text
With 7 health: PreconditionsNotMet at step 1, missing [hp(goblin, 8)]
```

Plan again from the state you have, as in [Tutorial 05](05-execution-loop.md).

## Only the forward strategies count

`forward`, the default, and `forwardFast` plan with numbers. `backward` refuses the model before it
searches:

```text
Refused: strategy 'backward', operator 'Shoot': it compares or computes numbers
```

## Run it

```bash
dotnet run --project dotnet/examples/Planter.Examples.Skirmish
```

The example checks the plan, the drift and the refusal, and fails if one differs from this page.

## Where to go next

- [Counting and thresholds](../modelling.md#counting-and-thresholds-counting-and-thresholds) in the
  modelling guide: how to keep such a model small, and how to heal up to a maximum.
- [Concepts § Numbers](../concepts.md#numbers-compare-and-change): the exact rules.
