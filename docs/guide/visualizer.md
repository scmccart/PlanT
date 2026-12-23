# The Planner Visualizer

The visualizer is a page that runs on your machine. You give it a world written in the PlanT
language and a goal, and it plans with the real TypeScript planner and plays the plan out. The world
it comes with is a lumberjack's clearing: Jack can fetch his axe, fell trees, split firewood, mend
his cabin, and make toast.

It is a tool for understanding PlanT, not part of any package.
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

You can leave out the `?-` and the final period of a PlanT goal. **Try a goal** lists goals to start
from, along with any your world text declares.

The answer is the planner's own. A plan shows its steps, what each costs, and the total. When there
is no plan, the page says that *this search* found none, which is not the same as the goal being
impossible: see [the planner's limits](#see-the-planners-limits).

Three options go to the planner as they are:

| Option | Meaning |
|--------|---------|
| Iteration limit | How many search nodes to expand before giving up. The default is the library's own, 20,000. |
| Longest plan | The most steps a plan may have. Empty means no limit. |
| Try every tied condition | The planner's `branchOverTiedConditions`: slower, and finds some plans it would miss. |

Planning runs beside the page, so you can keep working or cancel. If you change the world, the goal,
or an option afterwards, the plan is marked **Out of date** until you plan again.

## Watch the plan

**Play** acts the plan out. You can pause, step either way, change the speed, drag the slider, or
choose a step to jump to the moment before it. Everything works from the keyboard. If your system
asks for reduced motion, the picture moves from one state to the next without animation.

Beside the steps, the page explains the selected one: what it needed, added, and dropped, and every
fact before and after it. The picture between steps is drawn from those facts alone, so it looks the
same however you got there.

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

In your own host, leave movement out of the operators and let the host move the agent to where each
step happens. If distance should affect the plan, make it part of a step's cost.

## See the planner's limits

Three of the goals under **Try a goal** show documented limits, and each says what to look for:

| Goal | What happens |
|------|--------------|
| Toast and a repaired cabin | The plan costs 22. A valid plan costs 19. |
| Toast, a repaired cabin, and firewood | The search is exhausted. A valid plan costs 25. |
| Firewood, with walking in the world | The search reaches its iteration limit. |

The tests check each of these outcomes, and check by simulation that the plans costing 19 and 25 are
valid. "Completeness Boundary" in [`docs/designs/planner.md`](../designs/planner.md) explains why the
planner misses them and what to do about it.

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
