# The Planner Visualizer

The visualizer is a page that runs on your machine. You give it a world written in the Planter
language and a goal, and it plans with the real TypeScript planner, plays the plan out, and shows how
the planner searched for it. It always plans with the `backward`
[strategy](concepts.md#choosing-the-search), the one that reports its search. A host's default call
searches forward, and can return another plan for the same goal. The world it comes with is a lumberjack's clearing: Jack can fetch his axe, fell trees, split firewood, mend
his cabin, and make toast.

It is a tool for understanding Planter, not part of any package.
[ADR-0015](../adr/0015-visualizer-is-an-unpublished-tool-over-the-typescript-port.md) records why it
lives in `tools/`.

## Start it

You need a clone of the repository and the Node version in `tools/visualizer/.nvmrc`. From the root
of the clone:

```sh
cd tools/visualizer
npm ci
npm run dev
```

Open the address it prints. Once the packages are installed it needs no network, and nothing you
type leaves your machine.

## Plan a goal

Type what should be true at the end, and choose **Plan**:

- `cabinRepaired` is one condition.
- `fireLit, firewood(?t)` is two, planned together. `?t` stands for any tree.

You can leave out the `?-` and the final period of a Planter goal. **Try a goal** lists goals to start
from, along with any your world text declares.

The answer is the planner's own. A plan shows its steps, what each costs, and the total. When there
is no plan, the page says that *this search* found none, which need not mean that the goal is
impossible: see [the planner's limits](#see-the-planners-limits).

Four options go to the planner as they are:

| Option | Meaning |
|--------|---------|
| Iteration limit | How many search nodes to expand before giving up. The default is the library's own, 20,000. |
| Longest plan | The most steps a plan may have. Empty means no limit. |
| Alternative conditions | The planner's `maxSelectionRevisits`: how many times one plan may depart from the conditions the planner prefers. Empty means no limit, and 0 stops the search after its first pass. |
| Prefer every tied condition | The planner's `branchOverTiedConditions`: slower, and can find a cheaper plan. |

Planning runs beside the page, so you can keep working or cancel. If you change the world, the goal,
or an option afterwards, the plan is marked **Out of date** until you plan again.

## Watch the plan

**Play** acts the plan out. You can pause, step either way, change the speed, drag the slider, or
choose a step to jump to the moment before it. Everything works from the keyboard. If your system
asks for reduced motion, the picture moves from one state to the next without animation.

Beside the steps, the page explains the selected one: what it needed, added, and dropped, and every
fact before and after it. The picture between steps is drawn from those facts alone, so it looks the
same however you got there.

## Read the search

Under the plan, **How the planner searched** shows the search as a tree. The planner works backward,
so the goal is at the top, and each box below is one way of getting closer to the starting facts:

- The first line is how the search got there. An operator in bold, such as `Split(?t2)`, is a step
  added in front of the steps found so far. A fact, such as `tree(oak1)`, was already true and
  supplied a condition.
- The second line is what still has to be supplied.
- The third is the cost so far and the planner's estimate of what is left. The planner takes up the
  box with the lowest sum of the two next.
- The number in the corner is the order in which the planner took the box up. **Next expanded**
  follows that order, and shows it jumping from one branch to another.

Variables get a number when an operator is used, so `?t2` and `?t3` are different trees until
something settles them.

The boxes on the way to the plan are filled in, and a box with a dashed edge was never taken up.
Select a box to see all of its conditions, which one the planner worked on, and what came of it.
Choosing a step of the plan selects the box that added it.

You can drag the tree, zoom with the buttons or with Ctrl and the wheel, and move with the arrow
keys. A large search is cut to 2,000 boxes, the first ones of each pass and the way to the plan, and
the page says how many there were.

### Passes

At every box the planner prefers one condition, and its first pass works only on those. If that pass
finds no plan, the planner starts again from the goal in a pass that may work on another condition,
an **alternative**, once on the way down. Later passes allow two, and then any number. Each pass is a
tree of its own, and the buttons above the tree switch between them. The one that found the plan says
so.

A box reached through an alternative has **alternative** written above it and a dotted line leading
to it. The number in the corner runs on from one pass to the next, so **Next expanded** takes you
from the end of one tree into the next.
[Selection commitment](concepts.md#selection-commitment) explains why the passes are needed.

### Dead ends

A dead end is a box the planner took up and got nothing from. **Next dead end** goes to each in turn,
and the page gives the planner's reason. There are two sorts:

- **Nothing supplies the condition.** Plan `fish(jack)`: no fact or operator supplies it.
- **Every candidate was rejected.** Plan `log(oak1), firewood(oak1)`: `Split` would remove
  `log(oak1)`, which is still needed.

Everything here is what the planner reported during the one call that gave the outcome. The page
does not repeat or reconstruct the search. Your own host can receive the same reports: see "Search
Observation" in [`docs/designs/planner.md`](../designs/planner.md).

## Change the world

The world is text you can edit. Errors appear with their line and column as you type, and planning
waits until the text loads. [`docs/designs/language.md`](../designs/language.md) defines the
language. Some things to try:

- Add `tree(birch1).` and it appears in the clearing.
- Make `GatherSticks` cost 1 and see which plans change.
- Add an operator of your own. One the scene has no picture for is still played, by name. A fact it
  has no picture for is listed under the scene.

**Undo edits** restores the original text. Edits last until you reload the page.

## Why nobody walks in the plan

Jack walks about the clearing, yet no plan has a walking step, and the lumberjack world has no
places in it. The world says what must be done. Getting to where it is done is the scene's job, and
[`docs/designs/planner.md`](../designs/planner.md#plan-output-and-execution) gives movement to the
host in the same way.

This is more than tidiness. Choose **Firewood, with walking in the world** to plan the same job in a
world with places, paths, and a `Walk` operator. The search reaches its 20,000-node limit without a
plan. Working backward, each way of arriving somewhere opens more ways of having got there first.

That is a limit of the `backward` strategy and not of the world. The default strategy, `forward`, plans
the same goal in 13 steps after expanding 35 nodes. So a host can keep movement in its operators when
the plan should say how to get somewhere. When it need not, leaving movement to the host keeps plans
short under any strategy, and distance can still count as part of a step's cost. The
[modelling guide](modelling.md) compares the ways of writing a world with movement in it.

## Worlds with numbers

A world can [compare and compute numbers](concepts.md#numbers-compare-and-change). This tool loads one,
and then says that it cannot plan it: it always searches `backward`, which refuses such a model before
it searches. The default strategy, `forward`, plans it, so call the library from code.

## See the planner's limits

Four of the goals under **Try a goal** show documented limits of the `backward` strategy, and each says
what to look for. The default strategy has none of them: it finds the plans costing 19 and 25 and
solves the walking goal.

| Goal | What happens |
|------|--------------|
| Toast and a repaired cabin | The plan costs 22. A valid plan costs 19. |
| Toast, a repaired cabin, and firewood: first pass only | The search is exhausted. A valid plan costs 25. |
| Toast, a repaired cabin, and firewood | The first pass is exhausted, and the second finds a plan. It costs 28. |
| Firewood, with walking in the world | The search reaches its iteration limit. |

The second and third are the same goal. The second sets **Alternative conditions** to 0, so there is
only the first pass. The search shows why that pass fails. Both dead ends give the same reason:
`TakeAxe` would remove `axeInShed`, which is still needed. The planner has already placed one
`TakeAxe`, and it places each further step in front of the ones it has. A job placed in front of
`TakeAxe` needs the axe sooner, so it needs a `TakeAxe` of its own, and that would leave no axe in the
shed for the one already placed.
The valid plan takes the axe before all three jobs, but the first pass never gets to that order.

The third goal has the default options. Its second pass finds a plan with one alternative on the way.
The planner returns the first plan it finds, so it is not the cheapest.

In the walking goal, go down from the goal and most of the boxes you meet are `Walk`.

The tests check each of these outcomes, and check by simulation that the plans costing 19 and 25 are
valid. [Completeness Boundary](../designs/planner.md#completeness-boundary) in the planner design
describes these limits and what to do about them. The walking one is measured but not fully diagnosed.

## See what a limit does

A world can state limits: what is already true of it and its operators only imply. The world
**Lumberjack with walking and limits** is the walking world with three of them at the end.

- **A goal that breaks a limit is turned down at once.** Choose **Jack in two places, in a world with
  limits**. The planner answers without a search and names the limit. The same goal in the walking
  world reaches the iteration limit.
- **A limit cuts branches off.** Plan any other goal there and look at the rejected candidates. Some
  are rejected because they would leave conditions that no state can satisfy together, and the reason
  names the limit.
- **A false limit is reported.** Add `limit 1 tree(?t).` to the lumberjack world, which has three
  trees. The outcome names the limit and the facts that break it.

The limits do not make the planner find firewood in the walking world: that search still reaches its
iteration limit.

## Work on it

The commands and conventions are in [`tools/visualizer/CLAUDE.md`](../../tools/visualizer/CLAUDE.md).
What the tool must do is the `planner-visualizer` capability under `openspec/`.

The link between a world and its picture is data, in
[`src/worlds/lumberjack/scene.ts`](../../tools/visualizer/src/worlds/lumberjack/scene.ts). It says
how each fact is drawn, and where each operator happens and what it looks like:

```ts
Chop: { at: { argument: 0 }, action: "swing" },
```

Here `Chop(oak1)` is acted out at the spot belonging to `oak1`, by swinging the axe.
