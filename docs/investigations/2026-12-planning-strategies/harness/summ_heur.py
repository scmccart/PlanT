#!/usr/bin/env python3
"""Summarise run_heur_*.txt: per world, number of objectives, heuristic and tie-break.

Best cost per goal: forward search where recorded (run_tactics_sml.txt), otherwise the lowest
cost any configuration found.
"""
import re
import sys
from collections import defaultdict

best = {}
for path in sys.argv[2:]:
    for line in open(path):
        m = re.match(r"ROW (\S+) \| (.*?) \| best=Some\((\d+)\)", line)
        if m:
            best[(m.group(1), m.group(2))] = int(m.group(3)) / 1000

rows = []
pre = {}
for line in open(sys.argv[1]):
    m = re.match(r"PRE (\S+) \| (.*?) \| relaxed facts (\d+) rounds (\d+) us (\d+)", line)
    if m:
        pre[(m.group(1), m.group(2))] = int(m.group(5))
    m = re.match(r"HEUR (\S+) \| (.*?) \| mode=(\d) heur=(\w+) tie=(\d) \| cost=(\S+) nodes=(\d+) us=(\d+) valid=(\w+)", line)
    if m:
        w, g, mode, heur, tie, cost, nodes, us, valid = m.groups()
        rows.append((w, g, mode, heur, tie, None if cost.startswith("FAIL") else float(cost), int(nodes), int(us), valid == "true"))

found = defaultdict(lambda: float("inf"))
for w, g, _, _, _, cost, *_ in rows:
    if cost is not None:
        found[(w, g)] = min(found[(w, g)], cost)

agg = defaultdict(list)
for w, g, mode, heur, tie, cost, nodes, us, valid in rows:
    k = len(g.split(", "))
    agg[(w, k, mode, heur, tie)].append((g, cost, nodes, us, valid))

print(f"precompute us: median {sorted(pre.values())[len(pre) // 2]}" if pre else "")
print(f"{'world':11} k mode {'heur':6} tie  goals solved optimal  nodes med/p90/max        ms med/max   invalid")
for (w, k, mode, heur, tie), v in sorted(agg.items()):
    s = [x for x in v if x[1] is not None]
    opt = sum(1 for x in s if abs(x[1] - best.get((w, x[0]), found[(w, x[0])])) < 1e-9)
    n = sorted(x[2] for x in s) or [0]
    t = sorted(x[3] for x in s) or [0]
    inv = sum(1 for x in v if not x[4])
    print(f"{w:11} {k} {mode:4} {heur:6} {tie:3} {len(v):6} {len(s):6} {opt:7}  {n[len(n) // 2]:6}/{n[int(len(n) * .9)]:6}/{n[-1]:6}  {t[len(t) // 2] / 1000:7.1f}/{t[-1] / 1000:7.1f}   {inv}")
