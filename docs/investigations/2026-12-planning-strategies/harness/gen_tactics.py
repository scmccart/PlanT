#!/usr/bin/env python3
"""Generate a tactics world: one unit deciding where to stand, what to use, and on whom.

Usage: gen_tactics.py <out dir> <name> <width> <height> <enemies> <seed> [model]

The host is assumed to compute everything geometric before each call: which skill reaches
which enemy from which position, and which positions are safe. The planner sees them as facts.
Models: plain (one MoveTo step, planner tracks position), hp (plain plus enemy health as a
counter written with successor facts).
"""
import random
import sys

out, name, w, h, n_enemy, seed = sys.argv[1], sys.argv[2], int(sys.argv[3]), int(sys.argv[4]), int(sys.argv[5]), int(sys.argv[6])
model = sys.argv[7] if len(sys.argv) > 7 else "plain"
rng = random.Random(seed)
cells = [(x, y) for x in range(w) for y in range(h)]
pid = {c: f"p{c[0]}_{c[1]}" for c in cells}
start = (0, 0)
free = [c for c in cells if c != start]
rng.shuffle(free)
enemies = {f"e{i + 1}": free[i] for i in range(n_enemy)}
ally = free[n_enemy]
blocked = set(rng.sample(cells, max(1, len(cells) // 6)))  # cells with no line of sight out


def dist(a, b):
    return max(abs(a[0] - b[0]), abs(a[1] - b[1]))


RANGE = {"rifle": 3, "grenade": 2, "knife": 1}
facts = []
facts += [f"pos({pid[c]})." for c in cells]
facts.append(f"at(me, {pid[start]}).")
for e, ec in enemies.items():
    facts.append(f"alive({e}).")
    if model == "hp":
        facts.append(f"hp({e}, {rng.choice([1, 2, 3])}).")
for skill, r in RANGE.items():
    for c in cells:
        for e, ec in enemies.items():
            if c != ec and dist(c, ec) <= r and not (skill == "rifle" and c in blocked):
                facts.append(f"inRange({skill}, {pid[c]}, {e}).")
for c in cells:
    if dist(c, ally) <= 1:
        facts.append(f"inRange(medkit, {pid[c]}, buddy).")
    # safe: no enemy has a rifle line on this cell
    if c in blocked or all(dist(c, ec) > RANGE["rifle"] for ec in enemies.values()):
        facts.append(f"safe({pid[c]}).")
facts += ["loaded(rifle).", "has(grenade).", "ready(medkit).", "hurt(buddy)."]
if model == "hp":
    facts += ["oneLess(3, 2).", "oneLess(2, 1).", "oneLess(1, 0)."]

if model == "plain":
    attacks = """
operator Shoot(?e, ?p) cost 1
    needs at(me, ?p), inRange(rifle, ?p, ?e), alive(?e), loaded(rifle)
    adds down(?e), unloaded(rifle)
    drops alive(?e), loaded(rifle).

operator Stab(?e, ?p) cost 1
    needs at(me, ?p), inRange(knife, ?p, ?e), alive(?e)
    adds down(?e)
    drops alive(?e).

operator Grenade(?e, ?p) cost 3
    needs at(me, ?p), inRange(grenade, ?p, ?e), alive(?e), has(grenade)
    adds down(?e)
    drops alive(?e), has(grenade).
"""
else:
    attacks = """
operator Shoot(?e, ?p, ?h, ?h2) cost 1
    needs at(me, ?p), inRange(rifle, ?p, ?e), hp(?e, ?h), oneLess(?h, ?h2), loaded(rifle)
    adds hp(?e, ?h2), unloaded(rifle)
    drops hp(?e, ?h), loaded(rifle).

operator Stab(?e, ?p, ?h, ?h2) cost 1
    needs at(me, ?p), inRange(knife, ?p, ?e), hp(?e, ?h), oneLess(?h, ?h2)
    adds hp(?e, ?h2)
    drops hp(?e, ?h).

operator Grenade(?e, ?p, ?h) cost 3
    needs at(me, ?p), inRange(grenade, ?p, ?e), hp(?e, ?h), has(grenade)
    adds hp(?e, 0)
    drops hp(?e, ?h), has(grenade).
"""

ops = """
operator MoveTo(?from, ?to) cost 2
    needs at(me, ?from), pos(?to)
    adds at(me, ?to)
    drops at(me, ?from), inCover.
""" + attacks + """
operator Reload cost 2
    needs unloaded(rifle)
    adds loaded(rifle)
    drops unloaded(rifle).

operator TakeCover(?p) cost 1
    needs at(me, ?p), safe(?p)
    adds inCover.

operator Heal(?a, ?p) cost 2
    needs at(me, ?p), inRange(medkit, ?p, ?a), hurt(?a), ready(medkit)
    adds healed(?a)
    drops hurt(?a), ready(medkit).
"""

with open(f"{out}/{name}.plant", "w") as f:
    f.write(f"// Tactics world {name}: {w}x{h} positions, {n_enemy} enemies, seed {seed}, model {model}.\n")
    f.write("\n".join(facts) + "\n" + ops)
kill = (lambda e: f"down({e})") if model == "plain" else (lambda e: f"hp({e}, 0)")
goals = [kill(e) for e in enemies] + ["inCover", "healed(buddy)", "loaded(rifle)"]
with open(f"{out}/{name}.goals", "w") as f:
    f.write("\n".join(goals) + "\n")
print(name, "facts", len(facts), "goals", len(goals))
