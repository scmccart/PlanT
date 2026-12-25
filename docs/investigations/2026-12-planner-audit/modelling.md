# How much the model matters: one world written four ways

Run on 2026-12-25, after the report, on the Rust port in the audit's scratch harness. It is a first
measurement, not a study: one world, one second per planning call, so some outcomes were decided by the
clock and will not repeat exactly.

The courier world (a robot carries one thing at a time between four rooms) was written four ways. The
start state, the things, and the goal pool are the same in A, B and C. Every goal of one to three
conditions was planned and checked against an exhaustive forward search. The files are in `modelling/`
and the raw output is `results/modelling_courier.txt`.

| Model | How travel is written | Solvable goals | Today | Revisit selection (budgeted widening) |
|---|---|---|---|---|
| A. Paths | `Move(?from, ?to)` along `path` facts; `PickUp` and `PutDown` need the robot there | 80 | 8 | 22 |
| B. Go anywhere | `Go(?from, ?to)` to any place in one step; the host finds the route | 80 | 8 | 54 |
| C. Travel folded in | `Fetch` goes to the thing and picks it up; `Deliver` goes to the place and puts it down | 80 | 62 | 75 |
| D. Host moves | The planner does not track the robot. The host walks it to each step | 22 | 22 | 22 |

D has a smaller pool, because goals about where the robot is cannot be written.

What this shows:

- **The model decides more than the search does.** Folding travel into the actions takes today's planner
  from 8 to 62 of the same 80 goals. The search change takes the path model from 8 to 22.
- **The two add up.** Model C with the search change reaches 75 of 80.
- **Removing the path graph alone does nothing today** (8 of 80), but it lets the search change work
  (54 of 80). The remaining difficulty is the separate "be there first" condition on every action.
- **Leaving travel to the host solves everything that can still be asked**, at the price of not being
  able to ask where the robot ends up.
- **Unsolvable goals get no fast answer in any model.** Today 67 of the 92 unsolvable goals in A, B and C
  ran to a bound instead of exhausting. With the search change all 92 did, and so did all 40 in D.
- No invalid plan was returned.

Not measured: the keys-and-doors world, where travel cannot be folded away as easily because doors lock;
a plan-length limit; planning sub-goals in sequence and replanning; any of this on the .NET or
TypeScript ports.

Reproduce, from the rebuilt core harness (see README.md), through `harness/capped`:

```
WORLDS=<this folder>/modelling CFGS=widenB THREADS=2 TIMEOUT_MS=1000 CAP=20000 \
  cargo test --offline --release -p plant-language --test worlds -j 2 -- --exact worlds --nocapture
```
